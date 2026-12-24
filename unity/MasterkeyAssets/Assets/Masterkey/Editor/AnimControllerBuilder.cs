using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnimationEventSystem;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Masterkey.Build
{
    /// <summary>
    /// 依 AnimControllerSpec.json 建出 Masterkey 自己的 launcher controller。
    /// 狀態、參數、轉換與每個狀態的事件元件（AnimationEventsStateBehaviour＋AnimatorControllerStaticData）照原生 M203，
    /// 原生 operation 照常運作。clip：Masterkey 自製的（Assets/Masterkey/Animations/&lt;名稱&gt;.anim）優先，沒有時用佔位 clip，
    /// 由 relink 指回遊戲的 clip（relink_map.json）。
    /// </summary>
    public static class AnimControllerBuilder
    {
        public const string SpecPath = "Assets/Masterkey/Editor/AnimControllerSpec.json";
        public const string AnimFolder = "Assets/Masterkey/Animation";
        public const string ControllerPath = AnimFolder + "/masterkey_launcher.controller";
        public const string StaticDataPath = "Assets/Masterkey/Animation/masterkey_launcher_StaticData.asset";
        public const string AuthoredClipFolder = "Assets/Masterkey/Animations";
        public const string PlaceholderClipFolder = PrefabSpec.PlaceholderFolder + "/Anim";
        /// <summary>tools/anim/clip_bindings.py 在本機產生（build-bundle.ps1），不提交。</summary>
        public const string ClipBindingsPath = "../../build/anim/m203_clip_bindings.json";
        private static ClipBinding[] _bindings;
        private static readonly HashSet<string> Generated = new HashSet<string>();

        private static ClipBinding[] Bindings()
        {
            if (_bindings == null)
            {
                if (!File.Exists(ClipBindingsPath)) throw new InvalidOperationException($"{ClipBindingsPath} is missing; run tools/anim/clip_bindings.py");
                _bindings = JsonUtility.FromJson<ClipBindingFile>(File.ReadAllText(ClipBindingsPath)).clips;
            }
            return _bindings;
        }

        /// <summary>佔位 clip 名稱（＝遊戲 clip 名稱）；CI 把它們放進 placeholder bundle，relink 指回遊戲。</summary>
        public static readonly List<string> PlaceholderClips = new List<string>();

        public static AnimatorController Build()
        {
            PlaceholderClips.Clear();
            _bindings = null;
            Generated.Clear();
            var spec = JsonUtility.FromJson<SpecRoot>(File.ReadAllText(SpecPath)).@base;
            PrefabBuilder.Folder(Path.GetDirectoryName(ControllerPath).Replace('\\', '/'));
            AssetDatabase.DeleteAsset(ControllerPath);
            AssetDatabase.DeleteAsset(StaticDataPath);

            var data = ScriptableObject.CreateInstance<AnimatorControllerStaticData>();
            data._stateHashToEventsCollection = new List<EventsCollection>();
            data._stateHashToLActionSetups = new List<LActionSetup>();
            AssetDatabase.CreateAsset(data, StaticDataPath);

            var controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            foreach (var p in spec.parameters)
            {
                controller.AddParameter(new AnimatorControllerParameter
                {
                    name = p.name, type = (AnimatorControllerParameterType)p.type,
                    defaultFloat = p.defaultFloat, defaultInt = p.defaultInt, defaultBool = p.defaultBool,
                });
            }

            foreach (var old in AssetDatabase.FindAssets("t:AvatarMask", new[] { AnimFolder }))
                AssetDatabase.DeleteAsset(AssetDatabase.GUIDToAssetPath(old));
            var layers = new List<AnimatorControllerLayer>();
            for (var i = 0; i < spec.layers.Length; i++)
            {
                var l = spec.layers[i];
                var machine = i == 0 ? controller.layers[0].stateMachine : new AnimatorStateMachine { name = l.name, hideFlags = HideFlags.HideInHierarchy };
                if (i > 0) AssetDatabase.AddObjectToAsset(machine, controller);
                machine.name = l.name;
                layers.Add(new AnimatorControllerLayer
                {
                    name = l.name, stateMachine = machine, defaultWeight = l.defaultWeight,
                    blendingMode = (AnimatorLayerBlendingMode)l.blendingMode, syncedLayerIndex = l.syncedLayerIndex, iKPass = l.ikPass,
                    avatarMask = Mask(l),
                });
            }
            controller.layers = layers.ToArray();
            var weightTarget = WeightTarget(spec);

            for (var i = 0; i < spec.layers.Length; i++)
            {
                var l = spec.layers[i];
                var machine = controller.layers[i].stateMachine;
                var states = new Dictionary<string, AnimatorState>();
                var position = 0;
                foreach (var s in l.states)
                {
                    var state = machine.AddState(s.name, new Vector3(250 * (position % 5), 100 * (position / 5), 0));
                    position++;
                    state.speed = s.speed;
                    state.cycleOffset = s.cycleOffset;
                    state.mirror = s.mirror;
                    state.writeDefaultValues = s.writeDefaults;
                    state.tag = s.tag ?? "";
                    if (!string.IsNullOrEmpty(s.speedParameter)) { state.speedParameter = s.speedParameter; state.speedParameterActive = true; }
                    state.motion = Motion(s.motion, controller);
                    if (s.motion != null && !string.IsNullOrEmpty(s.motion.placeholder) && state.motion is AnimationClip stand && stand.name != s.motion.clip)
                        state.speed = s.speed * stand.length / s.motion.lengthSec; // 暫代 clip 以速度對齊目標時長
                    if (s.behaviour != null && !string.IsNullOrEmpty(s.behaviour.fullName)) AddEvents(state, s.behaviour, data);
                    foreach (var w in s.layerWeights ?? new LayerWeight[0]) AddLayerWeight(state, w, weightTarget);
                    states[s.name] = state;
                }
                if (!string.IsNullOrEmpty(l.defaultState)) machine.defaultState = states[l.defaultState];
                foreach (var s in l.states)
                    foreach (var t in s.transitions ?? new Transition[0])
                        Configure(t.to == "exit" ? states[s.name].AddExitTransition() : states[s.name].AddTransition(states[t.to]), t);
                foreach (var t in l.anyStateTransitions ?? new Transition[0])
                    Configure(machine.AddAnyStateTransition(states[t.to]), t);
            }

            CheckAuthoredMasks(spec);
            EditorUtility.SetDirty(data);
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            return controller;
        }

        /// <summary>
        /// 自製 clip 驅動的每條路徑都必須在該層遮罩內啟用，否則被濾掉、畫面不動（手部層遮罩只有 M203 的路徑）。
        /// </summary>
        private static void CheckAuthoredMasks(SpecBase spec)
        {
            foreach (var l in spec.layers)
            {
                if (l.mask == null || l.mask.Length == 0) continue;
                var active = new HashSet<string>(l.mask.Where(m => m.weight > 0.5f).Select(m => m.path));
                foreach (var s in l.states)
                {
                    if (s.motion == null || string.IsNullOrEmpty(s.motion.clip)) continue;
                    var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{AuthoredClipFolder}/{s.motion.clip}.anim");
                    if (clip == null) continue;
                    var missing = AnimationUtility.GetCurveBindings(clip).Select(b => b.path).Distinct().Where(p => !active.Contains(p)).ToArray();
                    if (missing.Length > 0)
                        throw new InvalidOperationException($"{l.name}.{s.name}: {clip.name} animates paths outside the layer mask: {string.Join(", ", missing)}");
                }
            }
        }

        /// <summary>
        /// 層的骨骼遮罩照遊戲編譯好的 controller（提取的 .controller 沒有遮罩）。沒有遮罩時瞄具距離層（權重 1）會蓋掉整個手部層，
        /// 手停在瞄具姿勢不動。
        /// </summary>
        private static AvatarMask Mask(Layer l)
        {
            if (l.mask == null || l.mask.Length == 0) return null;
            var mask = new AvatarMask { transformCount = l.mask.Length };
            for (var i = 0; i < l.mask.Length; i++)
            {
                mask.SetTransformPath(i, l.mask[i].path);
                mask.SetTransformActive(i, l.mask[i].weight > 0.5f);
            }
            AssetDatabase.CreateAsset(mask, $"{AnimFolder}/masterkey_launcher_{l.name.Replace(' ', '_')}.mask");
            return mask;
        }

        /// <summary>
        /// 層權重元件的目標層索引。規格以名稱記錄（遊戲版本之間層的順序會變），有任何狀態使用層權重時名稱必須存在。
        /// </summary>
        private static int WeightTarget(SpecBase spec)
        {
            var index = Array.FindIndex(spec.layers, l => l.name == spec.layerWeightTarget);
            var used = spec.layers.Any(l => l.states.Any(s => s.layerWeights != null && s.layerWeights.Length > 0));
            if (used && index < 0) throw new InvalidOperationException($"layer weight target '{spec.layerWeightTarget}' is not a layer of the controller");
            return index;
        }

        /// <summary>DefaultNamespace.LayerWeightStateController：照原生在狀態中設定目標層的權重。</summary>
        private static void AddLayerWeight(AnimatorState state, LayerWeight w, int targetLayer)
        {
            var behaviour = state.AddStateMachineBehaviour<DefaultNamespace.LayerWeightStateController>();
            behaviour.TargetLayerIndex = targetLayer;
            behaviour.StartValue = w.start;
            behaviour.EndValue = w.end;
            behaviour.LayerWeight = new AnimationCurve((w.keys ?? new CurveKey[0]).Select(k => new Keyframe(k.time, k.value, k.inSlope, k.outSlope, k.inWeight, k.outWeight)
            {
                weightedMode = (WeightedMode)k.weightedMode,
            }).ToArray());
            EditorUtility.SetDirty(behaviour);
        }

        /// <summary>FullNameHash 必須等於 Animator.StringToHash(FullName)（事件依它找狀態）。不符時建置失敗。</summary>
        private static void AddEvents(AnimatorState state, Behaviour b, AnimatorControllerStaticData data)
        {
            if (Animator.StringToHash(b.fullName) != b.fullNameHash)
                throw new InvalidOperationException($"FullNameHash of {b.fullName} is {b.fullNameHash}, expected {Animator.StringToHash(b.fullName)}");
            var behaviour = state.AddStateMachineBehaviour<AnimationEventsStateBehaviour>();
            behaviour.EventsContainer = new AnimationEventsContainer();
            behaviour.FullName = b.fullName;
            behaviour.FullNameHash = b.fullNameHash;
            behaviour.EventsData = data;
            behaviour.EventsListId = data._stateHashToEventsCollection.Count;
            data._stateHashToEventsCollection.Add(new EventsCollection
            {
                _animationEvents = (b.events ?? new Event[0]).Select(e => new AnimationEventSystem.AnimationEvent
                {
                    _functionName = e.name,
                    _functionNameHash = e.nameHash,
                    _time = e.normalizedTime,
                    Enabled = e.enabled,
                    Parameter = new AnimationEventParameter
                    {
                        StringParam = e.param ?? "", ParamType = (EAnimationEventParamType)e.paramType,
                        BoolParam = e.paramBool, FloatParam = e.paramFloat, IntParam = e.paramInt,
                    },
                    EventConditions = (e.conditionList ?? new EventCond[0]).Select(c => new EventCondition
                    {
                        ParameterName = c.parameter, ConditionParamType = (EEventConditionParamTypes)c.paramType,
                        ConditionMode = (EEventConditionModes)c.mode, BoolValue = c.@bool, FloatValue = c.@float, IntValue = c.@int,
                    }).ToList(),
                }).ToList(),
            });
            EditorUtility.SetDirty(behaviour);
        }

        private static UnityEngine.Motion Motion(MotionSpec m, AnimatorController controller)
        {
            if (m == null) return null;
            if (!string.IsNullOrEmpty(m.placeholder))
            {
                // Masterkey 自己的狀態（tools/anim/masterkey_states.json）：自製 clip 優先，沒有時用 M203 的暫代 clip。
                var authored = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{AuthoredClipFolder}/{m.clip}.anim");
                return authored != null ? authored : Clip(m.placeholder, 0f);
            }
            if (!string.IsNullOrEmpty(m.clip)) return Clip(m.clip, m.lengthSec);
            if (m.blendTree == null || m.blendTree.children == null || m.blendTree.children.Length == 0) return null;
            var tree = new BlendTree
            {
                name = "Blend Tree", hideFlags = HideFlags.HideInHierarchy,
                blendParameter = m.blendTree.parameter, blendParameterY = m.blendTree.parameterY,
                blendType = (BlendTreeType)m.blendTree.type, minThreshold = m.blendTree.minThreshold, maxThreshold = m.blendTree.maxThreshold,
                useAutomaticThresholds = m.blendTree.useAutomaticThresholds,
            };
            AssetDatabase.AddObjectToAsset(tree, controller);
            foreach (var c in m.blendTree.children) tree.AddChild(Clip(c.clip, c.lengthSec), c.threshold);
            var children = tree.children;
            for (var i = 0; i < children.Length; i++) children[i].timeScale = m.blendTree.children[i].timeScale;
            tree.children = children;
            return tree;
        }

        /// <summary>自製 clip 優先；否則建立同名、同長度的佔位 clip（relink 指回遊戲）。</summary>
        public static AnimationClip Clip(string name, float lengthSec)
        {
            var authored = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{AuthoredClipFolder}/{name}.anim");
            if (authored != null) return authored;
            // 開發中新加的狀態還沒有自製 clip 時先用 M203 的 clip（佔位 clip，relink 指回遊戲），controller 照樣建得出來；
            // 正式建置由 AnimValidator 拒絕（exit 45，2026-11-10 起每個狀態都有自製 clip）。
            PrefabBuilder.Folder(PlaceholderClipFolder);
            var path = $"{PlaceholderClipFolder}/{name}.anim";
            // 同一個 clip 可能被多個狀態使用（例如 PATROL 也用切換動作）；每次建置只重建一次，不能刪掉別的狀態正在引用的 clip。
            if (Generated.Contains(name)) return AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            // 綁定（路徑＋屬性種類）必須和遊戲 clip 相同：controller 建置時把所有 clip 的綁定編進去，
            // 少了的骨骼在 relink 成遊戲 clip 後不會動。內容是常數，relink 後由遊戲 clip 取代。
            var binding = Bindings().FirstOrDefault(b => b.name == name)
                ?? throw new InvalidOperationException($"no bindings for {name} in {ClipBindingsPath}; run tools/anim/clip_bindings.py");
            AssetDatabase.DeleteAsset(path);
            var clip = new AnimationClip { name = name, frameRate = 30 };
            var constant = AnimationCurve.Constant(0, Mathf.Max(binding.lengthSec > 0 ? binding.lengthSec : lengthSec, 1f / 30), 0);
            void Set(string[] paths, string property, string axes)
            {
                foreach (var p in paths ?? new string[0])
                    foreach (var axis in axes)
                        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(p, typeof(Transform), $"{property}.{axis}"), constant);
            }
            Set(binding.rotation, "m_LocalRotation", "xyzw");
            Set(binding.euler, "localEulerAnglesRaw", "xyz");
            Set(binding.position, "m_LocalPosition", "xyz");
            Set(binding.scale, "m_LocalScale", "xyz");
            AssetDatabase.CreateAsset(clip, path);
            Generated.Add(name);
            if (!PlaceholderClips.Contains(name)) PlaceholderClips.Add(name);
            return clip;
        }

        private static void Configure(AnimatorStateTransition transition, Transition t)
        {
            transition.hasExitTime = t.hasExitTime;
            transition.exitTime = t.exitTime;
            transition.duration = t.duration;
            transition.offset = t.offset;
            transition.hasFixedDuration = t.hasFixedDuration;
            transition.interruptionSource = (TransitionInterruptionSource)t.interruptionSource;
            transition.orderedInterruption = t.orderedInterruption;
            transition.canTransitionToSelf = t.canTransitionToSelf;
            transition.mute = t.mute;
            transition.solo = t.solo;
            foreach (var c in t.conditions ?? new TransitionCond[0])
                transition.AddCondition((AnimatorConditionMode)c.mode, c.threshold, c.parameter);
        }

#pragma warning disable 0649
        [Serializable] private class SpecRoot { public SpecBase @base; }
        [Serializable] private class SpecBase { public string name; public Param[] parameters; public Layer[] layers; public string layerWeightTarget; }
        [Serializable] private class Param { public string name; public int type; public float defaultFloat; public int defaultInt; public bool defaultBool; }
        [Serializable] private class Layer { public string name; public float defaultWeight; public int blendingMode; public int syncedLayerIndex; public bool ikPass; public string defaultState; public State[] states; public Transition[] anyStateTransitions; public MaskEntry[] mask; }
        [Serializable] private class MaskEntry { public string path; public float weight; }
        [Serializable] private class LayerWeight { public float start; public float end; public CurveKey[] keys; public int preInfinity; public int postInfinity; }
        [Serializable] private class CurveKey { public float time; public float value; public float inSlope; public float outSlope; public int weightedMode; public float inWeight; public float outWeight; }
        [Serializable] private class State { public string name; public float speed; public string speedParameter; public float cycleOffset; public bool mirror; public bool writeDefaults; public string tag; public MotionSpec motion; public Behaviour behaviour; public LayerWeight[] layerWeights; public Transition[] transitions; }
        [Serializable] private class MotionSpec { public string clip; public float lengthSec; public string placeholder; public Tree blendTree; }
        [Serializable] private class Tree { public string parameter; public string parameterY; public int type; public float minThreshold; public float maxThreshold; public bool useAutomaticThresholds; public TreeChild[] children; }
        [Serializable] private class TreeChild { public string clip; public float lengthSec; public float threshold; public float timeScale; }
        [Serializable] private class Behaviour { public string fullName; public int fullNameHash; public Event[] events; }
        [Serializable] private class Event { public string name; public int nameHash; public float normalizedTime; public string param; public int paramType; public bool paramBool; public float paramFloat; public int paramInt; public bool enabled; public EventCond[] conditionList; }
        [Serializable] private class EventCond { public string parameter; public int paramType; public int mode; public bool @bool; public float @float; public int @int; }
        [Serializable] private class Transition { public string to; public TransitionCond[] conditions; public bool hasExitTime; public float exitTime; public float duration; public float offset; public bool hasFixedDuration; public int interruptionSource; public bool orderedInterruption; public bool canTransitionToSelf; public bool mute; public bool solo; }
        [Serializable] private class TransitionCond { public int mode; public string parameter; public float threshold; }
        [Serializable] private class ClipBindingFile { public ClipBinding[] clips; }
        [Serializable] private class ClipBinding { public string name; public float lengthSec; public string[] rotation; public string[] euler; public string[] position; public string[] scale; }
#pragma warning restore 0649
    }
}

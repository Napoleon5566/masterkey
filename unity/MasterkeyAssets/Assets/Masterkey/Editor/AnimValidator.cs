using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Masterkey.Build
{
    /// <summary>
    /// 動畫檢查（exit 45）：依 AnimSpec（AnimSpec.json，tools/anim/anim_spec.py 產生）檢查動畫。
    /// 11 個動作的自製 clip 都存在、長度與目標相差 ≤ 10%、必要時間點（PumpCommitted、ShellInserted）都有。
    /// 每個使用自製 clip 的狀態真的播自製 clip，關鍵姿勢的 marker（clips.json events）與狀態事件的標準化時間差 ≤ 1 幀。
    /// </summary>
    public static class AnimValidator
    {
        public const int BadAnimation = 45;
        public const string SpecPath = "Assets/Masterkey/Editor/AnimSpec.json";

        /// <summary>建置用：讀 AnimSpec.json、自製 clip 資產、建好的 controller 與 clips.json 的 marker。</summary>
        public static PrefabValidator.Result Validate(AnimatorController controller, IEnumerable<string> placeholders)
        {
            if (!File.Exists(SpecPath)) return new PrefabValidator.Result(BadAnimation, $"{SpecPath} is missing; run tools/anim/anim_spec.py");
            var spec = JsonUtility.FromJson<Spec>(File.ReadAllText(SpecPath));
            var states = new Dictionary<string, string>();
            foreach (var layer in controller.layers)
                foreach (var child in layer.stateMachine.states)
                    if (child.state.motion is AnimationClip clip) states[child.state.name] = AssetDatabase.GetAssetPath(clip).StartsWith(AnimControllerBuilder.AuthoredClipFolder + "/") ? clip.name : "(placeholder) " + clip.name;
            var markers = new Dictionary<string, Marker[]>();
            if (File.Exists(AnimImporter.ClipsPath))
                foreach (var c in JsonUtility.FromJson<ClipFile>(File.ReadAllText(AnimImporter.ClipsPath)).clips)
                    markers[c.name] = c.events ?? new Marker[0];
            return Check(spec, name =>
            {
                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{AnimControllerBuilder.AuthoredClipFolder}/{name}.anim");
                return clip == null ? (float?)null : clip.length;
            }, states, markers, placeholders);
        }

        /// <summary>
        /// clipLength：自製 clip 的長度（秒），沒有時 null。stateClips：狀態名稱 → 播放的自製 clip 名稱。markers：clip → 關鍵姿勢 marker。
        /// placeholders：controller 引用的佔位 clip（AnimControllerBuilder.PlaceholderClips）。列出全部問題，不在第一個就停。
        /// </summary>
        public static PrefabValidator.Result Check(Spec spec, Func<string, float?> clipLength, IDictionary<string, string> stateClips, IDictionary<string, Marker[]> markers,
            IEnumerable<string> placeholders = null)
        {
            var problems = new List<string>();
            // 每個狀態都要用 Masterkey 自製 clip：controller 不得再引用遊戲的佔位 clip。
            var stand = (placeholders ?? new string[0]).ToArray();
            if (stand.Length > 0) problems.Add("placeholder clips are still used: " + string.Join(", ", stand));
            Marker[] MarkersOf(string clip) => markers.TryGetValue(clip, out var m) ? m : new Marker[0];
            foreach (var a in spec.actions)
            {
                var length = clipLength(a.clip);
                if (length == null)
                {
                    problems.Add($"{a.action}: clip {a.clip} is missing");
                    continue;
                }
                var off = Math.Abs(length.Value - a.targetSec) / a.targetSec;
                if (off > spec.lengthTolerance + 1e-6f)
                    problems.Add($"{a.action}: {a.clip} is {length.Value:F3} s, target {a.targetSec:F3} s ({off:P0}, limit {spec.lengthTolerance:P0})");
                foreach (var r in a.requires ?? new string[0])
                    if (MarkersOf(a.clip).All(m => m.name != r)) problems.Add($"{a.action}: {a.clip} has no {r}");
            }
            foreach (var s in spec.states)
            {
                if (!stateClips.TryGetValue(s.state, out var playing)) { problems.Add($"state {s.state} is missing"); continue; }
                if (playing != s.clip) { problems.Add($"state {s.state} plays {playing}, expected {s.clip}"); continue; }
                var length = clipLength(s.clip);
                if (length == null) continue; // 已在 actions 或下一行回報
                foreach (var e in s.keyEvents ?? new KeyEvent[0])
                {
                    var at = e.normalizedTime * length.Value;
                    var hits = MarkersOf(s.clip).Where(m => m.name == e.name).ToArray();
                    if (hits.Length == 0) { problems.Add($"{s.clip} ({s.state}): no key pose for {e.name} at {e.normalizedTime:F3}"); continue; }
                    var frames = hits.Min(m => Math.Abs(m.timeSec - at)) * spec.fps;
                    if (frames > spec.alignFrames + 1e-3f)
                    {
                        var nearest = hits.OrderBy(m => Math.Abs(m.timeSec - at)).First();
                        problems.Add($"{s.clip} ({s.state}): {e.name} key pose is {frames:F1} frames from the event " +
                                     $"(key {nearest.timeSec / length.Value:F3}, event {e.normalizedTime:F3}; limit {spec.alignFrames} frame)");
                    }
                }
            }
            return problems.Count == 0 ? new PrefabValidator.Result(0, "ok") : new PrefabValidator.Result(BadAnimation, string.Join("; ", problems));
        }

#pragma warning disable 0649
        [Serializable] public class Spec { public int fps; public float lengthTolerance; public float alignFrames; public ActionSpec[] actions; public State[] states; }
        [Serializable] public class ActionSpec { public string action; public string clip; public float targetSec; public string[] requires; }
        [Serializable] public class State { public string state; public string clip; public float lengthSec; public KeyEvent[] keyEvents; }
        [Serializable] public class KeyEvent { public string name; public float normalizedTime; }
        [Serializable] public class Marker { public string name; public float timeSec; }
        [Serializable] private class ClipFile { public ClipEntry[] clips; }
        [Serializable] private class ClipEntry { public string name; public Marker[] events; }
#pragma warning restore 0649
    }
}

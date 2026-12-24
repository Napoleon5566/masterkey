using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Masterkey.Build
{
    /// <summary>
    /// PrefabValidator 的 EditMode 測試。stub 在預設組件，Test Framework 的
    /// asmdef 參照不到，所以用 batchmode 入口。結果：[MK-TEST] RESULT n。
    /// </summary>
    public static class SelfTest
    {
        private static readonly List<string> Failures = new List<string>();

        public static void Run()
        {
            try
            {
                MissingNodeFails();
                SecondChamberNodeFails();
                MissingMaterialFails();
                UnmappedMaterialFails();
                UntexturedAuthoredMaterialFails();
                TexturedAuthoredMaterialPasses();
                MissingColliderFails();
                TooManyCollidersFails();
                ScaledParentFails();
                ScaledNodeFails();
                FarNodeFails();
                TurnedChamberFails();
                MissingPropBoneFails();
                MisplacedPropBoneFails();
                EnabledColliderFails();
                UncoveredMeshFails();
                ColliderFitCoversParts();
                DonorRigNodeFails();
                WildcardMatches();
                CompleteModelPasses();
                CompleteAnimationPasses();
                MissingPumpClipFails();
                LongPumpClipFails();
                MissingRequiredEventFails();
                PlaceholderStateFails();
                LateShellKeyFails();
                PlaceholderClipFails();
            }
            catch (Exception e)
            {
                Failures.Add(e.ToString());
            }
            foreach (var failure in Failures) Debug.LogError("[MK-TEST] FAIL " + failure);
            Debug.Log($"[MK-TEST] RESULT {Failures.Count}");
            EditorApplication.Exit(Failures.Count == 0 ? 0 : 1);
        }

        private static PrefabSpec Spec()
        {
            var spec = new PrefabSpec
            {
                rootComponents = new[] { "WeaponPrefab" },
                requiredNodes = new[] { "fireport", PrefabSpec.ChamberNode },
                forbiddenNodes = new[] { "aim_camera", "weapon_*_marker" },
            };
            spec.GameMaterials["game_material"] = "placeholder.bundle";
            spec.AuthoredMaterials.Add("authored_material");
            return spec;
        }

        private static GameObject Model(string material = "game_material")
        {
            var root = new GameObject("model");
            var muzzle = new GameObject("fireport").transform;
            muzzle.SetParent(root.transform);
            muzzle.localPosition = new Vector3(0, 0, 0.3f);
            // 原版 870 的方向：Y 指向槍尾（離開槍口），Z 朝上。
            var chamber = new GameObject(PrefabSpec.ChamberNode).transform;
            chamber.SetParent(root.transform);
            chamber.localRotation = Quaternion.LookRotation(Vector3.up, Vector3.back);
            var original = new GameObject(PrefabSpec.PropBoneParent).transform;
            original.SetParent(root.transform);
            var prop = new GameObject(PrefabSpec.PropBoneNode);
            prop.transform.SetParent(original);
            prop.AddComponent(typeof(WeaponPrefab).Assembly.GetType(PrefabSpec.PropBoneType));
            root.AddComponent<LODGroup>();
            root.AddComponent<BoxCollider>().enabled = false;
            var mesh = new GameObject("mesh").AddComponent<MeshRenderer>();
            mesh.transform.SetParent(root.transform);
            if (material != null) mesh.sharedMaterial = new Material(Shader.Find("Hidden/Masterkey/Placeholder")) { name = material };
            return root;
        }

        private static GameObject Container()
        {
            var root = new GameObject("container");
            root.AddComponent<WeaponPrefab>();
            return root;
        }

        private static void Expect(string test, GameObject model, int code)
        {
            var container = Container();
            var result = PrefabValidator.Validate(container, model, Spec());
            if (result.Code != code) Failures.Add($"{test}: expected {code}, got {result.Code} ({result.Message})");
            UnityEngine.Object.DestroyImmediate(model);
            UnityEngine.Object.DestroyImmediate(container);
        }

        private static void MissingNodeFails()
        {
            var model = Model();
            UnityEngine.Object.DestroyImmediate(model.transform.Find("fireport").gameObject);
            Expect(nameof(MissingNodeFails), model, PrefabValidator.MissingNode);
        }

        private static void SecondChamberNodeFails()
        {
            var model = Model();
            new GameObject(PrefabSpec.ChamberNode + "_001").transform.SetParent(model.transform);
            Expect(nameof(SecondChamberNodeFails), model, PrefabValidator.MissingNode);
        }

        private static void MissingMaterialFails() => Expect(nameof(MissingMaterialFails), Model(null), PrefabValidator.BadMaterial);

        private static void UnmappedMaterialFails() => Expect(nameof(UnmappedMaterialFails), Model("other"), PrefabValidator.BadMaterial);

        // 自製材質缺任何一張貼圖就失敗；三張都有才通過。
        private static void UntexturedAuthoredMaterialFails()
        {
            var model = Model("authored_material");
            var material = model.GetComponentInChildren<MeshRenderer>().sharedMaterial;
            material.SetTexture("_MainTex", Texture2D.grayTexture);
            material.SetTexture("_BumpMap", Texture2D.normalTexture);
            Expect(nameof(UntexturedAuthoredMaterialFails), model, PrefabValidator.BadMaterial);
        }

        private static void TexturedAuthoredMaterialPasses()
        {
            var model = Model("authored_material");
            var material = model.GetComponentInChildren<MeshRenderer>().sharedMaterial;
            foreach (var slot in PrefabBuilder.TextureSlots) material.SetTexture(slot[0], Texture2D.grayTexture);
            Expect(nameof(TexturedAuthoredMaterialPasses), model, 0);
        }

        private static void MissingColliderFails()
        {
            var model = Model();
            UnityEngine.Object.DestroyImmediate(model.GetComponent<BoxCollider>());
            Expect(nameof(MissingColliderFails), model, PrefabValidator.MissingNode);
        }

        private static void TooManyCollidersFails()
        {
            var model = Model();
            for (var i = 0; i < 4; i++) model.AddComponent<BoxCollider>().enabled = false;
            Expect(nameof(TooManyCollidersFails), model, PrefabValidator.MissingNode);
        }

        // FBX 根節點縮放 100，節點本身是 1。
        private static void ScaledParentFails()
        {
            var model = Model();
            var root = new GameObject("fbx_root").transform;
            root.SetParent(model.transform);
            root.localScale = Vector3.one * 100;
            model.transform.Find("fireport").SetParent(root, false);
            Expect(nameof(ScaledParentFails), model, PrefabValidator.MissingNode);
        }

        private static void ScaledNodeFails()
        {
            var model = Model();
            model.transform.Find(PrefabSpec.ChamberNode).localScale = new Vector3(1, 1, 1.01f);
            Expect(nameof(ScaledNodeFails), model, PrefabValidator.MissingNode);
        }

        private static void FarNodeFails()
        {
            var model = Model();
            model.transform.Find("fireport").localPosition = new Vector3(0, 0, 1.5f);
            Expect(nameof(FarNodeFails), model, PrefabValidator.MissingNode);
        }

        // 節點少轉 90 度。
        private static void TurnedChamberFails()
        {
            var model = Model();
            model.transform.Find(PrefabSpec.ChamberNode).localRotation *= Quaternion.Euler(-90, 0, 0);
            Expect(nameof(TurnedChamberFails), model, PrefabValidator.MissingNode);
        }

        // 沒有 AlternativePropBone。
        private static void MissingPropBoneFails()
        {
            var model = Model();
            var prop = model.transform.Find(PrefabSpec.PropBoneParent + "/" + PrefabSpec.PropBoneNode);
            UnityEngine.Object.DestroyImmediate(prop.GetComponent(typeof(WeaponPrefab).Assembly.GetType(PrefabSpec.PropBoneType)));
            Expect(nameof(MissingPropBoneFails), model, PrefabValidator.MissingNode);
        }

        private static void MisplacedPropBoneFails()
        {
            var model = Model();
            model.transform.Find(PrefabSpec.PropBoneParent + "/" + PrefabSpec.PropBoneNode).SetParent(model.transform);
            Expect(nameof(MisplacedPropBoneFails), model, PrefabValidator.MissingNode);
        }

        // 碰撞體開著。
        private static void EnabledColliderFails()
        {
            var model = Model();
            model.GetComponent<BoxCollider>().enabled = true;
            Expect(nameof(EnabledColliderFails), model, PrefabValidator.MissingNode);
        }

        // 網格在碰撞箱外（舊的估算箱子轉了 90°）。
        private static void UncoveredMeshFails()
        {
            var model = Model();
            var part = new GameObject("tube");
            part.transform.SetParent(model.transform, false);
            part.transform.localPosition = new Vector3(0, 0, 2f); // 預設箱子 1 m，中心在原點
            part.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            Expect(nameof(UncoveredMeshFails), model, PrefabValidator.MissingNode);
        }

        // 依零件外框算出的箱子（根節點座標，含旋轉的子節點與餘量）。
        private static void ColliderFitCoversParts()
        {
            var root = new GameObject("model");
            var part = new GameObject("tube");
            part.transform.SetParent(root.transform, false);
            part.transform.localPosition = new Vector3(0, -0.1f, 0.2f);
            part.transform.localRotation = Quaternion.Euler(90, 0, 0);
            part.transform.localScale = new Vector3(0.02f, 0.4f, 0.03f); // 方塊 1 m → 轉 90° 後 Y 0.03、Z 0.4
            part.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            var b = ColliderFit.Fit(root.transform, new[] { "tube" }, 1f);
            var ok = (b.center - new Vector3(0, -0.1f, 0.2f)).magnitude < 1e-4f
                     && (b.size - new Vector3(0.022f, 0.032f, 0.402f)).magnitude < 1e-4f;
            if (!ok) Failures.Add($"{nameof(ColliderFitCoversParts)}: center {b.center:F4} size {b.size:F4}");
            UnityEngine.Object.DestroyImmediate(root);
        }

        // 模型裡留著 870 的 aim_camera。
        private static void DonorRigNodeFails()
        {
            var model = Model();
            new GameObject("aim_camera").transform.SetParent(model.transform, false);
            Expect(nameof(DonorRigNodeFails), model, PrefabValidator.MissingNode);
        }

        // 萬用字元與保留名稱。
        private static void WildcardMatches()
        {
            void Check(bool actual, string what)
            {
                if (!actual) Failures.Add(nameof(WildcardMatches) + ": " + what);
            }
            Check(PrefabValidator.Matches("weapon_L_IK_marker", "weapon_*_marker"), "weapon_*_marker");
            Check(PrefabValidator.Matches("Base HumanRPalm", "Base Human*"), "Base Human*");
            Check(!PrefabValidator.Matches("Weapon_root_original_position", "Weapon_root"), "exact name only");
            Check(!PrefabValidator.Matches("weapon_trigger", "weapon"), "weapon is exact");
        }

        private static void CompleteModelPasses() => Expect(nameof(CompleteModelPasses), Model(), 0);

        // ---- 動畫檢查（exit 45）：以 repo 的 AnimSpec.json 為底，合成 clip 長度、狀態與 marker ----

        private sealed class AnimCase
        {
            public AnimValidator.Spec Spec;
            public readonly Dictionary<string, float?> Lengths = new Dictionary<string, float?>();
            public readonly Dictionary<string, string> States = new Dictionary<string, string>();
            public readonly Dictionary<string, List<AnimValidator.Marker>> Markers = new Dictionary<string, List<AnimValidator.Marker>>();

            public readonly List<string> Placeholders = new List<string>();

            public PrefabValidator.Result Run() => AnimValidator.Check(Spec, n => Lengths.TryGetValue(n, out var l) ? l : null, States,
                Markers.ToDictionary(p => p.Key, p => p.Value.ToArray()), Placeholders);
        }

        /// <summary>每個 clip 的長度＝目標，每個關鍵姿勢的 marker 剛好在事件時間上。</summary>
        private static AnimCase Complete()
        {
            var c = new AnimCase { Spec = JsonUtility.FromJson<AnimValidator.Spec>(System.IO.File.ReadAllText(AnimValidator.SpecPath)) };
            foreach (var s in c.Spec.states)
            {
                c.Lengths[s.clip] = s.lengthSec;
                c.States[s.state] = s.clip;
                if (!c.Markers.ContainsKey(s.clip)) c.Markers[s.clip] = new List<AnimValidator.Marker>();
                foreach (var e in s.keyEvents)
                    if (c.Markers[s.clip].All(m => m.name != e.name))
                        c.Markers[s.clip].Add(new AnimValidator.Marker { name = e.name, timeSec = e.normalizedTime * s.lengthSec });
            }
            return c;
        }

        private static void ExpectAnim(string test, AnimCase c, int code, params string[] mention)
        {
            var result = c.Run();
            if (result.Code != code) Failures.Add($"{test}: expected {code}, got {result.Code} ({result.Message})");
            foreach (var m in mention)
                if (!result.Message.Contains(m)) Failures.Add($"{test}: message does not mention {m}: {result.Message}");
        }

        private static void CompleteAnimationPasses()
        {
            var c = Complete();
            if (c.Spec.actions.Length != 11) Failures.Add($"{nameof(CompleteAnimationPasses)}: {c.Spec.actions.Length} actions, expected 11");
            ExpectAnim(nameof(CompleteAnimationPasses), c, 0);
        }

        private static void MissingPumpClipFails()
        {
            var c = Complete();
            c.Lengths.Remove("mk_pump");
            ExpectAnim(nameof(MissingPumpClipFails), c, AnimValidator.BadAnimation, "mk_pump is missing");
        }

        // 泵動 0.7 秒（目標 0.55 秒，偏差 27%）。
        private static void LongPumpClipFails()
        {
            var c = Complete();
            c.Lengths["mk_pump"] = 0.7f;
            ExpectAnim(nameof(LongPumpClipFails), c, AnimValidator.BadAnimation, "mk_pump is 0.700 s");
        }

        // 必要事件：逐發裝填沒有 ShellInserted。
        private static void MissingRequiredEventFails()
        {
            var c = Complete();
            c.Markers["mk_shell_in"].RemoveAll(m => m.name == "ShellInserted");
            ExpectAnim(nameof(MissingRequiredEventFails), c, AnimValidator.BadAnimation, "mk_shell_in has no ShellInserted");
        }

        // 狀態還在播佔位 clip（M203）。
        private static void PlaceholderStateFails()
        {
            var c = Complete();
            c.States["FIRE"] = "(placeholder) m203_fire";
            ExpectAnim(nameof(PlaceholderStateFails), c, AnimValidator.BadAnimation, "FIRE plays (placeholder) m203_fire");
        }

        // controller 還引用遊戲的佔位 clip（不得再出現）。
        private static void PlaceholderClipFails()
        {
            var c = Complete();
            c.Placeholders.Add("m203_look");
            ExpectAnim(nameof(PlaceholderClipFails), c, AnimValidator.BadAnimation, "placeholder clips are still used: m203_look");
        }

        // 塞彈的關鍵姿勢晚 3 幀。
        private static void LateShellKeyFails()
        {
            var c = Complete();
            var shell = c.Markers["mk_shell_in"].First(m => m.name == "ShellInserted");
            shell.timeSec += 3f / c.Spec.fps;
            ExpectAnim(nameof(LateShellKeyFails), c, AnimValidator.BadAnimation, "mk_shell_in", "ShellInserted", "3.0 frames");
        }
    }
}

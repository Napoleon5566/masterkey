using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace Masterkey.Build
{
    /// <summary>
    /// 在同版本 Unity 載入改寫後的 bundle 與遊戲 bundle，確認引用真的解得開。
    /// 只讀取，不是遊戲內驗證。參數：-gameRoot、-mkBundle、-dependencies（一行一個 key）。結束碼 0 OK / 1 有問題。
    /// </summary>
    public static class BundleCheck
    {
        private const string Bracket = "launcher_ar15_colt_m203_40x46_LOD0";
        private const float MaxBracketOffsetMm = 1f;
        private const float MaxPropBoneOffsetMm = 0.1f;
        private const float MaxPropBoneAngle = 0.1f;
        private static readonly Vector3 BracketMin = new Vector3(-0.0231f, -0.0352f, -0.0081f);
        private static readonly Vector3 BracketMax = new Vector3(0.0198f, 0.0145f, 0.2744f);
        private const string M203Bundle = "assets/content/weapons/m203/launcher_ar15_colt_m203_40x46_container.bundle";

        public static void Run()
        {
            var problems = new List<string>();
            try
            {
                Check(problems);
            }
            catch (Exception e)
            {
                problems.Add(e.ToString());
            }
            foreach (var problem in problems) Debug.LogError($"[MK-CHECK] PROBLEM {problem}");
            Debug.Log($"[MK-CHECK] RESULT {problems.Count}");
            UnityEditor.EditorApplication.Exit(problems.Count == 0 ? 0 : 1);
        }

        private static string Arg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            return args[Array.IndexOf(args, name) + 1];
        }

        private static void Check(List<string> problems)
        {
            var root = Arg("-gameRoot");
            var loaded = new Dictionary<string, AssetBundle>();
            foreach (var key in File.ReadAllLines(Arg("-dependencies")).Where(k => k.Length > 0))
            {
                var bundle = AssetBundle.LoadFromFile(Path.Combine(root, key));
                if (bundle == null) problems.Add($"cannot load {key}");
                else loaded[key] = bundle;
            }
            var mine = AssetBundle.LoadFromFile(Arg("-mkBundle"));
            if (mine == null)
            {
                problems.Add("cannot load the bundle");
                return;
            }
            var names = mine.GetAllAssetNames();
            Debug.Log("[MK-CHECK] assets " + string.Join(", ", names));
            var container = mine.LoadAsset<GameObject>(names.First(n => n.EndsWith("masterkey_underbarrel.prefab")));
            var model = mine.LoadAsset<GameObject>(names.First(n => n.EndsWith("_model.prefab")));

            var weapon = container.GetComponent<WeaponPrefab>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (var field in new[] { "_originalAnimatorController", "_animatorSimple", "_animatorSpirit", "_weaponObject", "DefaultMuzzlePrefab" })
            {
                var value = typeof(WeaponPrefab).GetField(field, flags).GetValue(weapon) as UnityEngine.Object;
                Debug.Log($"[MK-CHECK] {field} = {(value == null ? "NULL" : value.name)}");
                if (value == null) problems.Add($"{field} is null");
            }
            foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var material in renderer.sharedMaterials)
                {
                    if (material == null) problems.Add($"{renderer.name}: material is null");
                    else if (material.shader == null || material.shader.name.StartsWith("Hidden/")) problems.Add($"{renderer.name}: {material.name} has shader {material.shader?.name}");
                }
            }
            var shaders = model.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials).Where(m => m != null).Select(m => m.name + " -> " + m.shader.name).Distinct();
            foreach (var line in shaders) Debug.Log("[MK-CHECK] material " + line);

            var theirs = loaded[M203Bundle].LoadAsset<GameObject>(loaded[M203Bundle].GetAllAssetNames().First(n => n.EndsWith("_model.generated.prefab") || n.EndsWith("model.generated")));
            var mineInstance = Instantiate(model);
            var theirsInstance = Instantiate(theirs);
            CompareBracket(mineInstance, theirsInstance, problems);
            ComparePropBone(mineInstance, theirsInstance, problems);
        }

        private static void Log(string label, Bounds bounds, Transform transform) =>
            Debug.Log($"[MK-CHECK] bracket {label} min {bounds.min.ToString("F4")} max {bounds.max.ToString("F4")} rotation {transform.rotation.eulerAngles}");

        private static GameObject Instantiate(GameObject prefab) => UnityEngine.Object.Instantiate(prefab, Vector3.zero, Quaternion.identity);

        // launcher 模式下整把槍跟著 AlternativePropBone 所在的節點走，所以它的位置與方向必須和 M203 相同。
        private static void ComparePropBone(GameObject mine, GameObject theirs, List<string> problems)
        {
            // mod_aim_camera 是 Firing 群組失效時的備援：開鏡平時用主槍瞄具（FiringSights），
            // 群組失效時走原生 M203 的路徑，找不到它會每次瞄準都拋例外，所以位置與方向必須和 M203 相同。
            foreach (var name in new[] { PrefabSpec.PropBoneParent, PrefabSpec.PropBoneNode, PrefabSpec.AimCameraNode })
            {
                var a = PrefabBuilder.Find(mine.transform, name);
                var b = PrefabBuilder.Find(theirs.transform, name);
                if (a == null || b == null) { problems.Add($"{name} missing ({(a == null ? "mine" : "m203")})"); continue; }
                var mm = (a.position - b.position).magnitude * 1000;
                var degrees = Quaternion.Angle(a.rotation, b.rotation);
                Debug.Log($"[MK-CHECK] {name} differs from M203 by {mm:F3} mm, {degrees:F3} deg (local rotation mine {a.localRotation.ToString("F7")}, m203 {b.localRotation.ToString("F7")})");
                if (mm > MaxPropBoneOffsetMm || degrees > MaxPropBoneAngle) problems.Add($"{name} is {mm:F2} mm, {degrees:F2} deg from the M203");
            }
            var prop = PrefabBuilder.Find(mine.transform, PrefabSpec.PropBoneNode);
            var type = typeof(WeaponPrefab).Assembly.GetType(PrefabSpec.PropBoneType);
            if (prop != null && (type == null || prop.GetComponent(type) == null)) problems.Add($"{PrefabSpec.PropBoneNode} has no {PrefabSpec.PropBoneType}");
        }

        // 固定架是原封不動的 M203 網格，所以它在模型中的位置必須和 M203 相同。
        private static void CompareBracket(GameObject mine, GameObject theirs, List<string> problems)
        {
            var a = mine.GetComponentsInChildren<Renderer>(true).First(r => r.name == Bracket);
            var b = theirs.GetComponentsInChildren<Renderer>(true).First(r => r.name == Bracket);
            Log("mine", a.bounds, a.transform);
            Log("m203", b.bounds, b.transform);
            // 切割後的外框來自遊戲網格。X 兩側不對稱，所以也能看出左右鏡像。
            var differences = new[]
            {
                a.bounds.min.x - BracketMin.x, a.bounds.max.x - BracketMax.x,
                a.bounds.min.y - BracketMin.y, a.bounds.max.y - BracketMax.y,
                a.bounds.max.z - BracketMax.z,
            }.Select(d => Mathf.Abs(d) * 1000).ToArray();
            Debug.Log("[MK-CHECK] bracket differences mm " + string.Join(", ", differences.Select(d => d.ToString("F2"))));
            if (differences.Max() > MaxBracketOffsetMm) problems.Add($"bracket is {differences.Max():F2} mm from the M203 position");
        }
    }
}

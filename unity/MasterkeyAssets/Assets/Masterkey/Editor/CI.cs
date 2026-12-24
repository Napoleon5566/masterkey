using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Masterkey.Build
{
    /// <summary>batchmode 入口。只建置 AssetBundle。</summary>
    public static class CI
    {
        private const string Output = "../../build/bundles/raw";
        private const string ExpectedUnity = "2022.3.43f1";
        /// <summary>M203 的 clip 與材質在同一個遊戲 bundle（`assets/content/weapons/m203/client_assets.bundle`）。</summary>
        private const string AnimClipBundle = "placeholder_m203_assets.bundle";

        public static void BuildAll()
        {
            var code = 49;
            try
            {
                code = Run();
            }
            catch (Exception e)
            {
                Debug.LogError(e);
            }
            Debug.Log($"[MK-UNITY] RESULT {code}");
            EditorApplication.Exit(code);
        }

        private static int Fail(int code, string message)
        {
            Debug.LogError($"[MK-UNITY] {message}");
            return code;
        }

        private static int Run()
        {
            if (Application.unityVersion != ExpectedUnity) return Fail(40, $"Unity {Application.unityVersion}");
            if (typeof(WeaponPrefab).Assembly.GetType("WeaponPrefab") == null) return Fail(44, "stub missing");
            var spec = PrefabSpec.Load();
            AssetDatabase.Refresh();
            if (!File.Exists(spec.fbxPath)) return Fail(41, $"model missing: {spec.fbxPath}");

            // 自製 clip 要在建 controller（BuildContainer）之前建立。
            AnimImporter.Import();
            var model = PrefabBuilder.BuildModel(spec);
            var container = PrefabBuilder.BuildContainer(spec, model);
            AssetDatabase.SaveAssets();
            var result = PrefabValidator.Validate(container, model, spec);
            if (!result.Ok) return Fail(result.Code, result.Message);
            // 動畫檢查（exit 45）。
            var anim = AnimValidator.Validate(AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>(AnimControllerBuilder.ControllerPath),
                AnimControllerBuilder.PlaceholderClips);
            if (!anim.Ok) return Fail(anim.Code, anim.Message);
            Debug.Log("[MK-UNITY] animation check ok");

            // 佔位資產：遊戲材質，以及自建 controller 還沒有自製 clip 的狀態所用的 M203 clip（relink 指回遊戲）。
            var placeholders = spec.GameMaterials.Select(p => (bundle: p.Value, path: $"{PrefabSpec.PlaceholderFolder}/{p.Key}.mat"))
                .Concat(AnimControllerBuilder.PlaceholderClips.Select(c => (bundle: AnimClipBundle, path: $"{AnimControllerBuilder.PlaceholderClipFolder}/{c}.anim")));
            var builds = placeholders.GroupBy(p => p.bundle).Select(group => new AssetBundleBuild
            {
                assetBundleName = group.Key,
                assetNames = group.Select(p => p.path).ToArray(),
            }).ToList();
            builds.Add(new AssetBundleBuild { assetBundleName = spec.bundleFile, assetNames = new[] { spec.prefabPath, spec.modelPrefabPath } });

            var output = Path.GetFullPath(Output);
            if (Directory.Exists(output)) Directory.Delete(output, true);
            Directory.CreateDirectory(output);
            var options = BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle;
            var manifest = BuildPipeline.BuildAssetBundles(output, builds.ToArray(), options, BuildTarget.StandaloneWindows64);
            return manifest == null ? Fail(49, "bundle build failed") : 0;
        }
    }
}

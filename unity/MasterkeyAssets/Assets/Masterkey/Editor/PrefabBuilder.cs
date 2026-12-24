using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Masterkey.Build
{
    /// <summary>組出模型 prefab 與容器 prefab。遊戲資產用佔位資產代替，建置後改寫。</summary>
    public static class PrefabBuilder
    {
        public static Material Placeholder(string name)
        {
            Folder(PrefabSpec.PlaceholderFolder);
            var path = $"{PrefabSpec.PlaceholderFolder}/{name}.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return material;
            material = new Material(Shader.Find("Hidden/Masterkey/Placeholder"));
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        // 自製零件用本專案的貼圖（tools/unity/make_textures.py 產生），欄位同 870 的 shader。
        public static readonly string[][] TextureSlots =
        {
            new[] { "_MainTex", "_diff" }, new[] { "_BumpMap", "_nrm" }, new[] { "_SpecMap", "_gloss" },
        };

        public static Material Authored(string name)
        {
            Folder(PrefabSpec.MaterialFolder);
            var path = $"{PrefabSpec.MaterialFolder}/{name}.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(Shader.Find("Hidden/Masterkey/Placeholder"));
                AssetDatabase.CreateAsset(material, path);
            }
            // 每次建置都重新指定，材質資料夾留著上次的結果也一樣。
            foreach (var slot in TextureSlots) material.SetTexture(slot[0], AuthoredTexture(name + slot[1]));
            EditorUtility.SetDirty(material);
            return material;
        }

        public static Texture2D AuthoredTexture(string name)
        {
            var path = $"{PrefabSpec.TextureFolder}/{name}.png";
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) throw new System.InvalidOperationException($"{path} is missing; run tools/unity/make_textures.py");
            // 比照 870 的貼圖：顏色與光澤度 sRGB、法線線性（已是 DXT5nm 排列，以一般貼圖匯入）、串流 mipmap、異向 5。
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = !name.EndsWith("_nrm");
            importer.alphaSource = name.EndsWith("_gloss") ? TextureImporterAlphaSource.None : TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = false;
            importer.mipmapEnabled = true;
            importer.streamingMipmaps = true;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.filterMode = FilterMode.Bilinear;
            importer.anisoLevel = 5;
            importer.maxTextureSize = 1024;
            importer.textureCompression = TextureImporterCompression.Compressed; // 同 870：RGBA → DXT5、光澤度 RGB → DXT1
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        public static void Folder(string path)
        {
            var parent = Path.GetDirectoryName(path).Replace('\\', '/');
            if (AssetDatabase.IsValidFolder(path)) return;
            if (!AssetDatabase.IsValidFolder(parent)) Folder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        public static string BaseName(string material)
        {
            var dot = material.LastIndexOf('.');
            return dot > 0 && material.Substring(dot + 1).All(char.IsDigit) ? material.Substring(0, dot) : material;
        }

        public static GameObject BuildModel(PrefabSpec spec)
        {
            var importer = (ModelImporter)AssetImporter.GetAtPath(spec.fbxPath);
            importer.importAnimation = false;
            importer.animationType = ModelImporterAnimationType.None;
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
            importer.SaveAndReimport();

            var source = AssetDatabase.LoadAssetAtPath<GameObject>(spec.fbxPath);
            var root = (GameObject)PrefabUtility.InstantiatePrefab(source);
            PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            root.name = Path.GetFileNameWithoutExtension(spec.modelPrefabPath);

            foreach (var node in spec.addNodes)
            {
                var parent = node.parent.Length == 0 ? root.transform : Find(root.transform, node.parent);
                var added = new GameObject(node.name).transform;
                added.SetParent(parent, false);
                if (node.localPosition != null && node.localPosition.Length == 3)
                    added.localPosition = new Vector3(node.localPosition[0], node.localPosition[1], node.localPosition[2]);
                if (node.localRotation != null && node.localRotation.Length == 4)
                    added.localRotation = new Quaternion(node.localRotation[0], node.localRotation[1], node.localRotation[2], node.localRotation[3]);
                foreach (var typeName in node.components ?? new string[0])
                {
                    var type = typeof(WeaponPrefab).Assembly.GetType(typeName);
                    if (type == null) throw new System.InvalidOperationException($"stub type {typeName} is missing; run tools/unity/fetch-sdk.ps1");
                    added.gameObject.AddComponent(type);
                }
            }
            root.AddComponent<Animator>();
            AddGripPose(root, spec);
            ApplyRestPose(root, spec);
            AssignMaterials(root, spec);
            AddLods(root, spec);
            AddLinks(root, spec);
            // 每個箱子依它包住的零件網格外框計算（根節點座標）。
            foreach (var box in spec.colliders)
            {
                var fitted = ColliderFit.Fit(root.transform, box.parts ?? new string[0], box.padMm);
                var collider = root.AddComponent<BoxCollider>();
                collider.center = fitted.center;
                collider.size = fitted.size;
                // 和 870、M203 原版相同，預設關閉；遊戲在需要時自己開（`EFT/Player.cs:26698`、`EFT/ObjectsFactory.cs:1276`）。
                // 開著時拿在手上會撞到角色與環境（槍像卡到東西）。
                collider.enabled = false;
            }
            Folder(Path.GetDirectoryName(spec.modelPrefabPath).Replace('\\', '/'));
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, spec.modelPrefabPath);
            Object.DestroyImmediate(root);
            return prefab;
        }

        public static Transform Find(Transform root, string name)
        {
            if (root.name == name) return root;
            foreach (Transform child in root)
            {
                var hit = Find(child, name);
                if (hit != null) return hit;
            }
            return null;
        }

        private static void AssignMaterials(GameObject root, PrefabSpec spec)
        {
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                renderer.sharedMaterials = renderer.sharedMaterials.Select(m =>
                {
                    var name = m == null ? "" : BaseName(m.name);
                    if (spec.GameMaterials.ContainsKey(name)) return Placeholder(name);
                    return spec.AuthoredMaterials.Contains(name) ? Authored(name) : m;
                }).ToArray();
            }
        }

        private static void AddLods(GameObject root, PrefabSpec spec)
        {
            var all = root.GetComponentsInChildren<Renderer>(true);
            var levels = new List<LOD>();
            for (var level = 0; level <= spec.lodSuffixes.Length; level++)
            {
                var index = level;
                var renderers = all.Where(r => level == 0
                    ? !spec.lodSuffixes.Any(s => r.name.EndsWith(s))
                    : r.name.EndsWith(spec.lodSuffixes[index - 1])).ToArray();
                levels.Add(new LOD(spec.lodHeights[level], renderers));
            }
            // Unity already adds a LODGroup when mesh names end in _LOD0.
            var group = root.GetComponent<LODGroup>();
            if (group == null) group = root.AddComponent<LODGroup>();
            group.SetLODs(levels.ToArray());
        }

        /// <summary>
        /// launcher 模式的左手 IK 目標是武器階層中 Hand=Left、GripType=UnderbarrelWeapon 的 GripPose
        /// （`EFT/Player.cs:26597-26614`）。M203 掛在 Base HumanLPalm；沒有它時左手沿用主槍護木的握點，自製動作驅動手掌也不會動。
        /// </summary>
        private static void AddGripPose(GameObject root, PrefabSpec spec)
        {
            var g = spec.gripPose;
            if (g == null || string.IsNullOrEmpty(g.node)) return;
            var target = Find(root.transform, g.node) ?? throw new System.InvalidOperationException($"grip pose node {g.node} is missing");
            var grip = target.gameObject.AddComponent<GripPose>();
            grip.Hand = (GripPose.EHand)g.hand;
            grip.GripType = (GripPose.EGripType)g.gripType;
            grip.DoorState = (EFT.Interactive.EDoorState)g.doorState;
            grip.DontCache = g.dontCache;
            grip.FingerTransforms = new Transform[0];
            grip.Fingers = new Quaternion[0];
        }

        /// <summary>
        /// 手部節點的靜止姿勢改成主槍待機 clip 的第 0 幀，和 M203 原版相同：下掛 animator 還沒執行時，
        /// 左手握在主槍護木上，而不是 Masterkey 護木（建模時的靜止姿勢）。所有手部狀態的 clip 都有手掌曲線，不受影響。
        /// </summary>
        private static void ApplyRestPose(GameObject root, PrefabSpec spec)
        {
            if (string.IsNullOrEmpty(spec.restPoseClip)) return;
            var path = $"{AnimControllerBuilder.AuthoredClipFolder}/{spec.restPoseClip}.anim";
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path) ?? throw new System.InvalidOperationException($"rest pose clip {path} is missing");
            clip.SampleAnimation(root, 0f);
        }

        private static void AddLinks(GameObject root, PrefabSpec spec)
        {
            var links = root.AddComponent<TransformLinks>();
            links.Self = root.transform;
            links.Transforms = new Transform[spec.transformLinkCount];
            foreach (var link in spec.transformLinks) links.Transforms[link.index] = Find(root.transform, link.node);
            links._cachedTransforms = new TransformLinks.CachedTransform[0];
        }

        public static GameObject BuildContainer(PrefabSpec spec, GameObject model)
        {
            var root = new GameObject(Path.GetFileNameWithoutExtension(spec.prefabPath));
            foreach (var name in spec.rootComponents)
            {
                var type = typeof(WeaponPrefab).Assembly.GetType(name);
                root.AddComponent(type);
            }
            var jet = new GameObject("MuzzleJetCombinedMesh");
            jet.transform.SetParent(root.transform, false);
            jet.AddComponent<MeshFilter>();
            jet.AddComponent<MeshRenderer>();

            var weapon = root.GetComponent<WeaponPrefab>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            typeof(WeaponPrefab).GetField("_weaponObject", flags).SetValue(weapon, model);
            // 簡化模型與正常模型共用：client 40743 只宣告這個欄位、從不讀取（`WeaponPrefab.cs:95`），
            // 生成時一律用 WeaponObject（`WeaponPrefab.cs:564`）。原版的 _model_simple 網格同樣是 LOD0、LOD1，
            // 遠處效能由 LODGroup（LOD0～LOD2）處理。另做一份只會讓 bundle 變大；指向正常模型，避免日後版本讀到 null。
            typeof(WeaponPrefab).GetField("_weaponObjectSimple", flags).SetValue(weapon, model);
            // Masterkey 自己的 launcher controller，建立時就使用，執行中不切換。
            typeof(WeaponPrefab).GetField("_originalAnimatorController", flags).SetValue(weapon, AnimControllerBuilder.Build());
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, spec.prefabPath);
            Object.DestroyImmediate(root);
            return prefab;
        }
    }
}

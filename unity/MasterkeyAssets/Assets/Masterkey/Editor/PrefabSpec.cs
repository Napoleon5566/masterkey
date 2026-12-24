using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Masterkey.Build
{
    /// <summary>PrefabSpec。字典欄位用 JsonUtility 讀不到，所以另外解析。</summary>
    [Serializable]
    public sealed class NodeSpec
    {
        public string name;
        public string parent;
        // 數值取自 M203 prefab（launcher 模式下整把槍跟著這個節點）。沒有寫時為原點、不旋轉。
        public float[] localPosition;
        public float[] localRotation;
        public string[] components;
    }

    /// <summary>launcher 模式的左手 IK 目標（GripPose，取自 M203 的 Base HumanLPalm）。</summary>
    [Serializable]
    public sealed class GripSpec { public string node; public int hand; public int gripType; public int doorState; public bool dontCache; }

    [Serializable]
    public sealed class LinkSpec { public int index; public string node; }

    [Serializable]
    public sealed class BoxSpec
    {
        /// <summary>這個箱子要包住的零件（節點名稱，用 LOD0）；建置時依網格外框計算（ColliderFit）。</summary>
        public string[] parts;
        /// <summary>每邊加的餘量（mm）。</summary>
        public float padMm;
    }

    [Serializable]
    public sealed class PrefabSpec
    {
        public const string SpecPath = "Assets/Masterkey/Editor/PrefabSpec.json";
        public const string ChamberNode = "patron_in_weapon";
        public const string PropBoneNode = "Weapon_anim_override";
        public const string PropBoneParent = "Weapon_root_original_position";
        public const string PropBoneType = "CommonAssets.Scripts.AlternativePropBone";

        /// <summary>launcher 模式的瞄準點（ProceduralWeaponAnimation.FindUnderbarrelWeaponSight 依名稱尋找）。</summary>
        public const string AimCameraNode = "mod_aim_camera";
        public const string PlaceholderFolder = "Assets/Masterkey/Placeholders";
        public const string MaterialFolder = "Assets/Masterkey/Materials";
        public const string TextureFolder = "Assets/Masterkey/Textures";

        public string fbxPath;
        public string prefabPath;
        public string modelPrefabPath;
        public string bundleFile;
        public string[] rootComponents;
        public string[] requiredNodes;

        /// <summary>不得出現在 prefab 的節點名稱（`*` 為萬用字元）；列在 requiredNodes 的除外。</summary>
        public string[] forbiddenNodes;
        public NodeSpec[] addNodes;

        /// <summary>
        /// 以這個自製 clip 第 0 幀當手部節點的靜止姿勢。下掛 animator 開始執行前（例如剛進 raid），
        /// 主槍模式的左手 IK 目標就是這個靜止姿勢；M203 原版 prefab 的手掌靜止姿勢也等於它的主槍待機 clip 第 0 幀。
        /// </summary>
        public string restPoseClip;
        public GripSpec gripPose;
        public int transformLinkCount;
        public LinkSpec[] transformLinks;
        public string[] lodSuffixes;
        public float[] lodHeights;
        public BoxSpec[] colliders;

        [NonSerialized] public Dictionary<string, string> GameMaterials = new Dictionary<string, string>();
        [NonSerialized] public List<string> AuthoredMaterials = new List<string>();

        public static PrefabSpec Load()
        {
            var text = File.ReadAllText(SpecPath);
            var spec = JsonUtility.FromJson<PrefabSpec>(text);
            foreach (var pair in Section(text, "gameMaterials")) spec.GameMaterials[pair.Key] = pair.Value;
            foreach (var pair in Section(text, "authoredMaterials")) spec.AuthoredMaterials.Add(pair.Key);
            return spec;
        }

        // 只取一層的 "key": "value" 或 "key": { ... }。
        private static IEnumerable<KeyValuePair<string, string>> Section(string text, string name)
        {
            var at = text.IndexOf("\"" + name + "\"", StringComparison.Ordinal);
            if (at < 0) yield break;
            var i = text.IndexOf('{', at) + 1;
            var depth = 1;
            string key = null;
            while (depth > 0)
            {
                var c = text[i];
                if (c == '"')
                {
                    var end = text.IndexOf('"', i + 1);
                    var word = text.Substring(i + 1, end - i - 1);
                    i = end;
                    if (depth == 1)
                    {
                        if (key == null) key = word;
                        else
                        {
                            yield return new KeyValuePair<string, string>(key, word);
                            key = null;
                        }
                    }
                }
                else if (c == '{')
                {
                    depth++;
                }
                else if (c == '}')
                {
                    depth--;
                    if (depth == 1 && key != null)
                    {
                        yield return new KeyValuePair<string, string>(key, "");
                        key = null;
                    }
                }
                i++;
            }
        }
    }
}

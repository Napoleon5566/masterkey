using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Masterkey.Build
{
    /// <summary>prefab 結構檢查。結果碼見 tools/unity/build-bundle.ps1。</summary>
    public static class PrefabValidator
    {
        public const int MissingNode = 41;
        public const int BadMaterial = 42;

        /// <summary>功能節點相對模型根的縮放容許誤差。</summary>
        public const float ScaleTolerance = 0.001f;

        /// <summary>功能節點離模型根的最大距離（公尺）。整把約 0.46 m。</summary>
        public const float MaxNodeDistance = 1f;

        /// <summary>子彈與彈殼節點的方向容許誤差（度）。</summary>
        public const float MaxFrameAngle = 2f;

        /// <summary>遊戲把子彈、彈殼的模型對齊這些節點。原版 870 的 Y 軸指向槍尾、Z 軸朝上。</summary>
        public static readonly string[] OrientedNodes = { PrefabSpec.ChamberNode, "shellport" };

        public readonly struct Result
        {
            public readonly int Code;
            public readonly string Message;

            public Result(int code, string message)
            {
                Code = code;
                Message = message;
            }

            public bool Ok => Code == 0;
        }

        /// <summary>`*` 萬用字元比對（與 Blender 管線的 fnmatch 相同語意，只用到 `*`）。</summary>
        public static bool Matches(string name, string pattern) =>
            System.Text.RegularExpressions.Regex.IsMatch(name, "^" + System.Text.RegularExpressions.Regex.Escape(pattern).Replace(@"\*", ".*") + "$");

        public static Result Validate(GameObject container, GameObject model, PrefabSpec spec)
        {
            foreach (var name in spec.rootComponents)
            {
                var type = typeof(WeaponPrefab).Assembly.GetType(name);
                if (type == null || container.GetComponent(type) == null) return new Result(MissingNode, $"missing component {name}");
            }
            foreach (var node in spec.requiredNodes)
            {
                if (PrefabBuilder.Find(model.transform, node) == null) return new Result(MissingNode, $"missing node {node}");
            }
            // 遊戲會在整把槍的階層依名稱找這些節點（主槍沒有瞄具時以深度優先找第一個 aim_camera，
            // `EFT.Animations/ProceduralWeaponAnimation.cs:1362`，結果 M4 用了 Masterkey 裡 870 的 aim_camera 開鏡）。
            var allowed = new HashSet<string>(spec.requiredNodes);
            var forbidden = model.GetComponentsInChildren<Transform>(true)
                .Where(t => !allowed.Contains(t.name) && (spec.forbiddenNodes ?? new string[0]).Any(p => Matches(t.name, p)))
                .Select(t => t.name).ToArray();
            if (forbidden.Length > 0) return new Result(MissingNode, "donor rig nodes must not be in the prefab: " + string.Join(", ", forbidden));
            // 遊戲會把子彈、彈殼、手等物件掛在這些節點下，節點的縮放會直接套到它們身上
            // （FBX 根節點縮放 100，彈膛裡的子彈放大 100 倍）。
            var toModel = model.transform.worldToLocalMatrix;
            foreach (var name in spec.requiredNodes)
            {
                var node = PrefabBuilder.Find(model.transform, name);
                var matrix = toModel * node.localToWorldMatrix;
                var scale = matrix.lossyScale;
                if (Mathf.Abs(scale.x - 1) > ScaleTolerance || Mathf.Abs(scale.y - 1) > ScaleTolerance || Mathf.Abs(scale.z - 1) > ScaleTolerance)
                    return new Result(MissingNode, $"node {name} has scale {scale.x:F3}, {scale.y:F3}, {scale.z:F3}; expected 1");
                var position = (Vector3)matrix.GetColumn(3);
                if (position.magnitude > MaxNodeDistance)
                    return new Result(MissingNode, $"node {name} is {position.magnitude:F2} m from the model root; limit {MaxNodeDistance} m");
            }
            // 曾發生過：子彈直立穿出機匣（節點比原版少轉 90 度）。
            var muzzle = PrefabBuilder.Find(model.transform, "fireport");
            foreach (var name in OrientedNodes)
            {
                var node = PrefabBuilder.Find(model.transform, name);
                if (node == null || muzzle == null) continue;
                var rearward = model.transform.InverseTransformDirection(node.position - muzzle.position).normalized;
                var y = model.transform.InverseTransformDirection(node.up);
                var z = model.transform.InverseTransformDirection(node.forward);
                var yAngle = Vector3.Angle(y, rearward);
                var zAngle = Vector3.Angle(z, Vector3.up);
                if (yAngle > MaxFrameAngle || zAngle > MaxFrameAngle)
                    return new Result(MissingNode, $"node {name}: Y is {yAngle:F1} deg from the rear, Z is {zAngle:F1} deg from up; limit {MaxFrameAngle} deg");
            }
            var chambers = model.GetComponentsInChildren<Transform>(true).Where(t => t.name.Contains(PrefabSpec.ChamberNode)).ToArray();
            if (chambers.Length != 1) return new Result(MissingNode, $"expected one {PrefabSpec.ChamberNode} node, found {chambers.Length}");
            foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var material in renderer.sharedMaterials)
                {
                    if (material == null) return new Result(BadMaterial, $"{renderer.name}: missing material");
                    if (material.shader == null || material.shader.name == "Hidden/InternalErrorShader") return new Result(BadMaterial, $"{renderer.name}: {material.name} has no shader");
                    var name = PrefabBuilder.BaseName(material.name);
                    if (!spec.GameMaterials.ContainsKey(name) && !spec.AuthoredMaterials.Contains(name)) return new Result(BadMaterial, $"{renderer.name}: unmapped material {name}");
                    // 自製材質三個貼圖欄位都要有本專案的貼圖，否則改寫後只剩純色。
                    if (spec.AuthoredMaterials.Contains(name))
                        foreach (var slot in PrefabBuilder.TextureSlots)
                            if (!material.HasProperty(slot[0]) || material.GetTexture(slot[0]) == null)
                                return new Result(BadMaterial, $"{renderer.name}: {name} has no {slot[0]} texture");
                }
            }
            // launcher 模式會找 AlternativePropBone 帶動整把槍（`EFT/Player.cs:26565`），沒有就每幀 NullReference。
            var propType = typeof(WeaponPrefab).Assembly.GetType(PrefabSpec.PropBoneType);
            if (propType == null) return new Result(MissingNode, $"stub type {PrefabSpec.PropBoneType} is missing");
            var props = model.GetComponentsInChildren(propType, true);
            if (props.Length != 1) return new Result(MissingNode, $"expected one {PrefabSpec.PropBoneType}, found {props.Length}");
            var prop = props[0].transform;
            if (prop.name != PrefabSpec.PropBoneNode || prop.parent == null || prop.parent.name != PrefabSpec.PropBoneParent)
                return new Result(MissingNode, $"{PrefabSpec.PropBoneType} must be on {PrefabSpec.PropBoneParent}/{PrefabSpec.PropBoneNode}, found on {prop.name}");
            if (model.GetComponent<LODGroup>() == null) return new Result(MissingNode, "missing LODGroup");
            var boxes = model.GetComponents<BoxCollider>().Length;
            if (boxes < 1 || boxes > 4) return new Result(MissingNode, $"expected 1-4 box colliders, found {boxes}");
            // 每個 LOD0 網格都在某個碰撞箱內（容許 1 mm）。
            var uncovered = ColliderFit.Uncovered(model, spec.lodSuffixes, 1f);
            if (uncovered != null) return new Result(MissingNode, $"{uncovered} is outside every box collider");
            var enabled = model.GetComponentsInChildren<Collider>(true).Where(c => c.enabled).Select(c => c.name).ToArray();
            if (enabled.Length > 0) return new Result(MissingNode, "colliders must start disabled: " + string.Join(", ", enabled));
            return new Result(0, "ok");
        }
    }
}

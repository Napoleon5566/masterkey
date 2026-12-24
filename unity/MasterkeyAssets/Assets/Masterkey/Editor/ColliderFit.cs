using System.Linq;
using UnityEngine;

namespace Masterkey.Build
{
    /// <summary>
    /// 碰撞體依零件網格的實際外框計算（模型根節點座標），不寫死尺寸。
    /// 碰撞箱掛在模型根節點上，所以外框要換算到根節點座標；原版 870、M203 是掛在各網格節點上、用網格自己的座標，
    /// 之前的估算照網格座標的方向寫在根節點上，箱子轉了 90° 沒有包住模型。
    /// </summary>
    public static class ColliderFit
    {
        /// <summary>零件網格的外框（根節點座標）；沒有網格時為 null。</summary>
        public static Bounds? PartBounds(Transform root, Transform part)
        {
            var filter = part.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) return null;
            var local = filter.sharedMesh.bounds;
            var toRoot = root.worldToLocalMatrix * part.localToWorldMatrix;
            Bounds? result = null;
            for (var i = 0; i < 8; i++)
            {
                var corner = local.center + Vector3.Scale(local.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var p = toRoot.MultiplyPoint3x4(corner);
                if (result == null) result = new Bounds(p, Vector3.zero);
                else
                {
                    var b = result.Value;
                    b.Encapsulate(p);
                    result = b;
                }
            }
            return result;
        }

        /// <summary>包住指定零件的箱子，每邊再加 padMm。零件找不到或沒有網格時丟例外（建置失敗）。</summary>
        public static Bounds Fit(Transform root, string[] parts, float padMm)
        {
            Bounds? all = null;
            foreach (var name in parts)
            {
                var node = PrefabBuilder.Find(root, name);
                if (node == null) throw new System.InvalidOperationException($"collider part {name} not found");
                var b = PartBounds(root, node) ?? throw new System.InvalidOperationException($"collider part {name} has no mesh");
                if (all == null) all = b;
                else
                {
                    var a = all.Value;
                    a.Encapsulate(b);
                    all = a;
                }
            }
            if (all == null) throw new System.InvalidOperationException("collider has no parts");
            var fitted = all.Value;
            fitted.Expand(2f * padMm / 1000f);
            return fitted;
        }

        /// <summary>
        /// 第一個沒有被任何碰撞箱包住的 LOD0 網格（容許 tolMm）；全部包住時為 null。
        /// LOD1、LOD2 與 LOD0 外形相近，只檢查 LOD0（名稱不以 lodSuffixes 結尾）。
        /// </summary>
        public static string Uncovered(GameObject model, string[] lodSuffixes, float tolMm)
        {
            var root = model.transform;
            var boxes = model.GetComponents<BoxCollider>().Select(c => new Bounds(c.center, c.size)).ToArray();
            var tol = tolMm / 1000f;
            foreach (var filter in model.GetComponentsInChildren<MeshFilter>(true))
            {
                if ((lodSuffixes ?? new string[0]).Any(s => filter.name.EndsWith(s))) continue;
                var part = PartBounds(root, filter.transform);
                if (part == null) continue;
                var inside = boxes.Any(b =>
                {
                    var grown = b;
                    grown.Expand(2f * tol);
                    return grown.Contains(part.Value.min) && grown.Contains(part.Value.max);
                });
                if (!inside) return filter.name;
            }
            return null;
        }
    }
}

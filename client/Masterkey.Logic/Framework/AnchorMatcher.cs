using System.Collections.Generic;
using System.Linq;

namespace Masterkey.Logic.Framework
{
    /// <summary>一個候選方法：簽章已符合，<see cref="Confirmed"/> 表示 IL 內也找到 anchors 指定的字串或呼叫。</summary>
    public sealed class AnchorCandidate
    {
        public AnchorCandidate(string fullName, bool confirmed)
        {
            FullName = fullName;
            Confirmed = confirmed;
        }

        public string FullName { get; }
        public bool Confirmed { get; }
    }

    public sealed class AnchorPick
    {
        public AnchorPick(int index, string reason)
        {
            Index = index;
            Reason = reason;
        }

        /// <summary>選中的候選索引；-1 表示 Missing。</summary>
        public int Index { get; }

        public string Reason { get; }

        public bool Found => Index >= 0;
    }

    /// <summary>
    /// 選擇規則：先比型別與簽章，再以 IL 確認；剛好一個才算找到，0 個或多個都是 Missing，
    /// 多個時列出所有候選的全名。遊戲更新後最危險的是靜默 patch 到錯的方法。
    /// </summary>
    public static class AnchorMatcher
    {
        public static AnchorPick Pick(IReadOnlyList<AnchorCandidate> candidates, bool requiresConfirmation)
        {
            var pool = Enumerable.Range(0, candidates.Count).Where(i => !requiresConfirmation || candidates[i].Confirmed).ToList();
            if (pool.Count == 1) return new AnchorPick(pool[0], "ok");
            if (pool.Count == 0)
            {
                return candidates.Count == 0
                    ? new AnchorPick(-1, "no method matches the signature")
                    : new AnchorPick(-1, "signature matches but IL anchors do not: " + string.Join(", ", candidates.Select(c => c.FullName)));
            }
            return new AnchorPick(-1, "ambiguous, " + pool.Count + " candidates: " + string.Join(", ", pool.Select(i => candidates[i].FullName)));
        }

        /// <summary>Debug.SimulateMissingTarget 的格式 <c>Group:Name</c>。</summary>
        public static bool IsSimulatedMissing(string? setting, GroupId group, string name)
        {
            if (string.IsNullOrWhiteSpace(setting)) return false;
            var parts = setting!.Split(new[] { ':' }, 2);
            return parts.Length == 2 && parts[0].Trim() == group.ToString() && parts[1].Trim() == name;
        }
    }
}

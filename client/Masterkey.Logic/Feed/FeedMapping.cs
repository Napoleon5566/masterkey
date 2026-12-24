using System.Collections.Generic;
using System.Linq;

namespace Masterkey.Logic.Feed
{
    /// <summary>一個格子目前的內容：一疊彈藥（同一個物品，Count 為疊數），空格為 null。</summary>
    public sealed record SlotContent(Round Round, int Count);

    /// <summary>把格子內容改成目標時要做的一步。Slot 為 0（CHAMBER）～3（TUBE TOP）。</summary>
    public abstract record SlotOp;

    /// <summary>從格子移出且不放回（擊發後的彈、退出的未擊發彈，比照原生直接移出）。</summary>
    public sealed record RemoveOp(int Slot, Round Round) : SlotOp;

    /// <summary>同一個物品從一格搬到另一格（泵動送彈、寫回時補空隙）。</summary>
    public sealed record MoveOp(int From, int To, Round Round) : SlotOp;

    /// <summary>放入一發新彈（raid 中裝填，由 bridge 從玩家身上取）。</summary>
    public sealed record AddOp(int Slot, Round Round) : SlotOp;

    public sealed record LoadResult(FeedState State, IReadOnlyList<string> Warnings);

    /// <summary>
    /// 保存映射：格子 0 = CHAMBER（<c>Chambers[0]</c>），
    /// 1～3 = TUBE BOTTOM、MID、TOP（<c>patron_in_weapon_001</c>～<c>003</c>），索引小者為底。
    /// Load 略過空格並保持順序；Layout 由 TUBE BOTTOM 起連續排列；Spent 與 Malfunction 不保存。
    /// </summary>
    public static class FeedMapping
    {
        public const int SlotCount = 4;

        /// <summary>依物品資料重建狀態（每次切換到 Masterkey 都要重建）。Warnings 為 MK-C040 的內容。</summary>
        public static LoadResult Load(IReadOnlyList<SlotContent?> slots, FeedConfig cfg)
        {
            var warnings = new List<string>();
            Round? Take(int index)
            {
                var content = index < slots.Count ? slots[index] : null;
                if (content == null) return null;
                // 一格只該有 1 發。
                if (content.Count > 1) warnings.Add($"slot {index} holds {content.Count} rounds of {content.Round.AmmoTpl}; using 1");
                return content.Round;
            }

            var chamberRound = Take(0);
            var tube = new List<Round>();
            for (var i = 1; i < SlotCount; i++)
            {
                var r = Take(i);
                if (r != null) tube.Add(r);
            }
            for (var i = SlotCount; i < slots.Count; i++)
                if (slots[i] != null) warnings.Add($"unexpected slot {i}; ignored");
            if (tube.Count > cfg.TubeCapacity)
            {
                // server 端的存檔檢查已處理，此處只是防禦；保留底部的幾發，順序不變。
                warnings.Add($"tube holds {tube.Count} rounds, capacity {cfg.TubeCapacity}; truncated");
                tube = tube.Take(cfg.TubeCapacity).ToList();
            }
            var chamber = chamberRound != null ? ChamberSlot.Live(chamberRound) : ChamberSlot.Empty;
            return new LoadResult(FeedState.Create(chamber, tube), warnings);
        }

        /// <summary>狀態對應的格子內容（長度 4）。</summary>
        public static IReadOnlyList<Round?> Layout(FeedState state)
        {
            var slots = new Round?[SlotCount];
            if (state.Chamber.Kind == ChamberKind.Live) slots[0] = state.Chamber.Round;
            for (var i = 0; i < state.Tube.Count && i + 1 < SlotCount; i++) slots[i + 1] = state.Tube[i];
            return slots;
        }

        /// <summary>
        /// 把目前的格子內容改成目標要做的步驟：先移出，再搬移（每一步的目標格必須已空），最後放入新彈。
        /// 以物品 ID 判斷是不是同一發。搬移無法排出順序時回傳 null（不應發生：泵動與補空隙都是往空格搬）。
        /// </summary>
        public static IReadOnlyList<SlotOp>? Plan(IReadOnlyList<Round?> current, IReadOnlyList<Round?> target)
        {
            var ops = new List<SlotOp>();
            var occupied = new Round?[SlotCount];
            for (var i = 0; i < SlotCount; i++) occupied[i] = i < current.Count ? current[i] : null;

            int SlotOfInTarget(Round r)
            {
                for (var i = 0; i < SlotCount; i++)
                    if (i < target.Count && target[i] != null && target[i]!.ItemId == r.ItemId) return i;
                return -1;
            }

            for (var i = 0; i < SlotCount; i++)
            {
                var r = occupied[i];
                if (r != null && SlotOfInTarget(r) < 0)
                {
                    ops.Add(new RemoveOp(i, r));
                    occupied[i] = null;
                }
            }

            var pending = new List<(int From, int To, Round Round)>();
            for (var i = 0; i < SlotCount; i++)
            {
                var r = occupied[i];
                if (r == null) continue;
                var to = SlotOfInTarget(r);
                if (to != i) pending.Add((i, to, r));
            }
            while (pending.Count > 0)
            {
                var next = pending.FindIndex(p => occupied[p.To] == null);
                if (next < 0) return null;
                var (from, to, round) = pending[next];
                pending.RemoveAt(next);
                ops.Add(new MoveOp(from, to, round));
                occupied[to] = round;
                occupied[from] = null;
            }

            for (var i = 0; i < SlotCount; i++)
            {
                var r = i < target.Count ? target[i] : null;
                if (r == null || (occupied[i] != null && occupied[i]!.ItemId == r.ItemId)) continue;
                if (occupied[i] != null) return null;
                ops.Add(new AddOp(i, r));
                occupied[i] = r;
            }
            return ops;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace Masterkey.Logic.Feed
{
    /// <summary>一發彈藥：物品 ID 與彈藥模板。</summary>
    public sealed record Round(string ItemId, string AmmoTpl);

    /// <summary>Live：未擊發的彈；Spent：已擊發的彈殼；Empty：膛內無物。</summary>
    public enum ChamberKind { Empty, Live, Spent }

    public sealed record ChamberSlot(ChamberKind Kind, Round? Round)
    {
        public static readonly ChamberSlot Empty = new ChamberSlot(ChamberKind.Empty, null);

        public static ChamberSlot Live(Round round) => new ChamberSlot(ChamberKind.Live, round);

        public static ChamberSlot Spent(Round round) => new ChamberSlot(ChamberKind.Spent, round);

        public ChamberSlot ToSpent() => Round == null ? Empty : Spent(Round);
    }

    public enum MalfunctionKind { Misfire, FeedFailure, Jam }

    /// <summary>FeedState 的 Action。</summary>
    public abstract record FeedAction
    {
        public static readonly FeedAction Idle = new IdleAction();
    }

    public sealed record IdleAction : FeedAction;

    /// <summary>泵動中。Long：排除卡彈的長泵動；Resume：中斷時回到的故障（T6）。</summary>
    public sealed record Pumping(bool Long, MalfunctionKind? Resume) : FeedAction;

    /// <summary>
    /// 逐發裝填中。進行中的那發在 <see cref="ShellInserted"/> 時才從身上扣除，
    /// 所以狀態機不需要記錄它：中斷時它本來就還在玩家身上。
    /// </summary>
    public sealed record Reloading(bool StopRequested) : FeedAction;

    public sealed record Malfunction(MalfunctionKind Kind) : FeedAction;

    /// <summary>膛為 Empty 時的裝填順序（握手 <c>feed.emptyReloadMode</c>）。</summary>
    public enum EmptyReloadMode { Native870, TubeThenPump }

    /// <summary>來自握手設定（<c>feed</c>）。</summary>
    public sealed record FeedConfig(int TubeCapacity, int ChamberCapacity, EmptyReloadMode Mode, double PumpSeconds, double JamClearSeconds, double ShellSeconds)
    {
        public static readonly FeedConfig Default = new FeedConfig(3, 1, EmptyReloadMode.Native870, 0.6, 2.2, 0.55);

        /// <summary><c>native870</c>（預設）或 <c>tubeThenPump</c>；其他值視為預設。</summary>
        public static EmptyReloadMode ParseMode(string? value) =>
            string.Equals(value, "tubeThenPump", StringComparison.Ordinal) ? EmptyReloadMode.TubeThenPump : EmptyReloadMode.Native870;
    }

    /// <summary>
    /// FeedState。Tube 的索引 0 是底部，最後一項是下一發要送進膛的（LIFO）。
    /// PendingDiscard：這次泵動完成時要讓膛內那發未擊發彈消失（排除啞彈、卡彈）。
    /// </summary>
    public sealed record FeedState(ChamberSlot Chamber, IReadOnlyList<Round> Tube, FeedAction Action, bool PendingDiscard = false)
    {
        public static FeedState Create(ChamberSlot chamber, IEnumerable<Round> tube) =>
            new FeedState(chamber, tube.ToList(), FeedAction.Idle);

        public FeedState WithTube(IEnumerable<Round> tube) => this with { Tube = tube.ToList() };
    }
}

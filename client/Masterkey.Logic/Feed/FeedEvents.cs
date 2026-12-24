using System.Collections.Generic;

namespace Masterkey.Logic.Feed
{
    /// <summary>供彈狀態機的輸入事件。</summary>
    public abstract record FeedEvent;

    public sealed record TriggerPressed : FeedEvent;

    public sealed record ReloadPressed : FeedEvent;

    public sealed record SprintStarted : FeedEvent;

    public sealed record SwitchOut : FeedEvent;

    /// <summary>
    /// 一發裝填完成；bridge 在同一時點把它從玩家身上扣除。
    /// AmmoLeft：扣除後身上是否還有可裝的 12ga。沒有時裝填在這發之後結束。
    /// </summary>
    public sealed record ShellInserted(Round Round, bool AmmoLeft) : FeedEvent;

    /// <summary>泵動完成。FeedFailure 由射擊端判定，所有泵動都要判定。</summary>
    public sealed record PumpCommitted(bool FeedFailure) : FeedEvent;

    public enum FireOutcome { Fired, Misfire, Jam }

    /// <summary>射擊端在擊發前預先判定故障：故障時 bridge 送這個事件，不送 TriggerPressed。</summary>
    public sealed record FireResult(FireOutcome Outcome) : FeedEvent;

    public sealed record CheckChamberPressed : FeedEvent;

    /// <summary>動畫事件 PumpCommitted 未在逾時內到達。</summary>
    public sealed record AnimTimeout : FeedEvent;

    /// <summary>供彈狀態機的輸出效果，由 bridge 執行。</summary>
    public abstract record Effect;

    public sealed record Fire(Round Round) : Effect;

    public sealed record StartPumpAnim : Effect;

    public sealed record StartLongPumpAnim : Effect;

    public sealed record EjectCasing(string AmmoTpl) : Effect;

    /// <summary>未擊發彈消失，只有退出的視覺效果，不生成物品。</summary>
    public sealed record DiscardUnfired(Round Round) : Effect;

    public sealed record ShowMalfunctionKind(MalfunctionKind Kind) : Effect;

    public sealed record StartShellAnim : Effect;

    public sealed record StopReloadAnim : Effect;

    /// <summary>擊錘聲（空膛扣扳機，或啞彈、卡彈發生時）。</summary>
    public sealed record DryClick : Effect;

    public sealed record PersistChamber : Effect;

    public sealed record PersistTube : Effect;

    public sealed record NativeNoAmmoHint : Effect;

    public sealed record NativeFullHint : Effect;

    public sealed record HudRefresh : Effect;

    /// <summary>MK-C041：動畫事件逾時，改以計時器完成。</summary>
    public sealed record LogAnimTimeout : Effect;

    public sealed record FeedOutput(IReadOnlyList<Effect> Actions, FeedState State);
}

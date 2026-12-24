using System.Collections.Generic;
using System.Linq;

namespace Masterkey.Logic.Feed
{
    /// <summary>
    /// 供彈狀態機。純邏輯：同樣的狀態加同樣的事件，產生同樣的輸出；
    /// 所有遊戲互動都以 <see cref="Effect"/> 輸出。註解的 T 編號是轉移的代號。
    /// </summary>
    public sealed class FeedStateMachine
    {
        public FeedStateMachine(FeedConfig config, FeedState state)
        {
            Config = config;
            State = state;
        }

        public FeedConfig Config { get; }

        public FeedState State { get; private set; }

        /// <summary>依物品資料重建（每次切換到 Masterkey 都要重建）。</summary>
        public void Reset(FeedState state) => State = state;

        public FeedOutput Handle(FeedEvent e)
        {
            var output = Step(Config, State, e);
            State = output.State;
            return output;
        }

        public static FeedOutput Step(FeedConfig cfg, FeedState s, FeedEvent e)
        {
            switch (s.Action)
            {
                case IdleAction:
                    return Idle(cfg, s, e);
                case Pumping p:
                    return Pumping(s, p, e);
                case Reloading r:
                    return Reloading(cfg, s, r, e);
                case Malfunction m:
                    return Malfunction(s, m, e);
                default:
                    return None(s);
            }
        }

        private static FeedOutput Idle(FeedConfig cfg, FeedState s, FeedEvent e)
        {
            switch (e)
            {
                case TriggerPressed when s.Chamber.Kind == ChamberKind.Live:
                    // T1：擊發後膛為 Spent 並寫回（Spent 不保存，等於清空膛；撤離時膛為空）。
                    return Out(s with { Chamber = s.Chamber.ToSpent(), Action = new Pumping(false, null) },
                        new Fire(s.Chamber.Round!), new PersistChamber(), new HudRefresh(), new StartPumpAnim());
                case TriggerPressed when s.Chamber.Kind == ChamberKind.Spent || s.Tube.Count > 0:
                    // T2、T3
                    return Out(s with { Action = new Pumping(false, null) }, new StartPumpAnim());
                case TriggerPressed:
                    // T4
                    return Out(s, new DryClick());
                case ReloadPressed when !CanLoad(cfg, s):
                    // T18：已滿。身上沒有彈時 bridge 不送事件，直接 NativeNoAmmoHint。
                    return Out(s, new NativeFullHint());
                case ReloadPressed:
                    // T7
                    return Out(s with { Action = new Reloading(false) }, new StartShellAnim());
                case FireResult { Outcome: FireOutcome.Misfire or FireOutcome.Jam } fr when s.Chamber.Kind == ChamberKind.Live:
                    // T12、T14：沒有射出，只有擊錘聲；膛維持 Live（未擊發），HUD 不變。
                    return Out(s with { Action = new Malfunction(fr.Outcome == FireOutcome.Misfire ? MalfunctionKind.Misfire : MalfunctionKind.Jam) },
                        new DryClick());
                default:
                    return None(s);
            }
        }

        private static FeedOutput Pumping(FeedState s, Pumping p, FeedEvent e)
        {
            switch (e)
            {
                case PumpCommitted pc:
                    // T5、T13
                    return Commit(s, pc.FeedFailure);
                case AnimTimeout:
                    // 與 PumpCommitted(false) 相同，並記錄 MK-C041。
                    var timedOut = Commit(s, false);
                    return new FeedOutput(new Effect[] { new LogAnimTimeout() }.Concat(timedOut.Actions).ToList(), timedOut.State);
                case SprintStarted:
                case SwitchOut:
                case ReloadPressed:
                    // T6：狀態維持泵動前；排除故障中則回到原本的故障。
                    return Out(s with
                    {
                        Action = p.Resume is { } kind ? new Malfunction(kind) : FeedAction.Idle,
                        PendingDiscard = false,
                    });
                default:
                    // 泵動中扣扳機被忽略，不排入佇列。
                    return None(s);
            }
        }

        private static FeedOutput Reloading(FeedConfig cfg, FeedState s, Reloading r, FeedEvent e)
        {
            switch (e)
            {
                case ShellInserted si:
                    return InsertShell(cfg, s, r, si);
                case TriggerPressed:
                case SprintStarted:
                case ReloadPressed:
                    // T9：目前這發完成後停止。
                    return Out(s with { Action = r with { StopRequested = true } });
                case SwitchOut:
                    // T10：立即停止，進行中那發不計入（它還在玩家身上）。
                    return Out(s with { Action = FeedAction.Idle }, new StopReloadAnim());
                default:
                    return None(s);
            }
        }

        private static FeedOutput Malfunction(FeedState s, Malfunction m, FeedEvent e)
        {
            switch (e)
            {
                case TriggerPressed when m.Kind == MalfunctionKind.Jam:
                    // T17：長泵動；完成時膛內那發消失。
                    return Out(s with { Action = new Pumping(true, MalfunctionKind.Jam), PendingDiscard = true }, new StartLongPumpAnim());
                case TriggerPressed:
                    // T15：啞彈時膛內那發要消失；供彈失敗時膛已空。
                    return Out(s with { Action = new Pumping(false, m.Kind), PendingDiscard = m.Kind == MalfunctionKind.Misfire }, new StartPumpAnim());
                case CheckChamberPressed:
                    // T19：以原生通知顯示故障種類，不開始排除。
                    return Out(s, new ShowMalfunctionKind(m.Kind));
                default:
                    return None(s);
            }
        }

        private static FeedOutput InsertShell(FeedConfig cfg, FeedState s, Reloading r, ShellInserted si)
        {
            FeedState next;
            Effect persist;
            if (cfg.Mode == EmptyReloadMode.Native870 && s.Chamber.Kind == ChamberKind.Empty)
            {
                // native870：膛空時第一發送進膛，之後才進彈倉（比照原生 `ReloadInternalMagOperation.Prepare`）。
                next = s with { Chamber = ChamberSlot.Live(si.Round) };
                persist = new PersistChamber();
            }
            else
            {
                // T8：新彈放在目前最上面一發的上方，最先上膛。
                next = s.WithTube(s.Tube.Concat(new[] { si.Round }));
                persist = new PersistTube();
            }

            if (!r.StopRequested && si.AmmoLeft && CanLoad(cfg, next))
                return Out(next, persist, new HudRefresh(), new StartShellAnim());

            // 裝填結束（已滿、已請求停止、身上沒有彈）。
            if (cfg.Mode == EmptyReloadMode.TubeThenPump && next.Chamber.Kind != ChamberKind.Live && next.Tube.Count > 0)
            {
                // T11：tubeThenPump 結束後自動泵動一次。
                return Out(next with { Action = new Pumping(false, null) }, persist, new HudRefresh(), new StartPumpAnim());
            }
            return Out(next with { Action = FeedAction.Idle }, persist, new HudRefresh());
        }

        private static FeedOutput Commit(FeedState s, bool feedFailure)
        {
            var fx = new List<Effect>();
            if (s.Chamber.Kind == ChamberKind.Spent && s.Chamber.Round != null) fx.Add(new EjectCasing(s.Chamber.Round.AmmoTpl));
            // 啞彈、卡彈：比照原生，物品消失，只有視覺。
            if (s.Chamber.Kind == ChamberKind.Live && s.PendingDiscard && s.Chamber.Round != null) fx.Add(new DiscardUnfired(s.Chamber.Round));

            if (feedFailure)
            {
                // T13：膛內那發已退出，必須寫回，否則重新載入後會復活；彈倉不變。
                fx.Add(new PersistChamber());
                fx.Add(new HudRefresh());
                return Out(s with { Chamber = ChamberSlot.Empty, Action = new Malfunction(MalfunctionKind.FeedFailure), PendingDiscard = false }, fx);
            }

            // T5：頂端那發送進膛；彈倉空時膛為 Empty。
            var next = s.Tube.Count > 0
                ? s with { Chamber = ChamberSlot.Live(s.Tube[s.Tube.Count - 1]), Tube = s.Tube.Take(s.Tube.Count - 1).ToList() }
                : s with { Chamber = ChamberSlot.Empty };
            fx.Add(new PersistChamber());
            fx.Add(new PersistTube());
            fx.Add(new HudRefresh());
            return Out(next with { Action = FeedAction.Idle, PendingDiscard = false }, fx);
        }

        /// <summary>還能再裝一發嗎：彈倉未滿，或 native870 時膛為 Empty。</summary>
        public static bool CanLoad(FeedConfig cfg, FeedState s) =>
            s.Tube.Count < cfg.TubeCapacity || (cfg.Mode == EmptyReloadMode.Native870 && s.Chamber.Kind == ChamberKind.Empty);

        private static FeedOutput None(FeedState s) => new FeedOutput(new Effect[0], s);

        private static FeedOutput Out(FeedState s, params Effect[] fx) => new FeedOutput(fx, s);

        private static FeedOutput Out(FeedState s, List<Effect> fx) => new FeedOutput(fx, s);
    }
}

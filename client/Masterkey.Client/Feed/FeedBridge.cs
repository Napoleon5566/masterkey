using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using Masterkey.Client.Animation;
using Masterkey.Client.Framework;
using Masterkey.Client.Patches.Feed;
using Masterkey.Logic.Animation;
using Masterkey.Logic.Feed;
using Masterkey.Logic.Framework;
using UnityEngine;

namespace Masterkey.Client.Feed
{
    /// <summary>
    /// 把遊戲輸入轉成 FeedEvent，執行狀態機輸出的 Effect（寫回物品、拋殼、送彈）。
    /// 泵動與逐發裝填在 <c>LauncherIdling</c> 中進行：由 <see cref="AnimationDriver"/> 播放 Masterkey 自己的狀態，
    /// 依 state 進度送出 PumpCommitted、ShellInserted；逾時以 MK-C041 記錄並照常完成。
    /// controller 沒有 Masterkey 狀態時（Animation 群組不可用）改用計時器。
    /// </summary>
    public sealed class FeedBridge : IFeedInput
    {
        private enum TimerKind { Pump, LongPump, Shell }

        private sealed class Timer
        {
            public Timer(TimerKind kind, double seconds, bool waitFireEnd)
            {
                Kind = kind;
                Seconds = seconds;
                WaitFireEnd = waitFireEnd;
            }

            public TimerKind Kind { get; }
            public double Seconds { get; }

            /// <summary>擊發後的泵動要等原生射擊動畫結束才開始計時。</summary>
            public bool WaitFireEnd { get; set; }

            public double DueAt { get; set; } = double.MaxValue;
        }

        private readonly Runtime _runtime;
        private readonly AnimationDriver _anim;
        private FeedStateMachine? _machine;
        private string? _launcherId;
        private Player.FirearmController? _controller;
        private Timer? _timer;
        private AmmoPack? _ammoPack;
        private Callback? _reloadCallback;
        private bool _pumpAfterFire;
        private bool _casingEjected;
        private bool _shellLoop;

        public FeedBridge(Runtime runtime)
        {
            _runtime = runtime;
            _anim = new AnimationDriver(runtime);
        }

        /// <summary>HUD 訂閱：狀態改變時通知。</summary>
        public event Action<FeedState>? StateChanged;

        public FeedState? State => _machine?.State;

        // ---- IFeedInput ----

        public bool Trigger(Player.FirearmController controller, bool pressed)
        {
            if (!pressed) return true; // 放開扳機照原生（只重設 IsTriggerPressed 與動畫參數）
            var watch = PerfWatch.Enabled ? PerfWatch.Start() : null;
            try
            {
                return TriggerPressed(controller);
            }
            finally
            {
                if (watch != null) PerfWatch.Trigger(watch.Elapsed.TotalMilliseconds);
            }
        }

        private bool TriggerPressed(Player.FirearmController controller)
        {
            Ensure(controller);
            if (_anim.BlocksTrigger(Time.time))
            {
                // 泵動動畫播完前忽略扳機，不排入佇列（PumpCommitted 後手還在收回）。
                if (_runtime.Settings.Verbose) _runtime.Log.Debug("trigger ignored: pump animation still playing");
                return false;
            }
            var output = Dispatch(new TriggerPressed());
            if (output.Actions.OfType<Fire>().Any()) return true; // T1：原生 LauncherFire 擊發 Chambers[0]
            if (output.Actions.OfType<DryClick>().Any())
            {
                // T4：膛空時原生就是空擊；膛內有彈（啞彈、卡彈）時自己空擊。
                if (controller.UnderbarrelWeapon.Chamber.ContainedItem == null) return true;
                controller.DryShot(0, underbarrelShot: true);
            }
            return false;
        }

        public bool Reload(Player.FirearmController controller, AmmoPack ammoPack, Callback callback)
        {
            Ensure(controller);
            if (ammoPack.AmmoCount <= 0)
            {
                // 原生在身上沒有彈時已提示，不會走到這裡；保險起見照原生。
                return true;
            }
            // 原生彈藥來源是 GetReachableItemsOfType<Ammo>（未驗證的風險）：可能包含 Masterkey 自己彈倉格的子彈，
            // 那樣會把彈倉內的一發搬到另一格卻當成新彈。這裡以同樣的條件重建，並排除 Masterkey 自己格子內的彈藥。
            var launcher = controller.UnderbarrelWeapon;
            var own = new HashSet<string>(launcher.Chambers.Where(c => c.ContainedItem != null).Select(c => c.ContainedItem.Id));
            // 遊戲的集合與委派是 IL2CPP 型別（Il2CppSystem.*），不能直接傳 System.Collections 的 List。
            var reachable = new Il2CppSystem.Collections.Generic.List<Ammo>();
            controller.Player().InventoryController.GetReachableItemsOfTypeNonAlloc<Ammo>(reachable.Cast<Il2CppSystem.Collections.Generic.IList<Ammo>>(),
                (Il2CppSystem.Predicate<Ammo>)(a => a.StackObjectsCount > 0 && launcher.Chamber.CanAccept(a) && a.CheckAction(null).Succeeded));
            var usable = new Il2CppSystem.Collections.Generic.List<Ammo>();
            for (var i = 0; i < reachable.Count; i++)
                if (!own.Contains(reachable[i].Id)) usable.Add(reachable[i]);
            if (usable.Count != reachable.Count)
                _runtime.Log.Info($"reload source: excluded {reachable.Count - usable.Count} stack(s) held by the Masterkey itself");
            if (usable.Count == 0)
            {
                controller.ReloadMagNotFound();
                callback?.Succeed();
                return false;
            }
            ammoPack = new AmmoPack(usable.Cast<Il2CppSystem.Collections.Generic.IList<Ammo>>());

            if (_machine!.State.Action is Reloading)
            {
                // T9：裝填中再按一次是停止請求；沿用進行中的彈藥來源與 callback，這次的 callback 直接完成。
                Dispatch(new ReloadPressed());
                callback?.Succeed();
                return false;
            }
            _ammoPack = ammoPack;
            _reloadCallback = callback;
            Dispatch(new ReloadPressed());
            return false;
        }

        public void Sprint(Player.FirearmController controller, bool sprinting)
        {
            if (sprinting && Matches(controller)) Dispatch(new SprintStarted());
        }

        public bool? CheckChamber(Player.FirearmController controller)
        {
            Ensure(controller);
            var output = Dispatch(new CheckChamberPressed());
            // T19：故障時只顯示故障種類，不播放檢查動作；其他時候交給原生。
            return output.Actions.OfType<ShowMalfunctionKind>().Any() ? false : (bool?)null;
        }

        public void SwitchOut(Player.FirearmController controller)
        {
            if (!Matches(controller)) return;
            Dispatch(new SwitchOut());
            LogMainWeapon(controller, "switch out");
            _timer = null;
            _pumpAfterFire = false;
            _anim.Detach();
            FinishReload();
            // 切回時依物品資料重建。
            _machine = null;
            _launcherId = null;
            _controller = null;
        }

        public void InventoryOpened(Player.FirearmController controller, bool opened)
        {
            // 比照原生 870：開啟物品欄等同中斷請求。
            if (opened && Matches(controller)) Dispatch(new SprintStarted());
        }

        public void FireEnded(Player.FirearmController controller)
        {
            if (!Matches(controller) || !(_pumpAfterFire || _timer is { WaitFireEnd: true })) return;
            if (controller.UnderbarrelWeapon.Chamber.ContainedItem != null)
            {
                // 原生沒有真的擊發（射擊動畫走了空擊，膛內那發還在）。不能泵動：泵動會把這發當成彈殼移出而刪掉
                //。以物品資料重建，玩家再扣一次扳機即可。
                _runtime.Log.Warn("MK-C040", "the launcher did not fire; feed state rebuilt from the item");
                _timer = null;
                _pumpAfterFire = false;
                _machine = null;
                Ensure(controller);
                return;
            }
            if (_pumpAfterFire)
            {
                // 擊發後的泵動等原生射擊動畫結束才開始。
                _pumpAfterFire = false;
                _anim.Pump(Time.time, _controller != null && _controller.IsAiming);
                return;
            }
            _timer!.WaitFireEnd = false;
            _timer.DueAt = Time.time + _timer.Seconds;
        }

        /// <summary>
        /// HUD 用：手上是這把 Masterkey 的狀態（切進 launcher 後還沒有任何輸入時也要有，所以必要時以物品資料建立）。
        /// 只在第一次或換了一把時讀物品，不每幀比對格子。
        /// </summary>
        public FeedState Peek(Player.FirearmController controller)
        {
            if (_machine != null && Matches(controller)) return _machine.State;
            return Ensure(controller).State;
        }

        /// <summary>
        /// 檢查彈藥：以原生 <c>Player.OnShowAmmoDetails</c> 顯示。總數走「折疊機構武器」的顯示方式，
        /// 未滿、非空時顯示精確數字；膛與彈倉的精確數量與膛內彈種放在說明文字。
        /// </summary>
        public void ShowAmmoDetails(Player.FirearmController controller)
        {
            var state = Ensure(controller).State;
            var player = controller.Player();
            if (!player.FirstPersonPointOfView) return;
            // OnShowAmmoDetails 是 event，外部只能經由它的委派欄位呼叫；interop 把欄位公開成 OnShowAmmoDetailsField。
            if (_runtime.Settings.HudStyle == HudStyle.Native)
            {
                // Native：比照原生 870（只算彈倉、依彈匣技能估算、說明是下一發的彈種）。
                var native = FeedText.NativeCheck(state, _machine!.Config, player.Profile.MagDrillsMastering);
                var next = native.NextTpl == null ? null : AmmoName(controller, native.NextTpl);
                player.OnShowAmmoDetailsField?.Invoke(native.Count, native.Max, native.Mastering, next!, native.Folding);
                return;
            }
            var chambered = GameAccess.As<Ammo>(controller.UnderbarrelWeapon.Chamber.ContainedItem);
            var (count, max) = FeedText.Totals(state, _machine!.Config);
            var details = FeedText.CheckAmmo(state, tpl => chambered != null && chambered.StringTemplateId == tpl ? chambered.Name.Localized() : null);
            player.OnShowAmmoDetailsField?.Invoke(count, max, 0, details, true);
        }

        /// <summary>膛與彈倉格中第一個符合模板的彈藥名稱（原生檢查彈藥的說明文字）；找不到時用模板 ID。</summary>
        private static string AmmoName(Player.FirearmController controller, string tpl)
        {
            foreach (var slot in controller.UnderbarrelWeapon.Chambers)
                if (GameAccess.As<Ammo>(slot.ContainedItem) is { } ammo && ammo.StringTemplateId == tpl) return ammo.Name.Localized();
            return tpl;
        }

        /// <summary>每幀由 plugin 的 Update 呼叫。</summary>
        public void Tick()
        {
            if (_anim.Available) Guard.Postfix(GroupId.Feed, () => OnMarks(_anim.Tick(Time.time)));
            var timer = _timer;
            if (timer == null || timer.WaitFireEnd || Time.time < timer.DueAt) return;
            Guard.Postfix(GroupId.Feed, () =>
            {
                _timer = null;
                if (_controller == null || _machine == null) return;
                switch (timer.Kind)
                {
                    case TimerKind.Pump:
                    case TimerKind.LongPump:
                        // 目前不判定供彈失敗。
                        Dispatch(new PumpCommitted(false));
                        break;
                    case TimerKind.Shell:
                        InsertShell(_controller);
                        break;
                }
            });
        }

        // ---- 內部 ----

        /// <summary>動畫時間點 → FeedEvent。逾時的時間點照常處理，並記錄 MK-C041。</summary>
        private void OnMarks(AnimStep step)
        {
            if (step.Crossed.Count == 0 || _controller == null || _machine == null) return;
            foreach (var mark in step.Crossed)
            {
                switch (mark)
                {
                    case AnimMark.EjectCasing when !step.TimedOut && !_casingEjected && _machine.State.Action is Pumping && _machine.State.Chamber.Kind == ChamberKind.Spent:
                        // 彈殼在護木後行程末端退出；PumpCommitted 時的 EjectCasing effect 不再重複。
                        // 拋殼後泵動被中斷時，膛仍是 Spent，旗標保留到完成，重新泵動不再拋第二顆。
                        EjectVisual(_controller, _controller.UnderbarrelWeapon, unfired: false);
                        _casingEjected = true;
                        break;
                    case AnimMark.PumpCommitted when _machine.State.Action is Pumping:
                        // 逾時：狀態機以 AnimTimeout 完成並輸出 LogAnimTimeout（MK-C041）。
                        Dispatch(step.TimedOut ? (FeedEvent)new AnimTimeout() : new PumpCommitted(false));
                        break;
                    case AnimMark.ShellInserted when _machine.State.Action is Reloading:
                        if (step.TimedOut) _runtime.Log.Warn("MK-C041", "shell animation timed out; inserted by the timer");
                        InsertShell(_controller);
                        break;
                }
            }
            if (step.TimedOut && _runtime.Settings.Verbose) _runtime.Log.Debug("anim timeout: " + step.Reason);
        }

        private bool Matches(Player.FirearmController controller) =>
            _machine != null && GameAccess.Same(controller, _controller) && controller.UnderbarrelWeapon?.Id == _launcherId;

        /// <summary>
        /// 取得這把 Masterkey 的狀態機。第一次、換了一把、或閒置時物品資料和狀態不一致（倉庫操作、其他模組），
        /// 都以物品資料重建（MK-C040）。
        /// </summary>
        private FeedStateMachine Ensure(Player.FirearmController controller)
        {
            var launcher = controller.UnderbarrelWeapon;
            var config = FeedConfigOf(_runtime.Config!);
            if (_machine != null && Matches(controller))
            {
                if (!(_machine.State.Action is IdleAction)) return _machine;
                // 比的是「物品內容讀成的狀態」，不是格子位置：倉庫留下的空隙（例如 TUBE MID 空著）在下次寫回前都會存在，
                // 不算被改動（否則會誤報 MK-C040）。
                var actual = FeedMapping.Load(FeedPersistence.Read(launcher), config).State;
                if (FeedMapping.Layout(actual).SequenceEqual(FeedMapping.Layout(_machine.State))) return _machine;
                _runtime.Log.Warn("MK-C040", "Masterkey slots changed outside the feed system; rebuilt from the item");
            }
            var load = FeedPersistence.Load(launcher, config);
            foreach (var w in load.Warnings) _runtime.Log.Warn("MK-C040", w);
            _machine = new FeedStateMachine(config, load.State);
            LogMainWeapon(controller, "switch in");
            _launcherId = launcher.Id;
            _controller = controller;
            _timer = null;
            _pumpAfterFire = false;
            _casingEjected = false;
            _shellLoop = false;
            _anim.Attach(controller);
            StateChanged?.Invoke(_machine.State);
            return _machine;
        }

        public static FeedConfig FeedConfigOf(HandshakeConfig c) => new FeedConfig(
            c.TubeCapacity > 0 ? c.TubeCapacity : FeedConfig.Default.TubeCapacity,
            c.ChamberCapacity > 0 ? c.ChamberCapacity : FeedConfig.Default.ChamberCapacity,
            FeedConfig.ParseMode(c.EmptyReloadMode),
            c.PumpSeconds, c.JamClearSeconds, c.ShellSeconds);

        private FeedOutput Dispatch(FeedEvent e)
        {
            var before = _machine!.State.Action;
            var output = _machine.Handle(e);
            if (_runtime.Settings.Verbose)
                _runtime.Log.Debug($"feed {e.GetType().Name} -> {output.State.Action} [{string.Join(", ", output.Actions.Select(a => a.GetType().Name))}]");
            Execute(output);
            if (before is Pumping && !(output.State.Action is Pumping) && !(e is PumpCommitted || e is AnimTimeout))
            {
                // T6：泵動被中斷（衝刺、物品欄、裝填、切出），狀態維持泵動前，動作回到待機。
                _pumpAfterFire = false;
                _anim.Cancel();
            }
            return output;
        }

        private void Execute(FeedOutput output)
        {
            var controller = _controller!;
            var launcher = controller.UnderbarrelWeapon;
            var fire = output.Actions.OfType<Fire>().Any();
            var persisted = false;
            foreach (var effect in output.Actions)
            {
                switch (effect)
                {
                    case StartPumpAnim when _anim.Available:
                        _timer = null;
                        if (fire) _pumpAfterFire = true;
                        else _anim.Pump(Time.time, _controller != null && _controller.IsAiming);
                        break;
                    case StartPumpAnim:
                        // 動畫不可用：以計時器 feed.pumpSeconds 完成。
                        _timer = new Timer(TimerKind.Pump, _machine!.Config.PumpSeconds, waitFireEnd: fire);
                        if (!fire) _timer.DueAt = Time.time + _timer.Seconds;
                        break;
                    case StartLongPumpAnim:
                        // 排除卡彈不另做動畫；Masterkey 不會故障，實際不會走到這裡。
                        _timer = new Timer(TimerKind.LongPump, _machine!.Config.JamClearSeconds, waitFireEnd: false) { DueAt = Time.time + _machine.Config.JamClearSeconds };
                        break;
                    case StartShellAnim when _anim.Available:
                        _timer = null;
                        _anim.Shell(first: !_shellLoop, Time.time);
                        _shellLoop = true;
                        break;
                    case StartShellAnim:
                        // 動畫不可用：以計時器 feed.shellSeconds 完成。
                        _timer = new Timer(TimerKind.Shell, _machine!.Config.ShellSeconds, waitFireEnd: false) { DueAt = Time.time + _machine.Config.ShellSeconds };
                        break;
                    case StopReloadAnim:
                        if (_timer?.Kind == TimerKind.Shell) _timer = null;
                        _anim.Cancel();
                        break;
                    case EjectCasing when _casingEjected:
                        _casingEjected = false; // 已在動畫的拋殼時間點退出
                        break;
                    case EjectCasing:
                        EjectVisual(controller, launcher, unfired: false);
                        break;
                    case DiscardUnfired:
                        // 比照原生，物品消失，只有退出的視覺效果；物品在下面的寫回中移出。
                        EjectVisual(controller, launcher, unfired: true);
                        break;
                    case PersistChamber:
                    case PersistTube:
                        // 擊發時膛內那發由原生 LauncherFire.OnFireEvent 移出，這裡先移會變成空擊。
                        if (fire || persisted) break;
                        FeedPersistence.Save(output.State, launcher, controller.Player().InventoryController, add: null);
                        persisted = true;
                        break;
                    case ShowMalfunctionKind kind:
                        // Masterkey 比照原版 M203 不會故障，遊戲中沒有觸發來源；保留狀態機的這個輸出，只記錄。
                        _runtime.Log.Info("malfunction check: " + kind.Kind);
                        break;
                    case LogAnimTimeout:
                        _runtime.Log.Warn("MK-C041", "pump animation event timed out; committed by the timer");
                        break;
                }
            }
            if (persisted)
            {
                if (output.State.Chamber.Kind == ChamberKind.Live && GameAccess.As<Ammo>(launcher.Chamber.ContainedItem) is { } chambered)
                    UnderbarrelOf(controller).SetRoundIntoWeapon(chambered); // 膛內那發的模型
                // 射擊動畫依 AmmoInChamber 決定擊發或空擊。原生只在 LauncherIdling.Start 設定它（AC/EFT/Player.cs:6603），
                // 計時器裝填與泵動不會重跑 Start，不設的話膛空後裝填的第一發會播空擊而不擊發。
                controller.FirearmsAnimator.SetAmmoInChamber(output.State.Chamber.Kind == ChamberKind.Live ? 1f : 0f);
            }
            if (!(output.State.Action is Reloading))
            {
                _shellLoop = false;
                FinishReload();
            }
            StateChanged?.Invoke(output.State);
        }

        /// <summary>一發裝填完成：先把格子整理成連續，再從玩家身上取一發放進目標格（比照 LauncherReload.Prepare），然後送 ShellInserted（同一時點）。</summary>
        private void InsertShell(Player.FirearmController controller)
        {
            var machine = _machine!;
            var pack = _ammoPack;
            if (pack == null || pack.AmmoCount <= 0 || !(machine.State.Action is Reloading))
            {
                FinishReload();
                return;
            }
            var launcher = controller.UnderbarrelWeapon;
            var inventory = controller.Player().InventoryController;
            FeedPersistence.Save(machine.State, launcher, inventory, add: null);
            var slot = machine.Config.Mode == EmptyReloadMode.Native870 && machine.State.Chamber.Kind == ChamberKind.Empty
                ? 0
                : machine.State.Tube.Count + 1;
            var loaded = pack.LoadAmmo(inventory, inventory, launcher.Chambers[slot].CreateItemAddress());
            if (loaded.Failed) throw new FeedPersistenceException($"load into slot {slot}: {loaded.Error}");
            loaded.Value.RaiseEvents(inventory, CommandStatus.Begin);
            loaded.Value.RaiseEvents(inventory, CommandStatus.Succeed);
            // 從一疊中拆出一發時，結果的 Item 是原本那一疊，不是放進格子的那一發；一律讀格子裡實際的物品。
            if (!(GameAccess.As<Ammo>(launcher.Chambers[slot].ContainedItem) is { } ammo)) throw new FeedPersistenceException($"slot {slot} is empty after loading");
            Dispatch(new ShellInserted(FeedPersistence.RoundOf(ammo), pack.AmmoCount > 0));
        }

        /// <summary>
        /// Verbose 時記錄主槍的彈數、膛內、耐久、溫度，切進與切出 Masterkey 時各一次，
        /// 比對射擊 Masterkey 前後主槍是否不變。
        /// </summary>
        private void LogMainWeapon(Player.FirearmController controller, string when)
        {
            if (!_runtime.Settings.Verbose || !(GameAccess.As<Weapon>(controller.Item) is { } weapon)) return;
            _runtime.Log.Debug($"main weapon at {when}: mag={weapon.GetCurrentMagazineCount()} chamber={weapon.ChamberAmmoCount} " +
                               $"durability={weapon.Repairable?.Durability ?? -1:F2} overheat={weapon.MalfState.LastShotOverheat:F2}");
        }

        private void FinishReload()
        {
            var callback = _reloadCallback;
            _reloadCallback = null;
            _ammoPack = null;
            callback?.Succeed();
        }

        private static void EjectVisual(Player.FirearmController controller, Launcher launcher, bool unfired)
        {
            var container = UnderbarrelOf(controller);
            if (unfired) container.MoveAmmoFromChamberToShellPort(ammoIsUsed: false);
            container.StartSpawnShell(controller.Player().Velocity * 0.33f); // 比照 LauncherReload.OnShellEjectEvent
            for (var i = 0; i < launcher.ShellsInChambers.Length; i++) launcher.ShellsInChambers[i] = null;
        }

        private static Player.FirearmController.UnderbarrelContainer UnderbarrelOf(Player.FirearmController controller) => controller._underbarrelContainer;
    }

    internal static class FirearmControllerExtensions
    {
        public static Player Player(this Player.FirearmController controller) => controller._player;
    }
}

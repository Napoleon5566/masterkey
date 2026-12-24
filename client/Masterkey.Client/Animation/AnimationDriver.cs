using System.Linq;
using EFT;
using Masterkey.Client.Framework;
using Masterkey.Logic.Animation;
using Masterkey.Logic.Framework;

namespace Masterkey.Client.Animation
{
    /// <summary>
    /// 自建 controller：以觸發參數播放 Masterkey 自己的手部層狀態（MasterkeyAnim），
    /// 每幀讀 state 進度，回報拋殼、泵動完成、塞彈完成的時間點，由 FeedBridge 轉成 FeedEvent。
    /// 執行中不指定 runtimeAnimatorController；只設定 controller 自己的參數。
    /// controller 沒有這些參數（例如 bundle 舊版）時不可用，FeedBridge 改用計時器（MK-C012）。
    /// </summary>
    public sealed class AnimationDriver
    {
        private readonly Runtime _runtime;
        private IAnimator? _animator;
        private int _layer = -1;
        private AnimTrack? _track;
        private bool _warned;
        private double _pumpAt = double.NegativeInfinity;

        public AnimationDriver(Runtime runtime)
        {
            _runtime = runtime;
        }

        public bool Available => _animator != null;

        /// <summary>切進 Masterkey 時呼叫：取得 launcher 的 animator（launcher 模式下就是 Masterkey prefab 的）。</summary>
        public bool Attach(Player.FirearmController controller)
        {
            _track = null;
            _animator = null;
            if (!_runtime.Groups.IsOn(GroupId.Animation)) return false;
            var animator = controller.FirearmsAnimator?.Animator;
            var layer = animator?.GetLayerIndex(MasterkeyAnim.Layer) ?? -1;
            if (animator == null || layer < 0 || !MasterkeyAnim.Triggers.All(t => animator.HasParameter(animator.StringToHash(t))))
            {
                if (!_warned) _runtime.Log.Warn("MK-C012", $"the launcher animator has no Masterkey states ({animator?.name ?? "none"}); pump and reload use timers");
                _warned = true;
                return false;
            }
            _animator = animator;
            _layer = layer;
            ResetTriggers();
            return true;
        }

        /// <summary>切出：不設定 MK_Cancel（原生的 Active 轉換負責切出），只清掉沒用到的觸發參數。</summary>
        public void Detach()
        {
            _track = null;
            if (_animator != null) ResetTriggers();
            _animator = null;
        }

        /// <summary>泵動：從待機或裝填結束處進入 MK PUMP；開鏡時進入不收槍的 MK PUMP ADS（瞄準鏡不動）。</summary>
        public void Pump(double now, bool aiming)
        {
            var state = aiming ? MasterkeyAnim.PumpAds : MasterkeyAnim.Pump;
            _pumpAt = now;
            Play(aiming ? MasterkeyAnim.TriggerPumpAds : MasterkeyAnim.TriggerPump, state, state.LengthSec + MasterkeyAnim.TimeoutMarginSec, now);
        }

        /// <summary>逐發裝填：第一發先播 MK RELOAD START 再進 MK SHELL IN，之後每發在 MK SHELL IN 與 MK SHELL IN 2 之間輪流。</summary>
        public void Shell(bool first, double now)
        {
            if (_animator == null) return;
            var target = first ? MasterkeyAnim.ShellIn : MasterkeyAnim.NextShell(Sample());
            var budget = target.LengthSec + MasterkeyAnim.TimeoutMarginSec + (first ? MasterkeyAnim.ReloadStart.LengthSec : 0);
            Play(first ? MasterkeyAnim.TriggerReloadStart : MasterkeyAnim.TriggerShellIn, target, budget, now);
        }

        /// <summary>泵動動畫還沒播完（手還沒回到待機位置）時，扳機一律忽略。</summary>
        public bool BlocksTrigger(double now) =>
            _animator != null && MasterkeyAnim.BlocksTrigger(Sample(), now - _pumpAt);

        /// <summary>中斷（衝刺、物品欄、切出）：停止追蹤；還在 Masterkey 狀態時回到待機。</summary>
        public void Cancel()
        {
            _track = null;
            if (_animator == null) return;
            ResetTriggers();
            var s = Sample();
            if (MasterkeyAnim.IsMasterkeyState(s.CurrentHash) || MasterkeyAnim.IsMasterkeyState(s.NextHash))
                _animator.SetTrigger(MasterkeyAnim.TriggerCancel);
        }

        /// <summary>每幀呼叫；回傳這一幀到達的時間點（逾時時是剩下的時間點）。</summary>
        public AnimStep Tick(double now)
        {
            var track = _track;
            if (track == null || _animator == null) return AnimStep.None;
            var sample = Sample();
            var step = track.Step(now, sample);
            if (track.Done) _track = null;
            if (_runtime.Settings.Verbose && step.Crossed.Count > 0)
            {
                var nt = sample.NextHash == track.State.ShortNameHash ? sample.NextNt : sample.CurrentNt;
                _runtime.Log.Debug($"anim {track.State.Name} nt={nt:F3} marks={string.Join(",", step.Crossed)}" + (step.TimedOut ? $" timeout: {step.Reason}" : ""));
            }
            return step;
        }

        private void Play(string trigger, AnimStateSpec tracked, double budget, double now)
        {
            if (_animator == null) return;
            ResetTriggers();
            _animator.SetTrigger(trigger);
            _track = new AnimTrack(tracked, now, budget, Sample());
            if (_runtime.Settings.Verbose) _runtime.Log.Debug($"anim play {trigger} -> {tracked.Name}");
        }

        /// <summary>沒被消耗的觸發參數會留到下次（例如進入狀態前就切出），所以每次設定前都清掉。</summary>
        private void ResetTriggers()
        {
            foreach (var t in MasterkeyAnim.Triggers) _animator!.ResetTrigger(t);
        }

        private AnimSample Sample()
        {
            var current = _animator!.GetCurrentAnimatorStateInfo(_layer);
            if (!_animator.IsInTransition(_layer)) return new AnimSample(current.shortNameHash, current.normalizedTime, 0, 0);
            var next = _animator.GetNextAnimatorStateInfo(_layer);
            return new AnimSample(current.shortNameHash, current.normalizedTime, next.shortNameHash, next.normalizedTime);
        }
    }
}

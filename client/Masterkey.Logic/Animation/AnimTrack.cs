using System.Collections.Generic;

namespace Masterkey.Logic.Animation
{
    /// <summary>手部層某一幀的狀態：目前 state 與轉換中的下一個 state（沒有時 hash 為 0）。</summary>
    public readonly struct AnimSample
    {
        public AnimSample(int currentHash, float currentNt, int nextHash, float nextNt)
        {
            CurrentHash = currentHash;
            CurrentNt = currentNt;
            NextHash = nextHash;
            NextNt = nextNt;
        }

        public int CurrentHash { get; }
        public float CurrentNt { get; }
        public int NextHash { get; }
        public float NextNt { get; }
    }

    /// <summary>一次 <see cref="AnimTrack.Step"/> 的結果。<c>TimedOut</c> 時 <c>Crossed</c> 是還沒到的時間點，由呼叫者以逾時處理。</summary>
    public sealed record AnimStep(IReadOnlyList<AnimMark> Crossed, bool TimedOut, string? Reason)
    {
        public static readonly AnimStep None = new AnimStep(new AnimMark[0], false, null);
    }

    /// <summary>
    /// 追蹤一次要求的 state，依標準化時間依序回報時間點。
    /// 建立時同一個 state 已在播放（例如逐發裝填的下一發）時，那是上一次的實例，要等到新實例出現
    /// （在轉換的下一個 state，或進度變小，或 state 先離開）才開始算。
    /// 逾時：超過預算時間，或新實例已開始卻在時間點前離開，剩下的時間點以 <c>TimedOut</c> 一次回報。
    /// </summary>
    public sealed class AnimTrack
    {
        private readonly double _deadline;
        private int _next;
        private bool _entered;
        private float? _staleNt;

        public AnimTrack(AnimStateSpec state, double now, double budgetSec, AnimSample at)
        {
            State = state;
            _deadline = now + budgetSec;
            _staleNt = Progress(at);
        }

        public AnimStateSpec State { get; }

        public bool Done { get; private set; }

        public AnimStep Step(double now, AnimSample sample)
        {
            if (Done) return AnimStep.None;
            var nt = Progress(sample);
            if (_staleNt is float stale)
            {
                if (nt == null || nt < stale) _staleNt = null; // 舊實例離開或新實例開始
                if (nt != null && nt >= stale) nt = null;      // 還是舊實例
            }
            if (nt != null)
            {
                _entered = true;
                List<AnimMark>? crossed = null;
                while (_next < State.Marks.Count && nt >= State.Marks[_next].NormalizedTime)
                    (crossed ??= new List<AnimMark>()).Add(State.Marks[_next++].Mark);
                if (_next >= State.Marks.Count) Done = true;
                if (crossed != null) return new AnimStep(crossed, false, null);
            }
            else if (_entered)
            {
                return Expire($"{State.Name} left before its marks");
            }
            return now > _deadline ? Expire($"{State.Name} did not reach its marks in time") : AnimStep.None;
        }

        private AnimStep Expire(string reason)
        {
            var rest = new List<AnimMark>();
            while (_next < State.Marks.Count) rest.Add(State.Marks[_next++].Mark);
            Done = true;
            return new AnimStep(rest, true, reason);
        }

        /// <summary>轉換中以下一個 state 為準（新實例在那裡），否則看目前的 state。</summary>
        private float? Progress(AnimSample s)
        {
            if (s.NextHash == State.ShortNameHash) return s.NextNt;
            if (s.CurrentHash == State.ShortNameHash) return s.CurrentNt;
            return null;
        }
    }
}

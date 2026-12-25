using System;

namespace Masterkey.Logic.Framework
{
    /// <summary>
    /// 自動報告 <c>report.json</c> 的寫出時機：握手結果改變時立刻寫；每次有警告或錯誤就更新
    /// （含握手前，例如版本不符時不會握手），距離上次寫出不到 <see cref="Window"/> 的合併到時間到再寫。時鐘由呼叫者提供（秒）。
    /// </summary>
    public sealed class ReportSchedule
    {
        public static readonly TimeSpan Window = TimeSpan.FromSeconds(10);

        private string? _outcome;
        private long _problems;
        private double _lastWrite = double.NegativeInfinity;

        /// <summary>每幀呼叫；回傳 true 時呼叫者寫出報告。</summary>
        /// <param name="now">目前時間（秒）。</param>
        /// <param name="handshakeOutcome">握手結果；null 為尚未完成。</param>
        /// <param name="problems">到目前為止寫出的警告與錯誤行數。</param>
        public bool Due(double now, string? handshakeOutcome, long problems)
        {
            if (handshakeOutcome != null && handshakeOutcome != _outcome)
                return Mark(now, handshakeOutcome, problems);
            if (problems != _problems && now - _lastWrite >= Window.TotalSeconds)
                return Mark(now, _outcome, problems);
            return false;
        }

        private bool Mark(double now, string? outcome, long problems)
        {
            _outcome = outcome;
            _problems = problems;
            _lastWrite = now;
            return true;
        }
    }
}

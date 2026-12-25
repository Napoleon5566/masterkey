using System;
using System.Collections.Generic;
using System.Diagnostics;
using BepInEx.Logging;
using Masterkey.Logic.Framework;

namespace Masterkey.Client.Framework
{
    /// <summary>
    /// 前綴 <c>[Masterkey]</c>；同一錯誤碼 10 秒內只記錄 1 次（RateLimiter）；Debug 只在 Debug.Verbose 時輸出。
    /// 保留最近 200 行給診斷檔（Diagnostics.recentLog）。
    /// </summary>
    public sealed class ClientLog : ILog
    {
        public const int RecentLines = 200;

        private static readonly Stopwatch Clock = Stopwatch.StartNew();

        private readonly ManualLogSource _source;
        private readonly Func<bool> _verbose;
        private readonly RateLimiter _limiter = new RateLimiter(() => Clock.Elapsed.TotalSeconds);
        private readonly Queue<string> _recent = new Queue<string>();
        private readonly object _lock = new object();

        public ClientLog(ManualLogSource source, Func<bool> verbose)
        {
            _source = source;
            _verbose = verbose;
        }

        public void Info(string message) => Write(LogLevel.Info, message);

        /// <summary>
        /// 只在 Debug.Verbose 時寫出。以 Info 等級加上 <c>[debug]</c> 前綴：BepInEx 預設的磁碟 log 不含 Debug 等級
        /// （<c>BepInEx.cfg</c> 的 <c>LogLevels</c>），玩家開 Verbose 就是要在 LogOutput.log 看到這些紀錄。
        /// </summary>
        public void Debug(string message)
        {
            if (_verbose()) Write(LogLevel.Info, "[debug] " + message);
        }

        public void Warn(string code, string message) => Limited(LogLevel.Warning, code, message);

        public void Error(string code, string message) => Limited(LogLevel.Error, code, message);

        /// <summary>到目前為止寫出的警告與錯誤行數（自動報告用來判斷要不要更新）。</summary>
        public long Problems => System.Threading.Interlocked.Read(ref _problems);

        private long _problems;

        public IReadOnlyList<string> Recent()
        {
            lock (_lock) return _recent.ToArray();
        }

        private void Limited(LogLevel level, string code, string message)
        {
            var line = _limiter.Line(code, message);
            if (line == null) return;
            Write(level, line);
            System.Threading.Interlocked.Increment(ref _problems);
        }

        private void Write(LogLevel level, string message)
        {
            var line = "[Masterkey] " + message;
            lock (_lock)
            {
                _recent.Enqueue($"{DateTime.UtcNow:O} {level} {line}");
                while (_recent.Count > RecentLines) _recent.Dequeue();
            }
            _source.Log(level, line);
        }
    }
}

using System;
using System.Collections.Generic;

namespace Masterkey.Logic.Framework
{
    /// <summary>
    /// 同一錯誤碼在 <see cref="Window"/> 內只記錄 1 次，被抑制的次數附在下一次記錄。
    /// 時鐘由呼叫者提供（秒），測試用假時鐘。
    /// </summary>
    public sealed class RateLimiter
    {
        public static readonly TimeSpan Window = TimeSpan.FromSeconds(10);

        private sealed class Entry
        {
            public double LastLogged;
            public int Suppressed;
        }

        private readonly Func<double> _now;
        private readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>();
        private readonly object _lock = new object();

        public RateLimiter(Func<double> nowSeconds)
        {
            _now = nowSeconds;
        }

        /// <summary>要記錄時回傳完整的一行；被抑制時回傳 null。</summary>
        public string? Line(string code, string message)
        {
            var now = _now();
            lock (_lock)
            {
                if (_entries.TryGetValue(code, out var entry) && now - entry.LastLogged < Window.TotalSeconds)
                {
                    entry.Suppressed++;
                    return null;
                }
                var suppressed = entry?.Suppressed ?? 0;
                _entries[code] = new Entry { LastLogged = now };
                return suppressed > 0 ? $"{code} {message} (suppressed {suppressed})" : $"{code} {message}";
            }
        }
    }
}

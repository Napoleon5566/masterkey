using System;
using System.Diagnostics;

namespace Masterkey.Client.Framework
{
    /// <summary>
    /// 效能量測，只在 Debug.Verbose 時作用：
    /// <list type="bullet">
    /// <item>每幀配置：Masterkey 作用中時，本模組每幀的程式（FeedBridge.Tick、HUD）在主執行緒上配置的 managed 記憶體
    /// （<see cref="GC.GetAllocatedBytesForCurrentThread"/>，plugin 跑在 CoreCLR，不在遊戲的 IL2CPP heap）。
    /// 離開下掛模式時寫一行摘要；第一次使用時先配置 4096 bytes 校準，確認量得到。</item>
    /// <item>每次擊發的邏輯耗時：扳機的狀態機處理（FeedBridge.Trigger）加上瞄準修正（FiringShot.Begin），不含原生彈道。</item>
    /// </list>
    /// 上限：沒有事件的幀 64 bytes（存取遊戲物件時 interop 包裝的固定配置）、每發 2 ms（前 2 發的 JIT 暖機不計）。
    /// </summary>
    public static class PerfWatch
    {
        public const double ShotLimitMs = 2.0;
        public const long FrameLimitBytes = 64;

        private static bool _calibrated;
        private static int _frames, _allocFrames;
        private static long _maxAlloc, _totalAlloc;
        private static double _triggerMs;

        public static bool Enabled => Runtime.Current?.Settings.Verbose == true;

        public static long AllocatedNow() => GC.GetAllocatedBytesForCurrentThread();

        /// <summary>一幀中本模組程式的配置量（Masterkey 作用中時才呼叫）。</summary>
        public static void Frame(long allocatedBytes)
        {
            if (!_calibrated) Calibrate();
            _frames++;
            _totalAlloc += allocatedBytes;
            if (allocatedBytes > _maxAlloc) _maxAlloc = allocatedBytes;
            if (allocatedBytes > FrameLimitBytes) _allocFrames++;
        }

        /// <summary>離開下掛模式時寫摘要並歸零。</summary>
        public static void Flush()
        {
            if (_frames == 0) return;
            // 事件幀（擊發、泵動、裝填、Verbose log）可以配置，超過上限的幀數要和該時段的事件數比對。
            var verdict = _allocFrames == 0 ? "OK" : "CHECK";
            Runtime.Current?.Log.Debug($"perf: launcher frames={_frames} allocFrames={_allocFrames} maxAlloc={_maxAlloc}B totalAlloc={_totalAlloc}B (allocFrames = frames over {FrameLimitBytes}B, allowed only on event frames) {verdict}");
            _frames = _allocFrames = 0;
            _maxAlloc = _totalAlloc = 0;
        }

        public static void Trigger(double ms) => _triggerMs = ms;

        /// <summary>擊發時寫一行：扳機處理＋瞄準修正。</summary>
        public static void Shot(double aimMs)
        {
            var total = _triggerMs + aimMs;
            Runtime.Current?.Log.Debug($"perf: shot logic {total:F3} ms (trigger {_triggerMs:F3}, aim {aimMs:F3}; limit {ShotLimitMs} ms) {(total <= ShotLimitMs ? "OK" : "OVER")}");
            _triggerMs = 0;
        }

        public static Stopwatch Start() => Stopwatch.StartNew();

        private static void Calibrate()
        {
            _calibrated = true;
            var before = AllocatedNow();
            var probe = new byte[4096];
            var delta = AllocatedNow() - before;
            Runtime.Current?.Log.Debug($"perf: allocation probe calibration {probe.Length}B -> {delta}B measured");
        }
    }
}

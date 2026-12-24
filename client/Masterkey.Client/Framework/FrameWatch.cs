using Comfort.Common;
using EFT;
using UnityEngine;

namespace Masterkey.Client.Framework
{
    /// <summary>
    /// 只在 Debug.Verbose 時作用：raid 中超過 40 ms 的幀寫一行 log，附上當時是否為 launcher 模式、距離上次切換多久。
    /// 用來以數據判斷「第一次切到 Masterkey 卡頓」是不是本模組造成（trace 的切換時間量不到單一長幀）。
    /// 每場 raid 最多 60 行。
    /// </summary>
    public sealed class FrameWatch
    {
        private const float SlowSeconds = 0.04f;
        private const int MaxLinesPerRaid = 60;

        private readonly ClientLog _log;
        private readonly ClientSettings _settings;
        private GameWorld? _world;
        private int _lines;
        private bool _wasLauncher;
        private float _switchedAt = -1f;
        private int _switches;

        public FrameWatch(ClientLog log, ClientSettings settings)
        {
            _log = log;
            _settings = settings;
        }

        public void Update()
        {
            if (!_settings.Verbose) return;
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            if (!ReferenceEquals(world, _world))
            {
                _world = world;
                _lines = 0;
                _switches = 0;
                _switchedAt = -1f;
                _wasLauncher = false;
            }
            if (world == null) return;
            var launcher = world.MainPlayer?.HandsController is Player.FirearmController fc && fc.IsInLauncherMode();
            if (launcher != _wasLauncher)
            {
                _wasLauncher = launcher;
                _switchedAt = Time.unscaledTime;
                _switches++;
            }
            var dt = Time.unscaledDeltaTime;
            if (dt < SlowSeconds || _lines >= MaxLinesPerRaid) return;
            _lines++;
            var since = _switchedAt < 0 ? "never" : $"{Time.unscaledTime - _switchedAt:F2}s after switch #{_switches}";
            _log.Debug($"slow frame {dt * 1000f:F0} ms; launcher mode={launcher}; {since}");
        }
    }
}

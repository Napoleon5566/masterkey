using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using Masterkey.Client.Feed;
using Masterkey.Client.Framework;
using Masterkey.Client.Hud;
using Masterkey.Client.Patches.Feed;
using Masterkey.Logic.Framework;

namespace Masterkey.Client
{
    /// <summary>
    /// client plugin 的進入點。GUID 與 server 模組相同，也是 Harmony 的 patch owner，設定檔為 <c>com.napoleon5566.masterkey.cfg</c>。
    /// 先載入 SPT core，版本守門才讀得到它的版本。
    /// </summary>
    [BepInPlugin(Guid, "Masterkey", Version)]
    [BepInDependency("com.SPT.core")]
    public class MasterkeyPlugin : BaseUnityPlugin
    {
        public const string Guid = "com.napoleon5566.masterkey"; // = server Metadata.Guid（package_release.py 檢查）

        /// <summary>主版本號必須與 server 模組相同。</summary>
        public const string Version = "1.1.1"; // = Directory.Build.props MasterkeyVersion（package_release.py 檢查）

        private ClientLog? _log;
        private Notify? _notify;
        private ClientSettings? _settings;
        private Diagnostics? _diagnostics;
        private FeedBridge? _feed;
        private HudPresenter? _hud;
        private bool _warmedUp;
        private FrameWatch? _frames;
        private IReadOnlyList<string> _incompatible = Array.Empty<string>();

        private void Awake()
        {
            var settings = new ClientSettings(Config);
            _settings = settings;
            var log = new ClientLog(Logger, () => settings.Verbose);
            _log = log;
            try
            {
                var notify = new Notify(log);
                _notify = notify;
                var groups = new GroupStateMachine();
                var registry = new PatchRegistry(Guid, settings, log);
                registry.Register(Anchors.Core());
                registry.Register(Anchors.Feed());
                registry.Register(Anchors.Hud());
                registry.Register(Anchors.Firing());
                var startup = new StartupSequence(groups, new VersionGate(settings, log), registry, registry, new Handshake(log), notify, log);
                var runtime = new Runtime(groups, startup, log, notify, settings, registry);
                Runtime.Current = runtime;
                Guard.Init(groups, log, notify, settings);
                // Feed 群組的 patch 把輸入轉給它。
                _feed = new FeedBridge(runtime);
                FeedInput.Current = _feed;
                _hud = new HudPresenter(runtime, _feed);
                _frames = new FrameWatch(log, settings);
                // BepInEx/plugins/Masterkey/diag/
                _diagnostics = new Diagnostics(runtime, Path.Combine(Path.GetDirectoryName(Info.Location) ?? BepInEx.Paths.PluginPath, "diag"), () => _incompatible, () => _feed?.State);
                settings.WriteDiagnosticsNow.SettingChanged += (_, _) => Button(settings.WriteDiagnosticsNow, () => _diagnostics.Write());
                settings.RetryHandshake.SettingChanged += (_, _) => Button(settings.RetryHandshake, () =>
                {
                    if (!startup.RetryHandshake()) log.Info("handshake retry ignored: only allowed after the handshake failed");
                });

                // 版本守門是 Run 的第一步，早於任何解析、patch 與握手。
                startup.Run();
                if (startup.Gate?.Kind != GateKind.Ok)
                    log.Info($"patched methods = {registry.PatchedMethodCount()}"); // 版本不符時應為 0
            }
            catch (Exception e)
            {
                // 任何例外都不能讓遊戲崩潰（G4）。
                log.Error("MK-C020", "startup failed: " + e);
            }
        }

        private void Start()
        {
            // Start 時所有 plugin 都已載入。
            if (_settings != null && _log != null && _notify != null) _incompatible = CompatCheck.Run(_settings, _log, _notify);
        }

        private void Update()
        {
            MainThread.Drain(e => _log?.Error("MK-C020", "main thread task failed: " + e));
            _notify?.Tick();
            var perf = PerfWatch.Enabled;
            var heap = perf ? PerfWatch.HeapNow() : 0;
            _feed?.Tick();
            if (!_warmedUp && _log != null && Runtime.Current?.Startup.HandshakeOutcome == "ready")
            {
                _warmedUp = true;
                FeedWarmup.Run(_log); // 主選單時預先編譯，避免進 raid 第一次切換卡頓
            }
            _hud?.Update();
            if (perf) MeasureFrame(PerfWatch.HeapNow() - heap);
            try
            {
                _frames?.Update();
            }
            catch (Exception e)
            {
                _log?.Error("MK-C020", "frame watch failed: " + e.Message);
                _frames = null;
            }
            try
            {
                if (_settings != null && _settings.DiagnosticsHotkey.IsDown()) _diagnostics?.Write();
            }
            catch (Exception e)
            {
                _log?.Error("MK-C020", "diagnostics hotkey failed: " + e);
            }
        }

        private bool _perfActive;

        /// <summary>Masterkey 作用中的幀才計入；離開時寫摘要。</summary>
        private void MeasureFrame(long allocated)
        {
            try
            {
                var world = Comfort.Common.Singleton<EFT.GameWorld>.Instantiated ? Comfort.Common.Singleton<EFT.GameWorld>.Instance : null;
                var config = Runtime.Current?.Config;
                var active = world?.MainPlayer?.HandsController is EFT.Player.FirearmController fc && fc.IsInLauncherMode()
                             && config != null && fc.UnderbarrelWeapon?.TemplateId.ToString() == config.MasterkeyId;
                if (active) PerfWatch.Frame(allocated);
                else if (_perfActive) PerfWatch.Flush();
                _perfActive = active;
            }
            catch (Exception e)
            {
                _log?.Error("MK-C020", "perf watch failed: " + e.Message);
            }
        }

        private void OnGUI()
        {
            try
            {
                _hud?.OnGUI();
            }
            catch (Exception e)
            {
                _log?.Error("MK-C020", "hud failed: " + e);
                _hud = null; // 不在每一幀重複失敗
            }
        }

        /// <summary>勾選型的按鈕：勾選時執行一次，接著取消勾選。</summary>
        private void Button(BepInEx.Configuration.ConfigEntry<bool> entry, Action action)
        {
            if (!entry.Value) return;
            entry.Value = false;
            try
            {
                action();
            }
            catch (Exception e)
            {
                _log?.Error("MK-C020", entry.Definition.Key + " failed: " + e);
            }
        }
    }
}

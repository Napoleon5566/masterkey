using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime.Injection;
using Masterkey.Client.Feed;
using Masterkey.Client.Framework;
using Masterkey.Client.Hud;
using Masterkey.Client.Patches.Feed;
using Masterkey.Logic.Framework;
using UnityEngine;

namespace Masterkey.Client
{
    /// <summary>
    /// client plugin 的進入點。GUID 與 server 模組相同，也是 Harmony 的 patch owner，設定檔為 <c>com.napoleon5566.masterkey.cfg</c>。
    /// 先載入 SPT core，版本守門才讀得到它的版本。
    /// IL2CPP 的 BepInEx plugin 不是 MonoBehaviour：每幀的工作放在 <see cref="MasterkeyBehaviour"/>，
    /// 在 <see cref="Load"/> 註冊成 IL2CPP 型別後掛到 BepInEx 的常駐物件上。
    /// </summary>
    [BepInPlugin(Guid, "Masterkey", Version)]
    [BepInDependency(SptCoreGuid)]
    public class MasterkeyPlugin : BasePlugin
    {
        public const string Guid = "com.napoleon5566.masterkey"; // = server Metadata.Guid（package_release.py 檢查）
        public const string SptCoreGuid = "com.sptushonka.core";

        /// <summary>主版本號必須與 server 模組相同。</summary>
        public const string Version = "2.0.1"; // = Directory.Build.props MasterkeyVersion（package_release.py 檢查）

        public override void Load()
        {
            var settings = new ClientSettings(Config);
            var log = new ClientLog(Log, () => settings.Verbose);
            var host = new PluginHost(settings, log);
            try
            {
                host.Start();
                ClassInjector.RegisterTypeInIl2Cpp<MasterkeyBehaviour>();
                MasterkeyBehaviour.Host = host;
                AddComponent<MasterkeyBehaviour>();
            }
            catch (Exception e)
            {
                // 任何例外都不能讓遊戲崩潰（G4）。
                log.Error("MK-C020", "startup failed: " + e);
            }
        }
    }

    /// <summary>把 Unity 的 Start、Update、OnGUI 轉給 <see cref="PluginHost"/>。</summary>
    public class MasterkeyBehaviour : MonoBehaviour
    {
        public MasterkeyBehaviour(IntPtr pointer) : base(pointer)
        {
        }

        internal static PluginHost? Host;

        public void Start() => Host?.OnStart();

        public void Update() => Host?.OnUpdate();

        public void OnGUI() => Host?.OnGui();
    }

    /// <summary>plugin 的狀態與每幀工作。</summary>
    public sealed class PluginHost
    {
        private readonly ClientSettings _settings;
        private readonly ClientLog _log;
        private Notify? _notify;
        private Diagnostics? _diagnostics;
        private FeedBridge? _feed;
        private HudPresenter? _hud;
        private bool _warmedUp;
        private FrameWatch? _frames;
        private IReadOnlyList<string> _incompatible = Array.Empty<string>();
        private bool _perfActive;
        private readonly ReportSchedule _report = new ReportSchedule();

        public PluginHost(ClientSettings settings, ClientLog log)
        {
            _settings = settings;
            _log = log;
        }

        public void Start()
        {
            var settings = _settings;
            var log = _log;
            var notify = new Notify(log);
            _notify = notify;
            var groups = new GroupStateMachine();
            var registry = new PatchRegistry(MasterkeyPlugin.Guid, settings, log);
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
            var pluginDir = Path.GetDirectoryName(typeof(MasterkeyPlugin).Assembly.Location);
            _diagnostics = new Diagnostics(runtime, Path.Combine(string.IsNullOrEmpty(pluginDir) ? BepInEx.Paths.PluginPath : pluginDir, "diag"), () => _incompatible, () => _feed?.State);
            // Diagnostics 隱藏時兩個按鈕不接上（快捷鍵在 OnUpdate 檢查）。
            if (settings.DiagnosticsManual)
            {
                settings.WriteDiagnosticsNow.SettingChanged += (_, _) => Button(settings.WriteDiagnosticsNow, () => _diagnostics.Write());
                settings.RetryHandshake.SettingChanged += (_, _) => Button(settings.RetryHandshake, () =>
                {
                    if (!startup.RetryHandshake()) log.Info("handshake retry ignored: only allowed after the handshake failed");
                });
            }

            // 版本守門是 Run 的第一步，早於任何解析、patch 與握手。
            startup.Run();
            if (startup.Gate?.Kind != GateKind.Ok)
                log.Info($"patched methods = {registry.PatchedMethodCount()}"); // 版本不符時應為 0
        }

        public void OnStart()
        {
            // 第一幀之前所有 plugin 都已載入。
            try
            {
                if (_notify != null) _incompatible = CompatCheck.Run(_settings, _log, _notify);
            }
            catch (Exception e)
            {
                _log.Error("MK-C020", "compatibility check failed: " + e);
            }
        }

        public void OnUpdate()
        {
            MainThread.Drain(e => _log.Error("MK-C020", "main thread task failed: " + e));
            try
            {
                _notify?.Tick();
            }
            catch (Exception e)
            {
                _log.Error("MK-C020", "notification tick failed: " + e.Message);
            }
            var perf = PerfWatch.Enabled;
            var allocated = perf ? PerfWatch.AllocatedNow() : 0;
            _feed?.Tick();
            if (!_warmedUp && Runtime.Current?.Startup.HandshakeOutcome == "ready")
            {
                _warmedUp = true;
                FeedWarmup.Run(_log); // 主選單時預先編譯，避免進 raid 第一次切換卡頓
            }
            _hud?.Update();
            if (perf) MeasureFrame(PerfWatch.AllocatedNow() - allocated);
            try
            {
                _frames?.Update();
            }
            catch (Exception e)
            {
                _log.Error("MK-C020", "frame watch failed: " + e.Message);
                _frames = null;
            }
            try
            {
                if (_settings.DiagnosticsManual && _settings.DiagnosticsHotkey.IsDown()) _diagnostics?.Write();
                if (_report.Due(Time.realtimeSinceStartup, Runtime.Current?.Startup.HandshakeOutcome, _log.Problems)) _diagnostics?.WriteReport();
            }
            catch (Exception e)
            {
                _log.Error("MK-C020", "diagnostics failed: " + e);
            }
        }

        /// <summary>Masterkey 作用中的幀才計入；離開時寫摘要。</summary>
        private void MeasureFrame(long allocated)
        {
            try
            {
                var active = GameAccess.ActiveMasterkey(Runtime.Current?.Config) != null;
                if (active) PerfWatch.Frame(allocated);
                else if (_perfActive) PerfWatch.Flush();
                _perfActive = active;
            }
            catch (Exception e)
            {
                _log.Error("MK-C020", "perf watch failed: " + e.Message);
            }
        }

        public void OnGui()
        {
            try
            {
                _hud?.OnGUI();
            }
            catch (Exception e)
            {
                _log.Error("MK-C020", "hud failed: " + e);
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
                _log.Error("MK-C020", entry.Definition.Key + " failed: " + e);
            }
        }
    }
}

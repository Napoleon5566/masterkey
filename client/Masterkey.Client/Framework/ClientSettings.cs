using System.ComponentModel;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP.Configuration;
using Masterkey.Logic.Feed;
using Masterkey.Logic.Firing;
using UnityEngine;

namespace Masterkey.Client.Framework
{
    public enum HudAnchor { BottomRight, BottomLeft, TopRight }

    /// <summary>
    /// ClientConfig（BepInEx ConfigFile <c>com.napoleon5566.masterkey.cfg</c>）。client 只放顯示與除錯設定，
    /// 遊戲數值一律來自 server。Debug.* 只在 Debug.Verbose = true 時生效，避免玩家誤用。
    /// Debug、Compat、Diagnostics 三組是開發與支援用，是否顯示在 ConfigurationManager（F12）由 cfg 檔的
    /// [Visibility] 決定（預設都隱藏，重開遊戲生效）；Diagnostics 隱藏時快捷鍵與兩個按鈕也停用。
    /// </summary>
    public sealed class ClientSettings
    {
        private readonly ConfigEntry<AimMode> _aimMode;
        private readonly ConfigEntry<HudStyle> _hudStyle;
        private readonly ConfigEntry<bool> _hudEnabled;
        private readonly ConfigEntry<HudAnchor> _hudAnchor;
        private readonly ConfigEntry<float> _hudScale;
        private readonly ConfigEntry<KeyboardShortcut> _diagnosticsHotkey;
        private readonly ConfigEntry<bool> _verbose;
        private readonly ConfigEntry<int> _forceClientBuild;
        private readonly ConfigEntry<string> _simulateMissingTarget;
        private readonly ConfigEntry<string> _throwInGroup;
        private readonly ConfigEntry<string> _warnGuids;
        private readonly ConfigEntry<string> _warnDlls;

        /// <summary>ConfigurationManager 的按鈕：勾選後立即執行並自動取消勾選。</summary>
        public ConfigEntry<bool> WriteDiagnosticsNow { get; }

        public ConfigEntry<bool> RetryHandshake { get; }

        /// <summary>Diagnostics 的快捷鍵與按鈕是否可用（啟動時決定）。自動報告不受影響。</summary>
        public bool DiagnosticsManual { get; }

        public ClientSettings(ConfigFile config)
        {
            // 三個隱藏開關放在同一段，本身永遠不顯示在 F12。
            var hideDebug = config.Bind("Visibility", "HideDebug", true, Hidden("Hide the Debug settings in the settings window. Restart the game to apply.")).Value;
            var hideCompat = config.Bind("Visibility", "HideCompat", true, Hidden("Hide the Compat settings in the settings window. Restart the game to apply.")).Value;
            var hideDiagnostics = config.Bind("Visibility", "HideDiagnostics", true,
                Hidden("Hide the Diagnostics settings in the settings window and turn off its hotkey and buttons. The automatic report is always written. Restart the game to apply.")).Value;
            DiagnosticsManual = !hideDiagnostics;
            ConfigDescription Debug(string text) => hideDebug ? Hidden(text) : new ConfigDescription(text);
            ConfigDescription Compat(string text) => hideCompat ? Hidden(text) : new ConfigDescription(text);
            ConfigDescription Diag(string text) => hideDiagnostics ? Hidden(text) : new ConfigDescription(text);

            // F12 可選瞄準方式與剩餘子彈的顯示方式；預設 M203 瞄準、Native 顯示、HUD 關閉。
            _aimMode = config.Bind("Aim", "Mode", AimMode.M203,
                "M203: aim like the stock M203 (own sight point). MainSight: aim through the rifle's current sight. Applies the next time you switch to the Masterkey.");
            _hudStyle = config.Bind("Hud", "Style", HudStyle.Native,
                "Masterkey: always-on counter and exact numbers on ammo check. Native: no counter; ammo check shows the game's estimate like the 870.");
            _hudEnabled = config.Bind("Hud", "Enabled", false, "Show the Masterkey HUD when Style is Masterkey.");
            _hudAnchor = config.Bind("Hud", "Anchor", HudAnchor.BottomRight, "Screen corner of the HUD.");
            _hudScale = config.Bind("Hud", "Scale", 1.0f, new ConfigDescription("HUD scale.", new AcceptableValueRange<float>(0.5f, 2.0f)));
            _diagnosticsHotkey = config.Bind("Diagnostics", "Hotkey", new KeyboardShortcut(KeyCode.F9, KeyCode.LeftControl, KeyCode.LeftShift),
                Diag("Write a diagnostics file."));
            _verbose = config.Bind("Debug", "Verbose", false, Debug("Debug logging; also enables the other Debug settings."));
            _forceClientBuild = config.Bind("Debug", "ForceClientBuild", 0, Debug("Test only: pretend to be this client build (0 = off)."));
            _simulateMissingTarget = config.Bind("Debug", "SimulateMissingTarget", "", Debug("Test only: <Group>:<Name> of a patch target to treat as missing."));
            _throwInGroup = config.Bind("Debug", "ThrowInGroup", "", Debug("Test only: throw once in the next call of this group."));
            _warnGuids = config.Bind("Compat", "WarnGuids", Masterkey.Logic.Framework.CompatLogic.DefaultWarnGuids,
                Compat("Comma-separated plugin GUIDs that get a 'not supported' notice."));
            _warnDlls = config.Bind("Compat", "WarnDlls", Masterkey.Logic.Framework.CompatLogic.DefaultWarnDlls,
                Compat("Comma-separated plugin DLL file names that get the same notice; a GUID or a DLL name match is enough."));
            WriteDiagnosticsNow = config.Bind("Diagnostics", "Write now", false, Diag("Tick to write a diagnostics file now."));
            RetryHandshake = config.Bind("Diagnostics", "Retry handshake", false, Diag("Tick to retry the server handshake after it failed."));
        }

        /// <summary>ConfigurationManager 看到 BrowsableAttribute(false) 就不列出該項；cfg 檔照常寫出與讀取。</summary>
        private static ConfigDescription Hidden(string description) =>
            new ConfigDescription(description, null, new BrowsableAttribute(false));

        public AimMode AimMode => _aimMode.Value;
        public HudStyle HudStyle => _hudStyle.Value;
        public bool HudEnabled => _hudEnabled.Value && _hudStyle.Value == HudStyle.Masterkey;
        public HudAnchor HudAnchor => _hudAnchor.Value;
        public float HudScale => Mathf.Clamp(_hudScale.Value, 0.5f, 2.0f);
        public KeyboardShortcut DiagnosticsHotkey => _diagnosticsHotkey.Value;
        public bool Verbose => _verbose.Value;
        public string WarnGuids => _warnGuids.Value;
        public string WarnDlls => _warnDlls.Value;

        public int ForceClientBuild => Verbose ? _forceClientBuild.Value : 0;
        public string SimulateMissingTarget => Verbose ? _simulateMissingTarget.Value : "";

        public string ThrowInGroup
        {
            get => Verbose ? _throwInGroup.Value : "";
            set => _throwInGroup.Value = value;
        }
    }
}

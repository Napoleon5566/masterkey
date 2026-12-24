using System;
using System.Collections.Generic;

namespace Masterkey.Logic.Framework
{
    public interface IVersionSource
    {
        int? ClientBuild();
        string? SptVersion();
    }

    /// <summary>依 anchors 解析每群的目標，只解析不套用。回傳每群找不到的目標名稱。</summary>
    public interface ITargetLocator
    {
        IDictionary<GroupId, IList<string>> ResolveAll();
    }

    /// <summary>套用一個群組的所有 patch；失敗時拋出例外（Resolved→Missing）。</summary>
    public interface IPatchApplier
    {
        void Apply(GroupId group);
    }

    public interface IHandshake
    {
        /// <summary>非同步握手；回呼必須在主執行緒呼叫。失敗回呼的參數為結果（含錯誤碼、log 原因、通知文字）。</summary>
        void Begin(Action<HandshakeConfig> onReady, Action<HandshakeResult> onFail);
    }

    public interface INotify
    {
        /// <summary>進入主選單後顯示一次。</summary>
        void OnMainMenu(string code, string message);
    }

    public interface ILog
    {
        void Info(string message);
        void Warn(string code, string message);
        void Error(string code, string message);
    }

    /// <summary>
    /// 啟動順序。版本守門是第一步；不通過時不呼叫其他任何介面。
    /// </summary>
    public sealed class StartupSequence
    {
        private readonly IVersionSource _versions;
        private readonly ITargetLocator _locator;
        private readonly IPatchApplier _applier;
        private readonly IHandshake _handshake;
        private readonly INotify _notify;
        private readonly ILog _log;

        public StartupSequence(GroupStateMachine groups, IVersionSource versions, ITargetLocator locator, IPatchApplier applier,
            IHandshake handshake, INotify notify, ILog log)
        {
            Groups = groups;
            _versions = versions;
            _locator = locator;
            _applier = applier;
            _handshake = handshake;
            _notify = notify;
            _log = log;
        }

        public GroupStateMachine Groups { get; }

        public GateResult? Gate { get; private set; }

        /// <summary>讀到的 client build（Diagnostics.clientBuild）。</summary>
        public int? ClientBuild { get; private set; }

        public HandshakeConfig? Config { get; private set; }

        /// <summary>握手結果：null 為尚未完成；"ready" 或錯誤碼。</summary>
        public string? HandshakeOutcome { get; private set; }

        public void Run()
        {
            var build = _versions.ClientBuild();
            ClientBuild = build;
            var gate = VersionGateLogic.Evaluate(build, _versions.SptVersion());
            Gate = gate;
            if (gate.Kind != GateKind.Ok)
            {
                _log.Error(gate.Code!, gate.Message);
                Groups.DisableAll();
                _notify.OnMainMenu(gate.Code!, gate.Message);
                return;
            }
            // 兩行 OK 之後才解析與握手。
            _log.Info($"client build {build} OK");
            _log.Info($"SPT {gate.SptVersion} OK");

            foreach (var pair in _locator.ResolveAll())
            {
                Groups.SetResolved(pair.Key, pair.Value);
                foreach (var target in pair.Value) _log.Warn(GroupStateMachine.OffCode(pair.Key), $"{pair.Key}: target not found: {target}");
            }
            foreach (var g in GroupStateMachine.Order)
                if (Groups[g] == GroupState.Unresolved) Groups.SetResolved(g, Array.Empty<string>());

            _handshake.Begin(OnReady, OnFail);
        }

        /// <summary>
        /// 玩家在 ConfigurationManager 按「Retry handshake」，只允許在握手失敗後執行。
        /// 版本守門不通過時不允許（不握手）。回傳是否重新開始。
        /// </summary>
        public bool RetryHandshake()
        {
            if (Gate?.Kind != GateKind.Ok || HandshakeOutcome == null || HandshakeOutcome == "ready") return false;
            HandshakeOutcome = null;
            _log.Info("handshake retry requested");
            _handshake.Begin(OnReady, OnFail);
            return true;
        }

        private void OnReady(HandshakeConfig config)
        {
            Config = config;
            HandshakeOutcome = "ready";
            Groups.Apply(_applier.Apply);
            foreach (var g in GroupStateMachine.Order)
            {
                var error = Groups.LastError(g);
                if (error != null) _log.Warn(GroupStateMachine.OffCode(g), $"{g}: apply failed: {error}");
            }
            _log.Info($"patch groups: {Groups.Summary()}");
            var code = Groups.NoticeCode();
            if (code == null) return;
            var text = Texts.ForGroupNotice(code);
            if (text != null) _notify.OnMainMenu(code, text);
        }

        private void OnFail(HandshakeResult result)
        {
            HandshakeOutcome = result.Code;
            _log.Error(result.Code!, $"handshake failed: {result.Detail}");
            _notify.OnMainMenu(result.Code!, result.Notice);
        }
    }
}

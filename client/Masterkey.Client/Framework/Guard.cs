using System;
using Masterkey.Logic.Framework;

namespace Masterkey.Client.Framework
{
    /// <summary>
    /// 每個 patch 主體的包裝。群組不是 On 時放行原生行為；主體拋出例外時記錄 MK-C020（含 stack trace）、
    /// 群組改為 Faulted、通知一次，並放行原生行為。
    /// </summary>
    public static class Guard
    {
        private static GroupStateMachine? _groups;
        private static ClientLog? _log;
        private static Notify? _notify;
        private static ClientSettings? _settings;

        public static void Init(GroupStateMachine groups, ClientLog log, Notify notify, ClientSettings settings)
        {
            _groups = groups;
            _log = log;
            _notify = notify;
            _settings = settings;
        }

        /// <summary>prefix 用：回傳 true 表示執行原生方法。</summary>
        public static bool Prefix(GroupId group, Func<bool> body)
        {
            if (_groups == null || !_groups.IsOn(group)) return true;
            try
            {
                ThrowIfRequested(group);
                return body();
            }
            catch (Exception e)
            {
                Fault(group, e);
                return true;
            }
        }

        /// <summary>postfix 用。</summary>
        public static void Postfix(GroupId group, Action body)
        {
            if (_groups == null || !_groups.IsOn(group)) return;
            try
            {
                ThrowIfRequested(group);
                body();
            }
            catch (Exception e)
            {
                Fault(group, e);
            }
        }

        private static void ThrowIfRequested(GroupId group)
        {
            // Debug.ThrowInGroup 只拋一次。
            if (_settings == null || _settings.ThrowInGroup != group.ToString()) return;
            _settings.ThrowInGroup = "";
            throw new InvalidOperationException($"Debug.ThrowInGroup = {group}");
        }

        private static void Fault(GroupId group, Exception e)
        {
            if (_groups == null || !_groups.MarkFaulted(group, e)) return;
            _log?.Error("MK-C020", $"{group} faulted: {e}");
            _notify?.Once("MK-C020", Texts.RuntimeError);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace Masterkey.Logic.Framework
{
    /// <summary>patch 群組。</summary>
    public enum GroupId { Core, Feed, Firing, Animation, Hud }

    /// <summary>群組狀態。</summary>
    public enum GroupState { Unresolved, Disabled, Resolved, Missing, Blocked, On, Faulted }

    /// <summary>
    /// 群組狀態機。只管狀態，不碰 Harmony；
    /// 套用由呼叫者傳入，所以可以在沒有遊戲的環境測試。
    /// </summary>
    public sealed class GroupStateMachine
    {
        /// <summary>套用順序，也是依賴順序：被依賴的群組一定排在前面。</summary>
        public static readonly GroupId[] Order = { GroupId.Core, GroupId.Feed, GroupId.Firing, GroupId.Animation, GroupId.Hud };

        private static readonly Dictionary<GroupId, GroupId?> DependsOn = new Dictionary<GroupId, GroupId?>
        {
            [GroupId.Core] = null,
            [GroupId.Feed] = GroupId.Core,
            [GroupId.Firing] = GroupId.Feed,
            [GroupId.Animation] = GroupId.Feed,
            [GroupId.Hud] = GroupId.Feed,
        };

        private readonly Dictionary<GroupId, GroupState> _states = Order.ToDictionary(g => g, _ => GroupState.Unresolved);
        private readonly Dictionary<GroupId, List<string>> _missing = Order.ToDictionary(g => g, _ => new List<string>());
        private readonly Dictionary<GroupId, Exception?> _errors = Order.ToDictionary(g => g, _ => (Exception?)null);
        private readonly Dictionary<GroupId, DateTime?> _faultedAt = Order.ToDictionary(g => g, _ => (DateTime?)null);
        private readonly object _lock = new object();

        public GroupState this[GroupId group]
        {
            get { lock (_lock) return _states[group]; }
        }

        public IReadOnlyList<string> MissingTargets(GroupId group)
        {
            lock (_lock) return _missing[group].ToArray();
        }

        public Exception? LastError(GroupId group)
        {
            lock (_lock) return _errors[group];
        }

        /// <summary>Diagnostics.groups[].faultedAt（UTC）。</summary>
        public DateTime? FaultedAt(GroupId group)
        {
            lock (_lock) return _faultedAt[group];
        }

        /// <summary>Unresolved→Disabled：版本守門不通過，不經過解析。</summary>
        public void DisableAll()
        {
            lock (_lock)
            {
                foreach (var g in Order)
                    if (_states[g] == GroupState.Unresolved) _states[g] = GroupState.Disabled;
            }
        }

        /// <summary>Unresolved→Resolved 或 Missing：解析結果。</summary>
        public void SetResolved(GroupId group, IEnumerable<string> missingTargets)
        {
            var missing = missingTargets.ToList();
            lock (_lock)
            {
                if (_states[group] != GroupState.Unresolved) return;
                _missing[group].AddRange(missing);
                _states[group] = missing.Count == 0 ? GroupState.Resolved : GroupState.Missing;
            }
        }

        /// <summary>
        /// 依 <see cref="Order"/> 套用 Resolved 的群組。依賴群組不是 On 時為 Blocked；
        /// <paramref name="apply"/> 拋出例外時為 Missing（Resolved→Missing）。
        /// </summary>
        public void Apply(Action<GroupId> apply)
        {
            foreach (var g in Order)
            {
                lock (_lock)
                {
                    if (_states[g] != GroupState.Resolved) continue;
                    var dependency = DependsOn[g];
                    if (dependency.HasValue && _states[dependency.Value] != GroupState.On)
                    {
                        _states[g] = GroupState.Blocked;
                        continue;
                    }
                }
                try
                {
                    apply(g);
                    lock (_lock) _states[g] = GroupState.On;
                }
                catch (Exception e)
                {
                    lock (_lock)
                    {
                        _states[g] = GroupState.Missing;
                        _errors[g] = e;
                    }
                }
            }
        }

        /// <summary>On→Faulted。Faulted 之後不會回到 On。</summary>
        public bool MarkFaulted(GroupId group, Exception error)
        {
            lock (_lock)
            {
                if (_states[group] != GroupState.On) return false;
                _states[group] = GroupState.Faulted;
                _errors[group] = error;
                _faultedAt[group] = DateTime.UtcNow;
                return true;
            }
        }

        public bool IsOn(GroupId group)
        {
            lock (_lock) return _states[group] == GroupState.On;
        }

        /// <summary>群組不是 On 時對應的錯誤碼。</summary>
        public static string OffCode(GroupId group)
        {
            switch (group)
            {
                case GroupId.Core: return "MK-C011";
                case GroupId.Feed:
                case GroupId.Firing: return "MK-C010";
                case GroupId.Animation: return "MK-C012";
                default: return "MK-C013";
            }
        }

        /// <summary>log 格式：<c>Core=On Feed=On Firing=Off(MK-C010) …</c>。</summary>
        public string Summary()
        {
            lock (_lock)
                return string.Join(" ", Order.Select(g => _states[g] == GroupState.On ? $"{g}=On" : $"{g}=Off({OffCode(g)})"));
        }

        /// <summary>
        /// 套用後要通知玩家的錯誤碼，依嚴重程度只取一個：Core 不是 On 為 MK-C011；
        /// Feed 或 Firing 不是 On 為 MK-C010；Animation 不是 On 為 MK-C012。Hud 只記錄（MK-C013），不通知。
        /// 全部停用（版本守門）時回傳 null，由版本守門自己通知。
        /// </summary>
        public string? NoticeCode()
        {
            lock (_lock)
            {
                if (Order.All(g => _states[g] == GroupState.Disabled)) return null;
                if (_states[GroupId.Core] != GroupState.On) return "MK-C011";
                if (_states[GroupId.Feed] != GroupState.On || _states[GroupId.Firing] != GroupState.On) return "MK-C010";
                if (_states[GroupId.Animation] != GroupState.On) return "MK-C012";
                return null;
            }
        }

        /// <summary>切到 Masterkey 前，Feed 與 Firing 都必須是 On。</summary>
        public bool CanUseMasterkey()
        {
            lock (_lock) return _states[GroupId.Feed] == GroupState.On && _states[GroupId.Firing] == GroupState.On;
        }
    }
}

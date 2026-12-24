using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Masterkey.Logic.Framework;

namespace Masterkey.Client.Framework
{
    /// <summary>
    /// 註冊、解析（只解析不套用）、依群組套用。Harmony owner 固定為 plugin GUID。
    /// 一個群組內任一 patch 套用失敗時，先移除該群組已套用的 patch 再拋出，狀態機會把群組標為 Missing。
    /// </summary>
    public sealed class PatchRegistry : ITargetLocator, IPatchApplier
    {
        private readonly Harmony _harmony;
        private readonly ClientSettings _settings;
        private readonly ClientLog _log;
        private readonly List<PatchSpec> _specs = new List<PatchSpec>();
        private readonly Dictionary<PatchSpec, MethodBase> _resolved = new Dictionary<PatchSpec, MethodBase>();

        public PatchRegistry(string owner, ClientSettings settings, ClientLog log)
        {
            _harmony = new Harmony(owner);
            _settings = settings;
            _log = log;
        }

        public string Owner => _harmony.Id;

        public void Register(params PatchSpec[] specs) => _specs.AddRange(specs);

        public IReadOnlyList<PatchSpec> Specs => _specs;

        public IDictionary<GroupId, IList<string>> ResolveAll()
        {
            var missing = GroupStateMachine.Order.ToDictionary(g => g, _ => (IList<string>)new List<string>());
            foreach (var spec in _specs)
            {
                if (AnchorMatcher.IsSimulatedMissing(_settings.SimulateMissingTarget, spec.Group, spec.Name))
                {
                    missing[spec.Group].Add(spec.Name + " (simulated)");
                    continue;
                }
                var (method, reason) = TargetLocator.Locate(spec.Anchor);
                if (method == null)
                {
                    missing[spec.Group].Add($"{spec.Name}: {reason}");
                    continue;
                }
                _resolved[spec] = method;
                _log.Debug($"{spec.Group}:{spec.Name} -> {method.DeclaringType?.FullName}.{method.Name}");
            }
            return missing;
        }

        public void Apply(GroupId group)
        {
            var applied = new List<MethodBase>();
            try
            {
                foreach (var spec in _specs.Where(s => s.Group == group))
                {
                    var target = _resolved[spec];
                    _harmony.Patch(target,
                        prefix: spec.Prefix == null ? null : new HarmonyMethod(spec.Prefix),
                        postfix: spec.Postfix == null ? null : new HarmonyMethod(spec.Postfix));
                    applied.Add(target);
                }
            }
            catch (Exception)
            {
                foreach (var target in applied) _harmony.Unpatch(target, HarmonyPatchType.All, _harmony.Id);
                throw;
            }
        }

        /// <summary>本 plugin owner 的 patch 數。</summary>
        public int PatchedMethodCount() =>
            Harmony.GetAllPatchedMethods().Count(m =>
            {
                var info = Harmony.GetPatchInfo(m);
                return info != null && info.Owners.Contains(_harmony.Id);
            });
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Masterkey.Logic.Framework;

namespace Masterkey.Client.Framework
{
    /// <summary>定位資料（<see cref="AnchorSpec"/>）加上 patch 方法。</summary>
    public sealed class PatchSpec
    {
        public PatchSpec(AnchorSpec anchor, MethodInfo? prefix = null, MethodInfo? postfix = null)
        {
            Anchor = anchor;
            Prefix = prefix;
            Postfix = postfix;
        }

        public AnchorSpec Anchor { get; }
        public MethodInfo? Prefix { get; }
        public MethodInfo? Postfix { get; }

        public GroupId Group => Anchor.Group;
        public string Name => Anchor.Name;
    }

    /// <summary>
    /// 先比型別與簽章，再以 IL 內的呼叫確認；剛好一個候選才算找到，否則 Missing 並列出候選（AnchorMatcher）。
    /// </summary>
    public static class TargetLocator
    {
        public static (MethodBase? method, string reason) Locate(AnchorSpec spec)
        {
            var type = AccessTools.TypeByName(spec.TypeName);
            if (type == null) return (null, "type not found: " + spec.TypeName);
            var signature = type
                .GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(m => m.Name == spec.MethodName && m.GetParameters().Select(p => p.ParameterType.Name).SequenceEqual(spec.ParameterTypes))
                .ToList();
            var candidates = signature.Select(m => new AnchorCandidate(type.FullName + "." + m.Name, spec.ConfirmCall == null || Calls(m, spec.ConfirmCall))).ToList();
            var pick = AnchorMatcher.Pick(candidates, spec.ConfirmCall != null);
            return pick.Found ? (signature[pick.Index], "ok") : ((MethodBase?)null, pick.Reason);
        }

        private static bool Calls(MethodBase method, string call)
        {
            try
            {
                return PatchProcessor.ReadMethodBody(method).Any(op => op.Value is MethodBase called && Describe(called) == call);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary><c>Name</c> 或 <c>Name&lt;Arg1,Arg2&gt;</c>，泛型參數用短名稱。</summary>
        public static string Describe(MethodBase method)
        {
            if (method is MethodInfo info && info.IsGenericMethod)
                return info.Name + "<" + string.Join(",", info.GetGenericArguments().Select(t => t.Name)) + ">";
            return method.Name;
        }
    }
}

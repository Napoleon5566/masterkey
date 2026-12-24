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
    /// 比對型別與簽章；剛好一個候選才算找到，否則 Missing 並列出候選（AnchorMatcher）。
    /// IL2CPP 的 interop 組件只有轉呼叫原生碼的外殼，沒有原始 IL，所以不以 IL 內的呼叫確認；
    /// <see cref="AnchorSpec.ConfirmCall"/> 只作為移植時人工核對的依據。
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
            var candidates = signature.Select(m => new AnchorCandidate(type.FullName + "." + m.Name, true)).ToList();
            var pick = AnchorMatcher.Pick(candidates, false);
            return pick.Found ? (signature[pick.Index], "ok") : ((MethodBase?)null, pick.Reason);
        }
    }
}

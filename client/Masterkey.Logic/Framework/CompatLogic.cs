using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Masterkey.Logic.Framework
{
    /// <summary>已載入的 BepInEx plugin（GUID、名稱、版本、DLL 檔名）。</summary>
    public sealed class LoadedPlugin
    {
        public LoadedPlugin(string guid, string name, string version, string fileName = "")
        {
            Guid = guid;
            Name = name;
            Version = version;
            FileName = fileName;
        }

        public string Guid { get; }
        public string Name { get; }
        public string Version { get; }

        /// <summary>plugin 所在 DLL 的檔名（不含路徑）；取不到時為空字串。</summary>
        public string FileName { get; }
    }

    public sealed class CompatResult
    {
        public CompatResult(IReadOnlyList<(LoadedPlugin Plugin, string Notice, string MatchedBy)> warnings, LoadedPlugin? sain)
        {
            Warnings = warnings;
            Sain = sain;
        }

        /// <summary>
        /// MK-C030：每個不相容 plugin 一則通知。
        /// MatchedBy 為 <c>guid</c>、<c>dll</c> 或 <c>guid+dll</c>，寫進 log，用來發現推錯的 GUID。
        /// </summary>
        public IReadOnlyList<(LoadedPlugin Plugin, string Notice, string MatchedBy)> Warnings { get; }

        /// <summary>SAIN 必須相容，不通知，只記錄版本。</summary>
        public LoadedPlugin? Sain { get; }
    }

    /// <summary>
    /// plugin 的 GUID 或 DLL 檔名任一符合清單就算偵測到（Realism 的 GUID 是推得的，
    /// 推錯時不能靜默失效）。兩份清單都是設定預設值，可擴充（ClientConfig Compat.WarnGuids、Compat.WarnDlls）。
    /// </summary>
    public static class CompatLogic
    {
        // 來源：各模組的 plugin GUID 與 DLL 名稱。
        public const string FikaGuid = "com.fika.core";
        public const string FikaDll = "Fika.Core.dll";
        public const string RealismGuid = "RealismMod";
        public const string RealismDll = "RealismMod.dll";
        public const string SainGuid = "me.sol.sain";

        public static readonly string DefaultWarnGuids = FikaGuid + "," + RealismGuid;
        public static readonly string DefaultWarnDlls = FikaDll + "," + RealismDll;

        private static readonly (string Guid, string Dll, string Name, string Detail)[] Known =
        {
            (FikaGuid, FikaDll, "Fika", "multiplayer sync is not implemented"),
            (RealismGuid, RealismDll, "Realism", "its weapon and ballistics changes are not tested with the Masterkey"),
        };

        public static IReadOnlyList<string> ParseGuids(string? setting) =>
            (setting ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).Where(s => s.Length > 0).Distinct().ToList();

        public static CompatResult Detect(IEnumerable<LoadedPlugin> loaded, string? warnGuids, string? warnDlls = null)
        {
            var plugins = loaded.ToList();
            var guids = new HashSet<string>(ParseGuids(warnGuids), StringComparer.Ordinal);
            // Windows 檔名不分大小寫
            var dlls = new HashSet<string>(ParseGuids(warnDlls), StringComparer.OrdinalIgnoreCase);
            var warnings = new List<(LoadedPlugin, string, string)>();
            foreach (var p in plugins.OrderBy(p => p.Guid, StringComparer.Ordinal))
            {
                var byGuid = guids.Contains(p.Guid);
                var byDll = FileOf(p).Length > 0 && dlls.Contains(FileOf(p));
                if (!byGuid && !byDll) continue;
                warnings.Add((p, Notice(p), byGuid && byDll ? "guid+dll" : byGuid ? "guid" : "dll"));
            }
            return new CompatResult(warnings, plugins.FirstOrDefault(p => p.Guid == SainGuid));
        }

        private static string FileOf(LoadedPlugin p) => string.IsNullOrEmpty(p.FileName) ? "" : Path.GetFileName(p.FileName);

        private static string Notice(LoadedPlugin plugin)
        {
            foreach (var k in Known)
            {
                if (plugin.Guid == k.Guid || string.Equals(FileOf(plugin), k.Dll, StringComparison.OrdinalIgnoreCase))
                    return Texts.Incompatible(k.Name, k.Detail);
            }
            return Texts.Incompatible(plugin.Name, "it is not tested with the Masterkey");
        }
    }
}

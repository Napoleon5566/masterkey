using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx.Unity.IL2CPP;
using Masterkey.Logic.Framework;

namespace Masterkey.Client.Framework
{
    /// <summary>
    /// 以 plugin GUID 或 DLL 檔名偵測不相容模組（Fika、Realism），各通知一次 MK-C030；功能不因此停用。
    /// SAIN 必須相容，只記錄版本。在 Start 執行：這時所有 plugin 都已載入。
    /// </summary>
    public static class CompatCheck
    {
        public static IReadOnlyList<string> Run(ClientSettings settings, ClientLog log, Notify notify)
        {
            List<LoadedPlugin> loaded;
            try
            {
                loaded = IL2CPPChainloader.Instance.Plugins.Values
                    .Where(i => i?.Metadata != null)
                    .Select(i => new LoadedPlugin(i.Metadata.GUID, i.Metadata.Name, i.Metadata.Version?.ToString() ?? "",
                        string.IsNullOrEmpty(i.Location) ? "" : Path.GetFileName(i.Location)))
                    .ToList();
            }
            catch (Exception e)
            {
                log.Warn("MK-C030", "cannot list plugins: " + e.Message);
                return Array.Empty<string>();
            }
            var result = CompatLogic.Detect(loaded, settings.WarnGuids, settings.WarnDlls);
            foreach (var (plugin, notice, matchedBy) in result.Warnings)
            {
                // matchedBy = dll 代表 GUID 清單沒對上，該更新預設 GUID
                log.Warn("MK-C030", $"{plugin.Guid} {plugin.Version} ({plugin.FileName}, matched by {matchedBy}): {notice}");
                notify.OnMainMenu("MK-C030/" + plugin.Guid, notice);
            }
            if (result.Sain != null) log.Info($"SAIN {result.Sain.Version} detected (supported)");
            return result.Warnings.Select(w => w.Plugin.Guid).ToList();
        }
    }
}

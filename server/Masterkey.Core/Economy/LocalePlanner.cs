using Masterkey.Core.Config;

namespace Masterkey.Core.Economy;

/// <summary>逐語系產生文案；`ch` 用繁中，其他用英文。</summary>
public static class LocalePlanner
{
    public const string ZhLang = "ch";

    public static (Dictionary<string, Dictionary<string, string>> Entries, List<Warning> Warnings) Build(IReadOnlyList<string> langs, ServerConfig cfg)
    {
        var result = new Dictionary<string, Dictionary<string, string>>();
        foreach (var lang in langs)
        {
            var zh = lang == ZhLang;
            var text = zh ? LocaleTexts.ZhHant : LocaleTexts.En;
            var o = cfg.LocaleOverrides.GetValueOrDefault(lang);
            var entries = new Dictionary<string, string>
            {
                [$"{ModIds.Masterkey} Name"] = o?.Name ?? text.Name,
                [$"{ModIds.Masterkey} ShortName"] = o?.ShortName ?? text.ShortName,
                [$"{ModIds.Masterkey} Description"] = o?.Description ?? text.Description,
            };
            // 彈倉格的列名。原生只有 PATRON_IN_WEAPON 這個 key。
            var labels = zh ? LocaleTexts.TubeSlotLabelsZhHant : LocaleTexts.TubeSlotLabelsEn;
            for (var i = 0; i < ModIds.TubeSlots.Count; i++) entries[ModIds.TubeSlots[i].ToUpperInvariant()] = labels[i];
            result[lang] = entries;
        }
        var warnings = cfg.LocaleOverrides.Keys.Where(k => !langs.Contains(k))
            .Select(k => new Warning("MK-S010", Severity.Warn, $"config.locale.overrides.{k} invalid (\"{k}\"): language not in the database; using default ignored"))
            .ToList();
        return (result, warnings);
    }
}

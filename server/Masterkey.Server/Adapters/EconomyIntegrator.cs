using Masterkey.Core;
using Masterkey.Core.Bots;
using Masterkey.Core.Config;
using Masterkey.Core.Economy;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using BotModelType = Masterkey.Core.Bots.BotType;

namespace Masterkey.Server.Adapters;

/// <summary>本地化、商人、bot 排除。各子項各自 try/catch。</summary>
[Injectable(InjectionType.Singleton)]
public class EconomyIntegrator(
    ISptLogger<EconomyIntegrator> logger,
    TemplateTable templates,
    TradersTable traders,
    LocaleTable locales,
    BotTable bots,
    BotConfig botConfig,
    PmcConfig pmcConfig)
{
    private const string LauncherSlot = "mod_launcher";

    /// <summary>手冊分類與價格；要在建立物品之前算好（手冊項目由 CustomItemService 一起加入）。</summary>
    public (string Category, double Price) PlanHandbook(ServerConfig cfg)
    {
        var m203 = templates.Handbook.Items.FirstOrDefault(h => h.Id == new MongoId(ResearchIds.M203));
        var (category, warning) = HandbookPlanner.Category(m203?.ParentId.ToString());
        if (warning is not null) Log(warning);
        double? Rate(string tpl) => templates.Handbook.Items.FirstOrDefault(h => h.Id == new MongoId(tpl))?.Price;
        return (category, HandbookPlanner.PriceRoubles(cfg.Trader.Price, cfg.Trader.Currency, Rate));
    }

    public string ApplyLocales(ServerConfig cfg)
    {
        try
        {
            var (entries, warnings) = LocalePlanner.Build(locales.Languages.Keys.ToList(), cfg);
            warnings.ForEach(Log);
            var count = 0;
            foreach (var (lang, texts) in entries)
            {
                if (!locales.Global.TryGetValue(lang, out var table))
                {
                    logger.Warning($"MK-S024 locale {lang} not found; skipped");
                    continue;
                }
                table.AddTransformer(data =>
                {
                    foreach (var (key, value) in texts) data![key] = value;
                    return data;
                });
                count++;
            }
            return count.ToString();
        }
        catch (Exception e)
        {
            logger.Error($"[Masterkey] locale failed: {e.Message}");
            return "failed";
        }
    }

    public string ApplyTrader(ServerConfig cfg)
    {
        var t = cfg.Trader;
        if (!t.Enabled || cfg.UninstallEnabled) return "skipped";
        try
        {
            var trader = traders.GetTrader(new MongoId(t.TraderId));
            if (trader is null)
            {
                logger.Error($"MK-S021 trader not found {t.TraderId}; trader listing skipped");
                return "skipped";
            }
            var currency = new MongoId(HandbookPlanner.CurrencyTemplate(t.Currency));
            if (!templates.Items.ContainsKey(currency))
            {
                logger.Error($"MK-S022 currency item not found for {t.Currency}; trader listing skipped");
                return "skipped";
            }
            var root = new MongoId(ModIds.MasterkeyAssortRoot);
            var unlimited = t.StockPerRestock == -1;
            trader.Assort.Items.Add(new Item
            {
                Id = root,
                Template = new MongoId(ModIds.Masterkey),
                ParentId = "hideout",
                SlotId = "hideout",
                Upd = new Upd { UnlimitedCount = unlimited, StackObjectsCount = unlimited ? 999999 : t.StockPerRestock },
            });
            trader.Assort.BarterScheme[root] = [[new BarterScheme { Count = t.Price, Template = currency }]];
            trader.Assort.LoyalLevelItems[root] = t.LoyaltyLevel;
            return "ok";
        }
        catch (Exception e)
        {
            logger.Error($"[Masterkey] trader listing failed: {e.Message}");
            return "failed";
        }
    }

    /// <summary>加入每個角色的裝備黑名單。</summary>
    public void BlacklistForBots()
    {
        try
        {
            var id = new MongoId(ModIds.Masterkey);
            foreach (var filters in botConfig.Equipment.Values.OfType<EquipmentFilters>())
            {
                filters.Blacklist ??= [];
                if (filters.Blacklist.Count == 0) filters.Blacklist.Add(new EquipmentFilterDetails { LevelRange = new MinMax<int>(1, 100), Equipment = [] });
                foreach (var entry in filters.Blacklist)
                {
                    entry.Equipment ??= [];
                    if (!entry.Equipment.TryGetValue(LauncherSlot, out var set)) entry.Equipment[LauncherSlot] = set = [];
                    set.Add(id);
                }
            }
        }
        catch (Exception e)
        {
            logger.Error($"[Masterkey] bot blacklist failed: {e.Message}");
        }
    }

    /// <summary>晚於其他模組：掃描 bot 配件池，被加入就移除。</summary>
    public int CleanBotPools()
    {
        var removed = 0;
        try
        {
            var models = bots.Types
                .Where(t => t.Value?.BotInventory?.Mods is not null)
                .Select(t => new BotModelType(t.Key, t.Value!.BotInventory.Mods.ToDictionary(
                    m => m.Key.ToString(),
                    m => (IReadOnlyDictionary<string, IReadOnlySet<string>>)m.Value.ToDictionary(
                        s => s.Key,
                        s => (IReadOnlySet<string>)s.Value.Select(x => x.ToString()).ToHashSet()))))
                .ToList();
            var id = new MongoId(ModIds.Masterkey);
            foreach (var r in BotPoolPlanner.Build(models, ModIds.Masterkey))
            {
                bots.Types[r.BotType]!.BotInventory.Mods[new MongoId(r.ParentId)][r.Slot].Remove(id);
                logger.Warning(r.Log);
                removed++;
            }

            var lootPools = bots.Types
                .Where(t => t.Value?.BotInventory?.Items is not null)
                .Select(t => new BotLootPools(t.Key, LootPools(t.Value!.BotInventory.Items)
                    .ToDictionary(p => p.Key, p => (IReadOnlySet<string>)p.Value.Keys.Select(x => x.ToString()).ToHashSet())))
                .ToList();
            foreach (var r in BotPoolPlanner.BuildLoot(lootPools, ModIds.Masterkey))
            {
                LootPools(bots.Types[r.BotType]!.BotInventory.Items)[r.Slot].Remove(id);
                logger.Warning(r.Log);
                removed++;
            }

            // PMC 的背包、胸掛、口袋池由白名單動態產生（第一次生成 bot 時才建立），所以這裡加黑名單就來得及。
            pmcConfig.GlobalLootBlacklist = AddLootBlacklist(pmcConfig.GlobalLootBlacklist, id);
        }
        catch (Exception e)
        {
            logger.Error($"[Masterkey] bot pool scan failed: {e.Message}");
        }
        return removed;
    }

    public static List<MongoId> AddLootBlacklist(List<MongoId>? blacklist, MongoId id)
    {
        blacklist ??= [];
        if (!blacklist.Contains(id)) blacklist.Add(id);
        return blacklist;
    }

    private static Dictionary<string, Dictionary<MongoId, double>> LootPools(ItemPools items)
    {
        var pools = new Dictionary<string, Dictionary<MongoId, double>>();
        void Add(string name, Dictionary<MongoId, double>? pool) { if (pool is not null) pools[name] = pool; }
        Add("Backpack", items.Backpack);
        Add("Pockets", items.Pockets);
        Add("SecuredContainer", items.SecuredContainer);
        Add("SpecialLoot", items.SpecialLoot);
        Add("TacticalVest", items.TacticalVest);
        return pools;
    }

    private void Log(Warning w)
    {
        if (w.Severity == Severity.Error) logger.Error(w.ToString());
        else logger.Warning(w.ToString());
    }
}

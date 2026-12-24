namespace Masterkey.Core.Bots;

public sealed record PoolRemoval(string BotType, string ParentId, string Slot)
{
    public string Log => $"MK-S020 removed Masterkey from bot pool {BotType}/{ParentId}/{Slot}";
}

public sealed record BotType(string Name, IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlySet<string>>> ModPools);

public sealed record BotLootPools(string Name, IReadOnlyDictionary<string, IReadOnlySet<string>> Pools);

/// <summary>找出含指定物品的 bot 配件池與戰利品池。</summary>
public static class BotPoolPlanner
{
    public const string LootParent = "loot";

    public static List<PoolRemoval> Build(IEnumerable<BotType> bots, string itemId) =>
        (from bot in bots
         from parent in bot.ModPools
         from slot in parent.Value
         where slot.Value.Contains(itemId)
         select new PoolRemoval(bot.Name, parent.Key, slot.Key)).ToList();

    /// <summary>戰利品池（背包、胸掛、口袋等）沒有父物品，log 的 parentId 固定寫 <see cref="LootParent"/>。</summary>
    public static List<PoolRemoval> BuildLoot(IEnumerable<BotLootPools> bots, string itemId) =>
        (from bot in bots
         from pool in bot.Pools
         where pool.Value.Contains(itemId)
         select new PoolRemoval(bot.Name, LootParent, pool.Key)).ToList();
}

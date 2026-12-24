using Masterkey.Core.Config;
using Masterkey.Core.Model;

namespace Masterkey.Core.Injection;

/// <summary>注入階段 2：比對現有資料庫，只產生既有物品的新增，不新增任何物品 ID。</summary>
public sealed record RefreshPlan(IReadOnlyList<FilterAdd> AmmoAdds, IReadOnlyList<FilterAdd> MountAdds, IReadOnlyList<ConflictAdd> ConflictAdds)
{
    public IEnumerable<FilterAdd> FilterAdds => AmmoAdds.Concat(MountAdds);

    public int NewAmmoCount => AmmoAdds.Select(a => a.ItemId).Distinct().Count();

    public string Summary => $"late refresh: +{NewAmmoCount} ammo, +{MountAdds.Count} container";
}

public static class RefreshPlanner
{
    public static RefreshPlan Build(ItemModel db, ServerConfig cfg)
    {
        var blacklist = cfg.AmmoBlacklist.ToHashSet();
        var ammo = db.Ammo12g().Select(i => i.Id).Where(i => !blacklist.Contains(i)).OrderBy(i => i, StringComparer.Ordinal).ToList();
        var ownContainers = new[] { ModIds.Masterkey, ModIds.MasterkeyGhost }
            .SelectMany(id => db.Find(id)?.Containers ?? [])
            .Where(c => c.Kind is ContainerKind.Chambers);
        var ammoAdds = (from c in ownContainers
                        from a in ammo
                        where !c.Filter.Contains(a)
                        select new FilterAdd(c.ParentId, c.Kind, c.Name, a)).ToList();
        var mounts = InjectionPlanner.Mounts(db, cfg, null, fromCurrentDb: true).ToList();
        var conflicts = InjectionPlanner.ConflictAdds(db, cfg.SlotWhitelist.Count > 0).ToList();
        return new RefreshPlan(ammoAdds, mounts, conflicts);
    }
}

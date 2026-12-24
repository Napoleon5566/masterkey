using Masterkey.Core.Config;
using Masterkey.Core.Model;

namespace Masterkey.Core.Injection;

/// <summary>純函式，輸入相同時計畫相同（清單皆已排序）。</summary>
public static class InjectionPlanner
{
    public static PlanResult Build(ItemModel db, ServerConfig cfg, BundleManifest? manifest)
    {
        var m203 = db.Find(ResearchIds.M203);
        if (m203 is null) return PlanResult.Fail("MK-S001", "M203 template not found; Masterkey disabled");
        foreach (var id in ModIds.All)
        {
            if (db.Contains(id) && !IsOwn(db, id, m203)) return PlanResult.Fail("MK-S003", $"id collision {id}; Masterkey disabled");
        }
        var blacklist = cfg.AmmoBlacklist.ToHashSet();
        var ammo = db.Ammo12g().Select(i => i.Id).Where(i => !blacklist.Contains(i)).ToHashSet();
        if (ammo.Count == 0) return PlanResult.Fail("MK-S002", "no Caliber12g ammo found; Masterkey disabled");
        if (manifest is null) return PlanResult.Fail("MK-S004", "bundle manifest missing or invalid at bundles/bundle-manifest.json; Masterkey disabled");
        var r870 = db.Find(ResearchIds.R870Receiver);
        if (r870 is null) return PlanResult.Fail("MK-S001", "870 template not found; Masterkey disabled");

        var warnings = new List<Warning>();
        foreach (var id in cfg.AmmoBlacklist.Where(i => !db.Contains(i))) warnings.Add(new("MK-S011", Severity.Warn, $"ammoBlacklist id not found: {id}"));
        foreach (var id in cfg.SlotBlacklist.Where(i => !db.Contains(i))) warnings.Add(new("MK-S011", Severity.Warn, $"slotBlacklist id not found: {id}"));

        var filterAdds = Mounts(db, cfg, warnings, fromCurrentDb: false).ToList();
        var expanded = cfg.SlotWhitelist.Count > 0;
        var conflicts = new HashSet<string>(m203.Conflicts);
        if (expanded) conflicts.UnionWith(OneLauncherConflicts(db));
        var conflictAdds = ConflictAdds(db, expanded).ToList();

        var exists = db.Contains(ModIds.Masterkey);
        var dispersion = TemplateFactory.ShotgunDispersion(db.Find(ResearchIds.R870StockBarrel), r870, cfg.Stats);
        var drafts = exists ? null : TemplateFactory.Create(r870, dispersion, cfg.Stats, ammo, conflicts, manifest.PrefabPath);
        return PlanResult.Ok(new InjectionPlan(drafts, filterAdds, conflictAdds, warnings, ammo.Count, filterAdds.Count, conflictAdds.Count, dispersion));
    }

    private static bool IsOwn(ItemModel db, string id, ItemRecord m203) => id switch
    {
        ModIds.Masterkey => db.IsOwnedByMasterkey(id, m203.Parent),
        _ => db.Find(id)!.Name == ModIds.GhostName,
    };

    /// <summary>含 M203 的容器，扣掉 blacklist，加上 whitelist，略過已含 Masterkey 的。</summary>
    internal static IEnumerable<FilterAdd> Mounts(ItemModel db, ServerConfig cfg, List<Warning>? warnings, bool fromCurrentDb)
    {
        var blacklist = cfg.SlotBlacklist.ToHashSet();
        var targets = db.ContainersAccepting(ResearchIds.M203).Where(c => !blacklist.Contains(c.ParentId)).ToList();
        foreach (var slot in cfg.SlotWhitelist)
        {
            var c = db.ResolveSlot(slot.ParentId, slot.SlotName);
            if (c is not null) targets.Add(c);
            else if (!fromCurrentDb) warnings?.Add(new("MK-S011", Severity.Warn, $"slotWhitelist id not found: {slot.ParentId}/{slot.SlotName}"));
        }
        return targets
            .Where(c => !c.Filter.Contains(ModIds.Masterkey))
            .Select(c => new FilterAdd(c.ParentId, c.Kind, c.Name, ModIds.Masterkey))
            .Distinct()
            .OrderBy(f => f.ParentId, StringComparer.Ordinal).ThenBy(f => f.Kind).ThenBy(f => f.ContainerName, StringComparer.Ordinal);
    }

    /// <summary>M203、所有 Launcher 類物品、Masterkey 自己。</summary>
    private static IEnumerable<string> OneLauncherConflicts(ItemModel db) =>
        db.Items.Where(i => i.Parent == ResearchIds.LauncherParent).Select(i => i.Id)
            .Append(ResearchIds.M203).Append(ModIds.Masterkey);

    /// <summary>把 M203 列為衝突的物品也列 Masterkey；擴充掛載時所有 Launcher 類物品也要列（雙向）。</summary>
    internal static IEnumerable<ConflictAdd> ConflictAdds(ItemModel db, bool expanded)
    {
        var ids = db.Items.Where(i => i.Conflicts.Contains(ResearchIds.M203)).Select(i => i.Id);
        if (expanded) ids = ids.Concat(db.Items.Where(i => i.Parent == ResearchIds.LauncherParent && i.Id != ModIds.Masterkey).Select(i => i.Id));
        return ids.Distinct()
            .Where(id => !db.Find(id)!.Conflicts.Contains(ModIds.Masterkey))
            .OrderBy(id => id, StringComparer.Ordinal)
            .Select(id => new ConflictAdd(id, ModIds.Masterkey));
    }
}

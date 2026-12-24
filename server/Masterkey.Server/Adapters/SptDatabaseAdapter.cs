using Masterkey.Core;
using Masterkey.Core.Injection;
using Masterkey.Core.Model;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Modding.Custom;

namespace Masterkey.Server.Adapters;

/// <summary>SPT 資料庫 ↔ ItemModel；注入計畫的套用目標。</summary>
[Injectable(InjectionType.Singleton)]
public class SptDatabaseAdapter(TemplateTable templates, CustomItemService customItems) : IPlanTarget
{
    public double HandbookPriceRoubles { get; set; }
    public string HandbookCategory { get; set; } = "";
    public bool FleaAllow { get; set; }

    public ItemModel Snapshot() => new(templates.Items.Values.Select(ToRecord));

    private static ItemRecord ToRecord(TemplateItem t)
    {
        var id = t.Id.ToString();
        var p = t.Properties;
        var containers = new List<ItemContainer>();
        Collect(p?.Slots, ContainerKind.Slots);
        Collect(p?.Chambers, ContainerKind.Chambers);
        Collect(p?.Cartridges, ContainerKind.Cartridges);
        return new ItemRecord
        {
            Id = id,
            Parent = t.Parent.ToString(),
            Name = t.Name ?? "",
            Caliber = p?.Caliber,
            IsItem = string.Equals(t.Type, "Item", StringComparison.OrdinalIgnoreCase),
            ShotgunDispersion = p?.ShotgunDispersion,
            Containers = containers,
            Conflicts = (p?.ConflictingItems ?? []).Select(c => c.ToString()).ToHashSet(),
        };

        void Collect(IEnumerable<Slot>? slots, ContainerKind kind)
        {
            foreach (var s in slots ?? [])
            {
                var filter = (s.Properties?.Filters ?? []).SelectMany(f => f.Filter ?? []).Select(x => x.ToString()).ToHashSet();
                containers.Add(new ItemContainer(id, kind, s.Name ?? "", filter));
            }
        }
    }

    public Action CreateGhost(GhostDraft d)
    {
        var undo = Clone(ResearchIds.M203Ghost, ModIds.MasterkeyGhost, ModIds.GhostName, handbook: false);
        var p = Props(ModIds.MasterkeyGhost);
        var r870 = Props(ResearchIds.R870Receiver);
        p.Weight = d.Weight; // 遊戲顯示與計算都取 ghost 的重量
        p.AmmoCaliber = d.Caliber;
        p.Velocity = d.Velocity;
        p.ShotgunDispersion = d.ShotgunDispersion;
        // launcher 沒有槍管子物品時，原生讀這個整數欄位（M203 的 ghost 是 6）。client 會以握手的精確值覆寫，這裡是備援。
        p.shotgunDispersion = TemplateFactory.NativeShotgunDispersion(d.ShotgunDispersion);
        p.Durability = d.Durability;
        p.MaxDurability = d.Durability;
        p.BaseMalfunctionChance = r870.BaseMalfunctionChance;
        p.DurabilityBurnRatio = r870.DurabilityBurnRatio;
        p.AllowJam = r870.AllowJam;
        p.AllowFeed = r870.AllowFeed;
        p.AllowMisfire = r870.AllowMisfire;
        p.AllowSlide = r870.AllowSlide;
        p.BHearDist = r870.BHearDist;
        // 原生射擊事件（OnMakingShot）帶的是 ghost weapon；武器種類要是霰彈槍，不是 M203 的 grenadeLauncher。
        // 遊戲本身只在 Weapon 判斷 pistol 與 bot 散布時讀 weapClass，ghost weapon 不受影響。
        p.WeapClass = r870.WeapClass;
        p.Chambers = Retarget(p.Chambers, ModIds.MasterkeyGhost, ModIds.MasterkeyGhostSlotChamber, d.ChamberFilter);
        return undo;
    }

    public Action CreateMasterkey(MasterkeyDraft d)
    {
        var undo = Clone(ResearchIds.M203, ModIds.Masterkey, ModIds.MasterkeyName, handbook: true);
        var p = Props(ModIds.Masterkey);
        p.Prefab = p.Prefab is null ? new Prefab { Path = d.PrefabPath, Rcid = "" } : p.Prefab with { Path = d.PrefabPath };
        p.LinkedWeapon = ModIds.MasterkeyGhost;
        p.Weight = d.Weight;
        p.Width = d.Width;
        p.Height = d.Height;
        p.Ergonomics = d.Ergonomics;
        p.Recoil = d.Recoil;
        p.Durability = d.Durability;
        p.CanSellOnRagfair = FleaAllow;
        p.ConflictingItems = Ids(d.Conflicts);
        p.Chambers = FourChambers(p.Chambers, d);
        return undo;
    }

    public Action AddFilter(FilterAdd a)
    {
        var parent = templates.Items[new MongoId(a.ParentId)].Properties ?? throw new InvalidOperationException($"{a.ParentId} has no properties");
        var slots = a.Kind switch
        {
            ContainerKind.Slots => parent.Slots,
            ContainerKind.Chambers => parent.Chambers,
            _ => parent.Cartridges,
        };
        var slot = (slots ?? []).FirstOrDefault(s => s.Name == a.ContainerName) ?? throw new InvalidOperationException($"{a.ParentId}/{a.ContainerName} not found");
        var filter = slot.Properties?.Filters?.FirstOrDefault()?.Filter ?? throw new InvalidOperationException($"{a.ParentId}/{a.ContainerName} has no filter");
        var id = new MongoId(a.ItemId);
        return filter.Add(id) ? () => filter.Remove(id) : () => { };
    }

    public Action AddConflict(ConflictAdd a)
    {
        var p = templates.Items[new MongoId(a.ItemId)].Properties ?? throw new InvalidOperationException($"{a.ItemId} has no properties");
        var set = p.ConflictingItems ??= [];
        var id = new MongoId(a.ConflictId);
        return set.Add(id) ? () => set.Remove(id) : () => { };
    }

    private Action Clone(string from, string newId, string name, bool handbook)
    {
        var id = new MongoId(newId);
        if (templates.Items.ContainsKey(id)) return () => { };
        var result = customItems.CreateItemFromClone(new NewItemFromCloneDetails
        {
            ItemTplToClone = new MongoId(from),
            ParentId = templates.Items[new MongoId(from)].Parent,
            NewId = id,
            NewItemName = name,
            AddToHandbook = handbook,
            HandbookParentId = handbook ? HandbookCategory : null,
            HandbookPriceRoubles = handbook ? HandbookPriceRoubles : null,
            AddToFleaPriceDb = handbook && FleaAllow,
            FleaPriceRoubles = handbook && FleaAllow ? HandbookPriceRoubles : null,
            Locales = [],
        });
        if (!result.Success) throw new InvalidOperationException($"clone {from} -> {newId} failed: {string.Join("; ", result.Errors ?? [])}");
        return () =>
        {
            templates.Items.Remove(id);
            templates.Handbook.Items.RemoveAll(h => h.Id == id);
            templates.Prices.Remove(id);
        };
    }

    private TemplateItemProperties Props(string id) =>
        templates.Items[new MongoId(id)].Properties ?? throw new InvalidOperationException($"{id} has no properties");

    private static HashSet<MongoId> Ids(IEnumerable<string> ids) => ids.Select(i => new MongoId(i)).ToHashSet();

    /// <summary>膛沿用 M203 的 chamber，再複製 3 格當彈倉；每格的 filter 各自一份。</summary>
    private static List<Slot> FourChambers(IEnumerable<Slot>? chambers, MasterkeyDraft d)
    {
        var first = Retarget(chambers, ModIds.Masterkey, ModIds.MasterkeySlotChamber, d.ChamberFilter)[0];
        var tube = ModIds.TubeSlots.Zip(ModIds.TubeSlotIds, (name, id) =>
            first with { Id = new MongoId(id), Name = name, Properties = (first.Properties ?? new SlotProperties { Filters = [] }) with { Filters = [new SlotFilter { Filter = Ids(d.ChamberFilter) }] } });
        return [first, .. tube];
    }

    private static List<Slot> Retarget(IEnumerable<Slot>? chambers, string parentId, string slotId, IEnumerable<string> ammo)
    {
        var first = chambers?.FirstOrDefault() ?? throw new InvalidOperationException($"{parentId}: no chamber");
        var props = (first.Properties ?? new SlotProperties { Filters = [] }) with { Filters = [new SlotFilter { Filter = Ids(ammo) }] };
        return [first with { Id = new MongoId(slotId), Parent = new MongoId(parentId), Properties = props }];
    }
}

namespace Masterkey.Core.Model;

public enum ContainerKind { Slots, Chambers, Cartridges }

/// <summary>物品上的一個容器（Slots／Chambers／Cartridges 其中一個）。</summary>
public sealed record ItemContainer(string ParentId, ContainerKind Kind, string Name, IReadOnlySet<string> Filter);

/// <summary>SPT 物品 template 的簡化檢視：Core 只需要這些欄位，不參考 SPT 型別。</summary>
public sealed record ItemRecord
{
    public required string Id { get; init; }
    public string? Parent { get; init; }
    public string Name { get; init; } = "";
    public string? Caliber { get; init; }
    public bool IsItem { get; init; } = true;
    public double? ShotgunDispersion { get; init; }
    public IReadOnlyList<ItemContainer> Containers { get; init; } = [];
    public IReadOnlySet<string> Conflicts { get; init; } = new HashSet<string>();
}

public sealed class ItemModel
{
    private readonly Dictionary<string, ItemRecord> _items;

    public ItemModel(IEnumerable<ItemRecord> items) => _items = items.ToDictionary(i => i.Id);

    public IEnumerable<ItemRecord> Items => _items.Values;

    public ItemRecord? Find(string id) => _items.GetValueOrDefault(id);

    public bool Contains(string id) => _items.ContainsKey(id);

    /// <summary>判斷該 ID 是否為本模組先前注入的物品（同一行程內重複套用，例如熱重載）。</summary>
    public bool IsOwnedByMasterkey(string id, string? m203Parent) =>
        Find(id) is { } item && item.Name == ModIds.MasterkeyName && item.Parent == m203Parent;

    public IEnumerable<ItemRecord> Ammo12g() =>
        Items.Where(i => i.IsItem && i.Caliber == ResearchIds.Caliber12g && !ModIds.All.Contains(i.Id));

    public IEnumerable<ItemContainer> ContainersAccepting(string id) =>
        Items.SelectMany(i => i.Containers).Where(c => c.Filter.Contains(id));

    public ItemContainer? ResolveSlot(string parentId, string slotName) =>
        Find(parentId)?.Containers.FirstOrDefault(c => c.Kind == ContainerKind.Slots && c.Name == slotName);

    public bool ContainerAccepts(string parentId, string containerName, string itemId) =>
        Find(parentId)?.Containers.Any(c => c.Name == containerName && c.Filter.Contains(itemId)) ?? false;
}

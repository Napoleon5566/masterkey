namespace Masterkey.Core.Safety;

/// <summary>profile 物品中只讀需要的欄位。Location 是彈倉內序號（Cartridges），膛為 null。</summary>
public sealed record ProfileItem(string Id, string Tpl, string? ParentId, string? SlotId, int? Location);

public sealed class ProfileView(string id, IReadOnlyList<ProfileItem> items)
{
    public string Id { get; } = id;
    public IReadOnlyList<ProfileItem> Items { get; } = items;

    private readonly Dictionary<string, ProfileItem> _byId = items.GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First());

    public ProfileItem? Get(string? id) => id is null ? null : _byId.GetValueOrDefault(id);

    public IEnumerable<ProfileItem> ChildrenOf(string id) => Items.Where(i => i.ParentId == id);

    public IEnumerable<ProfileItem> ChildrenIn(string id, string slot) => ChildrenOf(id).Where(i => i.SlotId == slot);

    public List<ProfileItem> DescendantsOf(string id)
    {
        var result = new List<ProfileItem>();
        var stack = new Stack<string>([id]);
        while (stack.Count > 0)
        {
            foreach (var child in ChildrenOf(stack.Pop()))
            {
                result.Add(child);
                stack.Push(child.Id);
            }
        }
        return result;
    }
}

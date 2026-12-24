using Masterkey.Core.Config;
using Masterkey.Core.Model;

namespace Masterkey.Core.Safety;

public abstract record FixAction(string ItemId);

/// <summary>掛載位置已不接受 Masterkey：連同內容物拆下並寄信。</summary>
public sealed record Detach(string ItemId, string ParentTpl, string Slot) : FixAction(ItemId);

/// <summary>template 已不存在的彈藥（(b)）。</summary>
public sealed record RemoveOrphan(string ItemId, string Tpl) : FixAction(ItemId);

/// <summary>黑名單或超出容量的彈藥：拆出並寄信（(b)、(c)）。</summary>
public sealed record MailOut(string ItemId, bool OverCapacity) : FixAction(ItemId);

/// <summary>移除模式：Masterkey 連同內容物全部移除。</summary>
public sealed record RemoveAll(string ItemId, string Location, IReadOnlyList<string> Contents) : FixAction(ItemId);

public sealed record ProfileFix(string ProfileId, IReadOnlyList<FixAction> Actions)
{
    public bool NeedsBackup => Actions.Count > 0;
}

/// <summary>純函式。沒有問題時 Actions 為空，呼叫端不備份也不修改。</summary>
public static class ProfileScanner
{
    public static ProfileFix Scan(ProfileView p, ItemModel db, ServerConfig cfg)
    {
        var actions = new List<FixAction>();
        var masterkeys = p.Items.Where(i => i.Tpl == ModIds.Masterkey).ToList();
        if (cfg.UninstallEnabled)
        {
            foreach (var mk in masterkeys)
            {
                var where = p.Get(mk.ParentId) is { } parent ? $"{parent.Tpl}/{mk.SlotId}" : mk.SlotId ?? "root";
                actions.Add(new RemoveAll(mk.Id, where, p.DescendantsOf(mk.Id).Select(d => d.Tpl).ToList()));
            }
            return new ProfileFix(p.Id, actions);
        }
        foreach (var mk in masterkeys)
        {
            var parent = p.Get(mk.ParentId);
            var mountedOnItem = parent is not null && mk.SlotId != "hideout";
            if (mountedOnItem && !Accepted(parent!, mk, db, cfg)) actions.Add(new Detach(mk.Id, parent!.Tpl, mk.SlotId ?? ""));
            foreach (var slot in ModIds.TubeSlots.Prepend(ModIds.ChamberSlot)) ScanRounds(p.ChildrenIn(mk.Id, slot).ToList(), db, cfg, actions);
        }
        return new ProfileFix(p.Id, actions);
    }

    private static bool Accepted(ProfileItem parent, ProfileItem mk, ItemModel db, ServerConfig cfg) =>
        !cfg.SlotBlacklist.Contains(parent.Tpl) && db.ContainerAccepts(parent.Tpl, mk.SlotId ?? "", ModIds.Masterkey);

    /// <summary>每格 1 發。保留存檔中最先出現的；孤兒移除，黑名單與超量寄出。</summary>
    private static void ScanRounds(List<ProfileItem> rounds, ItemModel db, ServerConfig cfg, List<FixAction> actions)
    {
        var valid = new List<ProfileItem>();
        foreach (var r in rounds)
        {
            if (!db.Contains(r.Tpl)) actions.Add(new RemoveOrphan(r.Id, r.Tpl));
            else if (cfg.AmmoBlacklist.Contains(r.Tpl)) actions.Add(new MailOut(r.Id, false));
            else valid.Add(r);
        }
        actions.AddRange(valid.Skip(1).Select(r => new MailOut(r.Id, true)));
    }
}

using Masterkey.Core.Config;
using Masterkey.Core.Model;
using Masterkey.Core.Safety;
using Xunit;
using static Masterkey.Core.Tests.SynthDb;

namespace Masterkey.Core.Tests;

public class ProfileScannerTests
{
    private const string Orphan = "dddddddddddddddddddddddd";
    private const string Weapon = "w0w0w0w0w0w0w0w0w0w0w0w0";
    private const string Barrel1 = "w1w1w1w1w1w1w1w1w1w1w1w1";
    private const string Mk = "m1m1m1m1m1m1m1m1m1m1m1m1";

    private static ItemModel Db()
    {
        var items = BasicItems().Select(i => i.Id == B1 ? Barrel(B1, ResearchIds.M203, ModIds.Masterkey) : i).ToList();
        items.Add(new ItemRecord { Id = ModIds.Masterkey, Name = ModIds.MasterkeyName });
        return new ItemModel(items);
    }

    private static List<ProfileItem> Mounted() =>
    [
        new(Weapon, "weapontpl000000000000000", "stash", "hideout", null),
        new(Barrel1, B1, Weapon, "mod_barrel", null),
        new(Mk, ModIds.Masterkey, Barrel1, "mod_launcher", null),
    ];

    private static ProfileItem Round(string id, string tpl, int slot) => new(id, tpl, Mk, ModIds.TubeSlots[slot], null);

    private static ProfileFix Scan(IEnumerable<ProfileItem> items, ServerConfig? cfg = null) =>
        ProfileScanner.Scan(new ProfileView("p1", items.ToList()), Db(), cfg ?? new ServerConfig());

    [Fact]
    public void Healthy_profile_needs_nothing()
    {
        var items = Mounted();
        items.Add(Round("r1", A1, 0));
        items.Add(new("c1", A2, Mk, "patron_in_weapon", null));
        var fix = Scan(items);
        Assert.Empty(fix.Actions);
        Assert.False(fix.NeedsBackup);
    }

    [Fact]
    public void Blacklisted_parent_detaches_the_masterkey()
    {
        var a = Assert.IsType<Detach>(Assert.Single(Scan(Mounted(), new ServerConfig { SlotBlacklist = [B1] }).Actions));
        Assert.Equal(Mk, a.ItemId);
        Assert.Equal(B1, a.ParentTpl);
        Assert.Equal("mod_launcher", a.Slot);
    }

    [Fact]
    public void Masterkey_in_the_stash_is_not_detached()
    {
        var items = new List<ProfileItem> { new(Mk, ModIds.Masterkey, "stash", "hideout", null) };
        Assert.Empty(Scan(items).Actions);
    }

    [Fact]
    public void Orphan_rounds_are_removed_and_good_rounds_stay()
    {
        var items = Mounted();
        items.AddRange([Round("r1", A1, 0), Round("r2", Orphan, 1), Round("r3", A2, 2)]);
        var a = Assert.IsType<RemoveOrphan>(Assert.Single(Scan(items).Actions));
        Assert.Equal("r2", a.ItemId);
        Assert.Equal(Orphan, a.Tpl);
    }

    [Fact]
    public void Each_chamber_keeps_one_round()
    {
        var items = Mounted();
        items.AddRange([Round("r0", A1, 0), Round("r3", A1, 0), Round("r1", A2, 1), Round("r2", A1, 2), Round("r4", A2, 2)]);
        var mailed = Scan(items).Actions.Cast<MailOut>().ToList();
        Assert.Equal(["r3", "r4"], mailed.Select(m => m.ItemId));
        Assert.All(mailed, m => Assert.True(m.OverCapacity));
    }

    [Fact]
    public void Blacklisted_ammo_is_mailed_out()
    {
        var items = Mounted();
        items.Add(Round("r1", A1, 0));
        var m = Assert.IsType<MailOut>(Assert.Single(Scan(items, new ServerConfig { AmmoBlacklist = [A1] }).Actions));
        Assert.False(m.OverCapacity);
    }

    [Fact]
    public void Extra_round_in_the_chamber_is_mailed_out()
    {
        var items = Mounted();
        items.AddRange([new("c1", A1, Mk, "patron_in_weapon", null), new("c2", A1, Mk, "patron_in_weapon", null)]);
        Assert.Equal("c2", Assert.IsType<MailOut>(Assert.Single(Scan(items).Actions)).ItemId);
    }

    [Fact]
    public void Uninstall_removes_every_masterkey_with_its_contents()
    {
        var items = Mounted();
        items.Add(Round("r1", A1, 0));
        items.Add(new("m2", ModIds.Masterkey, "stash", "hideout", null));
        var cfg = new ServerConfig { UninstallEnabled = true };
        var actions = Scan(items, cfg).Actions.Cast<RemoveAll>().ToList();
        Assert.Equal(2, actions.Count);
        Assert.Equal([A1], actions[0].Contents);
        Assert.Equal($"{B1}/mod_launcher", actions[0].Location);
        Assert.Equal("hideout", actions[1].Location);
    }

    [Fact]
    public void Descendants_include_every_chamber()
    {
        var items = Mounted();
        items.AddRange([new("c1", A2, Mk, ModIds.ChamberSlot, null), Round("r1", A1, 0), Round("r3", A1, 2)]);
        var view = new ProfileView("p", items);
        Assert.Equal(["c1", "r1", "r3"], view.DescendantsOf(Mk).Select(i => i.Id));
    }
}

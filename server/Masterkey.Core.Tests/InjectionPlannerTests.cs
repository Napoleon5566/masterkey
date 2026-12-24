using Masterkey.Core.Config;
using Masterkey.Core.Injection;
using Masterkey.Core.Model;
using Xunit;
using static Masterkey.Core.Tests.SynthDb;

namespace Masterkey.Core.Tests;

public class InjectionPlannerTests
{
    private static InjectionPlan Plan(ItemModel db, ServerConfig? cfg = null)
    {
        var r = InjectionPlanner.Build(db, cfg ?? new ServerConfig(), TestBundle.Manifest);
        Assert.True(r.Success, r.Error?.ToString());
        return r.Plan!;
    }

    [Fact]
    public void Plans_ammo_slots_and_conflicts()
    {
        var p = Plan(Basic());
        Assert.Equal(3, p.AmmoCount);
        Assert.Equal(2, p.SlotCount);
        Assert.Equal(1, p.ConflictCount);
        Assert.Equal($"item {ModIds.Masterkey} injected (ammo=3, slots=2, conflicts=1)", p.Summary);
    }

    [Fact]
    public void Drafts_use_the_section_3_1_defaults()
    {
        var d = Plan(Basic()).Drafts!;
        Assert.Equal(1.4, d.Masterkey.Weight);
        Assert.Equal(2, d.Masterkey.Width);
        Assert.Equal(1, d.Masterkey.Height);
        Assert.Equal(-30, d.Masterkey.Ergonomics);
        Assert.Equal(-6, d.Masterkey.Recoil);
        Assert.Equal(1.4, d.Ghost.Weight);
        Assert.Equal(1.61, d.Ghost.ShotgunDispersion, 6); // 870 原廠槍管 1.4 × 1.15
        Assert.Equal(-12, d.Ghost.Velocity);
        Assert.Equal("Caliber12g", d.Ghost.Caliber);
        Assert.Equal(TestBundle.Manifest.PrefabPath, d.Masterkey.PrefabPath);
    }

    [Fact]
    public void Four_chambers_hold_the_same_ammo()
    {
        var d = Plan(Basic()).Drafts!;
        Assert.Equal(["patron_in_weapon", "patron_in_weapon_001", "patron_in_weapon_002", "patron_in_weapon_003"], d.Masterkey.ChamberSlots);
        Assert.Equal(Set(A1, A2, A3), d.Masterkey.ChamberFilter);
        Assert.Equal(Set(A1, A2, A3), d.Ghost.ChamberFilter);
    }

    [Fact]
    public void Manifest_path_is_used_and_a_missing_manifest_stops_injection()
    {
        var p = InjectionPlanner.Build(Basic(), new ServerConfig(), new BundleManifest("assets/x.bundle")).Plan!;
        Assert.Equal("assets/x.bundle", p.Drafts!.Masterkey.PrefabPath);
        Assert.Equal("MK-S004", InjectionPlanner.Build(Basic(), new ServerConfig(), null).Error!.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("{\"prefabPath\":\"assets/x.prefab\"}")]
    public void Unusable_manifest_file_reads_as_null(string? content)
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        if (content is not null)
        {
            Directory.CreateDirectory(Path.Combine(dir, "bundles"));
            File.WriteAllText(Path.Combine(dir, BundleManifestReader.RelativePath), content);
        }
        Assert.Null(BundleManifestReader.Read(dir));
    }

    [Fact]
    public void Valid_manifest_file_is_read()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        Directory.CreateDirectory(Path.Combine(dir, "bundles"));
        File.WriteAllText(Path.Combine(dir, BundleManifestReader.RelativePath), "{\"prefabPath\":\"assets/x.bundle\"}");
        Assert.Equal("assets/x.bundle", BundleManifestReader.Read(dir)!.PrefabPath);
    }

    [Fact] // 20 號彈不算
    public void Only_12_gauge_ammo_is_accepted() => Assert.DoesNotContain(X1, Plan(Basic()).Drafts!.Masterkey.ChamberFilter);

    [Fact]
    public void Blacklisted_ammo_is_left_out()
    {
        var p = Plan(Basic(), new ServerConfig { AmmoBlacklist = [A1] });
        Assert.Equal(Set(A2, A3), p.Drafts!.Masterkey.ChamberFilter);
        Assert.Empty(p.Warnings);
    }

    [Fact]
    public void Unknown_blacklist_id_warns_only()
    {
        const string missing = "ffffffffffffffffffffffff";
        var p = Plan(Basic(), new ServerConfig { AmmoBlacklist = [missing] });
        Assert.Equal(3, p.AmmoCount);
        Assert.Equal($"MK-S011 ammoBlacklist id not found: {missing}", Assert.Single(p.Warnings).ToString());
    }

    [Fact]
    public void Slot_blacklist_skips_that_parent()
    {
        var p = Plan(Basic(), new ServerConfig { SlotBlacklist = [B2] });
        Assert.Equal(B1, Assert.Single(p.FilterAdds).ParentId);
    }

    [Fact]
    public void Conflicts_are_copied_in_both_directions()
    {
        var p = Plan(Basic());
        Assert.Equal(new ConflictAdd(H1, ModIds.Masterkey), Assert.Single(p.ConflictAdds));
        Assert.Contains(H1, p.Drafts!.Masterkey.Conflicts);
    }

    [Fact]
    public void Whitelist_adds_a_slot_that_does_not_accept_m203()
    {
        var items = BasicItems();
        items.Add(Barrel("b3b3b3b3b3b3b3b3b3b3b3b3"));
        var p = Plan(new ItemModel(items), new ServerConfig { SlotWhitelist = [new SlotRef("b3b3b3b3b3b3b3b3b3b3b3b3", "mod_launcher")] });
        Assert.Contains(p.FilterAdds, f => f.ParentId == "b3b3b3b3b3b3b3b3b3b3b3b3");
    }

    [Fact]
    public void Whitelist_for_a_missing_slot_warns_only()
    {
        var p = Plan(Basic(), new ServerConfig { SlotWhitelist = [new SlotRef(B1, "mod_none")] });
        Assert.Equal("MK-S011", Assert.Single(p.Warnings).Code);
        Assert.Equal(2, p.SlotCount);
    }

    [Fact]
    public void Expanded_mounts_allow_only_one_launcher()
    {
        var items = BasicItems();
        items.Add(new ItemRecord { Id = L1, Parent = ResearchIds.LauncherParent });
        var p = Plan(new ItemModel(items), new ServerConfig { SlotWhitelist = [new SlotRef(B1, "mod_launcher")] });
        var conflicts = p.Drafts!.Masterkey.Conflicts;
        Assert.Contains(ResearchIds.M203, conflicts);
        Assert.Contains(L1, conflicts);
        Assert.Contains(ModIds.Masterkey, conflicts);
        Assert.Contains(new ConflictAdd(ResearchIds.M203, ModIds.Masterkey), p.ConflictAdds);
        Assert.Contains(new ConflictAdd(L1, ModIds.Masterkey), p.ConflictAdds);
    }

    [Fact]
    public void Default_mounts_add_no_extra_conflicts()
    {
        var items = BasicItems();
        items.Add(new ItemRecord { Id = L1, Parent = ResearchIds.LauncherParent });
        var p = Plan(new ItemModel(items));
        Assert.DoesNotContain(ModIds.Masterkey, p.Drafts!.Masterkey.Conflicts);
        Assert.DoesNotContain(L1, p.Drafts.Masterkey.Conflicts);
        Assert.DoesNotContain(p.ConflictAdds, c => c.ItemId == L1 || c.ItemId == ResearchIds.M203);
    }

    [Fact]
    public void Missing_m203_fails_with_S001()
    {
        var db = new ItemModel(BasicItems().Where(i => i.Id != ResearchIds.M203));
        Assert.Equal("MK-S001 M203 template not found; Masterkey disabled", InjectionPlanner.Build(db, new ServerConfig(), TestBundle.Manifest).Error!.ToString());
    }

    [Fact]
    public void No_12_gauge_ammo_fails_with_S002()
    {
        var db = new ItemModel(BasicItems().Where(i => i.Caliber != "Caliber12g"));
        Assert.Equal("MK-S002", InjectionPlanner.Build(db, new ServerConfig(), TestBundle.Manifest).Error!.Code);
    }

    [Fact]
    public void Foreign_item_with_our_id_fails_with_S003()
    {
        var items = BasicItems();
        items.Add(new ItemRecord { Id = ModIds.Masterkey, Parent = "other", Name = "other_item" });
        Assert.Equal($"MK-S003 id collision {ModIds.Masterkey}; Masterkey disabled", InjectionPlanner.Build(new ItemModel(items), new ServerConfig(), TestBundle.Manifest).Error!.ToString());
    }

    [Fact]
    public void Replanning_after_apply_adds_nothing()
    {
        var items = BasicItems().Select(i => i.Id switch
        {
            B1 or B2 => Barrel(i.Id, ResearchIds.M203, ModIds.Masterkey),
            H1 => i with { Conflicts = Set(ResearchIds.M203, ModIds.Masterkey) },
            _ => i,
        }).ToList();
        items.Add(new ItemRecord { Id = ModIds.Masterkey, Parent = M203Parent, Name = ModIds.MasterkeyName });
        var p = Plan(new ItemModel(items));
        Assert.Null(p.Drafts);
        Assert.Empty(p.FilterAdds);
        Assert.Empty(p.ConflictAdds);
    }

    [Fact]
    public void Plan_is_reproducible()
    {
        var a = Plan(Basic());
        var reversed = BasicItems();
        reversed.Reverse();
        var b = Plan(new ItemModel(reversed));
        Assert.Equal(a.FilterAdds, b.FilterAdds);
        Assert.Equal(a.ConflictAdds, b.ConflictAdds);
    }

    [Fact] // 霰彈散布：基準是 870 原廠槍管（launcher 沒有槍管子物品，原生改讀 ghost 的整數欄位）
    public void Dispersion_uses_the_stock_870_barrel_and_reaches_the_plan()
    {
        var p = Plan(Basic());
        Assert.Equal(1.61, p.ShotgunDispersion, 6);
        Assert.Equal(p.ShotgunDispersion, p.Drafts!.Ghost.ShotgunDispersion);
        var cfg = new ServerConfig { Stats = new StatsConfig { ShotgunDispersionMultiplier = 2 } };
        Assert.Equal(2.8, Plan(Basic(), cfg).ShotgunDispersion, 6);
    }

    [Fact]
    public void Dispersion_falls_back_to_the_receiver_without_the_stock_barrel()
    {
        var items = BasicItems().Where(i => i.Id != ResearchIds.R870StockBarrel).ToList();
        Assert.Equal(1.15, Plan(new ItemModel(items)).ShotgunDispersion, 6);
    }

    [Theory] // 原生整數欄位（WeaponTemplate.ShotgunDispersion）的備援值：四捨五入，至少 1
    [InlineData(1.61, 2)]
    [InlineData(1.15, 1)]
    [InlineData(2.5, 3)]
    [InlineData(0.3, 1)]
    public void Native_dispersion_is_a_rounded_integer(double value, int expected) =>
        Assert.Equal(expected, TemplateFactory.NativeShotgunDispersion(value));
}

public class RefreshPlannerTests
{
    private static List<ItemRecord> Injected()
    {
        var ammo = Set(A1, A2, A3);
        var items = BasicItems().Select(i => i.Id switch
        {
            B1 or B2 => Barrel(i.Id, ResearchIds.M203, ModIds.Masterkey),
            H1 => i with { Conflicts = Set(ResearchIds.M203, ModIds.Masterkey) },
            _ => i,
        }).ToList();
        var chambers = ModIds.TubeSlots.Prepend(ModIds.ChamberSlot).Select(s => new ItemContainer(ModIds.Masterkey, ContainerKind.Chambers, s, ammo)).ToList();
        items.Add(new ItemRecord { Id = ModIds.Masterkey, Name = ModIds.MasterkeyName, Containers = chambers });
        items.Add(new ItemRecord { Id = ModIds.MasterkeyGhost, Name = ModIds.GhostName, Containers = [new ItemContainer(ModIds.MasterkeyGhost, ContainerKind.Chambers, "patron_in_weapon", ammo)] });
        return items;
    }

    [Fact]
    public void Late_ammo_and_mount_are_picked_up_without_new_items()
    {
        const string lateAmmo = "a4a4a4a4a4a4a4a4a4a4a4a4";
        const string lateBarrel = "b4b4b4b4b4b4b4b4b4b4b4b4";
        var items = Injected();
        items.Add(new ItemRecord { Id = lateAmmo, Caliber = "Caliber12g" });
        items.Add(Barrel(lateBarrel, ResearchIds.M203));
        var r = RefreshPlanner.Build(new ItemModel(items), new ServerConfig());
        Assert.Equal(5, r.AmmoAdds.Count);          // 4 個 chamber、ghost 膛
        Assert.All(r.AmmoAdds, a => Assert.Equal(lateAmmo, a.ItemId));
        Assert.Equal(lateBarrel, Assert.Single(r.MountAdds).ParentId);
        Assert.Equal("late refresh: +1 ammo, +1 container", r.Summary);
    }

    [Fact]
    public void Nothing_new_means_an_empty_refresh()
    {
        var r = RefreshPlanner.Build(new ItemModel(Injected()), new ServerConfig());
        Assert.Empty(r.FilterAdds);
        Assert.Empty(r.ConflictAdds);
        Assert.Equal("late refresh: +0 ammo, +0 container", r.Summary);
    }

    [Fact]
    public void Late_launcher_joins_the_conflicts_when_mounts_are_expanded()
    {
        var items = Injected();
        items.Add(new ItemRecord { Id = L1, Parent = ResearchIds.LauncherParent });
        var cfg = new ServerConfig { SlotWhitelist = [new SlotRef(B1, "mod_launcher")] };
        Assert.Contains(new ConflictAdd(L1, ModIds.Masterkey), RefreshPlanner.Build(new ItemModel(items), cfg).ConflictAdds);
        Assert.Empty(RefreshPlanner.Build(new ItemModel(items), new ServerConfig()).ConflictAdds);
    }

    [Fact]
    public void Blacklisted_late_ammo_is_skipped()
    {
        const string lateAmmo = "a4a4a4a4a4a4a4a4a4a4a4a4";
        var items = Injected();
        items.Add(new ItemRecord { Id = lateAmmo, Caliber = "Caliber12g" });
        Assert.Empty(RefreshPlanner.Build(new ItemModel(items), new ServerConfig { AmmoBlacklist = [lateAmmo] }).AmmoAdds);
    }
}

internal static class TestBundle
{
    public static readonly BundleManifest Manifest = new("assets/content/weapons/masterkey/masterkey_underbarrel.bundle");
}

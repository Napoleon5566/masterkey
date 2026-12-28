using Masterkey.Core.Bots;
using Masterkey.Core.Config;
using Masterkey.Core.Diagnostics;
using Masterkey.Core.Economy;
using Masterkey.Core.Model;
using Masterkey.Core.Versioning;
using Xunit;
using static Masterkey.Core.Tests.SynthDb;

namespace Masterkey.Core.Tests;

public class SptVersionCheckTests
{
    [Theory]
    [InlineData("4.1.3", "4.1.3")]
    [InlineData("4.1.3-rc1", "4.1.3")]
    [InlineData("4.1.6", "4.1.6")]
    [InlineData("4.1.7", "4.1.7")]
    [InlineData("4.1.7-RELEASE+2ef1a5a", "4.1.7")]
    public void Supported_version_is_ok(string v, string shown)
    {
        var r = SptVersionCheck.Evaluate(v);
        Assert.Equal(VersionStatus.Ok, r.Status);
        Assert.Equal($"[Masterkey] SPT {shown} OK", r.Log);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Missing_version_is_unavailable(string? v) =>
        Assert.Equal("MK-S006 SPT version check anomaly: version unavailable; continuing", SptVersionCheck.Evaluate(v).Log);

    [Theory]
    [InlineData("abc")]
    [InlineData("4.1")]
    [InlineData("4.1.x")]
    public void Garbage_is_unparseable(string v) =>
        Assert.Equal($"MK-S006 SPT version check anomaly: cannot parse '{v}'; continuing", SptVersionCheck.Evaluate(v).Log);

    [Theory]
    [InlineData("4.1.0")]
    [InlineData("4.1.2")]
    [InlineData("4.1.8")]
    [InlineData("4.1.10")]
    [InlineData("4.2.0")]
    public void Other_versions_warn(string v)
    {
        var r = SptVersionCheck.Evaluate(v);
        Assert.Equal(VersionStatus.Mismatch, r.Status);
        Assert.Equal($"MK-S006 SPT version check anomaly: running {v} but only 4.1.3-4.1.7 is supported; continuing", r.Log);
    }
}

public class DbFactsTests
{
    private static string? Json(string id) => id == ResearchIds.M203 ? """{"b":[1,2],"a":{"z":1,"y":2}}""" : null;

    [Fact]
    public void Facts_are_sorted_and_leave_out_masterkey()
    {
        var items = BasicItems();
        items.Add(new ItemRecord { Id = ModIds.Masterkey, Caliber = "Caliber12g", Containers = [new ItemContainer(ModIds.Masterkey, ContainerKind.Slots, "x", Set(ResearchIds.M203))] });
        var f = DbFactsBuilder.Build(new ItemModel(items), "4.1.3", "1.0.0", "t", Json);
        Assert.Equal([A1, A2, A3], f.Ammo12g);
        Assert.Equal([B1, B2], f.M203Containers.Select(c => c.ParentId));
        Assert.Equal("Slots", f.M203Containers[0].Kind);
        Assert.Single(f.TemplateSha256);
    }

    [Fact]
    public void Hash_ignores_key_order_and_our_own_ids()
    {
        var a = DbFactsBuilder.CanonicalSha256("""{"a":1,"c":["x"],"b":2}""");
        var b = DbFactsBuilder.CanonicalSha256($$"""{"b":2,"c":["{{ModIds.Masterkey}}","x"],"a":1}""");
        Assert.Equal(a, b);
        Assert.NotEqual(a, DbFactsBuilder.CanonicalSha256("""{"a":1,"c":["y"],"b":2}"""));
    }

    [Fact]
    public void Missing_version_is_written_as_unknown() =>
        Assert.Equal("unknown", DbFactsBuilder.Build(Basic(), null, "1.0.0", "t", Json).SptVersion);
}

public class LocalePlannerTests
{
    private static readonly string[] Langs = ["en", "ch", "ru"];

    [Fact]
    public void Each_language_gets_the_expected_text()
    {
        var (e, w) = LocalePlanner.Build(Langs, new ServerConfig());
        Assert.Empty(w);
        Assert.Equal(LocaleTexts.En.Name, e["en"][$"{ModIds.Masterkey} Name"]);
        Assert.Equal(LocaleTexts.En.Description, e["en"][$"{ModIds.Masterkey} Description"]);
        Assert.Equal(LocaleTexts.ZhHant.Description, e["ch"][$"{ModIds.Masterkey} Description"]);
        Assert.Equal(e["en"], e["ru"]);
        Assert.Equal("TUBE BOTTOM", e["en"]["PATRON_IN_WEAPON_001"]);
        Assert.Equal("TUBE MID", e["en"]["PATRON_IN_WEAPON_002"]);
        Assert.Equal("TUBE TOP", e["ru"]["PATRON_IN_WEAPON_003"]);
        Assert.Equal("彈倉（底）", e["ch"]["PATRON_IN_WEAPON_001"]);
        Assert.Equal("彈倉（中）", e["ch"]["PATRON_IN_WEAPON_002"]);
        Assert.Equal("彈倉（頂）", e["ch"]["PATRON_IN_WEAPON_003"]);
    }

    [Fact]
    public void Overrides_apply_and_unknown_languages_warn()
    {
        var cfg = new ServerConfig
        {
            LocaleOverrides = new Dictionary<string, LocaleOverride>
            {
                ["ru"] = new("Тест", null, null),
                ["xx"] = new("nope", null, null),
            },
        };
        var (e, w) = LocalePlanner.Build(Langs, cfg);
        Assert.Equal("Тест", e["ru"][$"{ModIds.Masterkey} Name"]);
        Assert.Equal(LocaleTexts.En.ShortName, e["ru"][$"{ModIds.Masterkey} ShortName"]);
        Assert.False(e.ContainsKey("xx"));
        Assert.Equal("MK-S010", Assert.Single(w).Code);
    }
}

public class BotPoolPlannerTests
{
    private static BotType Bot(string name, params string[] ids) => new(name, new Dictionary<string, IReadOnlyDictionary<string, IReadOnlySet<string>>>
    {
        [B1] = new Dictionary<string, IReadOnlySet<string>> { ["mod_launcher"] = Set(ids) },
    });

    [Fact]
    public void Finds_polluted_pools()
    {
        var r = Assert.Single(BotPoolPlanner.Build([Bot("assault", ModIds.Masterkey), Bot("pmc", ResearchIds.M203)], ModIds.Masterkey));
        Assert.Equal($"MK-S020 removed Masterkey from bot pool assault/{B1}/mod_launcher", r.Log);
    }

    [Fact]
    public void Clean_pools_produce_nothing() => Assert.Empty(BotPoolPlanner.Build([Bot("assault", ResearchIds.M203)], ModIds.Masterkey));

    private static BotLootPools Loot(string name, string pool, params string[] ids) =>
        new(name, new Dictionary<string, IReadOnlySet<string>> { [pool] = Set(ids) });

    [Fact]
    public void Finds_polluted_loot_pools()
    {
        var r = Assert.Single(BotPoolPlanner.BuildLoot([Loot("assault", "Backpack", ModIds.Masterkey), Loot("bossBully", "Pockets", ResearchIds.M203)], ModIds.Masterkey));
        Assert.Equal("MK-S020 removed Masterkey from bot pool assault/loot/Backpack", r.Log);
    }

    [Fact]
    public void Clean_loot_pools_produce_nothing() => Assert.Empty(BotPoolPlanner.BuildLoot([Loot("assault", "Backpack", ResearchIds.M203)], ModIds.Masterkey));
}

// 啟動耗時一行紀錄（效能量測依它判讀）
public class StartupTimingTests
{
    [Fact]
    public void LineListsStagesAndTheVerdict()
    {
        var line = StartupTiming.Line(new List<(string, double)> { ("inject", 12.34), ("economy", 4), ("profiles", 1.5) }, 0);
        Assert.Equal("[Masterkey] timing: inject=12.3ms economy=4.0ms profiles=1.5ms total=17.8ms (limit 500ms) OK", line);
        Assert.EndsWith("OVER", StartupTiming.Line(new List<(string, double)> { ("inject", 501) }, 0));
        Assert.EndsWith("total limit not applied", StartupTiming.Line(new List<(string, double)> { ("profiles", 900) }, 2));
    }

    [Fact]
    public void ProfileLineUsesThe200msLimit()
    {
        Assert.EndsWith("OK", StartupTiming.ProfileLine("p1", 199.9));
        Assert.EndsWith("OVER", StartupTiming.ProfileLine("p1", 200.1));
    }
}

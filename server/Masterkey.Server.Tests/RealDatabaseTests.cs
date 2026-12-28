using System.Text.Json;
using Masterkey.Core;
using Masterkey.Core.Config;
using Masterkey.Core.Injection;
using Masterkey.Core.Model;
using Masterkey.Server;
using Masterkey.Server.Adapters;
using SPTarkov.Server.Core.Models.Common;
using Xunit;
using Version = SemanticVersioning.Version;

namespace Masterkey.Server.Tests;

public class LootBlacklistTests
{
    [Fact]
    public void Adds_once_and_handles_null()
    {
        var id = new MongoId(ModIds.Masterkey);
        var list = EconomyIntegrator.AddLootBlacklist(null, id);
        Assert.Equal([id], EconomyIntegrator.AddLootBlacklist(list, id));
    }
}

public class MetadataTests
{
    [Theory]
    [InlineData("4.1.0", true)]
    [InlineData("4.1.2", true)]
    [InlineData("4.1.3", true)]
    [InlineData("4.1.7", true)]
    [InlineData("4.1.8", true)]
    [InlineData("4.0.9", false)]
    [InlineData("4.2.0", false)]
    [InlineData("5.0.0", false)]
    public void Range_covers_only_4_1_x(string version, bool expected) =>
        Assert.Equal(expected, new Metadata().SptVersion.IsSatisfied(new Version(version)));
}

/// <summary>以真資料庫跑計畫，數量與 research 報告一致（只讀）。</summary>
public class RealDatabaseTests
{
    private static readonly string? Root = Environment.GetEnvironmentVariable("MK_SPT_ROOT");

    private static bool Available => Root is not null && File.Exists(ItemsPath);
    private static string ItemsPath => Path.Combine(Root!, "SPT_Runtime", "SPT_Data", "database", "templates", "items.json");

    private static ItemModel Load()
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(ItemsPath));
        return new ItemModel(doc.RootElement.EnumerateObject().Select(p => ToRecord(p.Name, p.Value)).ToList());
    }

    private static ItemRecord ToRecord(string id, JsonElement e)
    {
        var props = e.TryGetProperty("_props", out var p) ? p : default;
        var containers = new List<ItemContainer>();
        void Collect(string key, ContainerKind kind)
        {
            if (props.ValueKind != JsonValueKind.Object || !props.TryGetProperty(key, out var arr) || arr.ValueKind != JsonValueKind.Array) return;
            foreach (var s in arr.EnumerateArray())
            {
                var filter = new HashSet<string>();
                if (s.TryGetProperty("_props", out var sp) && sp.TryGetProperty("filters", out var fs))
                {
                    foreach (var f in fs.EnumerateArray())
                    {
                        if (f.TryGetProperty("Filter", out var ids)) filter.UnionWith(ids.EnumerateArray().Select(x => x.GetString()!));
                    }
                }
                containers.Add(new ItemContainer(id, kind, s.GetProperty("_name").GetString()!, filter));
            }
        }
        Collect("Slots", ContainerKind.Slots);
        Collect("Chambers", ContainerKind.Chambers);
        Collect("Cartridges", ContainerKind.Cartridges);
        var conflicts = new HashSet<string>();
        if (props.ValueKind == JsonValueKind.Object && props.TryGetProperty("ConflictingItems", out var c) && c.ValueKind == JsonValueKind.Array)
            conflicts.UnionWith(c.EnumerateArray().Select(x => x.GetString()!));
        string? Str(JsonElement o, string k) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        double? Num(JsonElement o, string k) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
        return new ItemRecord
        {
            Id = id,
            Parent = Str(e, "_parent"),
            Name = Str(e, "_name") ?? "",
            Caliber = Str(props, "Caliber"),
            IsItem = Str(e, "_type") == "Item",
            ShotgunDispersion = Num(props, "ShotgunDispersion"),
            Containers = containers,
            Conflicts = conflicts,
        };
    }

    [Fact]
    public void Plan_matches_the_expected_counts()
    {
        if (!Available) return;
        var r = InjectionPlanner.Build(Load(), new ServerConfig(), new BundleManifest("assets/x.bundle"));
        Assert.True(r.Success, r.Error?.ToString());
        var plan = r.Plan!;
        Assert.Equal(17, plan.AmmoCount);
        Assert.Equal(2, plan.SlotCount);
        Assert.Equal(1, plan.ConflictCount);
        Assert.Equal(32, plan.Drafts!.Masterkey.Conflicts.Count);
        Assert.Equal(1.61, plan.Drafts.Ghost.ShotgunDispersion, 6); // 870 原廠槍管（M870 Default 預設組）1.4 × 1.15
        Assert.Equal(1.61, plan.ShotgunDispersion, 6);
        Assert.Empty(plan.Warnings);
    }

    [Fact]
    public void Our_ids_are_free_in_the_real_database()
    {
        if (!Available) return;
        var db = Load();
        Assert.DoesNotContain(ModIds.All, db.Contains);
        Assert.True(db.Contains(ResearchIds.M203Ghost));
        Assert.True(db.Contains(ResearchIds.R870TubeCap));
    }
}

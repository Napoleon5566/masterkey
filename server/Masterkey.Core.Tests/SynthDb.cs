using Masterkey.Core.Model;

namespace Masterkey.Core.Tests;

/// <summary>共用合成測資 SynthDb.Basic。真實 ID 只用在 M203 與 870，其餘是測資代號。</summary>
public static class SynthDb
{
    public const string B1 = "b1b1b1b1b1b1b1b1b1b1b1b1";
    public const string B2 = "b2b2b2b2b2b2b2b2b2b2b2b2";
    public const string H1 = "c1c1c1c1c1c1c1c1c1c1c1c1";
    public const string A1 = "a1a1a1a1a1a1a1a1a1a1a1a1";
    public const string A2 = "a2a2a2a2a2a2a2a2a2a2a2a2";
    public const string A3 = "a3a3a3a3a3a3a3a3a3a3a3a3";
    public const string X1 = "e1e1e1e1e1e1e1e1e1e1e1e1";
    public const string L1 = "d1d1d1d1d1d1d1d1d1d1d1d1";
    public const string M203Parent = ResearchIds.LauncherParent;

    public static HashSet<string> Set(params string[] v) => new(v);

    public static ItemRecord Barrel(string id, params string[] launcherFilter) => new()
    {
        Id = id,
        Parent = "barrelparent0000000000000",
        Containers = [new ItemContainer(id, ContainerKind.Slots, "mod_launcher", Set(launcherFilter))],
    };

    public static List<ItemRecord> BasicItems() =>
    [
        new() { Id = ResearchIds.M203, Parent = M203Parent, Name = "launcher_ar15_colt_m203_40x46", Conflicts = Set(H1) },
        new() { Id = ResearchIds.R870Receiver, Parent = "shotgunparent000000000000", Name = "weapon_remington_model_870_12g", ShotgunDispersion = 1 },
        new() { Id = ResearchIds.R870StockBarrel, Parent = "barrelparent0000000000000", Name = "barrel_870_fixed_improved_cylinder_508mm", ShotgunDispersion = 1.4 },
        Barrel(B1, ResearchIds.M203),
        Barrel(B2, ResearchIds.M203),
        new() { Id = H1, Name = "handguard", Conflicts = Set(ResearchIds.M203) },
        new() { Id = A1, Caliber = "Caliber12g" },
        new() { Id = A2, Caliber = "Caliber12g" },
        new() { Id = A3, Caliber = "Caliber12g" },
        new() { Id = X1, Caliber = "Caliber20g" },
    ];

    public static ItemModel Basic() => new(BasicItems());
}

using Masterkey.Core.Model;

namespace Masterkey.Core.Injection;

public sealed record FilterAdd(string ParentId, ContainerKind Kind, string ContainerName, string ItemId);

public sealed record ConflictAdd(string ItemId, string ConflictId);

/// <summary>由 M203 複製的 Masterkey 本體（Launcher 類別，數值在 ghost weapon）。</summary>
public sealed record MasterkeyDraft(
    string PrefabPath,
    double Weight,
    int Width,
    int Height,
    int Ergonomics,
    double Recoil,
    int Durability,
    IReadOnlyList<string> ChamberSlots,
    IReadOnlySet<string> ChamberFilter,
    IReadOnlySet<string> Conflicts);

/// <summary>由 M203 ghost 複製的武器設定（散布與速度取自 ghost weapon）。</summary>
public sealed record GhostDraft(
    double Weight,
    string Caliber,
    double Velocity,
    double ShotgunDispersion,
    int Durability,
    IReadOnlySet<string> ChamberFilter);

public sealed record ItemDrafts(MasterkeyDraft Masterkey, GhostDraft Ghost);

/// <summary>注入計畫。Drafts 為 null 代表物品已存在（同一行程重複套用）。</summary>
public sealed record InjectionPlan(
    ItemDrafts? Drafts,
    IReadOnlyList<FilterAdd> FilterAdds,
    IReadOnlyList<ConflictAdd> ConflictAdds,
    IReadOnlyList<Warning> Warnings,
    int AmmoCount,
    int SlotCount,
    int ConflictCount,
    double ShotgunDispersion)
{
    public string Summary => $"item {ModIds.Masterkey} injected (ammo={AmmoCount}, slots={SlotCount}, conflicts={ConflictCount})";
}

public sealed record PlanError(string Code, string Message)
{
    public override string ToString() => $"{Code} {Message}";
}

public sealed record BundleManifest(string PrefabPath);

public sealed class PlanResult
{
    public InjectionPlan? Plan { get; private init; }
    public PlanError? Error { get; private init; }
    public bool Success => Plan is not null;

    public static PlanResult Ok(InjectionPlan plan) => new() { Plan = plan };

    public static PlanResult Fail(string code, string message) => new() { Error = new PlanError(code, message) };
}

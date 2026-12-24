using Masterkey.Core.Config;
using Masterkey.Core.Model;

namespace Masterkey.Core.Injection;

/// <summary>由 M203、ghost、870 產生物品草稿。</summary>
public static class TemplateFactory
{
    public const int Width = 2;
    public const int Height = 1;

    /// <summary>從 870 複製到 ghost weapon 的欄位（故障相關基礎欄位、噪音等級）；由 adapter 套用。</summary>
    public static readonly IReadOnlyList<string> Copied870Fields =
    [
        "BaseMalfunctionChance", "DurabilityBurnRatio", "AllowJam", "AllowFeed", "AllowMisfire", "AllowSlide", "HearDist", "weapClass",
    ];

    /// <summary>
    /// 霰彈散布：870 原廠槍管的散布 × 倍率。870 射擊時原生讀槍管的散布，不讀機匣，
    /// 所以基準取原廠槍管；找不到槍管時退回機匣的值。
    /// </summary>
    public static double ShotgunDispersion(ItemRecord? stockBarrel, ItemRecord r870, StatsConfig stats) =>
        (stockBarrel?.ShotgunDispersion ?? r870.ShotgunDispersion ?? 1) * stats.ShotgunDispersionMultiplier;

    /// <summary>
    /// 原生沒有槍管子物品時讀 ghost weapon 的整數欄位 <c>shotgunDispersion</c>。client 會以握手的精確值覆寫；
    /// 這是 client 沒有覆寫時的備援：四捨五入，至少 1。
    /// </summary>
    public static int NativeShotgunDispersion(double value) => Math.Max(1, (int)Math.Round(value, MidpointRounding.AwayFromZero));

    public static ItemDrafts Create(ItemRecord r870, double dispersion, StatsConfig stats, IReadOnlySet<string> ammo, IReadOnlySet<string> conflicts, string prefabPath)
    {
        string[] chambers = [ModIds.ChamberSlot, .. ModIds.TubeSlots];
        var masterkey = new MasterkeyDraft(prefabPath, stats.WeightKg, Width, Height, stats.Ergonomics, stats.RecoilPercent, stats.Durability, chambers, ammo, conflicts);
        var ghost = new GhostDraft(stats.WeightKg, ResearchIds.Caliber12g, stats.VelocityPercent, dispersion, stats.Durability, ammo);
        return new ItemDrafts(masterkey, ghost);
    }
}

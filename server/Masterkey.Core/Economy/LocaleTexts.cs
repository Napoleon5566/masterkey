namespace Masterkey.Core.Economy;

public sealed record LocaleText(string Name, string ShortName, string Description);

/// <summary>各語系的物品名稱與說明。</summary>
public static class LocaleTexts
{
    public static readonly LocaleText En = new(
        "KAC Masterkey 12ga underbarrel shotgun",
        "Masterkey",
        "A shortened Remington 870 pump-action shotgun mounted under the barrel of an M4-type rifle. Holds 3 shells in the tube plus 1 in the chamber. Originally developed as a door-breaching tool so assaulters would not have to carry a separate shotgun.");

    public static readonly LocaleText ZhHant = new(
        "KAC Masterkey 12 號下掛霰彈槍",
        "Masterkey",
        "以縮短的 Remington 870 泵動霰彈槍改裝，掛載於 M4 系步槍槍管下方。管式彈倉 3 發，加上膛內 1 發。原本設計作為破門工具，讓突擊隊員不必另外攜帶霰彈槍。");

    /// <summary>彈倉格列名，順序同 ModIds.TubeSlots（底到頂）。</summary>
    public static readonly IReadOnlyList<string> TubeSlotLabelsEn = ["TUBE BOTTOM", "TUBE MID", "TUBE TOP"];

    public static readonly IReadOnlyList<string> TubeSlotLabelsZhHant = ["彈倉（底）", "彈倉（中）", "彈倉（頂）"];
}

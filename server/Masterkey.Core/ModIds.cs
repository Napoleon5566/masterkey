namespace Masterkey.Core;

/// <summary>以 tools/gen-id.py 產生一次（2026-11-06），之後不得更改；更改會讓既有存檔的物品變成孤兒。</summary>
public static class ModIds
{
    public const string Masterkey = "6aed4529f2cde9ba49c8c848";
    public const string MasterkeyGhost = "6aed4529906ec0d27936a451";
    public const string MasterkeySlotChamber = "6aed45290cd7a9263a10e6da";
    public const string MasterkeySlotTube1 = "6aee199278fabcb7aa52a7c6";
    public const string MasterkeySlotTube2 = "6aee19920a1173b8de6c0b98";
    public const string MasterkeySlotTube3 = "6aee1992730a45d064ff9f9e";
    public const string MasterkeyGhostSlotChamber = "6aed4529cf51d8b7025c9179";
    public const string MasterkeyAssortRoot = "6aed4529ca80cf7ebc99370f";

    public const string MasterkeyName = "masterkey_12g_underbarrel";
    public const string GhostName = "masterkey_12g_underbarrel_settings";

    public static readonly IReadOnlySet<string> All = new HashSet<string> { Masterkey, MasterkeyGhost };

    /// <summary>Chambers[0] 是膛，其餘 3 格是彈倉；索引小者是彈倉底部。</summary>
    public const string ChamberSlot = "patron_in_weapon";

    public static readonly IReadOnlyList<string> TubeSlots = ["patron_in_weapon_001", "patron_in_weapon_002", "patron_in_weapon_003"];

    public static readonly IReadOnlyList<string> TubeSlotIds = [MasterkeySlotTube1, MasterkeySlotTube2, MasterkeySlotTube3];
}

/// <summary>遊戲原生物品的 ID（取自 SPT 資料庫）。</summary>
public static class ResearchIds
{
    public const string M203 = "6357c98711fb55120211f7e1";
    public const string M203Ghost = "639c3fbbd0446708ee622ee9";
    public const string R870Receiver = "5a7828548dc32e5a9c28b516";
    public const string R870TubeCap = "5a7882dcc5856700177af662";
    /// <summary>870 原廠槍管：globals.json 預設組「M870 Default」（5ac4ad7586f7747d14551da3）的 mod_barrel。霰彈散布的基準。</summary>
    public const string R870StockBarrel = "5a787f7ac5856700177af660";
    public const string LauncherParent = "55818b014bdc2ddc698b456b";
    public const string Peacekeeper = "5935c25fb3acc3127c3d8cd9";
    public const string Rub = "5449016a4bdc2d6f028b456f";
    public const string Usd = "5696686a4bdc2da3298b456a";
    public const string Eur = "569668774bdc2da2298b4568";
    public const string Caliber12g = "Caliber12g";

    public static readonly IReadOnlyList<string> R870Parts =
    [
        R870Receiver,
        "5a787ebcc5856700142fdd98", "5a787f25c5856700186c4ab9", "5a787f7ac5856700177af660",
        "5a787fadc5856700155a6ca1", "5a787fdfc5856700142fdd9a",
        "5a7882dcc5856700177af662", "5a78830bc5856700137e4c90", "5a78832ec5856700155a6ca3",
        "5a788031c585673f2b5c1c79", "5a788068c5856700137e4c8f", "5a788089c5856700142fdd9c",
    ];
}

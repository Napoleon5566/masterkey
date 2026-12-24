namespace Masterkey.Core.Config;

/// <summary>ServerConfig 的完整預設內容（02）。設定檔不存在時寫出。</summary>
public static class DefaultConfigText
{
    public const string Value = """
        {
          // Masterkey server config. Invalid values fall back to defaults with a warning (MK-S010).
          "schemaVersion": 1,
          "stats": {
            "weightKg": 1.4,                        // (0, 10]
            "ergonomics": -30,                      // [-100, 0]
            "recoilPercent": -6,                    // [-50, 50]
            "velocityPercent": -12,                 // [-50, 50]
            "shotgunDispersionMultiplier": 1.15,    // [0.1, 5]
            "durability": 100                       // [1, 1000]
          },
          "ammoBlacklist": [],                      // hex24[]
          "slotBlacklist": [],                      // hex24[] parent item ids
          "slotWhitelist": [],                      // [{ "parentId": hex24, "slotName": string }]
          "trader": {
            "enabled": true,
            "traderId": "5935c25fb3acc3127c3d8cd9", // Peacekeeper
            "loyaltyLevel": 3,                      // [1, 4]
            "price": 320,                           // [1, 10000000]
            "currency": "USD",                      // RUB | USD | EUR
            "stockPerRestock": -1                   // -1 = unlimited, or [1, 999]
          },
          "flea": { "allow": false },
          "locale": { "overrides": {} },            // { "<lang>": { "Name"?, "ShortName"?, "Description"? } }
          "feed": {
            "emptyReloadMode": "native870",         // native870 | tubeThenPump
            "pumpSeconds": 0.6,                     // [0.2, 2.0] fallback timer only
            "jamClearSeconds": 2.2,                 // [0.5, 5.0] fallback timer only
            "shellSeconds": 0.55                    // [0.2, 2.0] fallback timer only
          },
          "firing": { "zeroDistanceM": 25 },        // [5, 100]
          "safety": { "backupKeep": 10, "mailOnDetach": true },
          "uninstall": { "enabled": false },        // set true, start the server once, then delete the mod
          "debug": { "verbose": false }
        }

        """;
}

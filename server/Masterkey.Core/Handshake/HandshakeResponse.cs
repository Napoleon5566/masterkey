using System.Text.Json;
using Masterkey.Core.Config;

namespace Masterkey.Core.Handshake;

/// <summary>
/// 握手回應內容。client 以 HandshakeParser 驗證：protocol 必須是 1、
/// modVersion 主版本號必須相同、ids.masterkey 是 24 位小寫 hex。
/// </summary>
public static class HandshakeResponse
{
    public const string Route = "/masterkey/v1/config";
    public const int Protocol = 1;

    /// <summary>server 採用的實作方式；client 依此選擇實作分支。</summary>
    public static readonly IReadOnlyDictionary<string, string> Decisions = new SortedDictionary<string, string>
    {
        ["DEC-02"] = "A",
        ["DEC-03"] = "c1",
        ["DEC-04"] = "B",
        ["DEC-05"] = "A",
        ["DEC-06"] = "B",
        ["DEC-08"] = "B",
    };

    /// <param name="shotgunDispersion">注入時算出的霰彈散布；沒有注入時為 null。</param>
    public static string Build(bool injected, ServerConfig config, string modVersion, double? shotgunDispersion = null)
    {
        var body = new
        {
            protocol = Protocol,
            modVersion,
            injected,
            uninstallMode = config.UninstallEnabled,
            ids = new { masterkey = ModIds.Masterkey },
            feed = new
            {
                tubeCapacity = ModIds.TubeSlots.Count,
                chamberCapacity = 1,
                emptyReloadMode = config.Feed.EmptyReloadMode,
                // 動畫不可用時的計時器。
                pumpSeconds = config.Feed.PumpSeconds,
                jamClearSeconds = config.Feed.JamClearSeconds,
                shellSeconds = config.Feed.ShellSeconds,
            },
            firing = new
            {
                velocityPercent = config.Stats.VelocityPercent,
                shotgunDispersionMultiplier = config.Stats.ShotgunDispersionMultiplier,
                // 原生沒有槍管子物品時讀整數欄位，client 以這個精確值覆寫 Launcher.ShotgunDispersionBase。
                shotgunDispersion,
                zeroDistanceM = config.ZeroDistanceM,
            },
            decisions = Decisions,
        };
        return JsonSerializer.Serialize(body);
    }
}

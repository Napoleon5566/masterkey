using System.Globalization;

namespace Masterkey.Core.Diagnostics;

/// <summary>
/// server log 記錄各階段耗時。注入、經濟整合、存檔檢查合計 ≤ 500 ms（無需修正存檔時），每個需要修正的 profile ≤ 200 ms。
/// 一行格式：<c>[Masterkey] timing: inject=12.3ms economy=4.0ms ... total=40.1ms (limit 500ms) OK</c>。
/// </summary>
public static class StartupTiming
{
    public const double TotalLimitMs = 500;
    public const double ProfileLimitMs = 200;

    /// <param name="stages">依執行順序的（名稱, 毫秒）。</param>
    /// <param name="fixedProfiles">本次有修正的 profile 數；有修正時上限不適用總計（只看每個 profile）。</param>
    public static string Line(IReadOnlyList<(string Name, double Ms)> stages, int fixedProfiles)
    {
        var total = stages.Sum(s => s.Ms);
        var parts = string.Join(" ", stages.Select(s => $"{s.Name}={Ms(s.Ms)}"));
        var verdict = fixedProfiles > 0 ? $"profiles fixed={fixedProfiles}, total limit not applied" : total <= TotalLimitMs ? "OK" : "OVER";
        return $"[Masterkey] timing: {parts} total={Ms(total)} (limit {TotalLimitMs:0}ms) {verdict}";
    }

    public static string ProfileLine(string profileId, double ms) =>
        $"[Masterkey] timing: profile {profileId} fixed in {Ms(ms)} (limit {ProfileLimitMs:0}ms) {(ms <= ProfileLimitMs ? "OK" : "OVER")}";

    private static string Ms(double ms) => ms.ToString("0.0", CultureInfo.InvariantCulture) + "ms";
}

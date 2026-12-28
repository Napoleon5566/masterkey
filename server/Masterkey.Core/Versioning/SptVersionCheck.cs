namespace Masterkey.Core.Versioning;

public enum VersionStatus { Ok, Unavailable, Unparseable, Mismatch }

public sealed record VersionResult(VersionStatus Status, string? Raw)
{
    public const string MinSupported = "4.1.3";
    public const string MaxSupported = "4.1.7";

    public string Log => Status switch
    {
        VersionStatus.Ok => $"[Masterkey] SPT {Raw} OK",
        VersionStatus.Unavailable => "MK-S006 SPT version check anomaly: version unavailable; continuing",
        VersionStatus.Unparseable => $"MK-S006 SPT version check anomaly: cannot parse '{Raw}'; continuing",
        _ => $"MK-S006 SPT version check anomaly: running {Raw} but only {MinSupported}-{MaxSupported} is supported; continuing",
    };
}

/// <summary>版本異常時只警告，注入照常進行，存檔才載得起來。</summary>
public static class SptVersionCheck
{
    public static VersionResult Evaluate(string? version)
    {
        if (string.IsNullOrWhiteSpace(version)) return new(VersionStatus.Unavailable, null);
        var core = version.Trim().Split('-', '+')[0];
        var parts = core.Split('.');
        var numeric = parts.Length == 3 && parts.All(p => p.Length > 0 && p.All(char.IsAsciiDigit));
        if (!numeric) return new(VersionStatus.Unparseable, version);
        return IsSupported(core) ? new(VersionStatus.Ok, core) : new(VersionStatus.Mismatch, version.Trim());
    }

    /// <summary>支援範圍含兩端；逐段以數字比較。</summary>
    private static bool IsSupported(string core) =>
        Version.TryParse(core, out var v) && v >= new Version(VersionResult.MinSupported) && v <= new Version(VersionResult.MaxSupported);
}

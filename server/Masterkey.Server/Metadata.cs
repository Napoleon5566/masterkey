using SPTarkov.Server.Core.Models.Spt.Mod;
using Range = SemanticVersioning.Range;
using Version = SemanticVersioning.Version;

namespace Masterkey.Server;

/// <summary>範圍涵蓋 4.1.x，比支援的 4.1.3～4.1.7 寬：SPT 的版本檢查是全有全無，不符時所有 server 模組都不載入。支援範圍外由 MK-S006 警告。</summary>
public record Metadata : IModMetadata
{
    public const string SptRange = ">=4.1.0 <4.2.0";
    public const string ModVersion = "1.1.0"; // = Directory.Build.props MasterkeyVersion（package_release.py 檢查）

    /// <summary>與 client plugin 的 GUID 相同（mod 發佈站會比對兩者；package_release.py 檢查）。</summary>
    public const string Guid = "com.napoleon5566.masterkey";

    public string ModGuid { get; init; } = Guid;
    public string Name { get; init; } = "Masterkey";
    public string Author { get; init; } = "masterkey-mod";
    public List<string>? Contributors { get; init; }
    public Version Version { get; init; } = new(ModVersion);
    public Range SptVersion { get; init; } = new(SptRange);
    public bool HasPrepatcher { get; init; }
    public List<string>? Incompatibilities { get; init; }
    public Dictionary<string, Range>? ModDependencies { get; init; }
    public string? Url { get; init; }
    public string License { get; init; } = "MIT";
}

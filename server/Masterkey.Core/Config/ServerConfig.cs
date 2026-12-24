namespace Masterkey.Core.Config;

// ServerConfig（02）：所有預設值集中在這裡。
public sealed record StatsConfig
{
    public double WeightKg { get; init; } = 1.4;
    public int Ergonomics { get; init; } = -30;
    public double RecoilPercent { get; init; } = -6;
    public double VelocityPercent { get; init; } = -12;
    public double ShotgunDispersionMultiplier { get; init; } = 1.15;
    public int Durability { get; init; } = 100;
}

public sealed record SlotRef(string ParentId, string SlotName);

public sealed record TraderConfig
{
    public bool Enabled { get; init; } = true;
    public string TraderId { get; init; } = ResearchIds.Peacekeeper;
    public int LoyaltyLevel { get; init; } = 3;
    public int Price { get; init; } = 320;
    public string Currency { get; init; } = "USD";
    public int StockPerRestock { get; init; } = -1;
}

public sealed record LocaleOverride(string? Name, string? ShortName, string? Description);

public sealed record FeedConfig
{
    public string EmptyReloadMode { get; init; } = "native870";
    public double PumpSeconds { get; init; } = 0.6;
    public double JamClearSeconds { get; init; } = 2.2;
    public double ShellSeconds { get; init; } = 0.55;
}

public sealed record SafetyConfig
{
    public int BackupKeep { get; init; } = 10;
    public bool MailOnDetach { get; init; } = true;
}

public sealed record ServerConfig
{
    public StatsConfig Stats { get; init; } = new();
    public IReadOnlyList<string> AmmoBlacklist { get; init; } = [];
    public IReadOnlyList<string> SlotBlacklist { get; init; } = [];
    public IReadOnlyList<SlotRef> SlotWhitelist { get; init; } = [];
    public TraderConfig Trader { get; init; } = new();
    public bool FleaAllow { get; init; }
    public IReadOnlyDictionary<string, LocaleOverride> LocaleOverrides { get; init; } = new Dictionary<string, LocaleOverride>();
    public FeedConfig Feed { get; init; } = new();
    public double ZeroDistanceM { get; init; } = 25;
    public SafetyConfig Safety { get; init; } = new();
    public bool UninstallEnabled { get; init; }
    public bool DebugVerbose { get; init; }
}

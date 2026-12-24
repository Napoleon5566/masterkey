using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Masterkey.Core.Config;

/// <summary>讀 JSONC；無效欄位用預設值並逐條警告。</summary>
public static partial class ConfigLoader
{
    public const string RelativePath = "config/config.jsonc";

    [GeneratedRegex("^[0-9a-f]{24}$")]
    private static partial Regex Hex24();

    public static (ServerConfig Config, List<Warning> Warnings) Load(string modDir)
    {
        var warnings = new List<Warning>();
        var path = Path.Combine(modDir, RelativePath);
        if (!File.Exists(path))
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, DefaultConfigText.Value);
                warnings.Add(new("MK-S013", Severity.Info, $"default config written to {path}"));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                warnings.Add(new("MK-S013", Severity.Warn, $"default config not written to {path}: {e.Message}; using defaults in memory"));
            }
            return (new ServerConfig(), warnings);
        }
        return Parse(File.ReadAllText(path), warnings);
    }

    public static (ServerConfig Config, List<Warning> Warnings) Parse(string text, List<Warning>? warnings = null)
    {
        warnings ??= [];
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(text, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (JsonException e)
        {
            var line = (e.LineNumber ?? 0) + 1;
            var col = (e.BytePositionInLine ?? 0) + 1;
            warnings.Add(new("MK-S012", Severity.Error, $"config parse error at line {line} col {col}; using all defaults"));
            return (new ServerConfig(), warnings);
        }
        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new("MK-S012", Severity.Error, "config parse error at line 1 col 1; using all defaults"));
                return (new ServerConfig(), warnings);
            }
            return (new Reader(doc.RootElement, warnings).Read(), warnings);
        }
    }

    private sealed class Reader(JsonElement root, List<Warning> warnings)
    {
        public ServerConfig Read()
        {
            var d = new ServerConfig();
            var s = Section("stats");
            var t = Section("trader");
            var f = Section("feed");
            var sf = Section("safety");
            return new ServerConfig
            {
                Stats = new StatsConfig
                {
                    WeightKg = Num(s, "stats.weightKg", d.Stats.WeightKg, v => v > 0 && v <= 10, "must be > 0"),
                    Ergonomics = Int(s, "stats.ergonomics", d.Stats.Ergonomics, -100, 0),
                    RecoilPercent = Num(s, "stats.recoilPercent", d.Stats.RecoilPercent, v => v is >= -50 and <= 50, "must be in [-50, 50]"),
                    VelocityPercent = Num(s, "stats.velocityPercent", d.Stats.VelocityPercent, v => v is >= -50 and <= 50, "must be in [-50, 50]"),
                    ShotgunDispersionMultiplier = Num(s, "stats.shotgunDispersionMultiplier", d.Stats.ShotgunDispersionMultiplier, v => v is >= 0.1 and <= 5, "must be in [0.1, 5]"),
                    Durability = Int(s, "stats.durability", d.Stats.Durability, 1, 1000),
                },
                AmmoBlacklist = HexList(root, "ammoBlacklist"),
                SlotBlacklist = HexList(root, "slotBlacklist"),
                SlotWhitelist = Whitelist(),
                Trader = new TraderConfig
                {
                    Enabled = Bool(t, "trader.enabled", d.Trader.Enabled),
                    TraderId = Hex(t, "trader.traderId", d.Trader.TraderId),
                    LoyaltyLevel = Int(t, "trader.loyaltyLevel", d.Trader.LoyaltyLevel, 1, 4),
                    Price = Int(t, "trader.price", d.Trader.Price, 1, 10_000_000),
                    Currency = Enum(t, "trader.currency", d.Trader.Currency, "RUB", "USD", "EUR"),
                    StockPerRestock = Stock(t, d.Trader.StockPerRestock),
                },
                FleaAllow = Bool(Section("flea"), "flea.allow", d.FleaAllow),
                LocaleOverrides = Locale(),
                Feed = new FeedConfig
                {
                    EmptyReloadMode = Enum(f, "feed.emptyReloadMode", d.Feed.EmptyReloadMode, "native870", "tubeThenPump"),
                    PumpSeconds = Num(f, "feed.pumpSeconds", d.Feed.PumpSeconds, v => v is >= 0.2 and <= 2, "must be in [0.2, 2]"),
                    JamClearSeconds = Num(f, "feed.jamClearSeconds", d.Feed.JamClearSeconds, v => v is >= 0.5 and <= 5, "must be in [0.5, 5]"),
                    ShellSeconds = Num(f, "feed.shellSeconds", d.Feed.ShellSeconds, v => v is >= 0.2 and <= 2, "must be in [0.2, 2]"),
                },
                ZeroDistanceM = Num(Section("firing"), "firing.zeroDistanceM", d.ZeroDistanceM, v => v is >= 5 and <= 100, "must be in [5, 100]"),
                Safety = new SafetyConfig
                {
                    BackupKeep = Int(sf, "safety.backupKeep", d.Safety.BackupKeep, 1, 100),
                    MailOnDetach = Bool(sf, "safety.mailOnDetach", d.Safety.MailOnDetach),
                },
                UninstallEnabled = Bool(Section("uninstall"), "uninstall.enabled", d.UninstallEnabled),
                DebugVerbose = Bool(Section("debug"), "debug.verbose", d.DebugVerbose),
            };
        }

        private JsonElement? Section(string name)
        {
            if (!root.TryGetProperty(name, out var e)) return null;
            if (e.ValueKind == JsonValueKind.Object) return e;
            Bad(name, e, "must be an object", "section defaults");
            return null;
        }

        private static JsonElement? Get(JsonElement? section, string path)
        {
            var key = path[(path.IndexOf('.') + 1)..];
            return section is { } o && o.TryGetProperty(key, out var e) ? e : null;
        }

        private void Bad(string path, JsonElement value, string rule, object dflt)
        {
            var d = dflt is double n ? n.ToString(CultureInfo.InvariantCulture) : dflt.ToString();
            warnings.Add(new("MK-S010", Severity.Warn, $"config.{path} invalid ({value.GetRawText()}): {rule}; using default {d}"));
        }

        private double Num(JsonElement? s, string path, double dflt, Func<double, bool> ok, string rule)
        {
            if (Get(s, path) is not { } e) return dflt;
            if (e.ValueKind == JsonValueKind.Number && e.TryGetDouble(out var v) && ok(v)) return v;
            Bad(path, e, rule, dflt);
            return dflt;
        }

        private int Int(JsonElement? s, string path, int dflt, int min, int max)
        {
            if (Get(s, path) is not { } e) return dflt;
            if (e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var v) && v >= min && v <= max) return v;
            Bad(path, e, $"must be an integer in [{min}, {max}]", dflt);
            return dflt;
        }

        private int Stock(JsonElement? s, int dflt)
        {
            const string path = "trader.stockPerRestock";
            if (Get(s, path) is not { } e) return dflt;
            if (e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var v) && (v == -1 || v is >= 1 and <= 999)) return v;
            Bad(path, e, "must be -1 or in [1, 999]", dflt);
            return dflt;
        }

        private bool Bool(JsonElement? s, string path, bool dflt)
        {
            if (Get(s, path) is not { } e) return dflt;
            if (e.ValueKind is JsonValueKind.True or JsonValueKind.False) return e.GetBoolean();
            Bad(path, e, "must be true or false", dflt);
            return dflt;
        }

        private string Enum(JsonElement? s, string path, string dflt, params string[] allowed)
        {
            if (Get(s, path) is not { } e) return dflt;
            if (e.ValueKind == JsonValueKind.String && allowed.Contains(e.GetString())) return e.GetString()!;
            Bad(path, e, $"must be one of {string.Join(", ", allowed)}", dflt);
            return dflt;
        }

        private string Hex(JsonElement? s, string path, string dflt)
        {
            if (Get(s, path) is not { } e) return dflt;
            if (e.ValueKind == JsonValueKind.String && Hex24().IsMatch(e.GetString()!)) return e.GetString()!;
            Bad(path, e, "must be a 24-digit lowercase hex id", dflt);
            return dflt;
        }

        private List<string> HexList(JsonElement o, string name)
        {
            var result = new List<string>();
            if (!o.TryGetProperty(name, out var arr)) return result;
            if (arr.ValueKind != JsonValueKind.Array)
            {
                Bad(name, arr, "must be an array", "[]");
                return result;
            }
            foreach (var e in arr.EnumerateArray())
            {
                if (e.ValueKind == JsonValueKind.String && Hex24().IsMatch(e.GetString()!)) result.Add(e.GetString()!);
                else Bad(name, e, "must be a 24-digit lowercase hex id", "entry ignored");
            }
            return result;
        }

        private List<SlotRef> Whitelist()
        {
            var result = new List<SlotRef>();
            if (!root.TryGetProperty("slotWhitelist", out var arr)) return result;
            if (arr.ValueKind != JsonValueKind.Array)
            {
                Bad("slotWhitelist", arr, "must be an array", "[]");
                return result;
            }
            foreach (var e in arr.EnumerateArray())
            {
                if (e.ValueKind == JsonValueKind.Object
                    && e.TryGetProperty("parentId", out var p) && p.ValueKind == JsonValueKind.String && Hex24().IsMatch(p.GetString()!)
                    && e.TryGetProperty("slotName", out var n) && n.ValueKind == JsonValueKind.String && n.GetString()!.Length > 0)
                    result.Add(new SlotRef(p.GetString()!, n.GetString()!));
                else Bad("slotWhitelist", e, "must be { parentId: hex24, slotName: non-empty }", "entry ignored");
            }
            return result;
        }

        private Dictionary<string, LocaleOverride> Locale()
        {
            var result = new Dictionary<string, LocaleOverride>();
            if (Get(Section("locale"), "locale.overrides") is not { } o) return result;
            if (o.ValueKind != JsonValueKind.Object)
            {
                Bad("locale.overrides", o, "must be an object", "{}");
                return result;
            }
            foreach (var lang in o.EnumerateObject())
            {
                if (lang.Value.ValueKind != JsonValueKind.Object)
                {
                    Bad($"locale.overrides.{lang.Name}", lang.Value, "must be an object", "entry ignored");
                    continue;
                }
                result[lang.Name] = new LocaleOverride(Str(lang.Value, "Name"), Str(lang.Value, "ShortName"), Str(lang.Value, "Description"));
            }
            return result;
        }

        private static string? Str(JsonElement o, string key) =>
            o.TryGetProperty(key, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
    }
}

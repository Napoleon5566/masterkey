using Masterkey.Core.Config;
using Xunit;

namespace Masterkey.Core.Tests;

public class ConfigLoaderTests
{
    private static string TempDir() => Directory.CreateTempSubdirectory("mk-config-").FullName;

    [Fact]
    public void Overrides_a_valid_value()
    {
        var (c, w) = ConfigLoader.Parse("""{ "stats": { "ergonomics": -25 } }""");
        Assert.Equal(-25, c.Stats.Ergonomics);
        Assert.Empty(w);
    }

    [Fact]
    public void Invalid_field_falls_back_with_the_exact_warning()
    {
        var (c, w) = ConfigLoader.Parse("""{ "stats": { "weightKg": -1, "ergonomics": -25 } }""");
        Assert.Equal(1.4, c.Stats.WeightKg);
        Assert.Equal(-25, c.Stats.Ergonomics);
        var m = Assert.Single(w);
        Assert.Equal("MK-S010 config.stats.weightKg invalid (-1): must be > 0; using default 1.4", m.ToString());
    }

    [Theory] // 邊界
    [InlineData("""{ "stats": { "weightKg": 10 } }""", 0)]
    [InlineData("""{ "stats": { "weightKg": 10.01 } }""", 1)]
    [InlineData("""{ "stats": { "weightKg": 0 } }""", 1)]
    [InlineData("""{ "stats": { "ergonomics": 1 } }""", 1)]
    [InlineData("""{ "stats": { "ergonomics": -30.5 } }""", 1)]
    [InlineData("""{ "stats": { "durability": 1001 } }""", 1)]
    [InlineData("""{ "stats": "x" }""", 1)]
    [InlineData("""{ "trader": { "currency": "BTC" } }""", 1)]
    [InlineData("""{ "trader": { "stockPerRestock": 0 } }""", 1)]
    [InlineData("""{ "trader": { "stockPerRestock": 999 } }""", 0)]
    [InlineData("""{ "feed": { "jamClearSeconds": 9 } }""", 1)]
    [InlineData("""{ "safety": { "backupKeep": 0 } }""", 1)]
    [InlineData("""{ "ammoBlacklist": ["xyz"] }""", 1)]
    [InlineData("""{ "slotWhitelist": [{ "parentId": "aaaaaaaaaaaaaaaaaaaaaaaa" }] }""", 1)]
    public void Boundaries(string text, int warnings) => Assert.Equal(warnings, ConfigLoader.Parse(text).Warnings.Count);

    [Fact]
    public void Bad_currency_uses_the_default()
    {
        var (c, _) = ConfigLoader.Parse("""{ "trader": { "currency": "BTC" } }""");
        Assert.Equal("USD", c.Trader.Currency);
    }

    [Fact]
    public void Syntax_error_uses_defaults_and_leaves_the_file_alone()
    {
        var dir = TempDir();
        var path = Path.Combine(dir, ConfigLoader.RelativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        const string bad = "{\n  \"stats\": {\n    oops\n}";
        File.WriteAllText(path, bad);
        var (c, w) = ConfigLoader.Load(dir);
        Assert.Equal(new ServerConfig().Stats, c.Stats);
        var m = Assert.Single(w);
        Assert.Equal("MK-S012", m.Code);
        Assert.Equal(Severity.Error, m.Severity);
        Assert.Contains("line 3 col", m.Message);
        Assert.Equal(bad, File.ReadAllText(path));
    }

    [Fact]
    public void Accepts_comments_and_trailing_commas()
    {
        var (c, w) = ConfigLoader.Parse("{ // c\n \"stats\": { /* x */ \"ergonomics\": -20, }, }");
        Assert.Equal(-20, c.Stats.Ergonomics);
        Assert.Empty(w);
    }

    [Fact]
    public void Missing_file_writes_a_commented_default()
    {
        var dir = TempDir();
        var (c, w) = ConfigLoader.Load(dir);
        Assert.Equal("MK-S013", Assert.Single(w).Code);
        var written = File.ReadAllText(Path.Combine(dir, ConfigLoader.RelativePath));
        Assert.Contains("//", written);
        var (again, w2) = ConfigLoader.Load(dir);
        Assert.Empty(w2);
        Assert.Equal(c.Stats, again.Stats);
        Assert.Equal(c.Trader, again.Trader);
        Assert.Equal(c.Feed, again.Feed);
    }

    [Fact]
    public void Default_text_matches_the_record_defaults()
    {
        var (c, w) = ConfigLoader.Parse(DefaultConfigText.Value);
        var d = new ServerConfig();
        Assert.Empty(w);
        Assert.Equal(d.Stats, c.Stats);
        Assert.Equal(d.Trader, c.Trader);
        Assert.Equal(d.Feed, c.Feed);
        Assert.Equal(d.Safety, c.Safety);
    }
}

using System.Text.Json;
using Masterkey.Core.Config;
using Masterkey.Core.Handshake;
using Xunit;

namespace Masterkey.Core.Tests;

/// <summary>server 的回應與握手協定的範例欄位一致。</summary>
public class HandshakeResponseTests
{
    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public void Matches_the_contract_example()
    {
        var root = Parse(HandshakeResponse.Build(true, new ServerConfig(), "1.0.0", 1.61));
        Assert.Equal(1, root.GetProperty("protocol").GetInt32());
        Assert.Equal("1.0.0", root.GetProperty("modVersion").GetString());
        Assert.True(root.GetProperty("injected").GetBoolean());
        Assert.False(root.GetProperty("uninstallMode").GetBoolean());
        Assert.Equal(ModIds.Masterkey, root.GetProperty("ids").GetProperty("masterkey").GetString());
        var feed = root.GetProperty("feed");
        Assert.Equal(3, feed.GetProperty("tubeCapacity").GetInt32());
        Assert.Equal(1, feed.GetProperty("chamberCapacity").GetInt32());
        Assert.Equal("native870", feed.GetProperty("emptyReloadMode").GetString());
        Assert.Equal(0.6, feed.GetProperty("pumpSeconds").GetDouble(), 3);
        Assert.Equal(2.2, feed.GetProperty("jamClearSeconds").GetDouble(), 3);
        Assert.Equal(0.55, feed.GetProperty("shellSeconds").GetDouble(), 3);
        var firing = root.GetProperty("firing");
        Assert.Equal(-12, firing.GetProperty("velocityPercent").GetDouble());
        Assert.Equal(1.15, firing.GetProperty("shotgunDispersionMultiplier").GetDouble(), 3);
        Assert.Equal(1.61, firing.GetProperty("shotgunDispersion").GetDouble(), 3); // client 以此覆寫原生的整數散布
        Assert.Equal(25, firing.GetProperty("zeroDistanceM").GetDouble(), 3);
        var decisions = root.GetProperty("decisions").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString());
        Assert.Equal(new Dictionary<string, string?>
        {
            ["DEC-02"] = "A", ["DEC-03"] = "c1", ["DEC-04"] = "B", ["DEC-05"] = "A", ["DEC-06"] = "B", ["DEC-08"] = "B",
        }, decisions);
    }

    [Fact]
    public void Reflects_injection_and_config()
    {
        var config = new ServerConfig
        {
            UninstallEnabled = true,
            Stats = new StatsConfig { VelocityPercent = -5, ShotgunDispersionMultiplier = 1.3 },
            Feed = new FeedConfig { EmptyReloadMode = "custom", PumpSeconds = 1.0, JamClearSeconds = 3.0, ShellSeconds = 0.4 },
        };
        var root = Parse(HandshakeResponse.Build(false, config, "0.1.0"));
        Assert.False(root.GetProperty("injected").GetBoolean());
        Assert.True(root.GetProperty("uninstallMode").GetBoolean());
        Assert.Equal(-5, root.GetProperty("firing").GetProperty("velocityPercent").GetDouble());
        Assert.Equal(1.3, root.GetProperty("firing").GetProperty("shotgunDispersionMultiplier").GetDouble(), 3);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("firing").GetProperty("shotgunDispersion").ValueKind); // 沒有注入就沒有值
        Assert.Equal("custom", root.GetProperty("feed").GetProperty("emptyReloadMode").GetString());
        Assert.Equal(1.0, root.GetProperty("feed").GetProperty("pumpSeconds").GetDouble(), 3);
        Assert.Equal(3.0, root.GetProperty("feed").GetProperty("jamClearSeconds").GetDouble(), 3);
        Assert.Equal(0.4, root.GetProperty("feed").GetProperty("shellSeconds").GetDouble(), 3);
    }

    [Fact]
    public void Route_is_the_documented_path() => Assert.Equal("/masterkey/v1/config", HandshakeResponse.Route);
}

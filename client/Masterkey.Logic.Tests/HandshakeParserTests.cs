using Masterkey.Logic.Framework;
using Xunit;

namespace Masterkey.Logic.Tests;

public class HandshakeParserTests
{
    // 握手協定的範例回應。
    internal const string Example = """
        {
          "protocol": 1,
          "modVersion": "1.0.0",
          "injected": true,
          "uninstallMode": false,
          "ids": { "masterkey": "6aed4529f2cde9ba49c8c848" },
          "feed": { "tubeCapacity": 3, "chamberCapacity": 1, "emptyReloadMode": "native870", "pumpSeconds": 0.6, "jamClearSeconds": 2.2, "shellSeconds": 0.55 },
          "firing": { "velocityPercent": -12, "shotgunDispersionMultiplier": 1.15, "shotgunDispersion": 1.61, "zeroDistanceM": 30 },
          "decisions": { "DEC-02": "A", "DEC-03": "c1", "DEC-04": "B", "DEC-05": "A", "DEC-06": "B", "DEC-08": "B" }
        }
        """;

    private static string With(string key, string value) =>
        System.Text.RegularExpressions.Regex.Replace(Example, $"\"{key}\": [^,\\n]+", $"\"{key}\": {value}");

    [Fact]
    public void ExampleIsReady()
    {
        var r = HandshakeParser.Parse(Example, "1.0.0");
        Assert.True(r.Ready, r.Detail);
        var c = r.Config!;
        Assert.Equal("6aed4529f2cde9ba49c8c848", c.MasterkeyId);
        Assert.Equal(3, c.TubeCapacity);
        Assert.Equal(1, c.ChamberCapacity);
        Assert.Equal("native870", c.EmptyReloadMode);
        Assert.Equal(0.6, c.PumpSeconds, 3);
        Assert.Equal(2.2, c.JamClearSeconds, 3);
        Assert.Equal(0.55, c.ShellSeconds, 3);
        Assert.Equal(-12, c.VelocityPercent);
        Assert.Equal(1.15, c.ShotgunDispersionMultiplier, 3);
        Assert.Equal(30, c.ZeroDistanceM, 3);
        Assert.Equal(1.61, c.ShotgunDispersion!.Value, 3);
        Assert.Equal("c1", c.Decisions["DEC-03"]);
        Assert.False(c.UninstallMode);
    }

    [Fact]
    public void OtherProtocolIsC002()
    {
        var r = HandshakeParser.Parse(With("protocol", "2"), "1.0.0");
        Assert.Equal("MK-C002", r.Code);
    }

    [Theory]
    [InlineData("\"2.0.0\"", "1.3.0", "MK-C002")]
    [InlineData("\"1.4.1\"", "1.3.0", null)]
    [InlineData("\"garbage\"", "1.3.0", "MK-C002")]
    public void MajorVersionMustMatch(string server, string client, string? code)
    {
        var r = HandshakeParser.Parse(With("modVersion", server), client);
        Assert.Equal(code, r.Code);
    }

    [Fact]
    public void NotInjectedIsC003()
    {
        var r = HandshakeParser.Parse(With("injected", "false"), "1.0.0");
        Assert.Equal("MK-C003", r.Code);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("[]")]
    [InlineData("{ \"protocol\": 1 }")]
    [InlineData("{ \"protocol\": \"one\", \"modVersion\": \"1.0.0\", \"injected\": true }")]
    public void MalformedResponseIsC002(string? json)
    {
        Assert.Equal("MK-C002", HandshakeParser.Parse(json, "1.0.0").Code);
    }

    [Theory]
    [InlineData("\"ABCDEF0123456789abcdef01\"")]
    [InlineData("\"6aed4529f2cde9ba49c8c84\"")]
    [InlineData("\"\"")]
    public void MasterkeyIdMustBe24LowercaseHex(string id)
    {
        var json = Example.Replace("\"6aed4529f2cde9ba49c8c848\"", id);
        Assert.Equal("MK-C002", HandshakeParser.Parse(json, "1.0.0").Code);
    }

    [Theory]
    [InlineData("1.0.0", 1)]
    [InlineData("4.1.3+aab4874c", 4)]
    [InlineData("1.0.0-beta", 1)]
    [InlineData("1.0", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void MajorParsesSemver(string? version, int? major)
    {
        Assert.Equal(major, HandshakeParser.Major(version));
    }
}

// feed 計時器缺少時用預設值
public class HandshakeFeedTimerDefaultsTests
{
    [Fact]
    public void MissingTimersUseTheDefaults()
    {
        const string old = """
            {
              "protocol": 1, "modVersion": "1.0.0", "injected": true,
              "ids": { "masterkey": "6aed4529f2cde9ba49c8c848" },
              "feed": { "tubeCapacity": 3, "chamberCapacity": 1, "emptyReloadMode": "native870" }
            }
            """;
        var c = HandshakeParser.Parse(old, "1.0.0").Config!;
        Assert.Equal(0.6, c.PumpSeconds, 3);
        Assert.Equal(2.2, c.JamClearSeconds, 3);
        Assert.Equal(0.55, c.ShellSeconds, 3);
        Assert.Equal(25, c.ZeroDistanceM, 3);
        Assert.Null(c.ShotgunDispersion); // 舊 server：不覆寫原生散布
    }

    [Theory] // 沒有注入時 server 送 null；非正值不採用
    [InlineData("null")]
    [InlineData("0")]
    [InlineData("-1")]
    public void UnusableDispersionIsIgnored(string value)
    {
        var json = HandshakeParserTests.Example.Replace("\"shotgunDispersion\": 1.61", $"\"shotgunDispersion\": {value}");
        Assert.Null(HandshakeParser.Parse(json, "1.0.0").Config!.ShotgunDispersion);
    }
}

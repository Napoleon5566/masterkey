using Masterkey.Logic.Framework;
using Xunit;

namespace Masterkey.Logic.Tests;

public class VersionGateTests
{
    [Theory]
    [InlineData("4.1.3", "4.1.3")]
    [InlineData("4.1.3+aab4874c", "4.1.3")]
    [InlineData("4.1.4", "4.1.4")]
    [InlineData("4.1.6", "4.1.6")]
    [InlineData("4.1.7", "4.1.7")]
    [InlineData("4.1.7+c75b9041", "4.1.7")]
    public void SupportedSptIsOk(string version, string expected)
    {
        var r = VersionGateLogic.Evaluate(40743, version);
        Assert.Equal(GateKind.Ok, r.Kind);
        Assert.Null(r.Code);
        Assert.Equal(expected, r.SptVersion);
    }

    [Theory]
    [InlineData("4.1.0")]
    [InlineData("4.1.2")]
    [InlineData("4.1.8")]
    [InlineData("4.1.10")] // 數字比較，不是字串比較
    [InlineData("4.1.30")]
    [InlineData("4.1.99999999999")]
    [InlineData("4.0.5")]
    [InlineData("4.2.0")]
    [InlineData("4.2.5")]
    [InlineData("5.0.0")]
    public void OtherSptIsMismatch(string version)
    {
        var r = VersionGateLogic.Evaluate(40743, version);
        Assert.Equal(GateKind.SptMismatch, r.Kind);
        Assert.Equal("MK-C005", r.Code);
        Assert.Equal($"Masterkey disabled: unsupported SPT version {version} (requires 4.1.3-4.1.7)", r.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("4.1")]
    [InlineData("4.1.x")]
    public void UnparsableSptIsUnknown(string? version)
    {
        var r = VersionGateLogic.Evaluate(40743, version);
        Assert.Equal(GateKind.SptUnknown, r.Kind);
        Assert.Equal("MK-C005", r.Code);
        Assert.Equal("Masterkey disabled: unsupported SPT version unknown (requires 4.1.3-4.1.7)", r.Message);
    }

    // build 先檢查
    [Theory]
    [InlineData(40000, "4.1.3")]
    [InlineData(40000, "4.1.8")]
    [InlineData(40000, null)]
    public void WrongBuildWinsOverSpt(int build, string? version)
    {
        var r = VersionGateLogic.Evaluate(build, version);
        Assert.Equal(GateKind.BuildMismatch, r.Kind);
        Assert.Equal("MK-C001", r.Code);
        Assert.Equal("Masterkey disabled: unsupported game build 40000 (requires 40743)", r.Message);
    }

    [Fact]
    public void UnknownBuildIsMismatch()
    {
        var r = VersionGateLogic.Evaluate(null, "4.1.3");
        Assert.Equal("MK-C001", r.Code);
        Assert.Contains("build unknown", r.Message);
    }
}

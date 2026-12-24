using Masterkey.Logic.Framework;
using Xunit;

namespace Masterkey.Logic.Tests;

public class VersionGateTests
{
    [Theory]
    [InlineData("5.0.0")]
    [InlineData("5.0.0+aab4874c")]
    public void SupportedSptIsOk(string version)
    {
        var r = VersionGateLogic.Evaluate(48982, version);
        Assert.Equal(GateKind.Ok, r.Kind);
        Assert.Null(r.Code);
        Assert.Equal("5.0.0", r.SptVersion);
    }

    [Theory]
    [InlineData("4.1.6")]
    [InlineData("4.1.2")]
    [InlineData("4.1.0")]
    [InlineData("4.2.0")]
    public void OtherSptIsMismatch(string version)
    {
        var r = VersionGateLogic.Evaluate(48982, version);
        Assert.Equal(GateKind.SptMismatch, r.Kind);
        Assert.Equal("MK-C005", r.Code);
        Assert.Equal($"Masterkey disabled: unsupported SPT version {version} (requires 5.0.0)", r.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("4.1")]
    [InlineData("4.1.x")]
    public void UnparsableSptIsUnknown(string? version)
    {
        var r = VersionGateLogic.Evaluate(48982, version);
        Assert.Equal(GateKind.SptUnknown, r.Kind);
        Assert.Equal("MK-C005", r.Code);
        Assert.Equal("Masterkey disabled: unsupported SPT version unknown (requires 5.0.0)", r.Message);
    }

    // build 先檢查
    [Theory]
    [InlineData(40000, "5.0.0")]
    [InlineData(40000, "4.1.6")]
    [InlineData(40000, null)]
    public void WrongBuildWinsOverSpt(int build, string? version)
    {
        var r = VersionGateLogic.Evaluate(build, version);
        Assert.Equal(GateKind.BuildMismatch, r.Kind);
        Assert.Equal("MK-C001", r.Code);
        Assert.Equal("Masterkey disabled: unsupported game build 40000 (requires 48982)", r.Message);
    }

    [Fact]
    public void UnknownBuildIsMismatch()
    {
        var r = VersionGateLogic.Evaluate(null, "5.0.0");
        Assert.Equal("MK-C001", r.Code);
        Assert.Contains("build unknown", r.Message);
    }
}

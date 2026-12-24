using Masterkey.Logic.Framework;
using Xunit;

namespace Masterkey.Logic.Tests;

public class HandshakeRunnerTests
{
    private const string Ready = """
        { "protocol": 1, "modVersion": "0.1.0", "injected": true, "ids": { "masterkey": "6aed4529f2cde9ba49c8c848" } }
        """;

    // SPT 對不存在的 route 的回應（server SptHttpListener.cs:224；GetBodyResponseData.cs:8-16）
    private const string Unhandled = """{"err":404,"errmsg":"UNHANDLED RESPONSE: /masterkey/v1/config","data":null}""";

    private sealed class Clock
    {
        public readonly List<double> Waits = new();
        public Task Delay(double seconds) { Waits.Add(seconds); return Task.CompletedTask; }
    }

    [Fact]
    public async Task MissingRouteRetriesThreeTimesThenC004()
    {
        var clock = new Clock();
        var attempts = 0;
        var r = await HandshakeRunner.RunAsync(() => { attempts++; return Task.FromResult(Unhandled); }, clock.Delay, "0.1.0");
        Assert.Equal(4, attempts);
        Assert.Equal(new[] { 1.0, 2.0, 4.0 }, clock.Waits);
        Assert.Equal("MK-C004", r.Code);
        Assert.Equal(Texts.Unreachable, r.Notice);
        Assert.Contains("UNHANDLED RESPONSE", r.Detail);
    }

    [Fact]
    public async Task ConnectionErrorsAlsoRetryThenC004()
    {
        var clock = new Clock();
        var attempts = 0;
        var r = await HandshakeRunner.RunAsync(() => { attempts++; throw new HttpRequestException("refused"); }, clock.Delay, "0.1.0");
        Assert.Equal(4, attempts);
        Assert.Equal(new[] { 1.0, 2.0, 4.0 }, clock.Waits);
        Assert.Equal("MK-C004", r.Code);
        Assert.Contains("refused", r.Detail);
    }

    [Fact]
    public async Task RecoversWhenALaterAttemptAnswers()
    {
        var clock = new Clock();
        var attempts = 0;
        var r = await HandshakeRunner.RunAsync(() => Task.FromResult(++attempts < 3 ? Unhandled : Ready), clock.Delay, "0.1.0");
        Assert.True(r.Ready, r.Detail);
        Assert.Equal(3, attempts);
        Assert.Equal(new[] { 1.0, 2.0 }, clock.Waits);
    }

    [Fact]
    public async Task VersionMismatchIsNotRetried()
    {
        var clock = new Clock();
        var attempts = 0;
        var body = Ready.Replace("\"0.1.0\"", "\"2.0.0\"");
        var r = await HandshakeRunner.RunAsync(() => { attempts++; return Task.FromResult(body); }, clock.Delay, "0.1.0");
        Assert.Equal(1, attempts);
        Assert.Empty(clock.Waits);
        Assert.Equal("MK-C002", r.Code);
        Assert.Equal("Masterkey disabled: server/client mod version mismatch (server 2.0.0, client 0.1.0)", r.Notice);
    }

    [Fact]
    public async Task NotInjectedIsNotRetried()
    {
        var attempts = 0;
        var r = await HandshakeRunner.RunAsync(() => { attempts++; return Task.FromResult(Ready.Replace("true", "false")); }, new Clock().Delay, "0.1.0");
        Assert.Equal(1, attempts);
        Assert.Equal("MK-C003", r.Code);
        Assert.Equal(Texts.NotInjected, r.Notice);
    }

    [Theory]
    [InlineData(Unhandled, true)]
    [InlineData("""{"err":"HTTPNotFound","errmsg":"x","data":null}""", true)]
    [InlineData("""{"err":0,"errmsg":null,"data":{}}""", false)]
    [InlineData(Ready, false)]
    [InlineData("not json", false)]
    public void RecognisesSptErrorEnvelopes(string body, bool expected)
    {
        Assert.Equal(expected, HandshakeRunner.IsSptError(body, out _));
    }
}

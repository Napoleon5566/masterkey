using Masterkey.Logic.Framework;
using Xunit;

namespace Masterkey.Logic.Tests;

/// <summary>版本守門不通過時，啟動流程不碰任何其他介面。</summary>
public class StartupSequenceTests
{
    private sealed class Versions(int? build, string? spt) : IVersionSource
    {
        public int? ClientBuild() => build;
        public string? SptVersion() => spt;
    }

    private sealed class Locator : ITargetLocator
    {
        public int Calls;
        public Dictionary<GroupId, IList<string>> Result = GroupStateMachine.Order.ToDictionary(g => g, _ => (IList<string>)new List<string>());
        public IDictionary<GroupId, IList<string>> ResolveAll() { Calls++; return Result; }
    }

    private sealed class Applier : IPatchApplier
    {
        public readonly List<GroupId> Applied = new();
        public void Apply(GroupId group) => Applied.Add(group);
    }

    private sealed class Handshake(HandshakeResult result) : IHandshake
    {
        public int Calls;
        public void Begin(Action<HandshakeConfig> onReady, Action<HandshakeResult> onFail)
        {
            Calls++;
            if (result.Ready) onReady(result.Config!); else onFail(result);
        }
    }

    private sealed class Notify : INotify
    {
        public readonly List<(string Code, string Message)> Shown = new();
        public void OnMainMenu(string code, string message) => Shown.Add((code, message));
    }

    private sealed class Log : ILog
    {
        public readonly List<string> Lines = new();
        public void Info(string message) => Lines.Add("I " + message);
        public void Warn(string code, string message) => Lines.Add($"W {code} {message}");
        public void Error(string code, string message) => Lines.Add($"E {code} {message}");
    }

    private static readonly HandshakeConfig Config = new() { Protocol = 1, ModVersion = "0.1.0", Injected = true, MasterkeyId = "6aed4529f2cde9ba49c8c848" };

    private sealed record Run(StartupSequence Sequence, Locator Locator, Applier Applier, Handshake Handshake, Notify Notify, Log Log);

    private static Run Start(int? build, string? spt, HandshakeResult? handshake = null, Action<Locator>? setup = null)
    {
        var locator = new Locator();
        setup?.Invoke(locator);
        var applier = new Applier();
        var hs = new Handshake(handshake ?? HandshakeResult.Ok(Config));
        var notify = new Notify();
        var log = new Log();
        var seq = new StartupSequence(new GroupStateMachine(), new Versions(build, spt), locator, applier, hs, notify, log);
        seq.Run();
        return new Run(seq, locator, applier, hs, notify, log);
    }

    [Fact]
    public void UnsupportedSptTouchesNothing()
    {
        var r = Start(40743, "4.1.8");
        Assert.Equal(0, r.Locator.Calls);
        Assert.Empty(r.Applier.Applied);
        Assert.Equal(0, r.Handshake.Calls);
        Assert.All(GroupStateMachine.Order, g => Assert.Equal(GroupState.Disabled, r.Sequence.Groups[g]));
        Assert.Equal(new[] { ("MK-C005", "Masterkey disabled: unsupported SPT version 4.1.8 (requires 4.1.3-4.1.7)") }, r.Notify.Shown);
    }

    // 對照組：版本相符時正常套用
    [Theory]
    [InlineData("4.1.3+aab4874c", "4.1.3")]
    [InlineData("4.1.7", "4.1.7")]
    public void SupportedSptResolvesShakesHandsAndApplies(string version, string shown)
    {
        var r = Start(40743, version);
        Assert.Equal(1, r.Locator.Calls);
        Assert.Equal(1, r.Handshake.Calls);
        Assert.Equal(GroupStateMachine.Order, r.Applier.Applied);
        Assert.Empty(r.Notify.Shown);
        Assert.Equal("I client build 40743 OK", r.Log.Lines[0]);
        Assert.Equal($"I SPT {shown} OK", r.Log.Lines[1]);
        Assert.Contains("I patch groups: Core=On Feed=On Firing=On Animation=On Hud=On", r.Log.Lines);
        Assert.Equal("ready", r.Sequence.HandshakeOutcome);
    }

    [Fact]
    public void BuildAndSptWrongReportsOnlyTheBuild()
    {
        var r = Start(40000, "4.1.8");
        Assert.Equal(0, r.Locator.Calls);
        Assert.Equal(0, r.Handshake.Calls);
        Assert.Empty(r.Applier.Applied);
        Assert.Single(r.Notify.Shown);
        Assert.Equal("MK-C001", r.Notify.Shown[0].Code);
        Assert.DoesNotContain(r.Log.Lines, l => l.Contains("MK-C005"));
    }

    // 握手失敗不套用任何群組，通知一次
    [Theory]
    [InlineData("MK-C002")]
    [InlineData("MK-C003")]
    [InlineData("MK-C004")]
    public void FailedHandshakeAppliesNothing(string code)
    {
        var r = Start(40743, "4.1.3", HandshakeResult.Fail(code, "detail"));
        Assert.Empty(r.Applier.Applied);
        Assert.Single(r.Notify.Shown);
        Assert.Equal(code, r.Notify.Shown[0].Code);
        Assert.Equal(code, r.Sequence.HandshakeOutcome);
        Assert.Contains(r.Log.Lines, l => l.StartsWith($"E {code} handshake failed: detail"));
    }

    // 缺目標的群組在套用後記錄並通知
    [Fact]
    public void MissingFiringTargetIsLoggedAndNotified()
    {
        var r = Start(40743, "4.1.3", setup: l => l.Result[GroupId.Firing] = new List<string> { "LauncherFire" });
        Assert.DoesNotContain(GroupId.Firing, r.Applier.Applied);
        Assert.Contains("W MK-C010 Firing: target not found: LauncherFire", r.Log.Lines);
        Assert.Contains("I patch groups: Core=On Feed=On Firing=Off(MK-C010) Animation=On Hud=On", r.Log.Lines);
        Assert.Equal(new[] { ("MK-C010", Texts.ShootingMissing) }, r.Notify.Shown);
    }

    // Retry handshake 只允許在 Failed 狀態下執行
    [Fact]
    public void RetryOnlyAfterAFailure()
    {
        var failed = Start(40743, "4.1.3", HandshakeResult.Fail("MK-C004", "down"));
        Assert.True(failed.Sequence.RetryHandshake());
        Assert.Equal(2, failed.Handshake.Calls);

        var ready = Start(40743, "4.1.3");
        Assert.False(ready.Sequence.RetryHandshake());
        Assert.Equal(1, ready.Handshake.Calls);

        var gated = Start(40743, "4.1.8");
        Assert.False(gated.Sequence.RetryHandshake());
        Assert.Equal(0, gated.Handshake.Calls);
    }

    [Fact]
    public void GroupsTheLocatorDidNotMentionCountAsResolved()
    {
        var r = Start(40743, "4.1.3", setup: l => l.Result = new Dictionary<GroupId, IList<string>>());
        Assert.Equal(GroupStateMachine.Order, r.Applier.Applied);
    }
}

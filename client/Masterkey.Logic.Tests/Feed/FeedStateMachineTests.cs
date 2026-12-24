using System.Collections.Generic;
using System.Linq;
using Masterkey.Logic.Feed;
using Xunit;

namespace Masterkey.Logic.Tests.Feed;

/// <summary>供彈狀態機單元測試。共用測資：B1、B2（鹿彈）、S1（獨頭）、F1（箭形），設定 {Tube:3, Chamber:1, tubeThenPump}。</summary>
public class FeedStateMachineTests
{
    internal static readonly Round B1 = new("b1", "B"), B2 = new("b2", "B"), S1 = new("s1", "S"), F1 = new("f1", "F"), S2 = new("s2", "S"), S3 = new("s3", "S");
    internal static readonly FeedConfig TubeThenPump = FeedConfig.Default with { Mode = EmptyReloadMode.TubeThenPump };
    internal static readonly FeedConfig Native = FeedConfig.Default;

    internal static FeedStateMachine M(ChamberSlot chamber, params Round[] tube) => new(TubeThenPump, FeedState.Create(chamber, tube));

    internal static FeedStateMachine MN(ChamberSlot chamber, params Round[] tube) => new(Native, FeedState.Create(chamber, tube));

    /// <summary>依序送出事件，回傳每一步的效果。</summary>
    internal static List<IReadOnlyList<Effect>> Run(FeedStateMachine m, params FeedEvent[] events) => events.Select(e => m.Handle(e).Actions).ToList();

    internal static IEnumerable<Round> Fired(IEnumerable<IReadOnlyList<Effect>> steps) => steps.SelectMany(s => s).OfType<Fire>().Select(f => f.Round);

    internal static void AssertState(FeedStateMachine m, ChamberSlot chamber, Round[] tube, FeedAction action)
    {
        Assert.Equal(chamber, m.State.Chamber);
        Assert.Equal(tube, m.State.Tube);
        Assert.Equal(action, m.State.Action);
    }

    private static readonly FeedEvent Trigger = new TriggerPressed(), Reload = new ReloadPressed(), Sprint = new SprintStarted(), Out = new SwitchOut(),
        Check = new CheckChamberPressed(), Timeout = new AnimTimeout(), Commit = new PumpCommitted(false), CommitFail = new PumpCommitted(true);

    private static ShellInserted Shell(Round r, bool more = true) => new(r, more);

    // ---- US-009-01 ----

    [Fact] // T1、T5
    public void FireThenPumpFeedsTheTopRound()
    {
        var m = M(ChamberSlot.Live(B1), S1, F1);
        var steps = Run(m, Trigger, Commit);
        Assert.Contains(new Fire(B1), steps[0]);
        Assert.Contains(new StartPumpAnim(), steps[0]);
        Assert.Contains(new EjectCasing("B"), steps[1]);
        AssertState(m, ChamberSlot.Live(F1), new[] { S1 }, FeedAction.Idle);
    }

    [Fact] // T1：擊發後膛為 Spent 並寫回
    public void FiringPersistsTheSpentChamber()
    {
        var m = M(ChamberSlot.Live(B1));
        var fx = m.Handle(Trigger).Actions;
        Assert.Contains(new PersistChamber(), fx);
        Assert.Equal(ChamberSlot.Spent(B1), m.State.Chamber);
        Assert.Equal(new Pumping(false, null), m.State.Action);
    }

    [Fact]
    public void LastRoundLeavesTheChamberEmpty()
    {
        var m = M(ChamberSlot.Live(B1));
        Run(m, Trigger, Commit);
        AssertState(m, ChamberSlot.Empty, new Round[0], FeedAction.Idle);
    }

    [Fact] // T6、T2
    public void InterruptedPumpIsFinishedByTheTrigger()
    {
        var m = M(ChamberSlot.Live(B1), S1);
        var steps = Run(m, Trigger, Sprint);
        AssertState(m, ChamberSlot.Spent(B1), new[] { S1 }, FeedAction.Idle);
        steps.AddRange(Run(m, Trigger, Commit));
        Assert.Equal(new[] { B1 }, Fired(steps));
        Assert.Contains(new EjectCasing("B"), steps[3]);
        AssertState(m, ChamberSlot.Live(S1), new Round[0], FeedAction.Idle);
    }

    [Fact] // T3
    public void EmptyChamberWithRoundsPumps()
    {
        var m = M(ChamberSlot.Empty, S1);
        var steps = Run(m, Trigger, Commit);
        Assert.Empty(Fired(steps));
        Assert.Equal(new Effect[] { new StartPumpAnim() }, steps[0]);
        Assert.DoesNotContain(steps[1], fx => fx is EjectCasing);
        AssertState(m, ChamberSlot.Live(S1), new Round[0], FeedAction.Idle);
    }

    [Fact] // T4
    public void EmptyGunOnlyClicks()
    {
        var m = M(ChamberSlot.Empty);
        var before = m.State;
        Assert.Equal(new Effect[] { new DryClick() }, m.Handle(Trigger).Actions);
        Assert.Equal(before, m.State);
    }

    [Fact] // T6
    public void SwitchingOutStopsThePump()
    {
        var m = M(ChamberSlot.Live(B1), S1);
        Run(m, Trigger, Out);
        AssertState(m, ChamberSlot.Spent(B1), new[] { S1 }, FeedAction.Idle);
    }

    [Fact] // T6：再按裝填也中斷泵動
    public void ReloadInterruptsThePump()
    {
        var m = M(ChamberSlot.Live(B1), S1);
        Run(m, Trigger, Reload);
        AssertState(m, ChamberSlot.Spent(B1), new[] { S1 }, FeedAction.Idle);
    }

    [Fact]
    public void AnimTimeoutCommitsLikeANormalPump()
    {
        var a = M(ChamberSlot.Live(B1), S1, F1);
        var b = M(ChamberSlot.Live(B1), S1, F1);
        a.Handle(Trigger);
        b.Handle(Trigger);
        var timeout = a.Handle(Timeout).Actions;
        var commit = b.Handle(Commit).Actions;
        Assert.Equal(new LogAnimTimeout(), timeout[0]);
        Assert.Equal(commit, timeout.Skip(1));
        Assert.Equal(b.State.Chamber, a.State.Chamber);
        Assert.Equal(b.State.Tube, a.State.Tube);
        Assert.Equal(b.State.Action, a.State.Action);
    }

    [Fact]
    public void TriggerDuringPumpIsIgnored()
    {
        var m = M(ChamberSlot.Live(B1), S1);
        m.Handle(Trigger);
        var before = m.State;
        Assert.Empty(m.Handle(Trigger).Actions);
        Assert.Empty(m.Handle(Trigger).Actions);
        Assert.Equal(before, m.State);
        var steps = Run(m, Commit);
        Assert.Empty(Fired(steps)); // 泵動完成後不會自動擊發
        Assert.Equal(FeedAction.Idle, m.State.Action);
    }

    // ---- US-009-02 ----

    [Fact] // T7、T8
    public void ReloadsThreeAndStops()
    {
        var m = M(ChamberSlot.Live(B1));
        var steps = Run(m, Reload, Shell(S1), Shell(S2));
        Assert.Equal(new Effect[] { new StartShellAnim() }, steps[0]);
        Assert.Contains(new StartShellAnim(), steps[2]);
        var last = m.Handle(Shell(S3)).Actions;
        Assert.DoesNotContain(last, fx => fx is StartShellAnim);
        Assert.Contains(new PersistTube(), last);
        AssertState(m, ChamberSlot.Live(B1), new[] { S1, S2, S3 }, FeedAction.Idle);
    }

    [Fact] // T9
    public void TriggerStopsAfterTheCurrentShell()
    {
        var m = M(ChamberSlot.Live(B1));
        var steps = Run(m, Reload, Shell(S1), Trigger, Shell(S2));
        Assert.Empty(Fired(steps));
        Assert.DoesNotContain(steps[3], fx => fx is StartShellAnim);
        AssertState(m, ChamberSlot.Live(B1), new[] { S1, S2 }, FeedAction.Idle);
    }

    [Theory] // T9：衝刺、再按裝填也一樣
    [InlineData(true)]
    [InlineData(false)]
    public void SprintOrReloadStopsAfterTheCurrentShell(bool sprint)
    {
        var m = M(ChamberSlot.Live(B1));
        Run(m, Reload, sprint ? Sprint : Reload, Shell(S1));
        AssertState(m, ChamberSlot.Live(B1), new[] { S1 }, FeedAction.Idle);
    }

    [Fact] // T10
    public void SwitchingOutStopsTheReloadAtOnce()
    {
        var m = M(ChamberSlot.Live(B1));
        var steps = Run(m, Reload, Shell(S1), Out);
        Assert.Contains(new StopReloadAnim(), steps[2]);
        AssertState(m, ChamberSlot.Live(B1), new[] { S1 }, FeedAction.Idle);
        Assert.Empty(m.Handle(Shell(S2)).Actions); // 之後才到的事件不計入
        Assert.Equal(new[] { S1 }, m.State.Tube);
    }

    [Fact] // T18
    public void FullGunGivesTheNativeHint()
    {
        var m = M(ChamberSlot.Live(B1), S1, S2, S3);
        Assert.Equal(new Effect[] { new NativeFullHint() }, m.Handle(Reload).Actions);
        Assert.Equal(FeedAction.Idle, m.State.Action);
    }

    [Fact] // 身上的彈用完時裝填結束
    public void RunningOutOfAmmoEndsTheReload()
    {
        var m = M(ChamberSlot.Live(B1));
        var steps = Run(m, Reload, Shell(S1, more: false));
        Assert.DoesNotContain(steps[1], fx => fx is StartShellAnim);
        AssertState(m, ChamberSlot.Live(B1), new[] { S1 }, FeedAction.Idle);
    }

    [Fact] // T11
    public void TubeThenPumpPumpsAfterTheReload()
    {
        var m = M(ChamberSlot.Spent(B1));
        var steps = Run(m, Reload, Shell(S1, more: false));
        Assert.Contains(new StartPumpAnim(), steps[1]);
        Assert.Equal(new Pumping(false, null), m.State.Action);
        var commit = m.Handle(Commit).Actions;
        Assert.Contains(new EjectCasing("B"), commit);
        AssertState(m, ChamberSlot.Live(S1), new Round[0], FeedAction.Idle);
    }

    [Fact] // T11 的條件：膛已有彈時不自動泵動
    public void NoAutoPumpWhenTheChamberIsLive()
    {
        var m = M(ChamberSlot.Live(B1));
        var steps = Run(m, Reload, Shell(S1, more: false));
        Assert.DoesNotContain(steps[1], fx => fx is StartPumpAnim);
        Assert.Equal(FeedAction.Idle, m.State.Action);
    }

    // ---- US-009-03 ----

    [Fact]
    public void MixedLoadComesOutLastInFirstOut()
    {
        var m = M(ChamberSlot.Empty);
        Run(m, Reload, Shell(B1), Shell(S1), Shell(F1, more: false), Commit);
        AssertState(m, ChamberSlot.Live(F1), new[] { B1, S1 }, FeedAction.Idle);
        var steps = Run(m, Trigger, Commit, Trigger, Commit, Trigger, Commit);
        Assert.Equal(new[] { F1, S1, B1 }, Fired(steps));
    }

    [Fact]
    public void MixedStateFiresInOrder()
    {
        var m = M(ChamberSlot.Live(S1), B1, F1);
        var steps = Run(m, Trigger, Commit, Trigger, Commit, Trigger, Commit);
        Assert.Equal(new[] { S1, F1, B1 }, Fired(steps));
    }

    [Fact] // native870，膛空時第一發入膛（原生 Prepare 的行為），其餘進彈倉
    public void Native870ChambersTheFirstShell()
    {
        var m = MN(ChamberSlot.Empty);
        var steps = Run(m, Reload, Shell(B1), Shell(S1, more: false));
        Assert.Contains(new PersistChamber(), steps[1]);
        Assert.Contains(new PersistTube(), steps[2]);
        Assert.DoesNotContain(steps[2], fx => fx is StartPumpAnim);
        AssertState(m, ChamberSlot.Live(B1), new[] { S1 }, FeedAction.Idle);
    }

    [Fact] // native870：膛空、彈倉已滿時仍可裝一發進膛，之後才算滿
    public void Native870FillsTheChamberWhenTheTubeIsFull()
    {
        var m = MN(ChamberSlot.Empty, S1, S2, S3);
        var steps = Run(m, Reload, Shell(B1));
        Assert.Equal(new Effect[] { new StartShellAnim() }, steps[0]);
        Assert.DoesNotContain(steps[1], fx => fx is StartShellAnim);
        AssertState(m, ChamberSlot.Live(B1), new[] { S1, S2, S3 }, FeedAction.Idle);
        Assert.Equal(new Effect[] { new NativeFullHint() }, m.Handle(Reload).Actions);
    }

    [Fact] // native870：膛為 Spent（泵動被中斷）時只裝彈倉，不自動泵動；之後扣扳機泵動（T2）
    public void Native870KeepsTheSpentCasing()
    {
        var m = MN(ChamberSlot.Spent(B1));
        Run(m, Reload, Shell(S1, more: false));
        AssertState(m, ChamberSlot.Spent(B1), new[] { S1 }, FeedAction.Idle);
        Run(m, Trigger, Commit);
        AssertState(m, ChamberSlot.Live(S1), new Round[0], FeedAction.Idle);
    }

    [Fact] // tubeThenPump：膛空、彈倉已滿時不能再裝（T18）
    public void TubeThenPumpWithAFullTubeGivesTheHint()
    {
        var m = M(ChamberSlot.Empty, S1, S2, S3);
        Assert.Equal(new Effect[] { new NativeFullHint() }, m.Handle(Reload).Actions);
    }

    // ---- US-009-04 ----

    [Fact] // T12、T15
    public void MisfireIsClearedByAPump()
    {
        var m = M(ChamberSlot.Live(B1), S1);
        var steps = Run(m, new FireResult(FireOutcome.Misfire));
        Assert.Equal(new Effect[] { new DryClick() }, steps[0]);
        AssertState(m, ChamberSlot.Live(B1), new[] { S1 }, new Malfunction(MalfunctionKind.Misfire));
        steps.AddRange(Run(m, Trigger, Commit));
        Assert.Empty(Fired(steps));
        Assert.Contains(new StartPumpAnim(), steps[1]);
        Assert.Contains(new DiscardUnfired(B1), steps[2]);
        Assert.DoesNotContain(steps[2], fx => fx is EjectCasing);
        AssertState(m, ChamberSlot.Live(S1), new Round[0], FeedAction.Idle);
    }

    [Fact] // T13、T15
    public void FeedFailureNeedsAnotherPump()
    {
        var m = M(ChamberSlot.Live(B1), S1);
        m.Handle(Trigger);
        var first = m.Handle(CommitFail).Actions;
        Assert.Contains(new PersistChamber(), first);
        Assert.DoesNotContain(first, fx => fx is PersistTube);
        AssertState(m, ChamberSlot.Empty, new[] { S1 }, new Malfunction(MalfunctionKind.FeedFailure));
        Run(m, Trigger, Commit);
        AssertState(m, ChamberSlot.Live(S1), new Round[0], FeedAction.Idle);
    }

    [Fact] // T14、T17、T5
    public void JamIsClearedByALongPump()
    {
        var m = M(ChamberSlot.Live(B1), S1);
        var steps = Run(m, new FireResult(FireOutcome.Jam), Trigger, Trigger, Commit);
        Assert.Equal(new Effect[] { new DryClick() }, steps[0]);
        Assert.Equal(new Effect[] { new StartLongPumpAnim() }, steps[1]);
        Assert.Empty(steps[2]);
        Assert.Contains(new DiscardUnfired(B1), steps[3]);
        Assert.DoesNotContain(steps[3], fx => fx is EjectCasing);
        Assert.Empty(Fired(steps));
        AssertState(m, ChamberSlot.Live(S1), new Round[0], FeedAction.Idle);
    }

    [Theory] // T6，長泵動被中斷時維持卡彈
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void InterruptedLongPumpKeepsTheJam(int how)
    {
        var m = M(ChamberSlot.Live(B1), S1);
        Run(m, new FireResult(FireOutcome.Jam), Trigger, how == 0 ? Out : how == 1 ? Sprint : Reload);
        AssertState(m, ChamberSlot.Live(B1), new[] { S1 }, new Malfunction(MalfunctionKind.Jam));
        Assert.False(m.State.PendingDiscard);
        Assert.Equal(new Effect[] { new StartLongPumpAnim() }, m.Handle(Trigger).Actions);
    }

    [Fact]
    public void LongPumpTimeoutCommits()
    {
        var m = M(ChamberSlot.Live(B1));
        Run(m, new FireResult(FireOutcome.Jam), Trigger);
        var fx = m.Handle(Timeout).Actions;
        Assert.Equal(new LogAnimTimeout(), fx[0]);
        Assert.Contains(new DiscardUnfired(B1), fx);
        AssertState(m, ChamberSlot.Empty, new Round[0], FeedAction.Idle);
    }

    [Theory] // 排除啞彈、卡彈的泵動也判定供彈失敗
    [InlineData(FireOutcome.Jam)]
    [InlineData(FireOutcome.Misfire)]
    public void ClearingPumpCanFailToFeed(FireOutcome outcome)
    {
        var m = M(ChamberSlot.Live(B1), S1);
        Run(m, new FireResult(outcome), Trigger);
        var first = m.Handle(CommitFail).Actions;
        Assert.Contains(new DiscardUnfired(B1), first);
        Assert.Contains(new PersistChamber(), first);
        AssertState(m, ChamberSlot.Empty, new[] { S1 }, new Malfunction(MalfunctionKind.FeedFailure));
        Run(m, Trigger);
        var second = m.Handle(Commit).Actions;
        Assert.DoesNotContain(second, fx => fx is DiscardUnfired);
        AssertState(m, ChamberSlot.Live(S1), new Round[0], FeedAction.Idle);
    }

    [Theory] // T19
    [InlineData(FireOutcome.Jam, MalfunctionKind.Jam)]
    [InlineData(FireOutcome.Misfire, MalfunctionKind.Misfire)]
    public void CheckChamberShowsTheKind(FireOutcome outcome, MalfunctionKind kind)
    {
        var m = M(ChamberSlot.Live(B1), S1);
        m.Handle(new FireResult(outcome));
        var before = m.State;
        Assert.Equal(new Effect[] { new ShowMalfunctionKind(kind) }, m.Handle(Check).Actions);
        Assert.Equal(before, m.State);
    }

    [Fact] // 故障中按裝填、衝刺、切出都不改變故障（只有扳機能排除）
    public void MalfunctionIgnoresOtherInput()
    {
        var m = M(ChamberSlot.Live(B1), S1);
        m.Handle(new FireResult(FireOutcome.Misfire));
        var before = m.State;
        foreach (var e in new[] { Reload, Sprint, Out, Commit })
            Assert.Empty(m.Handle(e).Actions);
        Assert.Equal(before, m.State);
    }

    [Fact] // Idle 時檢查彈膛交給原生，狀態機不輸出效果
    public void CheckChamberWhenHealthyDoesNothing()
    {
        var m = M(ChamberSlot.Live(B1));
        Assert.Empty(m.Handle(Check).Actions);
    }

    [Fact] // 純函式語意
    public void SameStateAndEventGiveTheSameOutput()
    {
        var s = FeedState.Create(ChamberSlot.Live(B1), new[] { S1, F1 });
        var a = FeedStateMachine.Step(TubeThenPump, s, Trigger);
        var b = FeedStateMachine.Step(TubeThenPump, s, Trigger);
        Assert.Equal(a.Actions, b.Actions);
        Assert.Equal(a.State.Chamber, b.State.Chamber);
        Assert.Equal(a.State.Tube, b.State.Tube);
        Assert.Equal(new[] { S1, F1 }, s.Tube); // 輸入狀態不被修改
    }

    [Theory]
    [InlineData("tubeThenPump", EmptyReloadMode.TubeThenPump)]
    [InlineData("native870", EmptyReloadMode.Native870)]
    [InlineData("", EmptyReloadMode.Native870)]
    [InlineData(null, EmptyReloadMode.Native870)]
    public void ParsesTheReloadMode(string? value, EmptyReloadMode expected) => Assert.Equal(expected, FeedConfig.ParseMode(value));
}

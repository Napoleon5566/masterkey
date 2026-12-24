using System.Collections.Generic;
using System.Linq;
using Masterkey.Logic.Feed;
using Xunit;
using static Masterkey.Logic.Tests.Feed.FeedStateMachineTests;

namespace Masterkey.Logic.Tests.Feed;

/// <summary>保存映射：格子 0 = CHAMBER，1～3 = TUBE BOTTOM、MID、TOP。</summary>
public class FeedMappingTests
{
    private static SlotContent? C(Round? r, int count = 1) => r == null ? null : new SlotContent(r, count);

    private static FeedStateMachine Loaded(params Round?[] slots)
    {
        var load = FeedMapping.Load(slots.Select(r => C(r)).ToList(), TubeThenPump);
        Assert.Empty(load.Warnings);
        return new FeedStateMachine(TubeThenPump, load.State);
    }

    private static readonly FeedEvent Trigger = new TriggerPressed(), Commit = new PumpCommitted(false);

    [Fact]
    public void SlotsMapBottomToTop()
    {
        var m = Loaded(null, B1, S1, F1);
        Assert.Equal(ChamberSlot.Empty, m.State.Chamber);
        Assert.Equal(new[] { B1, S1, F1 }, m.State.Tube);
        var steps = Run(m, Trigger, Commit, Trigger, Commit, Trigger, Commit, Trigger);
        Assert.Equal(new[] { F1, S1, B1 }, Fired(steps));
    }

    [Fact]
    public void GapsAreSkippedAndClosedOnSave()
    {
        var m = Loaded(null, B1, null, F1);
        Assert.Equal(new[] { B1, F1 }, m.State.Tube);
        Run(m, Trigger, Commit);
        Assert.Equal(ChamberSlot.Live(F1), m.State.Chamber);
        Run(m, new ReloadPressed(), new ShellInserted(S1, false));
        Assert.Equal(new Round?[] { F1, B1, S1, null }, FeedMapping.Layout(m.State));
        Assert.Equal(S1, m.State.Tube[^1]); // 下一發是 S
    }

    [Fact] // Spent 不保存
    public void SpentIsSavedAsEmpty()
    {
        var spent = FeedState.Create(ChamberSlot.Spent(B1), new[] { S1 });
        var layout = FeedMapping.Layout(spent);
        Assert.Equal(new Round?[] { null, S1, null, null }, layout);
        var back = FeedMapping.Load(layout.Select(r => C(r)).ToList(), TubeThenPump).State;
        Assert.Equal(ChamberSlot.Empty, back.Chamber);
        Assert.Equal(new[] { S1 }, back.Tube);
    }

    [Fact] // Malfunction 不保存：載入時是無故障的 Idle
    public void MalfunctionIsNotSaved()
    {
        var jammed = FeedState.Create(ChamberSlot.Live(B1), new Round[0]) with { Action = new Malfunction(MalfunctionKind.Jam) };
        var back = FeedMapping.Load(FeedMapping.Layout(jammed).Select(r => C(r)).ToList(), TubeThenPump).State;
        Assert.Equal(FeedAction.Idle, back.Action);
        Assert.Equal(ChamberSlot.Live(B1), back.Chamber);
    }

    [Fact]
    public void AStackInOneSlotCountsAsOne()
    {
        var load = FeedMapping.Load(new[] { C(B1), C(S1, 2), null, null }, TubeThenPump);
        Assert.Equal(new[] { S1 }, load.State.Tube);
        Assert.Contains(load.Warnings, w => w.Contains("slot 1 holds 2"));
    }

    [Fact] // 超過容量時截斷並警告
    public void OverCapacityIsTruncated()
    {
        var load = FeedMapping.Load(new[] { null, C(B1), C(S1), C(F1) }, TubeThenPump with { TubeCapacity = 2 });
        Assert.Equal(new[] { B1, S1 }, load.State.Tube);
        Assert.Single(load.Warnings);
    }

    [Fact]
    public void RoundTripKeepsLiveContents()
    {
        var s = FeedState.Create(ChamberSlot.Live(S1), new[] { B1, F1 });
        var back = FeedMapping.Load(FeedMapping.Layout(s).Select(r => C(r)).ToList(), TubeThenPump).State;
        Assert.Equal(s.Chamber, back.Chamber);
        Assert.Equal(s.Tube, back.Tube);
    }

    // ---- Plan ----

    [Fact] // 泵動：TOP 那發搬進 CHAMBER（擊發的那發已由原生移出）
    public void PumpMovesTheTopRoundIntoTheChamber()
    {
        var ops = FeedMapping.Plan(new Round?[] { null, S1, F1, null }, new Round?[] { F1, S1, null, null });
        Assert.Equal(new SlotOp[] { new MoveOp(2, 0, F1) }, ops);
    }

    [Fact] // 排除啞彈：膛內那發移出，TOP 那發搬進膛
    public void DiscardThenFeed()
    {
        var ops = FeedMapping.Plan(new Round?[] { B1, S1, null, null }, new Round?[] { S1, null, null, null });
        Assert.Equal(new SlotOp[] { new RemoveOp(0, B1), new MoveOp(1, 0, S1) }, ops);
    }

    [Fact] // 補空隙：TOP 那發往下搬
    public void GapIsClosed()
    {
        var ops = FeedMapping.Plan(new Round?[] { F1, B1, null, S1 }, new Round?[] { F1, B1, S1, null });
        Assert.Equal(new SlotOp[] { new MoveOp(3, 2, S1) }, ops);
    }

    [Fact] // 裝填：新彈放進下一個空格
    public void NewShellIsAdded()
    {
        var ops = FeedMapping.Plan(new Round?[] { F1, B1, null, null }, new Round?[] { F1, B1, S1, null });
        Assert.Equal(new SlotOp[] { new AddOp(2, S1) }, ops);
    }

    [Fact] // 同時有搬移與補入：搬到空格的先做
    public void MovesBeforeAdds()
    {
        var ops = FeedMapping.Plan(new Round?[] { null, B1, null, S1 }, new Round?[] { S1, B1, F1, null })!;
        Assert.Equal(new SlotOp[] { new MoveOp(3, 0, S1), new AddOp(2, F1) }, ops);
    }

    [Fact]
    public void NothingToDo() =>
        Assert.Empty(FeedMapping.Plan(new Round?[] { F1, B1, null, null }, new Round?[] { F1, B1, null, null })!);

    [Fact] // 兩發互換位置無法只靠搬到空格完成：回傳 null，由 bridge 以 MK-C040 重建
    public void ASwapCannotBePlanned() =>
        Assert.Null(FeedMapping.Plan(new Round?[] { null, B1, S1, F1 }, new Round?[] { null, S1, B1, F1 }));

    [Fact] // 每一步執行後，格子內容正好等於目標
    public void PlanReachesTheTargetForEveryTransitionOfAFullCycle()
    {
        var m = Loaded(null, B1, S1, F1);
        var slots = FeedMapping.Layout(m.State).ToArray();
        var events = new FeedEvent[] { Trigger, Commit, Trigger, Commit, new ReloadPressed(), new ShellInserted(S2, true), new ShellInserted(B2, false), Trigger, Commit, Trigger, Commit };
        foreach (var e in events)
        {
            m.Handle(e);
            var target = FeedMapping.Layout(m.State);
            var ops = FeedMapping.Plan(slots, target);
            Assert.NotNull(ops);
            foreach (var op in ops!)
            {
                switch (op)
                {
                    case RemoveOp r: Assert.Equal(r.Round, slots[r.Slot]); slots[r.Slot] = null; break;
                    case MoveOp mv: Assert.Null(slots[mv.To]); slots[mv.To] = slots[mv.From]; slots[mv.From] = null; break;
                    case AddOp a: Assert.Null(slots[a.Slot]); slots[a.Slot] = a.Round; break;
                }
            }
            Assert.Equal(target, slots);
        }
    }
}

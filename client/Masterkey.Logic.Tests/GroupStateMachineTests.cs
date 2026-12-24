using Masterkey.Logic.Framework;
using Xunit;

namespace Masterkey.Logic.Tests;

public class GroupStateMachineTests
{
    private static GroupStateMachine Resolved(params GroupId[] missing)
    {
        var m = new GroupStateMachine();
        foreach (var g in GroupStateMachine.Order)
            m.SetResolved(g, missing.Contains(g) ? new[] { $"{g}:target" } : Array.Empty<string>());
        return m;
    }

    [Fact]
    public void AllResolvedTurnsAllOn()
    {
        var m = Resolved();
        m.Apply(_ => { });
        Assert.All(GroupStateMachine.Order, g => Assert.Equal(GroupState.On, m[g]));
        Assert.Equal("Core=On Feed=On Firing=On Animation=On Hud=On", m.Summary());
        Assert.Null(m.NoticeCode());
        Assert.True(m.CanUseMasterkey());
    }

    [Fact]
    public void MissingAnimationLeavesTheRestOn()
    {
        var m = Resolved(GroupId.Animation);
        m.Apply(_ => { });
        Assert.Equal(GroupState.Missing, m[GroupId.Animation]);
        foreach (var g in new[] { GroupId.Core, GroupId.Feed, GroupId.Firing, GroupId.Hud }) Assert.Equal(GroupState.On, m[g]);
        Assert.Equal("MK-C012", m.NoticeCode());
        Assert.True(m.CanUseMasterkey());
    }

    [Fact]
    public void MissingHudOnlyAffectsHud()
    {
        var m = Resolved(GroupId.Hud);
        m.Apply(_ => { });
        Assert.Equal(GroupState.Missing, m[GroupId.Hud]);
        foreach (var g in new[] { GroupId.Core, GroupId.Feed, GroupId.Firing, GroupId.Animation }) Assert.Equal(GroupState.On, m[g]);
        Assert.Null(m.NoticeCode()); // MK-C013 只記錄，不通知
        Assert.Contains("Hud=Off(MK-C013)", m.Summary());
    }

    [Fact]
    public void MissingFiringIsReportedAndBlocksTheSwitch()
    {
        var m = Resolved(GroupId.Firing);
        m.Apply(_ => { });
        Assert.Equal("Core=On Feed=On Firing=Off(MK-C010) Animation=On Hud=On", m.Summary());
        Assert.Equal("MK-C010", m.NoticeCode());
        Assert.False(m.CanUseMasterkey());
    }

    [Fact]
    public void MissingCoreBlocksEveryOtherGroup()
    {
        var m = Resolved(GroupId.Core);
        m.Apply(_ => { });
        Assert.Equal(GroupState.Missing, m[GroupId.Core]);
        foreach (var g in new[] { GroupId.Feed, GroupId.Firing, GroupId.Animation, GroupId.Hud }) Assert.Equal(GroupState.Blocked, m[g]);
        Assert.Equal("MK-C011", m.NoticeCode());
    }

    [Fact]
    public void MissingFeedBlocksItsDependents()
    {
        var m = Resolved(GroupId.Feed);
        m.Apply(_ => { });
        Assert.Equal(GroupState.On, m[GroupId.Core]);
        Assert.Equal(GroupState.Missing, m[GroupId.Feed]);
        foreach (var g in new[] { GroupId.Firing, GroupId.Animation, GroupId.Hud }) Assert.Equal(GroupState.Blocked, m[g]);
        Assert.Equal("MK-C010", m.NoticeCode());
        Assert.False(m.CanUseMasterkey());
    }

    [Fact]
    public void ApplyExceptionMarksTheGroupMissingAndBlocksDependents()
    {
        var m = Resolved();
        var boom = new InvalidOperationException("patch failed");
        m.Apply(g => { if (g == GroupId.Feed) throw boom; });
        Assert.Equal(GroupState.Missing, m[GroupId.Feed]);
        Assert.Same(boom, m.LastError(GroupId.Feed));
        Assert.Equal(GroupState.Blocked, m[GroupId.Firing]);
    }

    [Fact]
    public void ApplyIsCalledInDependencyOrder()
    {
        var m = Resolved();
        var calls = new List<GroupId>();
        m.Apply(calls.Add);
        Assert.Equal(GroupStateMachine.Order, calls);
    }

    [Fact]
    public void FaultedNeverReturnsToOn()
    {
        var m = Resolved();
        m.Apply(_ => { });
        Assert.True(m.MarkFaulted(GroupId.Feed, new Exception("runtime")));
        Assert.False(m.IsOn(GroupId.Feed));
        Assert.Equal(GroupState.Faulted, m[GroupId.Feed]);
        m.Apply(_ => { });
        m.SetResolved(GroupId.Feed, Array.Empty<string>());
        Assert.Equal(GroupState.Faulted, m[GroupId.Feed]);
        Assert.False(m.CanUseMasterkey());
    }

    [Fact]
    public void OnlyAnOnGroupCanFault()
    {
        var m = Resolved(GroupId.Hud);
        m.Apply(_ => { });
        Assert.False(m.MarkFaulted(GroupId.Hud, new Exception()));
        Assert.Equal(GroupState.Missing, m[GroupId.Hud]);
    }

    [Fact]
    public void DisableAllSkipsResolveAndApply()
    {
        var m = new GroupStateMachine();
        m.DisableAll();
        m.SetResolved(GroupId.Core, Array.Empty<string>());
        var applied = 0;
        m.Apply(_ => applied++);
        Assert.Equal(0, applied);
        Assert.All(GroupStateMachine.Order, g => Assert.Equal(GroupState.Disabled, m[g]));
        Assert.Null(m.NoticeCode());
    }
}

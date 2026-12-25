using Masterkey.Logic.Framework;
using Xunit;

namespace Masterkey.Logic.Tests;

public class ReportScheduleTests
{
    [Fact]
    public void NothingIsWrittenBeforeTheHandshakeEnds()
    {
        var schedule = new ReportSchedule();
        Assert.False(schedule.Due(0, null, 0));
        Assert.False(schedule.Due(30, null, 0));
    }

    [Fact]
    public void HandshakeResultIsWrittenOnceRightAway()
    {
        var schedule = new ReportSchedule();
        Assert.True(schedule.Due(1, "ready", 0));
        Assert.False(schedule.Due(2, "ready", 0));
        Assert.False(schedule.Due(60, "ready", 0));
    }

    [Fact]
    public void ChangedHandshakeResultIsWrittenEvenInsideTheWindow()
    {
        var schedule = new ReportSchedule();
        Assert.True(schedule.Due(1, "MK-C004", 1));
        Assert.True(schedule.Due(2, "ready", 1));
    }

    [Fact]
    public void ProblemsInsideTheWindowAreMergedIntoOneWrite()
    {
        var schedule = new ReportSchedule();
        Assert.True(schedule.Due(0, "ready", 0));
        Assert.False(schedule.Due(3, "ready", 1));
        Assert.False(schedule.Due(9.9, "ready", 4));
        Assert.True(schedule.Due(10, "ready", 4));
        Assert.False(schedule.Due(11, "ready", 4));
    }

    [Fact]
    public void FirstProblemAfterAQuietPeriodIsWrittenRightAway()
    {
        var schedule = new ReportSchedule();
        Assert.True(schedule.Due(0, "ready", 0));
        Assert.True(schedule.Due(50, "ready", 1));
    }

    [Fact]
    public void ProblemsBeforeTheHandshakeAreWrittenToo()
    {
        // 版本不符時不會握手，報告仍要記下警告。
        var schedule = new ReportSchedule();
        Assert.True(schedule.Due(0, null, 2));
        Assert.True(schedule.Due(1, "MK-C004", 3));
        Assert.False(schedule.Due(5, "MK-C004", 3));
    }
}

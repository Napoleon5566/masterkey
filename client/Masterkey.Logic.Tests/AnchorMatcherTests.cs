using Masterkey.Logic.Framework;
using Xunit;

namespace Masterkey.Logic.Tests;

public class AnchorMatcherTests
{
    private static AnchorCandidate C(string name, bool confirmed = true) => new(name, confirmed);

    [Fact]
    public void OneConfirmedCandidateIsFound()
    {
        var pick = AnchorMatcher.Pick(new[] { C("A.Idling.ToggleLauncher") }, requiresConfirmation: true);
        Assert.True(pick.Found);
        Assert.Equal(0, pick.Index);
    }

    [Fact]
    public void TwoMatchingCandidatesAreMissingAndListed()
    {
        var pick = AnchorMatcher.Pick(new[] { C("A.Idling.ToggleLauncher"), C("A.Other.ToggleLauncher") }, requiresConfirmation: true);
        Assert.False(pick.Found);
        Assert.Contains("A.Idling.ToggleLauncher", pick.Reason);
        Assert.Contains("A.Other.ToggleLauncher", pick.Reason);
        Assert.Contains("ambiguous", pick.Reason);
    }

    [Fact]
    public void ConfirmationNarrowsTheCandidates()
    {
        var pick = AnchorMatcher.Pick(new[] { C("A.Wrong", confirmed: false), C("A.Right") }, requiresConfirmation: true);
        Assert.True(pick.Found);
        Assert.Equal(1, pick.Index);
    }

    [Fact]
    public void NoCandidateIsMissing()
    {
        var pick = AnchorMatcher.Pick(Array.Empty<AnchorCandidate>(), requiresConfirmation: false);
        Assert.False(pick.Found);
        Assert.Contains("no method", pick.Reason);
    }

    [Fact]
    public void SignatureWithoutConfirmationIsMissing()
    {
        var pick = AnchorMatcher.Pick(new[] { C("A.Moved", confirmed: false) }, requiresConfirmation: true);
        Assert.False(pick.Found);
        Assert.Contains("IL anchors do not", pick.Reason);
    }

    [Fact]
    public void WithoutConfirmationTwoSignaturesAreStillAmbiguous()
    {
        Assert.False(AnchorMatcher.Pick(new[] { C("A.X", false), C("A.Y", false) }, requiresConfirmation: false).Found);
    }

    [Theory]
    [InlineData("Firing:LauncherFire", GroupId.Firing, "LauncherFire", true)]
    [InlineData(" Firing : LauncherFire ", GroupId.Firing, "LauncherFire", true)]
    [InlineData("Feed:LauncherFire", GroupId.Firing, "LauncherFire", false)]
    [InlineData("Firing", GroupId.Firing, "LauncherFire", false)]
    [InlineData("", GroupId.Firing, "LauncherFire", false)]
    [InlineData(null, GroupId.Firing, "LauncherFire", false)]
    public void SimulatedMissingSetting(string? setting, GroupId group, string name, bool expected)
    {
        Assert.Equal(expected, AnchorMatcher.IsSimulatedMissing(setting, group, name));
    }
}

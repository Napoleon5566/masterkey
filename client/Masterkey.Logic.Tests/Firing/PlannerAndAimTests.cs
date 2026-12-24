using Masterkey.Logic.Firing;
using Xunit;

namespace Masterkey.Logic.Tests.Firing;

/// <summary>PelletPlanner（預期值）與 AimSolver。</summary>
public class PelletPlannerTests
{
    private static ShotParams P(int count = 8, double speed = 400, double velocity = -12, double recoil = 100, double stock = 1) =>
        new("tpl", count, speed, velocity, recoil, stock);

    [Fact]
    public void BuckshotKeepsItsPelletCount() => Assert.Equal(8, PelletPlanner.Plan(P(8)).Pellets);

    [Fact]
    public void SlugIsOnePellet() => Assert.Equal(1, PelletPlanner.Plan(P(1)).Pellets);

    [Fact]
    public void ZeroPelletsBecomeOneWithAWarning()
    {
        var plan = PelletPlanner.Plan(P(0));
        Assert.Equal(1, plan.Pellets);
        Assert.Contains(plan.Warnings, w => w.StartsWith("MK-C050"));
    }

    [Fact]
    public void TooManyPelletsAreClamped()
    {
        var plan = PelletPlanner.Plan(P(100));
        Assert.Equal(64, plan.Pellets);
        Assert.Contains(plan.Warnings, w => w.StartsWith("MK-C050"));
    }

    [Fact]
    public void NormalCountHasNoWarning() => Assert.Empty(PelletPlanner.Plan(P(8)).Warnings);

    [Fact]
    public void VelocityIsAppliedOnce() => Assert.Equal(352.0, PelletPlanner.Plan(P(speed: 400, velocity: -12)).Speed, 3);

    [Fact] // 初速無效 → 啞彈、MK-C052
    public void BadSpeedAbortsTheShot()
    {
        var plan = PelletPlanner.Plan(P(speed: 0));
        Assert.True(plan.Abort);
        Assert.Contains(plan.Warnings, w => w.StartsWith("MK-C052"));
    }

    [Fact]
    public void RecoilScalesWithTheStock()
    {
        Assert.Equal(80, PelletPlanner.Plan(P(recoil: 100, stock: 0.8)).Recoil, 6);
        Assert.Equal(100, PelletPlanner.Plan(P(recoil: 100, stock: 1.0)).Recoil, 6);
    }
}

public class AimSolverTests
{
    [Fact] // 槍口在視線下方 6 cm，歸零 25 m，目標 5 m → 下方 4.8 cm
    public void ConvergingShotIsLowBeforeTheZero() =>
        Assert.Equal(0.048, AimSolver.DropBelowSight(0.06, 25, 5), 6);

    [Fact]
    public void ShotCrossesTheSightLineAtTheZero()
    {
        Assert.Equal(0, AimSolver.DropBelowSight(0.06, 25, 25), 9);
        Assert.True(AimSolver.DropBelowSight(0.06, 25, 50) < 0); // 歸零距離之後在視線上方
    }

    [Fact] // 幾何與 DropBelowSight 一致：沿方向前進 5 m 時，與視線的高度差
    public void DirectionPointsAtTheZeroPoint()
    {
        var sight = new Vec3(0, 0.06, 0);
        var muzzle = new Vec3(0, 0, 0);
        var aim = AimSolver.AimPoint(sight, new Vec3(0, 0, 1), 25);
        Assert.Equal(new Vec3(0, 0.06, 25), aim);
        var dir = AimSolver.Direction(muzzle, aim);
        var at5 = muzzle + dir * (5 / dir.Z);
        Assert.Equal(0.06 - AimSolver.DropBelowSight(0.06, 25, 5), at5.Y, 6);
    }

    [Theory] // 歸零距離 5～100 m
    [InlineData(1, 5)]
    [InlineData(25, 25)]
    [InlineData(500, 100)]
    public void ZeroDistanceIsClamped(double given, double used) => Assert.Equal(used, AimSolver.ClampZero(given));

    [Fact] // 實測 25 m 偏低，部分來自下墜。獨頭彈 325.6 m/s 飛 25 m 下墜 0.5 × 9.81 × (25 / 325.6)² ≈ 2.89 cm
    public void GravityLiftMatchesTheDropAtTheZero() =>
        Assert.Equal(0.5 * 9.81 * (25 / 325.6) * (25 / 325.6), AimSolver.GravityLift(25, 325.6, 9.81), 9);

    [Fact] // 瞄準點往上抬下墜量，彈丸在歸零距離回到視線上
    public void AimPointIsRaisedByTheGravityLift()
    {
        var aim = AimSolver.AimPoint(new Vec3(0, 0.06, 0), new Vec3(0, 0, 1), 25, 325.6, 9.81);
        Assert.Equal(0.06 + AimSolver.GravityLift(25, 325.6, 9.81), aim.Y, 9);
        Assert.Equal(25, aim.Z, 9);
    }

    [Theory] // 速度或重力不合理時不補償
    [InlineData(0, 9.81)]
    [InlineData(-5, 9.81)]
    [InlineData(325.6, 0)]
    public void NoLiftWithoutUsableSpeedOrGravity(double speed, double gravity) =>
        Assert.Equal(0, AimSolver.GravityLift(25, speed, gravity));
}

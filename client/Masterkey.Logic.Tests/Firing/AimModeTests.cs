using Masterkey.Logic.Firing;
using Xunit;

namespace Masterkey.Logic.Tests.Firing;

/// <summary>瞄準方式（Aim.Mode）。</summary>
public class AimModeTests
{
    [Fact] // 預設 M203 時照原生（Masterkey 自己的 mod_aim_camera），MainSight 才改收主槍瞄具
    public void OnlyMainSightModeSwapsInTheMainGunSights()
    {
        Assert.False(AimSights.UseMainSights(AimMode.M203, true, true, true));
        Assert.True(AimSights.UseMainSights(AimMode.MainSight, true, true, true));
        Assert.False(AimSights.UseMainSights(AimMode.MainSight, false, true, true)); // 拿主槍時本來就是主槍瞄具
        Assert.False(AimSights.UseMainSights(AimMode.MainSight, true, false, true)); // 其他玩家、AI
        Assert.False(AimSights.UseMainSights(AimMode.MainSight, true, true, false)); // 原版 M203
    }

    [Fact]
    public void TheDefaultIsM203() => Assert.Equal(AimMode.M203, default(AimMode));
}

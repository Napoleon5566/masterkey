using System.Collections.Generic;

namespace Masterkey.Logic.Firing
{
    /// <summary>ShotParams 中射擊前就能決定的部分（彈丸方向由原生產生）。</summary>
    public sealed record ShotParams(string AmmoTpl, int ProjectileCount, double InitialSpeed, double VelocityPercent, double RecoilBase, double StockRecoilModifier);

    /// <summary>
    /// ShotPlan。彈丸由原生 <c>CreateMultiProjectileShot</c> 依 <c>ammo.ProjectileCount</c> 產生，
    /// 初速由原生以 ghost weapon 的 Velocity（= server 的 velocityPercent）套用一次，
    /// 所以這裡算的是「預期值」：寫進 Verbose log，供遊戲內實測比對。
    /// </summary>
    public sealed record ShotPlan(int Pellets, double Speed, double Recoil, bool Abort, IReadOnlyList<string> Warnings);

    /// <summary>純函式。</summary>
    public static class PelletPlanner
    {
        public const int MaxPellets = 64;

        public static ShotPlan Plan(ShotParams p)
        {
            var warnings = new List<string>();
            var count = p.ProjectileCount;
            // <1 視為 1；>64 夾到 64；兩者都記錄 MK-C050。
            if (count < 1)
            {
                warnings.Add($"MK-C050 {p.AmmoTpl}: projectile count {count}; using 1");
                count = 1;
            }
            else if (count > MaxPellets)
            {
                warnings.Add($"MK-C050 {p.AmmoTpl}: projectile count {count}; using {MaxPellets}");
                count = MaxPellets;
            }
            // 初速 ≤ 0 是資料損壞，這發改為啞彈並記錄 MK-C052。
            var abort = p.InitialSpeed <= 0;
            if (abort) warnings.Add($"MK-C052 {p.AmmoTpl}: initial speed {p.InitialSpeed}; treated as a misfire");
            var speed = p.InitialSpeed * (1 + p.VelocityPercent / 100.0);   // 只套用一次
            var recoil = p.RecoilBase * p.StockRecoilModifier;
            return new ShotPlan(count, speed, recoil, abort, warnings);
        }
    }
}

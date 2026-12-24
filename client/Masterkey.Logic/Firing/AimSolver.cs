namespace Masterkey.Logic.Firing
{
    /// <summary>
    /// Masterkey 對主槍瞄具歸零。彈丸從 Masterkey 槍口射向「主槍視線在歸零距離上的點」，
    /// 所以槍口在視線下方 h 時，彈道在距離 d 處位於視線下方 h × (1 − d / 歸零距離)：歸零距離前偏低、之後偏高。
    /// </summary>
    public static class AimSolver
    {
        public const double DefaultZeroDistanceM = 25;
        public const double MinZeroDistanceM = 5;
        public const double MaxZeroDistanceM = 100;

        /// <summary>主槍視線在歸零距離上的點。</summary>
        public static Vec3 AimPoint(Vec3 sightOrigin, Vec3 sightForward, double zeroDistanceM) =>
            sightOrigin + sightForward.Normalized() * ClampZero(zeroDistanceM);

        /// <summary>
        /// 主槍視線在歸零距離上的點，再往世界上方抬高彈丸飛到該距離的下墜量，讓彈丸在歸零距離回到視線上
        /// （實測未補償時 25 m 偏低）。<paramref name="gravity"/> 為重力加速度大小（m/s²）。
        /// </summary>
        public static Vec3 AimPoint(Vec3 sightOrigin, Vec3 sightForward, double zeroDistanceM, double muzzleSpeed, double gravity) =>
            AimPoint(sightOrigin, sightForward, zeroDistanceM) + new Vec3(0, GravityLift(zeroDistanceM, muzzleSpeed, gravity), 0);

        /// <summary>以初速估計飛到歸零距離的時間，下墜 = ½ g t²（不計空氣阻力，阻力使實際下墜略大，約 2%）。</summary>
        public static double GravityLift(double zeroDistanceM, double muzzleSpeed, double gravity)
        {
            if (muzzleSpeed <= 0 || gravity <= 0) return 0;
            var t = ClampZero(zeroDistanceM) / muzzleSpeed;
            return 0.5 * gravity * t * t;
        }

        /// <summary>從槍口指向瞄準點的單位方向（射擊中心方向）。</summary>
        public static Vec3 Direction(Vec3 muzzle, Vec3 aimPoint) => (aimPoint - muzzle).Normalized();

        /// <summary>歸零距離 5～100 m，超出時夾回範圍。</summary>
        public static double ClampZero(double zeroDistanceM) =>
            zeroDistanceM < MinZeroDistanceM ? MinZeroDistanceM : zeroDistanceM > MaxZeroDistanceM ? MaxZeroDistanceM : zeroDistanceM;

        /// <summary>槍口在視線下方 <paramref name="muzzleBelowSightM"/> 時，距離 d 處彈道在視線下方多少（直線、不計彈道下墜）。</summary>
        public static double DropBelowSight(double muzzleBelowSightM, double zeroDistanceM, double distanceM) =>
            muzzleBelowSightM * (1 - distanceM / ClampZero(zeroDistanceM));
    }
}

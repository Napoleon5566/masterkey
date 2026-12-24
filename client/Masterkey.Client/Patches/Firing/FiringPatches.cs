using Comfort.Common;
using EFT;
using EFT.Animations;
using EFT.InventoryLogic;
using HarmonyLib;
using Masterkey.Client.Framework;
using Masterkey.Logic.Firing;
using Masterkey.Logic.Framework;
using UnityEngine;

namespace Masterkey.Client.Patches.Firing
{
    /// <summary>
    /// Firing 群組：彈丸、初速、散布都由原生產生，
    /// 這裡只做瞄準（主槍瞄具、射向主槍視線在歸零距離上的點）與 Verbose 擊發紀錄。
    /// 參數用 object，遊戲型別只在 Guard 內出現（同 SwitchGuard）。
    /// </summary>
    internal static class FiringShot
    {
        /// <summary>目前正在進行的 Masterkey 射擊；只在 LauncherShot 的前後之間有值（主執行緒）。</summary>
        internal static Vector3? AimPoint;
        internal static bool Active;

        internal static bool IsMasterkey(Item? item)
        {
            var config = Runtime.Current?.Config;
            return item != null && config != null && item.TemplateId.ToString() == config.MasterkeyId;
        }

        public static void Prefix(object __instance, object launcher, object ammo) =>
            Guard.Postfix(GroupId.Firing, () => Begin((Player.FirearmController)__instance, (Launcher)launcher, (Ammo)ammo));

        public static void Postfix() => End();

        private static void Begin(Player.FirearmController controller, Launcher launcher, Ammo ammo)
        {
            if (!IsMasterkey(launcher)) return;
            var watch = PerfWatch.Enabled ? PerfWatch.Start() : null;
            Active = true;
            AimPoint = null;
            var runtime = Runtime.Current!;
            var player = controller._player;
            var aiming = player.ProceduralWeaponAnimation != null && player.ProceduralWeaponAnimation.IsAiming;
            if (aiming && player.CameraPosition != null)
            {
                // 開鏡時鏡頭對齊目前的瞄準點（M203 式是 Masterkey 的 mod_aim_camera，MainSight 是主槍瞄具），鏡頭視線就是瞄準線。
                // 瞄準點抬高彈丸飛到歸零距離的下墜量（AimSolver.GravityLift；彈道用 Physics.gravity，BallisticsCalculator）。
                var zero = AimSolver.ClampZero(runtime.Config!.ZeroDistanceM);
                var lift = AimSolver.GravityLift(zero, ammo.InitialSpeed * launcher.SpeedFactor, -Physics.gravity.y);
                AimPoint = player.CameraPosition.position + player.CameraPosition.forward * (float)zero + Vector3.up * (float)lift;
            }
            if (runtime.Settings.Verbose)
            {
                // pellets 與 v0 是原生實際使用的值（ProjectileCount、InitialSpeed × Launcher.SpeedFactor）。
                var plan = PelletPlanner.Plan(new ShotParams(ammo.StringTemplateId, ammo.ProjectileCount, ammo.InitialSpeed, 0, launcher.RecoilBase, 1));
                runtime.Log.Debug($"shot ammo={ammo.StringTemplateId} pellets={ammo.ProjectileCount} v0={ammo.InitialSpeed * launcher.SpeedFactor:F1} " +
                                  $"disp={launcher.TotalShotgunDispersion:F3} aim={(AimPoint.HasValue ? "sight" : "barrel")} " +
                                  // 原生後座 = ghost weapon 的 RecoilForceUp/Back × (1 + launcher 修正 + 主槍槍托修正)（ShotEffector.RecoilDelta）
                                  $"recoilBase={launcher.RecoilBase:F0} stockDelta={(controller.Item as Weapon)?.StockRecoilDelta ?? 0:F3}" +
                                  (plan.Warnings.Count > 0 ? " " + string.Join("; ", plan.Warnings) : ""));
            }
            if (watch != null) PerfWatch.Shot(watch.Elapsed.TotalMilliseconds); // 效能量測（含 Verbose 紀錄本身，偏保守）
        }

        internal static void End()
        {
            Active = false;
            AimPoint = null;
        }
    }

    /// <summary>LauncherShot 期間修正方向：從（修正後的）射擊位置指向瞄準點（AimSolver.Direction 的同一個算式）。</summary>
    internal static class FiringDirection
    {
        public static void Postfix(ref Vector3 position, ref Vector3 direction)
        {
            if (!FiringShot.Active || !FiringShot.AimPoint.HasValue) return;
            var aim = FiringShot.AimPoint.Value;
            var from = position;
            Vector3? result = null;
            Guard.Postfix(GroupId.Firing, () =>
            {
                var d = aim - from;
                if (d.sqrMagnitude > 1e-6f) result = d.normalized;
            });
            if (result.HasValue) direction = result.Value;
        }
    }

    /// <summary>
    /// Aim.Mode = MainSight 時 Masterkey 模式收集主槍瞄具：原生在 launcher 模式只收下掛的 mod_aim_camera。
    /// 只對本機玩家、下掛為 Masterkey 時，在 FindAimTransforms 期間暫時視為非 launcher 模式。
    /// 預設 M203 時不改，照原生用 Masterkey 自己的 mod_aim_camera；FindAimTransforms 在切換時才呼叫，所以設定在下一次切換生效。
    /// </summary>
    internal static class FiringSights
    {
        private static AccessTools.FieldRef<ProceduralWeaponAnimation, bool>? _grenadeMode;

        public static void Prefix(object __instance, ref bool __state)
        {
            var changed = false;
            Guard.Postfix(GroupId.Firing, () => changed = Enter((ProceduralWeaponAnimation)__instance));
            __state = changed;
        }

        public static void Postfix(object __instance, bool __state)
        {
            if (__state) _grenadeMode!((ProceduralWeaponAnimation)__instance) = true;
        }

        private static bool Enter(ProceduralWeaponAnimation pwa)
        {
            _grenadeMode ??= AccessTools.FieldRefAccess<ProceduralWeaponAnimation, bool>("_isGrenadeMode");
            var mode = Runtime.Current?.Settings.AimMode ?? AimMode.M203;
            if (mode != AimMode.MainSight || !_grenadeMode(pwa)) return false;
            var player = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance.MainPlayer : null;
            var local = player != null && ReferenceEquals(player.ProceduralWeaponAnimation, pwa);
            var masterkey = local && player!.HandsController is Player.FirearmController controller && FiringShot.IsMasterkey(controller.UnderbarrelWeapon);
            if (!AimSights.UseMainSights(mode, true, local, masterkey)) return false;
            _grenadeMode(pwa) = false;
            return true;
        }
    }

    /// <summary>
    /// Masterkey 的散布基準改用握手的精確值。launcher 沒有槍管子物品時，原生讀 ghost weapon 的
    /// 整數欄位（M203 沿用 6），存不了 1.61 這種值。原生再乘上 (1 + CenterOfImpactDelta)，與 870 的算法相同。
    /// </summary>
    internal static class FiringSpread
    {
        public static void Postfix(object __instance, ref float __result)
        {
            var value = Runtime.Current?.Config?.ShotgunDispersion;
            if (!value.HasValue) return;
            var result = __result;
            Guard.Postfix(GroupId.Firing, () =>
            {
                if (FiringShot.IsMasterkey((Launcher)__instance)) result = (float)value.Value;
            });
            __result = result;
        }
    }

    /// <summary>記錄 Masterkey 擊發經過原生射擊事件（AI 以 AISoundType.gun 聽到），附上武器種類。</summary>
    internal static class FiringShotEvent
    {
        public static void Postfix(object weapon) =>
            Guard.Postfix(GroupId.Firing, () =>
            {
                var runtime = Runtime.Current;
                if (runtime == null || !runtime.Settings.Verbose || !(weapon is Launcher launcher) || !FiringShot.IsMasterkey(launcher)) return;
                runtime.Log.Debug($"native shot event: OnMakingShot weapon={launcher.WeaponTemplate.weapClass} ai=gun");
            });
    }
}

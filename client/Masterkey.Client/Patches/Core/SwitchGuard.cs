using EFT;
using Masterkey.Client.Framework;
using Masterkey.Logic.Framework;

namespace Masterkey.Client.Patches.Core
{
    /// <summary>
    /// 切到 launcher 時（`Idling.ToggleLauncher`），手上的下掛是 Masterkey 且 Feed 或 Firing 不是 On，
    /// 就取消切換並通知 MK-C010。回傳 false 表示切換沒有發生，與原生「沒有下掛」相同。
    /// </summary>
    public static class SwitchGuard
    {
        public static bool Prefix(object __instance, ref bool __result)
        {
            var block = false;
            var proceed = Guard.Prefix(GroupId.Core, () =>
            {
                var runtime = Runtime.Current;
                if (runtime?.Config == null || runtime.Groups.CanUseMasterkey()) return true;
                if (!HoldsMasterkey(__instance, runtime.Config.MasterkeyId)) return true;
                block = true;
                runtime.Notify.Now(Texts.ShootingMissing);
                runtime.Log.Warn("MK-C010", "switch to the Masterkey blocked: " + runtime.Groups.Summary());
                return false;
            });
            if (block) __result = false;
            return proceed;
        }

        // 遊戲型別只在這裡出現：遊戲更新後 JIT 失敗會在 Guard 的 try 內拋出，群組改為 Faulted，而不是讓遊戲崩潰。
        private static bool HoldsMasterkey(object operation, string masterkeyId)
        {
            var idling = GameAccess.As<Player.FirearmController.Idling>(operation as Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase);
            var launcher = idling?.Controller?.UnderbarrelWeapon;
            return launcher != null && launcher.TemplateId.ToString() == masterkeyId;
        }
    }
}

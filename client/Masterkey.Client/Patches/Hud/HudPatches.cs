using EFT;
using Masterkey.Client.Feed;
using Masterkey.Client.Framework;
using Masterkey.Client.Patches.Feed;
using Masterkey.Logic.Framework;

namespace Masterkey.Client.Patches.Hud
{
    /// <summary>
    /// launcher 模式按檢查彈藥時，原生落到基底 <c>FirearmOperation.CheckAmmo</c> 而沒有任何顯示。
    /// 下掛是 Masterkey 且目前是 <c>LauncherIdling</c> 時，改由 FeedBridge 顯示膛與彈倉；其他情況照原生。
    /// </summary>
    public static class HudCheckAmmoPatch
    {
        public static bool Prefix(object __instance, ref bool __result)
        {
            var handled = false;
            var proceed = Guard.Prefix(GroupId.Hud, () =>
            {
                if (GameAccess.As<Player.FirearmController.LauncherIdling>(__instance as Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase) == null) return true;
                if (!(FeedInput.For(__instance, out var controller) is FeedBridge bridge)) return true;
                bridge.ShowAmmoDetails(controller);
                handled = true;
                return false;
            });
            if (handled) __result = true;
            return proceed;
        }
    }
}

namespace Masterkey.Client.Patches.Hud
{
    /// <summary>
    /// 物品視窗中 Masterkey 的彈倉格顯示 TUBE BOTTOM／MID／TOP（locale 由 server 注入，
    /// key 為 <c>PATRON_IN_WEAPON_001</c>～<c>003</c>）。原生用 <c>Slot.Name</c>，3 格都會顯示 CHAMBER。
    /// patch 失效時退回原生的 CHAMBER，不影響裝卸。
    /// </summary>
    public static class HudSlotLabelsPatch
    {
        // 參數用 object，遊戲型別只在 Guard 內出現（同 SwitchGuard）：遊戲更新後型別不符時群組改為 Faulted，而不是讓 UI 出錯。
        public static void Postfix(object __instance, object slot, object parentItemContext) =>
            Guard.Postfix(GroupId.Hud, () => Relabel(__instance, slot, parentItemContext));

        private static void Relabel(object view, object slotObject, object context)
        {
            var config = Runtime.Current?.Config;
            var slot = (EFT.InventoryLogic.Slot)slotObject;
            // 看格子本身屬於哪件物品：從 M4 的改裝畫面看時，parentItemContext 是 M4 而不是 Masterkey（否則一半會顯示 CHAMBER）。
            var parent = slot?.ParentItem;
            if (config == null || slot == null || parent == null || parent.TemplateId.ToString() != config.MasterkeyId) return;
            if (!slot.ID.StartsWith("patron_in_weapon_0", System.StringComparison.Ordinal)) return;
            ((EFT.UI.DragAndDrop.ModSlotView)view)._slotName.text = slot.ID.ToUpperInvariant().Localized().ToUpper();
        }
    }
}

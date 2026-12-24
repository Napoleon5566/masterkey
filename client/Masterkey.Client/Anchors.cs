using HarmonyLib;
using Masterkey.Client.Framework;
using Masterkey.Client.Patches.Core;
using Masterkey.Client.Patches.Feed;
using Masterkey.Client.Patches.Firing;
using Masterkey.Client.Patches.Hud;
using Masterkey.Logic.Framework;

namespace Masterkey.Client
{
    /// <summary>
    /// 把 <see cref="AnchorTable"/> 的定位資料接上 patch 方法。每個目標的 C-xx 依據寫在 AnchorTable，
    /// 並由 Masterkey.Logic.Tests 的 AnchorTableTests 對遊戲 dll 檢查。
    /// </summary>
    public static class Anchors
    {
        public static PatchSpec[] Core() => new[]
        {
            new PatchSpec(AnchorTable.SwitchGuard, prefix: AccessTools.Method(typeof(SwitchGuard), nameof(SwitchGuard.Prefix))),
        };

        /// <summary>launcher 模式的輸入轉給 FeedBridge。</summary>
        public static PatchSpec[] Feed() => new[]
        {
            new PatchSpec(AnchorTable.FeedTrigger, prefix: AccessTools.Method(typeof(FeedTriggerPatch), nameof(FeedTriggerPatch.Prefix))),
            new PatchSpec(AnchorTable.FeedReload, prefix: AccessTools.Method(typeof(FeedReloadPatch), nameof(FeedReloadPatch.Prefix))),
            new PatchSpec(AnchorTable.FeedSprint, postfix: AccessTools.Method(typeof(FeedSprintPatch), nameof(FeedSprintPatch.Postfix))),
            new PatchSpec(AnchorTable.FeedCheckChamber, prefix: AccessTools.Method(typeof(FeedCheckChamberPatch), nameof(FeedCheckChamberPatch.Prefix))),
            new PatchSpec(AnchorTable.FeedSwitchOut, prefix: AccessTools.Method(typeof(FeedSwitchOutPatch), nameof(FeedSwitchOutPatch.Prefix))),
            new PatchSpec(AnchorTable.FeedHide, prefix: AccessTools.Method(typeof(FeedSwitchOutPatch), nameof(FeedSwitchOutPatch.Prefix))),
            new PatchSpec(AnchorTable.FeedInventory, postfix: AccessTools.Method(typeof(FeedInventoryPatch), nameof(FeedInventoryPatch.Postfix))),
            new PatchSpec(AnchorTable.FeedFireEnd, postfix: AccessTools.Method(typeof(FeedFireEndPatch), nameof(FeedFireEndPatch.Postfix))),
        };

        /// <summary>Masterkey 射擊的瞄準與 Verbose 紀錄。</summary>
        public static PatchSpec[] Firing() => new[]
        {
            new PatchSpec(AnchorTable.FiringShot, prefix: AccessTools.Method(typeof(FiringShot), nameof(FiringShot.Prefix)), postfix: AccessTools.Method(typeof(FiringShot), nameof(FiringShot.Postfix))),
            new PatchSpec(AnchorTable.FiringDirection, postfix: AccessTools.Method(typeof(FiringDirection), nameof(FiringDirection.Postfix))),
            new PatchSpec(AnchorTable.FiringSights, prefix: AccessTools.Method(typeof(FiringSights), nameof(FiringSights.Prefix)), postfix: AccessTools.Method(typeof(FiringSights), nameof(FiringSights.Postfix))),
            new PatchSpec(AnchorTable.FiringShotEvent, postfix: AccessTools.Method(typeof(FiringShotEvent), nameof(FiringShotEvent.Postfix))),
            new PatchSpec(AnchorTable.FiringSpread, postfix: AccessTools.Method(typeof(FiringSpread), nameof(FiringSpread.Postfix))),
        };

        /// <summary>檢查彈藥與物品視窗的彈倉格列名。HUD 本身不需要 patch。</summary>
        public static PatchSpec[] Hud() => new[]
        {
            new PatchSpec(AnchorTable.HudCheckAmmo, prefix: AccessTools.Method(typeof(HudCheckAmmoPatch), nameof(HudCheckAmmoPatch.Prefix))),
            new PatchSpec(AnchorTable.HudSlotLabels, postfix: AccessTools.Method(typeof(HudSlotLabelsPatch), nameof(HudSlotLabelsPatch.Postfix))),
        };
    }
}

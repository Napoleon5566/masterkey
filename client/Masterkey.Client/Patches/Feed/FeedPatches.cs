using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using Masterkey.Client.Framework;
using Masterkey.Logic.Framework;

namespace Masterkey.Client.Patches.Feed
{
    /// <summary>
    /// 供彈的輸入端：launcher 模式下的遊戲輸入轉給 <see cref="FeedInput.Current"/>（FeedBridge）。
    /// 只在手上的下掛是 Masterkey 時介入；沒有 bridge 時一律照原生流程。目標與依據見 AnchorTable 的 Feed 段。
    /// Prefix 回傳 false 表示 bridge 已處理，不執行原生方法。
    /// </summary>
    public interface IFeedInput
    {
        /// <summary>扳機。回傳 true 時交給原生（擊發或空擊）。</summary>
        bool Trigger(Player.FirearmController controller, bool pressed);

        /// <summary>裝填鍵。回傳 true 時交給原生。</summary>
        bool Reload(Player.FirearmController controller, AmmoPack ammoPack, Callback callback);

        void Sprint(Player.FirearmController controller, bool sprinting);

        /// <summary>檢查彈膛。回傳 null 時交給原生；否則為原生方法的回傳值，不執行原生。</summary>
        bool? CheckChamber(Player.FirearmController controller);

        /// <summary>即將離開 launcher 模式（切回主武器或收起武器）。</summary>
        void SwitchOut(Player.FirearmController controller);

        void InventoryOpened(Player.FirearmController controller, bool opened);

        /// <summary>原生 launcher 射擊動畫結束，回到 LauncherIdling。</summary>
        void FireEnded(Player.FirearmController controller);
    }

    public static class FeedInput
    {
        public static IFeedInput? Current { get; set; }

        /// <summary>
        /// 手上的下掛是 Masterkey、且 operation 的原生類別是 <typeparamref name="TOperation"/> 時回傳 bridge 與 controller；否則 null（照原生）。
        /// IL2CPP 會把本體相同的方法合併成同一份原生程式，patch 也會收到其他類別的呼叫，所以先確認原生類別。
        /// </summary>
        internal static IFeedInput? For<TOperation>(object operation, out Player.FirearmController controller)
            where TOperation : Player.FirearmController.FirearmOperation
        {
            controller = null!;
            var op = GameAccess.As<TOperation>(operation as Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase);
            return op == null ? null : ForController(op.Controller, out controller);
        }

        internal static IFeedInput? ForController(Player.FirearmController target, out Player.FirearmController controller)
        {
            controller = target;
            var input = Current;
            var config = Runtime.Current?.Config;
            if (input == null || config == null || controller == null) return null;
            var launcher = controller.UnderbarrelWeapon;
            return launcher != null && launcher.TemplateId.ToString() == config.MasterkeyId ? input : null;
        }
    }

    public static class FeedTriggerPatch
    {
        public static bool Prefix(object __instance, bool pressed) =>
            Guard.Prefix(GroupId.Feed, () => FeedInput.For<Player.FirearmController.LauncherIdling>(__instance, out var c) is not { } input || input.Trigger(c, pressed));
    }

    public static class FeedReloadPatch
    {
        public static bool Prefix(object __instance, AmmoPack ammoPack, Callback callback) =>
            Guard.Prefix(GroupId.Feed, () => FeedInput.For<Player.FirearmController.LauncherIdling>(__instance, out var c) is not { } input || input.Reload(c, ammoPack, callback));
    }

    /// <summary>
    /// 衝刺：掛在 controller 的 SprintStateChangedEvent，不是 LauncherIdling.SprintStateChanged——
    /// 後者在這版遊戲沒有任何呼叫者（AC/EFT/Player.cs:13067 只 SetSprint、不轉給 operation）。
    /// </summary>
    public static class FeedSprintPatch
    {
        public static void Postfix(Player.FirearmController __instance, bool value) =>
            Guard.Postfix(GroupId.Feed, () => FeedInput.ForController(__instance, out var c)?.Sprint(c, value));
    }

    public static class FeedCheckChamberPatch
    {
        public static bool Prefix(object __instance, ref bool __result)
        {
            bool? handled = null;
            var proceed = Guard.Prefix(GroupId.Feed, () =>
            {
                handled = FeedInput.For<Player.FirearmController.LauncherIdling>(__instance, out var c)?.CheckChamber(c);
                return handled == null;
            });
            if (!proceed && handled != null) __result = handled.Value;
            return proceed;
        }
    }

    /// <summary>切回主武器與收起武器都先通知 bridge，讓它在 launcher 關閉前停止泵動或裝填（T6、T10）。</summary>
    public static class FeedSwitchOutPatch
    {
        public static bool Prefix(object __instance) =>
            Guard.Prefix(GroupId.Feed, () =>
            {
                FeedInput.For<Player.FirearmController.LauncherIdling>(__instance, out var c)?.SwitchOut(c);
                return true;
            });
    }

    public static class FeedInventoryPatch
    {
        public static void Postfix(object __instance, bool opened) =>
            Guard.Postfix(GroupId.Feed, () => FeedInput.For<Player.FirearmController.LauncherIdling>(__instance, out var c)?.InventoryOpened(c, opened));
    }

    public static class FeedFireEndPatch
    {
        public static void Postfix(object __instance) =>
            Guard.Postfix(GroupId.Feed, () => FeedInput.For<Player.FirearmController.LauncherFire>(__instance, out var c)?.FireEnded(c));
    }
}

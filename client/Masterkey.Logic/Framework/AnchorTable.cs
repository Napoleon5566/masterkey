using System.Collections.Generic;
using System.Linq;

namespace Masterkey.Logic.Framework
{
    /// <summary>patch 目標的定位資料（不含 patch 方法）。client 用反射定位，單元測試用 Mono.Cecil 對遊戲 dll 檢查同一份資料。</summary>
    public sealed class AnchorSpec
    {
        public AnchorSpec(GroupId group, string name, string research, string typeName, string methodName, string[] parameterTypes, string? confirmCall)
        {
            Group = group;
            Name = name;
            Research = research;
            TypeName = typeName;
            MethodName = methodName;
            ParameterTypes = parameterTypes;
            ConfirmCall = confirmCall;
        }

        public GroupId Group { get; }
        public string Name { get; }

        /// <summary>調查紀錄中的項目代號（C-xx）。</summary>
        public string Research { get; }

        /// <summary>完整型別名稱，巢狀型別用 <c>+</c>。</summary>
        public string TypeName { get; }

        public string MethodName { get; }

        /// <summary>參數型別的短名稱，依序。</summary>
        public string[] ParameterTypes { get; }

        /// <summary>IL 中必須出現的呼叫，<c>Method</c> 或 <c>Method&lt;GenericArg&gt;</c>；null 表示只比簽章。</summary>
        public string? ConfirmCall { get; }
    }

    /// <summary>
    /// patch 目標。錨點不用混淆名稱（`method_N`、`Class####`），只用未混淆的型別、方法名與 IL 內的呼叫。
    /// 各功能的目標加在對應群組。
    /// </summary>
    public static class AnchorTable
    {
        // 按快捷鍵切到 launcher 的入口。`Idling.ToggleLauncher` 在武器有下掛時啟動 ToggleLauncherOperation(true)
        // （AC/EFT/Player.cs:6161-6168）；IL 內的 InitiateOperation<ToggleLauncherOperation> 用來確認。
        public static readonly AnchorSpec SwitchGuard = new AnchorSpec(GroupId.Core, "SwitchGuard", "C-02",
            "EFT.Player+FirearmController+Idling", "ToggleLauncher", new[] { "Action" }, "InitiateOperation<ToggleLauncherOperation>");

        // ---- Feed ----
        // launcher 模式的輸入都進同一個 FirearmOperation：LauncherIdling（AC/EFT/Player.cs:6549）。
        private const string LauncherIdling = "EFT.Player+FirearmController+LauncherIdling";

        // 扳機；膛有物品時啟動 LauncherFire，否則空擊（:6697）。
        public static readonly AnchorSpec FeedTrigger = new AnchorSpec(GroupId.Feed, "FeedTrigger", "C-09",
            LauncherIdling, "SetTriggerPressed", new[] { "Boolean" }, "InitiateOperation<LauncherFire>");

        // 裝填鍵；原生只在膛空時啟動 LauncherReload（:6734）。
        public static readonly AnchorSpec FeedReload = new AnchorSpec(GroupId.Feed, "FeedReload", "C-09",
            LauncherIdling, "ReloadGrenadeLauncher", new[] { "AmmoPack", "Callback" }, "InitiateOperation<LauncherReload>");

        // 衝刺中斷泵動與裝填。玩家衝刺狀態改變時 Physical.OnSprintStateChangedEvent 呼叫
        // FirearmController.SprintStateChangedEvent（:13067，訂閱在 :13572）；它不轉給 operation，
        // 所以 LauncherIdling.SprintStateChanged（:6658）沒有呼叫者（因此改掛別處）。
        public static readonly AnchorSpec FeedSprint = new AnchorSpec(GroupId.Feed, "FeedSprint", "C-08",
            "EFT.Player+FirearmController", "SprintStateChangedEvent", new[] { "Boolean" }, "SetSprint");

        // 檢查彈膛（Shift+T）；故障時改為顯示故障種類（:6877）。
        public static readonly AnchorSpec FeedCheckChamber = new AnchorSpec(GroupId.Feed, "FeedCheckChamber", "C-16",
            LauncherIdling, "CheckChamber", new string[0], "CheckChamber");

        // 從 launcher 切回主武器（:6618，經 SwitchToIdle 啟動 ToggleLauncherOperation(false)）。
        public static readonly AnchorSpec FeedSwitchOut = new AnchorSpec(GroupId.Feed, "FeedSwitchOut", "C-02",
            LauncherIdling, "ToggleLauncher", new[] { "Action" }, "SwitchToIdle");

        // launcher 模式下收起武器（換槍、丟槍），同樣先關閉 launcher（:6837）。
        public static readonly AnchorSpec FeedHide = new AnchorSpec(GroupId.Feed, "FeedHide", "C-02",
            LauncherIdling, "HideWeapon", new[] { "Action", "Boolean", "Item" }, "InitiateOperation<ToggleLauncherOperation>");

        // 開啟物品欄；原生裝填在這時中止（:6744）。
        public static readonly AnchorSpec FeedInventory = new AnchorSpec(GroupId.Feed, "FeedInventory", "C-08",
            LauncherIdling, "SetInventoryOpened", new[] { "Boolean" }, "SetInventory");

        // launcher 射擊動畫結束、回到 LauncherIdling 的時點，泵動從這裡開始（:6505）。
        public static readonly AnchorSpec FeedFireEnd = new AnchorSpec(GroupId.Feed, "FeedFireEnd", "C-07",
            "EFT.Player+FirearmController+LauncherFire", "OnFireEndEvent", new string[0], "SwitchToIdling");

        // ---- Hud----
        // 檢查彈藥（Alt+T）的入口 FirearmController.CheckAmmo 轉給 CurrentOperation.CheckAmmo（EFT/Player.cs:13969）；
        // launcher 模式落到基底 FirearmOperation.CheckAmmo（ProhibitedCall，回傳 false）。Masterkey 時改為以原生的
        // OnShowAmmoDetails 顯示膛與彈倉。不直接 patch 基底方法：IL2CPP 把它和 CheckFireMode、CheckChamber、
        // ToggleLauncher、ToggleBipod 合併成同一份原生程式，按射擊模式或腳架鍵也會進 patch。
        public static readonly AnchorSpec HudCheckAmmo = new AnchorSpec(GroupId.Hud, "HudCheckAmmo", "C-16",
            "EFT.Player+FirearmController", "CheckAmmo", new string[0], "CheckAmmo");

        // 物品視窗的列名用 Slot.Name.Localized()（AC/EFT.UI.DragAndDrop/ModSlotView.cs:201），
        // patron_in_weapon_001～003 都收斂成 PATRON_IN_WEAPON 而顯示 CHAMBER；Masterkey 的彈倉格改用 Slot.ID 查 locale。
        public static readonly AnchorSpec HudSlotLabels = new AnchorSpec(GroupId.Hud, "HudSlotLabels", "C-01",
            "EFT.UI.DragAndDrop.ModSlotView", "Show", new[] { "Slot", "ItemContext", "ItemController", "ItemUiContext" }, "Localized");

        // ---- Firing ----
        private const string FirearmController = "EFT.Player+FirearmController";

        // launcher 射擊（AC/EFT/Player.cs:14301）。前後標記「這是 Masterkey 的射擊」，並寫 Verbose 擊發紀錄。
        public static readonly AnchorSpec FiringShot = new AnchorSpec(GroupId.Firing, "FiringShot", "C-23",
            FirearmController, "LauncherShot", new[] { "Launcher", "Ammo" }, "InitiateShot");

        // 射擊方向修正（:14286）。Masterkey 開鏡時改為指向主槍視線在歸零距離上的點。
        public static readonly AnchorSpec FiringDirection = new AnchorSpec(GroupId.Firing, "FiringDirection", "C-23",
            FirearmController, "AdjustShotVectors", new[] { "Vector3&", "Vector3&" }, null);

        // 瞄準清單（AC/EFT.Animations/ProceduralWeaponAnimation.cs:1399）。Masterkey 模式收集主槍瞄具。
        public static readonly AnchorSpec FiringSights = new AnchorSpec(GroupId.Firing, "FiringSights", "C-23",
            "EFT.Animations.ProceduralWeaponAnimation", "FindAimTransforms", new string[0], "Clear");

        // 原生射擊事件（AC/EFT/Player.cs:26339，AI 以 AISoundType.gun 聽到）。只記錄。
        public static readonly AnchorSpec FiringShotEvent = new AnchorSpec(GroupId.Firing, "FiringShotEvent", "C-23",
            "EFT.Player", "OnMakingShot", new[] { "IWeapon", "Vector3" }, "TryPlayShootSound");

        // launcher 的霰彈散布基準（AC/EFT.InventoryLogic/Launcher.cs:195）。沒有槍管子物品時原生讀 ghost 的整數欄位，
        // Masterkey 改回傳握手的精確值。
        public static readonly AnchorSpec FiringSpread = new AnchorSpec(GroupId.Firing, "FiringSpread", "C-24",
            "EFT.InventoryLogic.Launcher", "get_ShotgunDispersionBase", new string[0], "GetItemComponentsInChildren<BarrelComponent>");

        public static IReadOnlyList<AnchorSpec> All => new[]
        {
            SwitchGuard,
            FeedTrigger, FeedReload, FeedSprint, FeedCheckChamber, FeedSwitchOut, FeedHide, FeedInventory, FeedFireEnd,
            HudCheckAmmo, HudSlotLabels,
            FiringShot, FiringDirection, FiringSights, FiringShotEvent, FiringSpread,
        };

        public static IEnumerable<AnchorSpec> For(GroupId group) => All.Where(a => a.Group == group);
    }
}

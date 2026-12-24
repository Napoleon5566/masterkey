using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using Il2CppInterop.Runtime.InteropTypes;
using Masterkey.Logic.Framework;

namespace Masterkey.Client.Framework
{
    /// <summary>
    /// 取得遊戲物件的共用寫法。遊戲以 IL2CPP 執行時，C# 的 <c>is</c>／<c>as</c> 只看 interop 外殼的宣告型別，
    /// 不看原生物件的實際型別，所以向下轉型一律經過 <see cref="As{T}"/>（<c>TryCast</c>）。
    /// </summary>
    public static class GameAccess
    {
        /// <summary>原生物件是 <typeparamref name="T"/>（或其子類別）時回傳轉型後的外殼，否則 null。</summary>
        public static T? As<T>(Il2CppObjectBase? value) where T : Il2CppObjectBase =>
            value == null ? null : value.TryCast<T>();

        /// <summary>
        /// 是否為同一個原生物件。同一個原生物件可能拿到不同的 interop 外殼，<c>ReferenceEquals</c> 不可靠，改比原生指標。
        /// </summary>
        public static bool Same(Il2CppObjectBase? a, Il2CppObjectBase? b) =>
            a == null || b == null ? a == null && b == null : a.Pointer == b.Pointer;

        public static Player? MainPlayer()
        {
            if (!Singleton<GameWorld>.Instantiated) return null;
            return Singleton<GameWorld>.Instance?.MainPlayer;
        }

        /// <summary>手上是槍而且在下掛模式時回傳該槍的 FirearmController。</summary>
        public static Player.FirearmController? LauncherController(Player? player)
        {
            var controller = As<Player.FirearmController>(player?.HandsController);
            return controller != null && controller.IsInLauncherMode() ? controller : null;
        }

        /// <summary>本機玩家正在使用 Masterkey 時回傳它，否則 null。握手完成前一律 null。</summary>
        public static Launcher? ActiveMasterkey(HandshakeConfig? config)
        {
            if (config == null) return null;
            var launcher = LauncherController(MainPlayer())?.UnderbarrelWeapon;
            return IsMasterkey(launcher, config) ? launcher : null;
        }

        public static bool IsMasterkey(Item? item, HandshakeConfig? config) =>
            item != null && config != null && item.StringTemplateId == config.MasterkeyId;
    }
}

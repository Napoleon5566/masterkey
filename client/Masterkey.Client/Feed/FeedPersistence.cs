using System;
using System.Collections.Generic;
using System.Linq;
using EFT.InventoryLogic;
using Masterkey.Client.Framework;
using Masterkey.Logic.Feed;

namespace Masterkey.Client.Feed
{
    /// <summary>寫回物品失敗。由 Guard 把 Feed 群組設為 Faulted。</summary>
    public sealed class FeedPersistenceException : Exception
    {
        public FeedPersistenceException(string message) : base(message)
        {
        }
    }

    /// <summary>
    /// 保存映射的遊戲端：Masterkey（<c>Launcher</c>）的 <c>Chambers[0..3]</c>
    /// 對應 CHAMBER、TUBE BOTTOM、MID、TOP。對應與步驟由 Logic 的 <see cref="FeedMapping"/> 決定，這裡只讀格子與執行步驟。
    /// </summary>
    public static class FeedPersistence
    {
        /// <summary>目前 4 格的內容（<c>Launcher.Chambers</c>）。</summary>
        public static IReadOnlyList<SlotContent?> Read(Launcher launcher)
        {
            var chambers = launcher.Chambers;
            var result = new SlotContent?[FeedMapping.SlotCount];
            for (var i = 0; i < result.Length && i < chambers.Length; i++)
                if (GameAccess.As<Ammo>(chambers[i].ContainedItem) is { } ammo) result[i] = new SlotContent(RoundOf(ammo), ammo.StackObjectsCount);
            return result;
        }

        public static Round RoundOf(Ammo ammo) => new Round(ammo.Id, ammo.StringTemplateId);

        public static LoadResult Load(Launcher launcher, FeedConfig config) => FeedMapping.Load(Read(launcher), config);

        /// <summary>
        /// 把格子改成 <paramref name="state"/> 的內容。目前內容每次重新讀取：擊發的那發已由原生
        /// <c>LauncherFire.OnFireEvent</c> 移出，所以不會重複移出。
        /// <paramref name="add"/> 由 bridge 提供：把玩家身上的那發放進指定格（裝填，比照 <c>LauncherReload.Prepare</c>）。
        /// 任何一步失敗都拋出 <see cref="FeedPersistenceException"/>。
        /// </summary>
        public static void Save(FeedState state, Launcher launcher, InventoryController controller, Action<int, Round>? add)
        {
            var chambers = launcher.Chambers;
            if (chambers.Length < FeedMapping.SlotCount)
                throw new FeedPersistenceException($"Masterkey has {chambers.Length} chambers, expected {FeedMapping.SlotCount}");
            var current = Read(launcher).Select(c => c?.Round).ToList();
            var ops = FeedMapping.Plan(current, FeedMapping.Layout(state))
                ?? throw new FeedPersistenceException("cannot order the slot moves");
            // 先確認整個計畫做得完再動任何物品：曾發生移出先執行、補入才失敗，剛裝進膛的那發因此被刪掉。
            if (add == null && ops.OfType<AddOp>().FirstOrDefault() is { } missing)
                throw new FeedPersistenceException($"no source for the new round in slot {missing.Slot}; nothing was changed");
            foreach (var op in ops)
            {
                switch (op)
                {
                    case RemoveOp remove:
                    {
                        // 比照原生擊發：直接從格子移出，不放回任何地方。
                        var removed = chambers[remove.Slot].RemoveItem();
                        if (removed.Failed) throw new FeedPersistenceException($"remove from slot {remove.Slot}: {removed.Error}");
                        break;
                    }
                    case MoveOp move:
                    {
                        var item = chambers[move.From].ContainedItem;
                        if (item == null || item.Id != move.Round.ItemId)
                            throw new FeedPersistenceException($"slot {move.From} does not hold {move.Round.ItemId}");
                        // 比照 LauncherReload.Prepare：以 ItemManipulator 搬移，再送出 Begin、Succeed 事件。
                        var moved = ItemManipulator.Move(item, chambers[move.To].CreateItemAddress(), controller);
                        if (moved.Failed) throw new FeedPersistenceException($"move {move.From}->{move.To}: {moved.Error}");
                        moved.Value.RaiseEvents(controller, CommandStatus.Begin);
                        moved.Value.RaiseEvents(controller, CommandStatus.Succeed);
                        break;
                    }
                    case AddOp addOp:
                        if (add == null) throw new FeedPersistenceException($"no source for the new round in slot {addOp.Slot}");
                        add(addOp.Slot, addOp.Round);
                        break;
                }
            }
        }
    }
}

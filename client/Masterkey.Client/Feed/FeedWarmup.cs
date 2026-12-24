using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Masterkey.Client.Framework;
using Masterkey.Client.Hud;
using Masterkey.Client.Patches.Feed;
using Masterkey.Client.Patches.Firing;
using Masterkey.Client.Patches.Hud;
using Masterkey.Logic.Feed;
using Masterkey.Logic.Firing;

namespace Masterkey.Client.Feed
{
    /// <summary>
    /// 進 raid 後第一次切到 Masterkey 會多卡約 0.2 秒：供彈與 HUD 的程式碼第一次 JIT、第一次讀格子（
    /// 沒有 client 時第一次切換與之後相同，約 0.1 秒）。握手完成後在主選單先做一次：
    /// 以假資料走過狀態機、對應與文字，並對 bridge、HUD、patch 的方法（含 lambda 的編譯器產生類別）呼叫 PrepareMethod。
    /// </summary>
    public static class FeedWarmup
    {
        public static void Run(ClientLog log)
        {
            var watch = Stopwatch.StartNew();
            var prepared = 0;
            try
            {
                Exercise();
                foreach (var type in new[]
                {
                    typeof(FeedBridge), typeof(FeedPersistence), typeof(HudPresenter), typeof(Guard),
                    typeof(FeedInput), typeof(FeedTriggerPatch), typeof(FeedReloadPatch), typeof(FeedSprintPatch),
                    typeof(FeedCheckChamberPatch), typeof(FeedSwitchOutPatch), typeof(FeedInventoryPatch), typeof(FeedFireEndPatch),
                    typeof(HudCheckAmmoPatch), typeof(HudSlotLabelsPatch),
                    typeof(FiringShot), typeof(FiringDirection), typeof(FiringSights), typeof(FiringShotEvent), typeof(FiringSpread),
                })
                    prepared += Prepare(type);
            }
            catch (Exception e)
            {
                // 暖機失敗只影響第一次切換的流暢度，不影響功能。
                log.Info("feed warm-up skipped: " + e.Message);
            }
            log.Debug($"feed warm-up: {prepared} methods prepared in {watch.Elapsed.TotalMilliseconds:F1} ms");
        }

        /// <summary>以假資料走過一輪：擊發、泵動、裝填、寫回計畫、HUD 文字。</summary>
        private static void Exercise()
        {
            var a = new Round("warmup-a", "a");
            var b = new Round("warmup-b", "b");
            var slots = new SlotContent?[] { new SlotContent(a, 1), new SlotContent(b, 1), null, null };
            var machine = new FeedStateMachine(FeedConfig.Default, FeedMapping.Load(slots, FeedConfig.Default).State);
            foreach (var e in new FeedEvent[]
            {
                new TriggerPressed(), new PumpCommitted(false), new ReloadPressed(), new ShellInserted(new Round("warmup-c", "c"), false),
                new SprintStarted(), new CheckChamberPressed(), new SwitchOut(),
            })
            {
                var output = machine.Handle(e);
                FeedMapping.Plan(FeedMapping.Layout(machine.State), FeedMapping.Layout(output.State));
            }
            FeedText.Hud(machine.State, _ => null);
            FeedText.CheckAmmo(machine.State, _ => null);
            PelletPlanner.Plan(new ShotParams("warmup", 8, 400, 0, 100, 1));
            AimSolver.Direction(new Vec3(0, 0, 0), AimSolver.AimPoint(new Vec3(0, 0.06, 0), new Vec3(0, 0, 1), 25));
        }

        private static int Prepare(Type type)
        {
            var count = 0;
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            foreach (var method in type.GetMethods(all).Where(m => !m.IsAbstract && !m.ContainsGenericParameters))
            {
                try
                {
                    RuntimeHelpers.PrepareMethod(method.MethodHandle);
                    count++;
                }
                catch (Exception)
                {
                    // 個別方法無法預先編譯時略過。
                }
            }
            foreach (var nested in type.GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public).Where(t => !t.ContainsGenericParameters))
                count += Prepare(nested);
            return count;
        }
    }
}

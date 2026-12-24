using Masterkey.Core;
using Masterkey.Core.Diagnostics;
using Masterkey.Core.Injection;
using Masterkey.Server.Adapters;
using Masterkey.Server.Diagnostics;
using Masterkey.Server.Safety;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;

namespace Masterkey.Server;

/// <summary>
/// 注入階段 2：所有模組與 profile 都載入後執行（PostLoad 之後）。順序有意義：
/// 先刷新 filter，存檔檢查才看得到其他模組晚加入的位置；否則合法的掛載會被誤判而拆下。
/// </summary>
[Injectable(TypePriority = OnLoadOrder.PostLoad + 1)]
public class LateRefreshHook(
    ISptLogger<LateRefreshHook> logger,
    SptDatabaseAdapter db,
    EconomyIntegrator economy,
    DbFactsWriter facts,
    ProfileSafetyRunner safety,
    MasterkeyState state) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        Guard("refresh", Refresh);
        Guard("diagnostics", facts.Write);
        Guard("bots", () =>
        {
            if (!state.Injected) return;
            logger.Info($"[Masterkey] economy: botPoolsCleaned={economy.CleanBotPools()}");
        });
        Guard("profiles", safety.Run);
        // 各階段耗時寫成一行（diagnostics 只在 Verbose 時寫檔，仍計入）。
        logger.Info(StartupTiming.Line(state.Timings, safety.FixedProfiles));
        return Task.CompletedTask;
    }

    private void Refresh()
    {
        if (!state.Injected) return;
        try
        {
            var plan = RefreshPlanner.Build(db.Snapshot(), state.Config);
            var result = PlanApplier.Apply(plan, db);
            if (result.Success) logger.Info($"[Masterkey] {plan.Summary}");
            else logger.Warning($"MK-S008 late filter refresh failed: {result.Exception?.Message}; keeping initial filters");
        }
        catch (Exception e)
        {
            logger.Warning($"MK-S008 late filter refresh failed: {e.Message}; keeping initial filters");
        }
    }

    private void Guard(string name, Action action)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            action();
            state.Timings.Add((name, watch.Elapsed.TotalMilliseconds));
        }
        catch (Exception e)
        {
            logger.Error($"[Masterkey] {name} failed: {e}");
        }
    }
}

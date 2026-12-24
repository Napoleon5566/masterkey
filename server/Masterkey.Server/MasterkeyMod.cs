using System.Reflection;
using Masterkey.Core;
using Masterkey.Core.Config;
using Masterkey.Core.Injection;
using Masterkey.Core.Versioning;
using Masterkey.Server.Adapters;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Utils;

namespace Masterkey.Server;

/// <summary>注入階段 1：SaveCallbacks 之前最晚的時點；任何例外都不能讓 server 起不來。</summary>
[Injectable(TypePriority = OnLoadOrder.SaveCallbacks - 1)]
public class MasterkeyMod(
    ISptLogger<MasterkeyMod> logger,
    ModHelper modHelper,
    SptDatabaseAdapter db,
    EconomyIntegrator economy,
    MasterkeyState state) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            Run(watch);
        }
        catch (Exception e)
        {
            logger.Error($"[Masterkey] unexpected failure: {e}");
        }
        return Task.CompletedTask;
    }

    /// <summary>記下從上一個時點到現在的耗時。</summary>
    private void Lap(System.Diagnostics.Stopwatch watch, string name)
    {
        state.Timings.Add((name, watch.Elapsed.TotalMilliseconds));
        watch.Restart();
    }

    private void Run(System.Diagnostics.Stopwatch watch)
    {
        state.ModDir = modHelper.GetAbsolutePathToModFolder(Assembly.GetExecutingAssembly());
        var (cfg, warnings) = ConfigLoader.Load(state.ModDir);
        state.Config = cfg;
        warnings.ForEach(Log);
        CheckVersion();

        var planned = InjectionPlanner.Build(db.Snapshot(), cfg, BundleManifestReader.Read(state.ModDir));
        if (!planned.Success)
        {
            logger.Error(planned.Error!.ToString());
            logger.Warning("MK-S029 economy integration skipped: item not injected");
            return;
        }
        var plan = planned.Plan!;
        foreach (var w in plan.Warnings) Log(w);

        (db.HandbookCategory, db.HandbookPriceRoubles) = economy.PlanHandbook(cfg);
        db.FleaAllow = cfg.FleaAllow;
        var result = PlanApplier.Apply(plan, db);
        if (!result.Success)
        {
            logger.Error($"{result.Error}\n{result.Exception}");
            logger.Warning("MK-S029 economy integration skipped: item not injected");
            return;
        }
        Lap(watch, "inject");
        state.Injected = true;
        state.ShotgunDispersion = plan.ShotgunDispersion;
        logger.Success($"[Masterkey] {plan.Summary}");

        var locale = economy.ApplyLocales(cfg);
        var trader = economy.ApplyTrader(cfg);
        economy.BlacklistForBots();
        Lap(watch, "economy");
        logger.Info($"[Masterkey] economy: handbook=ok locale={locale} trader={trader}");
    }

    private void CheckVersion()
    {
        string? version;
        try
        {
            version = ProgramStatics.SPT_VERSION()?.ToString();
        }
        catch (Exception)
        {
            version = null;
        }
        var r = SptVersionCheck.Evaluate(version);
        if (r.Status == VersionStatus.Ok) logger.Info(r.Log);
        else logger.Warning(r.Log);
    }

    private void Log(Warning w)
    {
        switch (w.Severity)
        {
            case Severity.Error: logger.Error(w.ToString()); break;
            case Severity.Warn: logger.Warning(w.ToString()); break;
            default: logger.Info(w.ToString()); break;
        }
    }
}

using System.Text;
using System.Text.Json;
using Masterkey.Core;
using Masterkey.Core.Injection;
using Masterkey.Core.Safety;
using Masterkey.Server.Adapters;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Utils;

namespace Masterkey.Server.Safety;

/// <summary>存檔安全流程：掃描每個 profile，必要時備份、修正、儲存。</summary>
[Injectable(InjectionType.Singleton)]
public class ProfileSafetyRunner(
    ISptLogger<ProfileSafetyRunner> logger,
    SaveServer saves,
    MailSendService mail,
    JsonUtil json,
    SptDatabaseAdapter db,
    MasterkeyState state)
{
    /// <summary>上一次 Run 修正（寫入）的 profile 數。</summary>
    public int FixedProfiles { get; private set; }

    public void Run()
    {
        FixedProfiles = 0;
        var cfg = state.Config;
        var backupRoot = System.IO.Path.Combine(state.ModDir, "backups");
        var backup = new BackupStore(backupRoot, cfg.Safety.BackupKeep);
        var model = db.Snapshot();
        var report = new StringBuilder();
        var (removed, touched) = (0, 0);
        foreach (var (sessionId, profile) in saves.GetProfiles())
        {
            var pid = sessionId.ToString();
            try
            {
                var inventory = profile.CharacterData?.PmcData?.Inventory?.Items;
                if (inventory is null) continue;
                var view = new ProfileView(pid, inventory.Select(ToView).ToList());
                if (!state.Injected)
                {
                    if (view.Items.Any(i => ModIds.All.Contains(i.Tpl))) logger.Warning($"MK-S039 profile {pid} contains Masterkey items but the item is not loaded; see README");
                    continue;
                }
                var fix = ProfileScanner.Scan(view, model, cfg);
                if (!fix.NeedsBackup) continue;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var result = ProfileFixer.Apply(fix, new SptProfileEditor(sessionId, profile, inventory, saves, mail, json), backup, cfg.Safety.MailOnDetach);
                if (result.Changed)
                {
                    FixedProfiles++;
                    logger.Info(Masterkey.Core.Diagnostics.StartupTiming.ProfileLine(pid, watch.Elapsed.TotalMilliseconds));
                }
                foreach (var w in result.Warnings)
                {
                    if (w.Severity == Severity.Error) logger.Error(w.ToString());
                    else logger.Warning(w.ToString());
                }
                if (cfg.UninstallEnabled && result.Changed)
                {
                    touched++;
                    removed += result.Removed;
                    foreach (var a in fix.Actions.OfType<RemoveAll>())
                        report.AppendLine($"profile {pid}: item {a.ItemId} at {a.Location}; contents: {(a.Contents.Count == 0 ? "none" : string.Join(", ", a.Contents))}");
                }
            }
            catch (Exception e)
            {
                logger.Error($"MK-S034 profile {pid} could not be processed: {e.Message}; left unchanged");
            }
        }
        if (cfg.UninstallEnabled) FinishUninstall(backupRoot, report, removed, touched);
    }

    private void FinishUninstall(string backupRoot, StringBuilder report, int removed, int profiles)
    {
        var path = System.IO.Path.Combine(state.ModDir, "UNINSTALL_REPORT.txt");
        try
        {
            File.WriteAllText(path, report.ToString());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.Warning($"[Masterkey] report not written: {e.Message}");
        }
        logger.Success($"[Masterkey] UNINSTALL complete: removed {removed} item(s) from {profiles} profile(s). Backups: {backupRoot}. Report: {path}. Now stop the server and delete the Masterkey mod folder.");
    }

    internal static ProfileItem ToView(Item i) => new(i.Id.ToString(), i.Template.ToString(), i.ParentId, i.SlotId, ReadLocation(i.Location));

    /// <summary>Cartridges 內的 location 是整數；grid 位置是物件，不算序號。</summary>
    internal static int? ReadLocation(object? location) => location switch
    {
        int n => n,
        long n => (int)n,
        double n => (int)n,
        JsonElement { ValueKind: JsonValueKind.Number } e when e.TryGetInt32(out var n) => n,
        _ => null,
    };
}

/// <summary>IProfileEditor 的 SPT 實作。</summary>
internal sealed class SptProfileEditor(MongoId sessionId, SptProfile profile, List<Item> inventory, SaveServer saves, MailSendService mail, JsonUtil json) : IProfileEditor
{
    public byte[] Snapshot() => Encoding.UTF8.GetBytes(json.Serialize(profile) ?? throw new InvalidOperationException("profile did not serialize"));

    public void Mail(string itemId, string message)
    {
        var tree = Tree(itemId).Select(i => i with { }).ToList();   // 信件服務可能改寫 ID；保留原物件給 RemoveTree
        mail.SendSystemMessageToPlayer(sessionId, message, tree);
    }

    public void RemoveTree(string itemId)
    {
        var ids = Tree(itemId).Select(i => i.Id).ToHashSet();
        inventory.RemoveAll(i => ids.Contains(i.Id));
    }

    public void Save() => saves.SaveProfileAsync(sessionId).GetAwaiter().GetResult();

    private List<Item> Tree(string rootId)
    {
        var view = new ProfileView("", inventory.Select(ProfileSafetyRunner.ToView).ToList());
        var ids = view.DescendantsOf(rootId).Select(i => i.Id).Prepend(rootId).ToHashSet();
        return inventory.Where(i => ids.Contains(i.Id.ToString())).ToList();
    }
}

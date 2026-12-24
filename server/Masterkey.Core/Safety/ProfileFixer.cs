namespace Masterkey.Core.Safety;

/// <summary>對單一 profile 的修改操作，由 adapter 實作。</summary>
public interface IProfileEditor
{
    byte[] Snapshot();

    /// <summary>把物品連同子物品寄給玩家。失敗時拋出例外，物品保持原位。</summary>
    void Mail(string itemId, string message);

    void RemoveTree(string itemId);

    void Save();
}

public sealed record FixResult(IReadOnlyList<Warning> Warnings, bool Changed, int Removed, string? BackupPath);

/// <summary>先備份並驗證，再修改；一個 profile 的失敗不影響其他 profile。</summary>
public static class ProfileFixer
{
    public const string MailEn = "Your Masterkey (or its shells) could not stay where it was because of a compatibility change. The items are attached to this message.";
    public const string MailZh = "由於相容性變更，你的 Masterkey（或其中的子彈）無法留在原位，已附在此信件中。";
    public static readonly string MailText = MailEn + "\n\n" + MailZh;

    public static FixResult Apply(ProfileFix fix, IProfileEditor profile, IBackup backup, bool mailOnDetach = true)
    {
        var warnings = new List<Warning>();
        var pid = fix.ProfileId;
        if (!fix.NeedsBackup) return new FixResult(warnings, false, 0, null);
        string? path;
        try
        {
            path = backup.Write(pid, profile.Snapshot());
        }
        catch (Exception e)
        {
            warnings.Add(new("MK-S034", Severity.Error, $"profile {pid} could not be processed: {e.Message}; left unchanged"));
            return new FixResult(warnings, false, 0, null);
        }
        if (path is null)
        {
            warnings.Add(new("MK-S033", Severity.Error, $"backup failed for {pid}; profile left unchanged"));
            return new FixResult(warnings, false, 0, null);
        }

        var changed = false;
        var removed = 0;
        var overCapacity = 0;
        try
        {
            foreach (var group in fix.Actions.OfType<RemoveOrphan>().GroupBy(a => a.Tpl))
            {
                foreach (var a in group)
                {
                    profile.RemoveTree(a.ItemId);
                    changed = true;
                }
                warnings.Add(new("MK-S031", Severity.Warn, $"profile {pid}: removed orphan ammo {group.Key} x{group.Count()}"));
            }
            foreach (var a in fix.Actions)
            {
                switch (a)
                {
                    case RemoveAll all:
                        profile.RemoveTree(all.ItemId);
                        changed = true;
                        removed++;
                        break;
                    case MailOut m when TryMail(profile, m.ItemId, pid, warnings):
                        changed = true;
                        if (m.OverCapacity) overCapacity++;
                        break;
                    case Detach d when !mailOnDetach:
                        warnings.Add(new("MK-S035", Severity.Warn, $"profile {pid}: mail failed for {d.ItemId}; kept in place, will retry next start"));
                        break;
                    case Detach d when TryMail(profile, d.ItemId, pid, warnings):
                        changed = true;
                        warnings.Add(new("MK-S030", Severity.Warn, $"profile {pid}: detached Masterkey {d.ItemId} from {d.ParentTpl}/{d.Slot}; mailed"));
                        break;
                }
            }
            if (overCapacity > 0) warnings.Add(new("MK-S032", Severity.Warn, $"profile {pid}: {overCapacity} round(s) over capacity mailed"));
            if (changed) profile.Save();
        }
        catch (Exception e)
        {
            warnings.Add(new("MK-S034", Severity.Error, $"profile {pid} could not be processed: {e.Message}; left unchanged"));
            return new FixResult(warnings, false, removed, path);
        }
        return new FixResult(warnings, changed, removed, path);
    }

    private static bool TryMail(IProfileEditor profile, string itemId, string pid, List<Warning> warnings)
    {
        try
        {
            profile.Mail(itemId, MailText);
            profile.RemoveTree(itemId);
            return true;
        }
        catch (Exception)
        {
            warnings.Add(new("MK-S035", Severity.Warn, $"profile {pid}: mail failed for {itemId}; kept in place, will retry next start"));
            return false;
        }
    }
}

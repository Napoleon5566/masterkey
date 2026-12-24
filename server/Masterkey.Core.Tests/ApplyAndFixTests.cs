using Masterkey.Core.Config;
using Masterkey.Core.Economy;
using Masterkey.Core.Injection;
using Masterkey.Core.Model;
using Masterkey.Core.Safety;
using Xunit;
using static Masterkey.Core.Tests.SynthDb;

namespace Masterkey.Core.Tests;

public class PlanApplierTests
{
    private sealed class FakeTarget(int failAt = 0) : IPlanTarget
    {
        public List<string> State { get; } = [];
        private int _step;

        private Action Do(string what)
        {
            if (++_step == failAt) throw new InvalidOperationException("injected fault");
            if (State.Contains(what)) return () => { };
            State.Add(what);
            return () => State.Remove(what);
        }

        public Action CreateGhost(GhostDraft d) => Do("ghost");
        public Action CreateMasterkey(MasterkeyDraft d) => Do("masterkey");
        public Action AddFilter(FilterAdd a) => Do($"filter:{a.ParentId}");
        public Action AddConflict(ConflictAdd a) => Do($"conflict:{a.ItemId}");
    }

    private static InjectionPlan Plan() => InjectionPlanner.Build(Basic(), new ServerConfig(), TestBundle.Manifest).Plan!;

    [Fact]
    public void Applies_every_step()
    {
        var t = new FakeTarget();
        Assert.True(PlanApplier.Apply(Plan(), t).Success);
        Assert.Equal(5, t.State.Count);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Failure_at_any_step_rolls_everything_back(int step)
    {
        var t = new FakeTarget(step);
        var r = PlanApplier.Apply(Plan(), t);
        Assert.False(r.Success);
        Assert.Equal($"MK-S005 injection failed at step {step}; rolled back", r.Error!.ToString());
        Assert.Empty(t.State);
    }

    [Fact]
    public void Applying_twice_equals_applying_once()
    {
        var t = new FakeTarget();
        PlanApplier.Apply(Plan(), t);
        var once = t.State.ToList();
        PlanApplier.Apply(Plan(), t);
        Assert.Equal(once, t.State);
    }

    [Fact]
    public void Refresh_failure_keeps_the_phase_1_state()
    {
        var plan = new RefreshPlan([new FilterAdd(B1, ContainerKind.Slots, "mod_launcher", A1), new FilterAdd(B2, ContainerKind.Slots, "mod_launcher", A1)], [], []);
        var t = new FakeTarget(2);
        Assert.False(PlanApplier.Apply(plan, t).Success);
        Assert.Empty(t.State);
    }
}

public class HandbookPlannerTests
{
    [Fact]
    public void Missing_category_falls_back_with_a_warning()
    {
        var (cat, w) = HandbookPlanner.Category(null);
        Assert.Equal(HandbookPlanner.FallbackCategory, cat);
        Assert.Equal("MK-S023", w!.Code);
        Assert.Null(HandbookPlanner.Category("abc").Warning);
    }

    [Fact]
    public void Price_uses_the_current_rate()
    {
        Assert.Equal(32000, HandbookPlanner.PriceRoubles(320, "USD", _ => 100));
        Assert.Equal(320, HandbookPlanner.PriceRoubles(320, "RUB", _ => null));
        Assert.Throws<InvalidOperationException>(() => HandbookPlanner.PriceRoubles(1, "EUR", _ => null));
    }
}

public class BackupStoreTests
{
    private static string Dir() => Directory.CreateTempSubdirectory("mk-backup-").FullName;

    [Fact]
    public void Writes_a_byte_exact_copy()
    {
        var path = new BackupStore(Dir(), 10, () => new DateTime(2026, 11, 6, 1, 2, 3, DateTimeKind.Utc)).Write("p1", [1, 2, 3]);
        Assert.EndsWith("20261106-010203Z.json", path);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path!));
    }

    [Fact]
    public void Unwritable_root_returns_null()
    {
        var file = Path.Combine(Dir(), "blocked");
        File.WriteAllText(file, "x");
        Assert.Null(new BackupStore(file, 10).Write("p1", [1]));
    }

    [Fact]
    public void Rotation_keeps_the_newest()
    {
        var root = Dir();
        var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var store = new BackupStore(root, 10, () => t);
        for (var i = 0; i < 11; i++)
        {
            store.Write("p1", [(byte)i]);
            t = t.AddMinutes(1);
        }
        var files = Directory.GetFiles(Path.Combine(root, "p1")).Select(Path.GetFileName).Order().ToList();
        Assert.Equal(10, files.Count);
        Assert.DoesNotContain("20260101-000000Z.json", files);
    }

    [Fact]
    public void Same_second_does_not_overwrite()
    {
        var root = Dir();
        var store = new BackupStore(root, 10, () => new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.NotEqual(store.Write("p1", [1]), store.Write("p1", [2]));
    }
}

public class ProfileFixerTests
{
    private sealed class FakeProfile : IProfileEditor
    {
        public bool MailFails { get; init; }
        public bool SnapshotFails { get; init; }
        public List<string> Mailed { get; } = [];
        public List<string> Removed { get; } = [];
        public int Saves { get; private set; }

        public byte[] Snapshot() => SnapshotFails ? throw new InvalidOperationException("bad profile") : [1];

        public void Mail(string itemId, string message)
        {
            if (MailFails) throw new IOException("mail down");
            Assert.Contains(ProfileFixer.MailZh, message);
            Mailed.Add(itemId);
        }

        public void RemoveTree(string itemId) => Removed.Add(itemId);

        public void Save() => Saves++;
    }

    private sealed class FakeBackup(string? path) : IBackup
    {
        public int Writes { get; private set; }

        public string? Write(string profileId, byte[] bytes)
        {
            Writes++;
            return path;
        }
    }

    private static readonly ProfileFix Detaching = new("p1", [new Detach("mk", "b1", "mod_launcher")]);

    [Fact]
    public void Nothing_to_do_means_no_backup_and_no_save()
    {
        var (p, b) = (new FakeProfile(), new FakeBackup("x"));
        var r = ProfileFixer.Apply(new ProfileFix("p1", []), p, b);
        Assert.False(r.Changed);
        Assert.Equal(0, b.Writes);
        Assert.Equal(0, p.Saves);
    }

    [Fact]
    public void Detach_mails_then_removes_and_saves()
    {
        var p = new FakeProfile();
        var r = ProfileFixer.Apply(Detaching, p, new FakeBackup("x"));
        Assert.Equal(["mk"], p.Mailed);
        Assert.Equal(["mk"], p.Removed);
        Assert.Equal(1, p.Saves);
        Assert.Equal("MK-S030 profile p1: detached Masterkey mk from b1/mod_launcher; mailed", Assert.Single(r.Warnings).ToString());
    }

    [Fact]
    public void Mail_failure_keeps_the_item_in_place()
    {
        var p = new FakeProfile { MailFails = true };
        var r = ProfileFixer.Apply(Detaching, p, new FakeBackup("x"));
        Assert.Empty(p.Removed);
        Assert.Equal(0, p.Saves);
        Assert.Equal("MK-S035", Assert.Single(r.Warnings).Code);
    }

    [Fact]
    public void Backup_failure_leaves_the_profile_untouched()
    {
        var p = new FakeProfile();
        var r = ProfileFixer.Apply(Detaching, p, new FakeBackup(null));
        Assert.Empty(p.Mailed);
        Assert.Equal("MK-S033 backup failed for p1; profile left unchanged", Assert.Single(r.Warnings).ToString());
    }

    [Fact]
    public void Broken_profile_reports_S034()
    {
        var r = ProfileFixer.Apply(Detaching, new FakeProfile { SnapshotFails = true }, new FakeBackup("x"));
        Assert.Equal("MK-S034", Assert.Single(r.Warnings).Code);
    }

    [Fact]
    public void Orphans_are_counted_per_template()
    {
        var p = new FakeProfile();
        var r = ProfileFixer.Apply(new ProfileFix("p1", [new RemoveOrphan("a", "t"), new RemoveOrphan("b", "t")]), p, new FakeBackup("x"));
        Assert.Equal(["a", "b"], p.Removed);
        Assert.Equal("MK-S031 profile p1: removed orphan ammo t x2", Assert.Single(r.Warnings).ToString());
    }

    [Fact]
    public void Overflow_reports_S032()
    {
        var p = new FakeProfile();
        var r = ProfileFixer.Apply(new ProfileFix("p1", [new MailOut("a", true), new MailOut("b", true), new MailOut("c", false)]), p, new FakeBackup("x"));
        Assert.Equal(["a", "b", "c"], p.Mailed);
        Assert.Equal("MK-S032 profile p1: 2 round(s) over capacity mailed", Assert.Single(r.Warnings).ToString());
    }

    [Fact]
    public void Uninstall_removes_without_mailing()
    {
        var p = new FakeProfile();
        var r = ProfileFixer.Apply(new ProfileFix("p1", [new RemoveAll("m1", "x", []), new RemoveAll("m2", "y", [])]), p, new FakeBackup("x"));
        Assert.Empty(p.Mailed);
        Assert.Equal(2, r.Removed);
        Assert.Equal(1, p.Saves);
    }
}

using System.Text.Json;
using Masterkey.Logic.Animation;
using Xunit;

namespace Masterkey.Logic.Tests.Animation;

/// <summary>依 state 進度回報泵動與逐發裝填的時間點，逾時與提前離開。</summary>
public class AnimTrackTests
{
    private static readonly int Pump = MasterkeyAnim.Pump.ShortNameHash;
    private static readonly int Shell = MasterkeyAnim.ShellIn.ShortNameHash;
    private const int Idle = 12345;

    private static AnimSample At(int hash, float nt, int next = 0, float nextNt = 0) => new AnimSample(hash, nt, next, nextNt);

    [Fact]
    public void Pump_marks_arrive_in_order_once()
    {
        var t = new AnimTrack(MasterkeyAnim.Pump, 0, 0.75, At(Idle, 0.5f));
        Assert.Empty(t.Step(0.01, At(Idle, 0.6f, Pump, 0.02f)).Crossed);
        Assert.Equal(new[] { AnimMark.EjectCasing }, t.Step(0.25, At(Pump, 0.45f)).Crossed);
        Assert.Empty(t.Step(0.3, At(Pump, 0.5f)).Crossed);
        var last = t.Step(0.4, At(Pump, 0.72f));
        Assert.Equal(new[] { AnimMark.PumpCommitted }, last.Crossed);
        Assert.False(last.TimedOut);
        Assert.True(t.Done);
        Assert.Empty(t.Step(0.5, At(Pump, 0.9f)).Crossed);
    }

    [Fact]
    public void A_long_frame_crosses_both_marks()
    {
        var t = new AnimTrack(MasterkeyAnim.Pump, 0, 0.75, At(Idle, 0f));
        Assert.Equal(new[] { AnimMark.EjectCasing, AnimMark.PumpCommitted }, t.Step(0.5, At(Pump, 0.8f)).Crossed);
    }

    [Fact]
    public void Times_out_when_the_state_never_plays()
    {
        var t = new AnimTrack(MasterkeyAnim.Pump, 10, 0.75, At(Idle, 0f));
        Assert.False(t.Step(10.7, At(Idle, 0.3f)).TimedOut);
        var step = t.Step(10.8, At(Idle, 0.4f));
        Assert.True(step.TimedOut);
        Assert.Equal(new[] { AnimMark.EjectCasing, AnimMark.PumpCommitted }, step.Crossed);
        Assert.True(t.Done);
    }

    [Fact]
    public void Leaving_early_expires_the_remaining_marks()
    {
        var t = new AnimTrack(MasterkeyAnim.Pump, 0, 0.75, At(Idle, 0f));
        Assert.Equal(new[] { AnimMark.EjectCasing }, t.Step(0.25, At(Pump, 0.46f)).Crossed);
        var step = t.Step(0.3, At(Idle, 0.1f));
        Assert.True(step.TimedOut);
        Assert.Equal(new[] { AnimMark.PumpCommitted }, step.Crossed);
    }

    [Fact]
    public void Next_shell_waits_for_the_new_instance()
    {
        // 上一發在 0.6 時要求下一發；舊實例到 0.95 前都不算
        var t = new AnimTrack(MasterkeyAnim.ShellIn, 0, 0.7, At(Shell, 0.6f));
        Assert.Empty(t.Step(0.1, At(Shell, 0.8f)).Crossed);
        Assert.Empty(t.Step(0.18, At(Shell, 0.96f, Shell, 0.01f)).Crossed); // 自我轉換：新實例在下一個 state
        Assert.Empty(t.Step(0.3, At(Shell, 0.3f)).Crossed);
        Assert.Equal(new[] { AnimMark.ShellInserted }, t.Step(0.45, At(Shell, 0.6f)).Crossed);
    }

    [Fact]
    public void Stale_instance_leaving_clears_the_wait()
    {
        var t = new AnimTrack(MasterkeyAnim.ShellIn, 0, 2, At(Shell, 0.7f));
        Assert.Empty(t.Step(0.2, At(Idle, 0f)).Crossed);
        Assert.False(t.Step(0.2, At(Idle, 0f)).TimedOut); // 還沒進入新實例，不算提前離開
        Assert.Equal(new[] { AnimMark.ShellInserted }, t.Step(0.5, At(Shell, 0.75f)).Crossed);
    }

    [Fact]
    public void Next_shell_alternates_between_the_two_states()
    {
        var a = MasterkeyAnim.ShellIn.ShortNameHash;
        var b = MasterkeyAnim.ShellIn2.ShortNameHash;
        Assert.Same(MasterkeyAnim.ShellIn2, MasterkeyAnim.NextShell(At(a, 0.6f)));
        Assert.Same(MasterkeyAnim.ShellIn, MasterkeyAnim.NextShell(At(b, 0.6f)));
        Assert.Same(MasterkeyAnim.ShellIn2, MasterkeyAnim.NextShell(At(b, 0.97f, a, 0.02f))); // 轉換中以下一個為準
        Assert.Same(MasterkeyAnim.ShellIn, MasterkeyAnim.NextShell(At(Idle, 0f)));
        Assert.NotEqual(a, b);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Directory.Build.props"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("repo root not found");
    }

    [Fact]
    public void Table_matches_the_controller_spec()
    {
        var path = Path.Combine(RepoRoot(), "unity", "MasterkeyAssets", "Assets", "Masterkey", "Editor", "AnimControllerSpec.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var mk = doc.RootElement.GetProperty("masterkey");
        Assert.Equal(MasterkeyAnim.Layer, mk.GetProperty("layer").GetString());
        Assert.Equal(MasterkeyAnim.Triggers, mk.GetProperty("parameters").EnumerateArray().Select(p => p.GetString()!).ToArray());
        var states = mk.GetProperty("states").EnumerateArray().ToArray();
        Assert.Equal(MasterkeyAnim.All.Count, states.Length);
        for (var i = 0; i < states.Length; i++)
        {
            var s = MasterkeyAnim.All[i];
            Assert.Equal(s.Name, states[i].GetProperty("name").GetString());
            Assert.Equal(s.ShortNameHash, states[i].GetProperty("shortNameHash").GetInt32());
            Assert.Equal(s.LengthSec, states[i].GetProperty("lengthSec").GetSingle(), 4);
            var marks = states[i].GetProperty("marks").EnumerateArray()
                .Select(m => new MarkSpec(Enum.Parse<AnimMark>(m.GetProperty("name").GetString()!), m.GetProperty("normalizedTime").GetSingle())).ToArray();
            Assert.Equal(s.Marks, marks);
        }
    }

    /// <summary>泵動動畫播完前扳機一律忽略。</summary>
    [Fact]
    public void Trigger_is_blocked_until_the_pump_clip_finishes()
    {
        var ads = MasterkeyAnim.PumpAds.ShortNameHash;
        Assert.True(MasterkeyAnim.BlocksTrigger(At(Idle, 1.1f, Pump, 0.01f), 0.05));   // 進入泵動的轉換中
        Assert.True(MasterkeyAnim.BlocksTrigger(At(Pump, 0.77f), 0.62));             // PumpCommitted 之後、手還在收回
        Assert.True(MasterkeyAnim.BlocksTrigger(At(ads, 0.99f), 0.79));
        Assert.False(MasterkeyAnim.BlocksTrigger(At(Pump, 1.0f, Idle, 0.01f), 0.8)); // 播完、轉回待機
        Assert.False(MasterkeyAnim.BlocksTrigger(At(Idle, 0.2f), 0.9));
        Assert.False(MasterkeyAnim.BlocksTrigger(At(Pump, 0.5f), 1.2));              // 超過長度 + 0.2 秒：動畫卡住不鎖死扳機
        Assert.False(MasterkeyAnim.BlocksTrigger(At(Pump, 0.5f), double.PositiveInfinity)); // 沒有泵動過
    }
}

using System.Collections.Generic;
using System.Linq;
using Masterkey.Logic.Feed;
using Xunit;
using static Masterkey.Logic.Tests.Feed.FeedStateMachineTests;

namespace Masterkey.Logic.Tests.Feed;

/// <summary>HUD 與檢查彈藥文字。</summary>
public class FeedTextTests
{
    private static readonly Dictionary<string, string> Short = new() { ["B"] = "Buck", ["S"] = "Slug", ["F"] = "Flech" };

    private static string? Lookup(string tpl) => Short.TryGetValue(tpl, out var s) ? s : null;

    [Fact]
    public void HudShowsChamberTubeAndChamberedAmmo() =>
        Assert.Equal("MK 1+2  Slug", FeedText.Hud(FeedState.Create(ChamberSlot.Live(S1), new[] { B1, B2 }), Lookup));

    [Fact]
    public void SpentChamberShowsZeroAndADash() =>
        Assert.Equal("MK 0+1  —", FeedText.Hud(FeedState.Create(ChamberSlot.Spent(B1), new[] { S1 }), Lookup));

    [Fact]
    public void EmptyChamberShowsZeroAndADash() =>
        Assert.Equal("MK 0+0  —", FeedText.Hud(FeedState.Create(ChamberSlot.Empty, new Round[0]), Lookup));

    [Fact] // 格子 C=S1、1=B1、3=F1（中間空著）
    public void HudMatchesTheStashView()
    {
        var slots = new SlotContent?[] { new(S1, 1), new(B1, 1), null, new(F1, 1) };
        var state = FeedMapping.Load(slots.ToList(), TubeThenPump).State;
        Assert.Equal("MK 1+2  Slug", FeedText.Hud(state, Lookup));
    }

    [Fact] // 檢查彈藥
    public void CheckAmmoShowsExactCountsAndTheName()
    {
        var s = FeedState.Create(ChamberSlot.Live(S1), new[] { B1, B2 });
        Assert.Equal("Chamber 1 / Tube 2: Slug", FeedText.CheckAmmo(s, Lookup));
        Assert.Equal((3, 4), FeedText.Totals(s, FeedConfig.Default));
    }

    [Fact] // Hud.Style = Native 比照原生 870：只算彈倉、上限 3、技能熟練度、下一發（頂端）的彈種、非折疊機構
    public void NativeCheckCountsTheTubeLikeThe870()
    {
        var s = FeedState.Create(ChamberSlot.Live(S1), new[] { B1, F1 });
        Assert.Equal((2, 3, 1, "F", false), FeedText.NativeCheck(s, FeedConfig.Default, 1));
        var empty = FeedState.Create(ChamberSlot.Live(S1), new Round[0]);
        Assert.Equal((0, 3, 0, (string?)null, false), FeedText.NativeCheck(empty, FeedConfig.Default, 0));
    }

    [Fact] // 預設和遊戲原本一樣的顯示
    public void TheDefaultStyleIsNative() => Assert.Equal(HudStyle.Native, default(HudStyle));

    [Fact] // 找不到名稱時退回模板 ID，不顯示空白
    public void UnknownNameFallsBackToTheTemplate() =>
        Assert.Equal("MK 1+0  X", FeedText.Hud(FeedState.Create(ChamberSlot.Live(new Round("x", "X")), new Round[0]), Lookup));
}

// 診斷檔：feedSnapshot 是 FeedState 的 JSON
public class FeedSnapshotTests
{
    [Fact]
    public void SnapshotListsChamberTubeAndAction()
    {
        var s = FeedState.Create(ChamberSlot.Live(S1), new[] { B1, F1 }) with { Action = new Pumping(true, MalfunctionKind.Jam) };
        var j = FeedSnapshot.ToJson(s);
        Assert.Equal("Live", (string?)j["chamber"]!["kind"]);
        Assert.Equal("s1", (string?)j["chamber"]!["itemId"]);
        Assert.Equal(new[] { "b1", "f1" }, j["tube"]!.AsArray().Select(t => (string?)t!["itemId"]).ToArray());
        Assert.Equal("Pumping", (string?)j["action"]!["kind"]);
        Assert.True((bool)j["action"]!["long"]!);
        Assert.Equal("Jam", (string?)j["action"]!["resume"]);
    }

    [Fact]
    public void IdleWithEmptyChamber()
    {
        var j = FeedSnapshot.ToJson(FeedState.Create(ChamberSlot.Empty, new Round[0]));
        Assert.Equal("Empty", (string?)j["chamber"]!["kind"]);
        Assert.Null(j["chamber"]!["itemId"]);
        Assert.Equal("Idle", (string?)j["action"]!["kind"]);
        Assert.Empty(j["tube"]!.AsArray());
    }
}

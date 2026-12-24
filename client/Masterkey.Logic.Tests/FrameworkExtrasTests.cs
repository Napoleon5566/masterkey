using Masterkey.Logic.Framework;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Masterkey.Logic.Tests;

public class CompatLogicTests
{
    private static LoadedPlugin P(string guid, string name = "x", string version = "1.0.0") => new(guid, name, version);

    // 判斷部分（通知本身要在遊戲中確認）
    [Fact]
    public void FikaIsWarnedWithTheSpecText()
    {
        var r = CompatLogic.Detect(new[] { P("com.fika.core", "Fika.Core"), P("com.SPT.core") }, CompatLogic.DefaultWarnGuids);
        var w = Assert.Single(r.Warnings);
        Assert.Equal("com.fika.core", w.Plugin.Guid);
        Assert.Equal("Masterkey: Fika is not supported; multiplayer sync is not implemented", w.Notice);
    }

    [Fact]
    public void SainIsNotWarnedButReported()
    {
        var r = CompatLogic.Detect(new[] { P("me.sol.sain", "SAIN", "4.5.0") }, CompatLogic.DefaultWarnGuids);
        Assert.Empty(r.Warnings);
        Assert.Equal("4.5.0", r.Sain!.Version);
    }

    [Fact]
    public void ExtraGuidsCanBeAdded()
    {
        var r = CompatLogic.Detect(new[] { P("com.other.mod", "Other") }, CompatLogic.DefaultWarnGuids + ", com.other.mod");
        Assert.Equal("Masterkey: Other is not supported; it is not tested with the Masterkey", Assert.Single(r.Warnings).Notice);
    }

    [Fact]
    public void NothingLoadedNothingWarned()
    {
        Assert.Empty(CompatLogic.Detect(new[] { P("com.SPT.core") }, CompatLogic.DefaultWarnGuids).Warnings);
        Assert.Empty(CompatLogic.Detect(new[] { P("com.fika.core") }, "").Warnings);
    }

    // GUID 或 DLL 檔名任一符合就算偵測到
    private static LoadedPlugin F(string guid, string name, string file) => new(guid, name, "1.0.0", file);

    [Fact]
    public void RealismWithAWrongGuidIsFoundByItsDll()
    {
        var r = CompatLogic.Detect(new[] { F("com.realism.guessedwrong", "SPT Realism", "RealismMod.dll") },
            CompatLogic.DefaultWarnGuids, CompatLogic.DefaultWarnDlls);
        var w = Assert.Single(r.Warnings);
        Assert.Equal("dll", w.MatchedBy);
        Assert.Equal("Masterkey: Realism is not supported; its weapon and ballistics changes are not tested with the Masterkey", w.Notice);
    }

    [Fact]
    public void FikaInARenamedDllIsFoundByItsGuid()
    {
        var w = Assert.Single(CompatLogic.Detect(new[] { F("com.fika.core", "Fika.Core", "Fika.Core.renamed.dll") },
            CompatLogic.DefaultWarnGuids, CompatLogic.DefaultWarnDlls).Warnings);
        Assert.Equal("guid", w.MatchedBy);
        Assert.Equal("Masterkey: Fika is not supported; multiplayer sync is not implemented", w.Notice);
    }

    [Fact]
    public void BothMatchesGiveOneNotice()
    {
        var w = Assert.Single(CompatLogic.Detect(new[] { F("com.fika.core", "Fika.Core", "Fika.Core.dll") },
            CompatLogic.DefaultWarnGuids, CompatLogic.DefaultWarnDlls).Warnings);
        Assert.Equal("guid+dll", w.MatchedBy);
    }

    [Theory]
    [InlineData("realismmod.DLL")]
    [InlineData(@"C:\SPT\BepInEx\plugins\RealismMod.dll")]
    public void DllNamesIgnoreCaseAndFolders(string file) =>
        Assert.Single(CompatLogic.Detect(new[] { F("x", "x", file) }, "", CompatLogic.DefaultWarnDlls).Warnings);

    [Fact]
    public void OtherDllsAndEmptyFileNamesAreIgnored()
    {
        Assert.Empty(CompatLogic.Detect(new[] { F("x", "x", "SAIN.dll"), F("y", "y", "") }, CompatLogic.DefaultWarnGuids, CompatLogic.DefaultWarnDlls).Warnings);
        Assert.Empty(CompatLogic.Detect(new[] { F("x", "x", "RealismMod.dll") }, CompatLogic.DefaultWarnGuids, "").Warnings);
    }

    [Theory]
    [InlineData("a, b;c,,a", new[] { "a", "b", "c" })]
    [InlineData("", new string[0])]
    [InlineData(null, new string[0])]
    public void ParsesTheGuidList(string? setting, string[] expected) => Assert.Equal(expected, CompatLogic.ParseGuids(setting));
}

public class DiagnosticsBuilderTests
{
    private static readonly string[] TopLevel =
        { "schemaVersion", "utc", "clientBuild", "pluginVersion", "serverModVersion", "handshake", "groups", "incompatiblePlugins", "feedSnapshot", "recentLog" };

    // 欄位與 tools/check_diag.py 的 TOP_LEVEL 相同
    [Fact]
    public void BuildsTheDocumentedFields()
    {
        var groups = new GroupStateMachine();
        foreach (var g in GroupStateMachine.Order) groups.SetResolved(g, g == GroupId.Hud ? new[] { "Hud:x" } : Array.Empty<string>());
        groups.Apply(_ => { });
        groups.MarkFaulted(GroupId.Feed, new InvalidOperationException("boom"));
        var snapshot = new DiagnosticsSnapshot
        {
            Utc = new DateTime(2026, 11, 8, 5, 15, 30, DateTimeKind.Utc),
            ClientBuild = "40743",
            PluginVersion = "0.1.0",
            ServerModVersion = "0.1.0",
            HandshakeState = "Ready",
            Config = new HandshakeConfig { Protocol = 1, ModVersion = "0.1.0", Injected = true, MasterkeyId = "6aed4529f2cde9ba49c8c848" },
            Groups = GroupStateMachine.Order.ToDictionary(g => g, g => DiagnosticsBuilder.Group(groups, g)),
            IncompatiblePlugins = new[] { "com.fika.core" },
            RecentLog = Enumerable.Range(0, 250).Select(i => $"line {i}").ToList(),
        };
        // 不讓 Newtonsoft 把 ISO 字串轉成 DateTime，才看得到檔案裡的原文。
        using var reader = new Newtonsoft.Json.JsonTextReader(new StringReader(DiagnosticsBuilder.Build(snapshot))) { DateParseHandling = Newtonsoft.Json.DateParseHandling.None };
        var doc = JObject.Load(reader);
        Assert.Equal(TopLevel, doc.Properties().Select(p => p.Name));
        Assert.Equal(1, (int)doc["schemaVersion"]!);
        Assert.Equal("2026-11-08T05:15:30.0000000Z", (string)doc["utc"]!);
        Assert.Equal("Ready", (string)doc["handshake"]!["state"]!);
        Assert.Equal("6aed4529f2cde9ba49c8c848", (string)doc["handshake"]!["config"]!["MasterkeyId"]!);
        Assert.Equal("Faulted", (string)doc["groups"]!["Feed"]!["state"]!);
        Assert.NotNull(doc["groups"]!["Feed"]!["faultedAt"]);
        Assert.Contains("boom", (string)doc["groups"]!["Feed"]!["lastError"]!);
        Assert.Equal("Missing", (string)doc["groups"]!["Hud"]!["state"]!);
        Assert.Equal(JTokenType.Null, doc["feedSnapshot"]!.Type);
        var log = (JArray)doc["recentLog"]!;
        Assert.Equal(200, log.Count);
        Assert.Equal("line 249", (string)log.Last!);
    }

    [Fact]
    public void FileNameHasNoColons() =>
        Assert.Equal("diag-20261108T051530Z.json", DiagnosticsBuilder.FileName(new DateTime(2026, 11, 8, 5, 15, 30, DateTimeKind.Utc)));
}

public class GroupFaultTimeTests
{
    [Fact]
    public void FaultRecordsTheTime()
    {
        var m = new GroupStateMachine();
        foreach (var g in GroupStateMachine.Order) m.SetResolved(g, Array.Empty<string>());
        m.Apply(_ => { });
        Assert.Null(m.FaultedAt(GroupId.Feed));
        var before = DateTime.UtcNow;
        m.MarkFaulted(GroupId.Feed, new Exception());
        Assert.InRange(m.FaultedAt(GroupId.Feed)!.Value, before, DateTime.UtcNow);
    }
}

// client build 取二進位欄位，不受遊戲內 Mono 少一個字元的版本字串影響
public class ClientBuildFromTests
{
    [Theory]
    [InlineData(40743, "0.16.9.4074", 40743)] // 實際讀到的字串
    [InlineData(40743, "0.16.9.40743", 40743)]
    [InlineData(0, "0.16.9.40743", 40743)]   // 二進位欄位取不到時退回字串
    [InlineData(0, "", null)]
    [InlineData(0, null, null)]
    [InlineData(0, "0.16.9.x", null)]
    public void PrefersTheNumericField(int privatePart, string? fileVersion, int? expected) =>
        Assert.Equal(expected, VersionGateLogic.ClientBuildFrom(privatePart, fileVersion));

    [Fact]
    public void TheMonoStringAloneWouldFailTheGate() =>
        Assert.Equal(GateKind.BuildMismatch, VersionGateLogic.Evaluate(VersionGateLogic.ClientBuildFrom(0, "0.16.9.4074"), "4.1.3").Kind);
}

// 主選單通知要等主選單目前可見且穩定 1.5 秒（MenuUI 在載入畫面就已建立）
public class MenuVisibleGateTests
{
    [Fact]
    public void WaitsForTheMenuToStayVisible()
    {
        var g = new MenuVisibleGate();
        Assert.False(g.Update(false, 0));
        Assert.False(g.Update(true, 10));
        Assert.False(g.Update(true, 11.4));
        Assert.True(g.Update(true, 11.5));
        Assert.True(g.Update(true, 30));
    }

    [Fact]
    public void LeavingTheMenuRestartsTheWait()
    {
        var g = new MenuVisibleGate();
        Assert.False(g.Update(true, 0));
        Assert.False(g.Update(false, 1));   // 例如淡出或進 raid
        Assert.False(g.Update(true, 2));
        Assert.False(g.Update(true, 3));
        Assert.True(g.Update(true, 3.5));
    }

    [Fact]
    public void NeverReadyWhileHidden()
    {
        var g = new MenuVisibleGate();
        for (var t = 0; t < 100; t++) Assert.False(g.Update(false, t));
    }
}

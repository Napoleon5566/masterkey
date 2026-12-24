using Masterkey.Logic.Framework;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace Masterkey.Logic.Tests;

/// <summary>需要 MK_SPT_ROOT（由 dev.cmd 設定）；沒有時略過，不算通過。只讀遊戲 dll，不寫入 SPT 安裝。</summary>
public sealed class GameDllFactAttribute : FactAttribute
{
    public GameDllFactAttribute()
    {
        if (!File.Exists(AnchorTableTests.GameDll)) Skip = "MK_SPT_ROOT is not set or has no Assembly-CSharp.dll";
    }
}

/// <summary>
/// 每個 patch 目標都有 C-xx 依據，並且在目前的遊戲 dll 中剛好定位到一個方法
/// （與 client 的 TargetLocator 同一套規則：簽章、IL 確認、AnchorMatcher）。
/// </summary>
public class AnchorTableTests
{
    public static string GameDll => Path.Combine(Environment.GetEnvironmentVariable("MK_SPT_ROOT") ?? "", "EscapeFromTarkov_Data", "Managed", "Assembly-CSharp.dll");

    [Fact]
    public void Anchor_names_are_unique()
    {
        Assert.Equal(AnchorTable.All.Count, AnchorTable.All.Select(a => (a.Group, a.Name)).Distinct().Count());
    }

    [GameDllFact]
    public void Every_anchor_resolves_to_exactly_one_method_in_the_game()
    {
        using var module = ModuleDefinition.ReadModule(GameDll, new ReaderParameters { ReadingMode = ReadingMode.Deferred, ReadSymbols = false });
        foreach (var anchor in AnchorTable.All)
        {
            var type = FindType(module, anchor.TypeName);
            Assert.True(type != null, $"{anchor.Name}: type not found: {anchor.TypeName}");
            var signature = type!.Methods
                .Where(m => m.Name == anchor.MethodName && m.Parameters.Select(p => p.ParameterType.Name).SequenceEqual(anchor.ParameterTypes))
                .ToList();
            var candidates = signature.Select(m => new AnchorCandidate(type.FullName + "." + m.Name, anchor.ConfirmCall == null || Calls(m, anchor.ConfirmCall))).ToList();
            var pick = AnchorMatcher.Pick(candidates, anchor.ConfirmCall != null);
            Assert.True(pick.Found, $"{anchor.Group}:{anchor.Name} ({anchor.Research}): {pick.Reason}");
        }
    }

    /// <summary>
    /// 檢查彈藥以 <c>Player.OnShowAmmoDetails</c> 的委派欄位顯示（event 不能從外部呼叫），
    /// 所以欄位名稱與型別也要對遊戲 dll 檢查。
    /// </summary>
    [GameDllFact]
    public void Ammo_details_event_field_exists_in_the_game()
    {
        using var module = ModuleDefinition.ReadModule(GameDll, new ReaderParameters { ReadingMode = ReadingMode.Deferred, ReadSymbols = false });
        var field = FindType(module, "EFT.Player")?.Fields.SingleOrDefault(f => f.Name == "OnShowAmmoDetails");
        Assert.NotNull(field);
        Assert.Equal("System.Action`5<System.Int32,System.Int32,System.Int32,System.String,System.Boolean>", field!.FieldType.FullName);
    }

    /// <summary>反射的巢狀型別寫法 <c>A+B</c>；Cecil 的 FullName 是 <c>A/B</c>。</summary>
    private static TypeDefinition? FindType(ModuleDefinition module, string name)
    {
        var parts = name.Split('+');
        var type = module.GetType(parts[0]);
        foreach (var nested in parts.Skip(1))
            type = type?.NestedTypes.FirstOrDefault(t => t.Name == nested);
        return type;
    }

    private static bool Calls(MethodDefinition method, string call) =>
        method.HasBody && method.Body.Instructions.Any(i =>
            (i.OpCode == OpCodes.Call || i.OpCode == OpCodes.Callvirt || i.OpCode == OpCodes.Newobj) && i.Operand is MethodReference r && Describe(r) == call);

    private static string Describe(MethodReference method) =>
        method is GenericInstanceMethod g ? g.Name + "<" + string.Join(",", g.GenericArguments.Select(a => a.Name)) + ">" : method.Name;
}

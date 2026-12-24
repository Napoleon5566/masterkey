// 從 IL2CPP 遊戲產生 dummy 組件。
//   DummyGen <GameAssembly.dll> <global-metadata.dat> <Unity 版本，例如 6000.5.7> <輸出資料夾>
// 步驟與 BepInEx 產生 interop 前的 Cpp2IL 階段相同。結束碼：0 OK / 44 無法產生。
using AssetRipper.Primitives;
using Cpp2IL.Core;
using Cpp2IL.Core.Api;
using Cpp2IL.Core.InstructionSets;
using Cpp2IL.Core.OutputFormats;
using Cpp2IL.Core.ProcessingLayers;
using LibCpp2IL;

if (args.Length != 4)
{
    Console.Error.WriteLine("usage: DummyGen <GameAssembly.dll> <global-metadata.dat> <unity version> <out dir>");
    return 44;
}
var (gameAssembly, metadata, versionText, outDir) = (args[0], args[1], args[2], args[3]);
foreach (var file in new[] { gameAssembly, metadata })
{
    if (!File.Exists(file))
    {
        Console.Error.WriteLine("[dummy] FAIL: not found: " + file);
        return 44;
    }
}
try
{
    Cpp2IL.Core.Logging.Logger.WarningLog += (message, source) => Console.WriteLine($"[cpp2il] warn [{source}] {message.Trim()}");
    Cpp2IL.Core.Logging.Logger.ErrorLog += (message, source) => Console.WriteLine($"[cpp2il] error [{source}] {message.Trim()}");
    InstructionSetRegistry.RegisterInstructionSet<X86InstructionSet>(DefaultInstructionSets.X86_32);
    InstructionSetRegistry.RegisterInstructionSet<X86InstructionSet>(DefaultInstructionSets.X86_64);

    var watch = System.Diagnostics.Stopwatch.StartNew();
    Cpp2IlApi.InitializeLibCpp2Il(gameAssembly, metadata, UnityVersion.Parse(versionText));
    var layers = new List<Cpp2IlProcessingLayer> { new AttributeInjectorProcessingLayer() };
    foreach (var layer in layers) layer.PreProcess(Cpp2IlApi.CurrentAppContext!, layers);
    foreach (var layer in layers) layer.Process(Cpp2IlApi.CurrentAppContext!);
    var assemblies = new AsmResolverDllOutputFormatDefault().BuildAssemblies(Cpp2IlApi.CurrentAppContext!);
    LibCpp2IlMain.Reset();

    Directory.CreateDirectory(outDir);
    foreach (var assembly in assemblies) assembly.Write(Path.Combine(outDir, assembly.Name + ".dll"));
    Console.WriteLine($"[dummy] OK {assemblies.Count} assemblies in {watch.Elapsed.TotalSeconds:F0} s -> {outDir}");
    return 0;
}
catch (Exception e)
{
    Console.Error.WriteLine("[dummy] FAIL: " + e);
    return 44;
}

using Masterkey.Core.Config;
using SPTarkov.DI.Annotations;

namespace Masterkey.Server;

/// <summary>階段 1 與階段 2 共用的狀態。</summary>
[Injectable(InjectionType.Singleton)]
public class MasterkeyState
{
    public ServerConfig Config { get; set; } = new();
    public string ModDir { get; set; } = "";

    /// <summary>物品定義已存在（階段 1 成功）。</summary>
    public bool Injected { get; set; }

    /// <summary>注入時算出的霰彈散布，由握手傳給 client。</summary>
    public double? ShotgunDispersion { get; set; }

    /// <summary>階段 1 的耗時（ms），階段 2 結束時和其他階段一起寫成一行。</summary>
    public List<(string Name, double Ms)> Timings { get; } = new();
}

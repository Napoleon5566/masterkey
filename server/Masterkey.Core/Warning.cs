namespace Masterkey.Core;

public enum Severity { Info, Warn, Error }

/// <summary>帶錯誤碼的訊息；由 adapter 寫進 server log。</summary>
public sealed record Warning(string Code, Severity Severity, string Message)
{
    public override string ToString() => $"{Code} {Message}";
}

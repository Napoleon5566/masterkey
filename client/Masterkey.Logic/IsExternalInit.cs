// netstandard2.1 沒有這個型別；C# record 與 init 屬性需要它（編譯器只檢查名稱）。
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit
    {
    }
}

using System.Security.Cryptography;

namespace Masterkey.Core.Safety;

public interface IBackup
{
    /// <summary>寫入並讀回比對 SHA256；成功回傳路徑，失敗回傳 null。</summary>
    string? Write(string profileId, byte[] bytes);
}

/// <summary>先寫暫存檔、改名、讀回比對，最後輪替。</summary>
public sealed class BackupStore(string root, int keep, Func<DateTime>? utcNow = null) : IBackup
{
    private readonly Func<DateTime> _now = utcNow ?? (() => DateTime.UtcNow);

    public string? Write(string profileId, byte[] bytes)
    {
        try
        {
            var dir = Path.Combine(root, profileId);
            Directory.CreateDirectory(dir);
            var stamp = _now().ToString("yyyyMMdd-HHmmss");
            var path = Path.Combine(dir, $"{stamp}Z.json");
            for (var n = 1; File.Exists(path); n++) path = Path.Combine(dir, $"{stamp}Z-{n}.json");
            var tmp = path + ".tmp";
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, path);
            if (!SHA256.HashData(File.ReadAllBytes(path)).SequenceEqual(SHA256.HashData(bytes))) return null;
            Rotate(dir);
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void Rotate(string dir)
    {
        var files = Directory.GetFiles(dir, "*.json").OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal).ToList();
        foreach (var old in files.Take(Math.Max(0, files.Count - keep))) File.Delete(old);
    }
}

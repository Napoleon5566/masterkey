using System.Text.Json;

namespace Masterkey.Core.Injection;

/// <summary>讀 bundles/bundle-manifest.json。檔案缺失或內容無效時回傳 null（MK-S004）。</summary>
public static class BundleManifestReader
{
    public const string RelativePath = "bundles/bundle-manifest.json";

    public static BundleManifest? Read(string modDir)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(modDir, RelativePath)));
            var path = doc.RootElement.GetProperty("prefabPath").GetString();
            return string.IsNullOrEmpty(path) || !path.EndsWith(".bundle", StringComparison.Ordinal) ? null : new BundleManifest(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }
}

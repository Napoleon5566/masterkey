using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Masterkey.Core.Model;

namespace Masterkey.Core.Diagnostics;

public sealed record ContainerFact(string ParentId, string Kind, string Name);

/// <summary>DbFacts：注入結果的摘要，供兩個 SPT 安裝之間比對。</summary>
public sealed record DbFacts(
    int SchemaVersion,
    string GeneratedUtc,
    string SptVersion,
    string MasterkeyVersion,
    IReadOnlyList<string> Ammo12g,
    IReadOnlyList<ContainerFact> M203Containers,
    IReadOnlyDictionary<string, string> TemplateSha256);

/// <summary>清單排序、排除 Masterkey 自身，讓 A、B 兩環境的差異只反映其他模組。</summary>
public static class DbFactsBuilder
{
    public static DbFacts Build(ItemModel db, string? sptVersion, string masterkeyVersion, string generatedUtc, Func<string, string?> templateJson)
    {
        var ammo = db.Ammo12g().Select(i => i.Id).OrderBy(i => i, StringComparer.Ordinal).ToList();
        var containers = db.ContainersAccepting(ResearchIds.M203)
            .Where(c => !ModIds.All.Contains(c.ParentId))
            .Select(c => new ContainerFact(c.ParentId, c.Kind.ToString(), c.Name))
            .OrderBy(c => c.ParentId, StringComparer.Ordinal).ThenBy(c => c.Kind, StringComparer.Ordinal).ThenBy(c => c.Name, StringComparer.Ordinal)
            .ToList();
        var hashes = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var id in ResearchIds.R870Parts.Prepend(ResearchIds.M203))
        {
            if (templateJson(id) is { } json) hashes[id] = CanonicalSha256(json);
        }
        return new DbFacts(1, generatedUtc, string.IsNullOrWhiteSpace(sptVersion) ? "unknown" : sptVersion, masterkeyVersion, ammo, containers, hashes);
    }

    /// <summary>鍵排序的正規化 JSON 的 SHA256；陣列中的 Masterkey ID 先移除。</summary>
    public static string CanonicalSha256(string json)
    {
        var node = JsonNode.Parse(json);
        var canonical = Canonical(node)?.ToJsonString(new JsonSerializerOptions { WriteIndented = false }) ?? "null";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    private static JsonNode? Canonical(JsonNode? node) => node switch
    {
        JsonObject o => new JsonObject(o.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => KeyValuePair.Create(p.Key, Canonical(p.Value)))),
        JsonArray a => new JsonArray(a.Where(v => !IsOwnId(v)).Select(Canonical).ToArray()),
        null => null,
        _ => node.DeepClone(),
    };

    private static bool IsOwnId(JsonNode? v) =>
        v is JsonValue value && value.TryGetValue<string>(out var s) && ModIds.All.Contains(s);
}

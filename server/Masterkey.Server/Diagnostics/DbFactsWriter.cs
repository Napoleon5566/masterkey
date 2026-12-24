using System.Globalization;
using System.Text.Json;
using Masterkey.Core.Diagnostics;
using Masterkey.Server.Adapters;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;

namespace Masterkey.Server.Diagnostics;

/// <summary>所有模組載入後取樣，寫到模組目錄。失敗只警告。</summary>
[Injectable(InjectionType.Singleton)]
public class DbFactsWriter(
    ISptLogger<DbFactsWriter> logger,
    SptDatabaseAdapter db,
    TemplateTable templates,
    JsonUtil json,
    MasterkeyState state)
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    public void Write()
    {
        var path = Path.Combine(state.ModDir, "diagnostics", "db_facts.json");
        try
        {
            var version = SafeVersion();
            var facts = DbFactsBuilder.Build(db.Snapshot(), version, Metadata.ModVersion,
                DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture), TemplateJson);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(facts, Options) + "\n");
            logger.Info($"[Masterkey] db facts written: {path}");
        }
        catch (Exception e)
        {
            logger.Warning($"MK-S007 diagnostics write failed: {path}: {e.Message}");
        }
    }

    private string? TemplateJson(string id) =>
        templates.Items.TryGetValue(new MongoId(id), out var t) ? json.Serialize(t) : null;

    private static string? SafeVersion()
    {
        try
        {
            return ProgramStatics.SPT_VERSION()?.ToString();
        }
        catch (Exception)
        {
            return null;
        }
    }
}

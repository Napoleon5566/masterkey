using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Masterkey.Logic.Framework
{
    /// <summary>主執行緒取的快照（快照 &lt; 5ms，寫檔在背景）。</summary>
    public sealed class DiagnosticsSnapshot
    {
        public DateTime Utc { get; set; }
        public string ClientBuild { get; set; } = "";
        public string PluginVersion { get; set; } = "";
        public string ServerModVersion { get; set; } = "";
        public string HandshakeState { get; set; } = "NotStarted";
        public string? HandshakeCode { get; set; }
        public HandshakeConfig? Config { get; set; }
        public IReadOnlyDictionary<GroupId, (GroupState State, IReadOnlyList<string> Missing, DateTime? FaultedAt, string? LastError)> Groups { get; set; }
            = new Dictionary<GroupId, (GroupState, IReadOnlyList<string>, DateTime?, string?)>();
        public IReadOnlyList<string> IncompatiblePlugins { get; set; } = Array.Empty<string>();

        /// <summary>FeedState；沒有時為 null。</summary>
        public JsonNode? FeedSnapshot { get; set; }

        public IReadOnlyList<string> RecentLog { get; set; } = Array.Empty<string>();
    }

    /// <summary>Diagnostics，schemaVersion 1。欄位順序固定，方便比對。</summary>
    public static class DiagnosticsBuilder
    {
        public const int SchemaVersion = 1;

        public static (GroupState, IReadOnlyList<string>, DateTime?, string?) Group(GroupStateMachine groups, GroupId g) =>
            (groups[g], groups.MissingTargets(g), groups.FaultedAt(g), groups.LastError(g)?.ToString());

        public static string HandshakeStateOf(StartupSequence startup)
        {
            if (startup.Gate == null || startup.Gate.Kind != GateKind.Ok) return "NotStarted";
            if (startup.HandshakeOutcome == null) return "InProgress";
            return startup.HandshakeOutcome == "ready" ? "Ready" : "Failed";
        }

        public static string Build(DiagnosticsSnapshot s)
        {
            var handshake = new JsonObject { ["state"] = s.HandshakeState };
            if (s.HandshakeCode != null) handshake["code"] = s.HandshakeCode;
            if (s.Config != null) handshake["config"] = JsonSerializer.SerializeToNode(s.Config);
            var groups = new JsonObject();
            foreach (var g in GroupStateMachine.Order)
            {
                if (!s.Groups.TryGetValue(g, out var info)) continue;
                var entry = new JsonObject { ["state"] = info.State.ToString() };
                if (info.Missing.Count > 0) entry["missingTargets"] = Strings(info.Missing);
                if (info.FaultedAt.HasValue) entry["faultedAt"] = info.FaultedAt.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
                if (info.LastError != null) entry["lastError"] = info.LastError;
                groups[g.ToString()] = entry;
            }
            var root = new JsonObject
            {
                ["schemaVersion"] = SchemaVersion,
                ["utc"] = s.Utc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                ["clientBuild"] = s.ClientBuild,
                ["pluginVersion"] = s.PluginVersion,
                ["serverModVersion"] = s.ServerModVersion,
                ["handshake"] = handshake,
                ["groups"] = groups,
                ["incompatiblePlugins"] = Strings(s.IncompatiblePlugins),
                ["feedSnapshot"] = s.FeedSnapshot,
                ["recentLog"] = Strings(s.RecentLog.Skip(Math.Max(0, s.RecentLog.Count - 200))),
            };
            return root.ToJsonString(Indented);
        }

        // 與舊版輸出相同：縮排、非 ASCII 字元不跳脫（log 中的中文路徑保持可讀）。
        private static readonly JsonSerializerOptions Indented = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        private static JsonArray Strings(IEnumerable<string> values) => new JsonArray(values.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray());

        /// <summary>模組自動維護的報告，每次覆寫同一個檔案。</summary>
        public const string ReportFileName = "report.json";

        /// <summary><c>diag-20261108T051530Z.json</c>：檔名中不能有冒號。</summary>
        public static string FileName(DateTime utc) => "diag-" + utc.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture) + ".json";
    }
}

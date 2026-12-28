namespace Masterkey.Logic.Framework
{
    /// <summary>使用者可見文字。通知一律英文並附錯誤碼。</summary>
    public static class Texts
    {
        public const int RequiredClientBuild = 40743;
        public const string MinSptVersion = "4.1.3";
        public const string MaxSptVersion = "4.1.7";

        public static string BuildMismatch(string build) => $"Masterkey disabled: unsupported game build {build} (requires {RequiredClientBuild})";

        public static string SptMismatch(string version) => $"Masterkey disabled: unsupported SPT version {version} (requires {MinSptVersion}-{MaxSptVersion})";

        public static string VersionMismatch(string server, string client) => $"Masterkey disabled: server/client mod version mismatch (server {server}, client {client})";

        public const string NotInjected = "Masterkey disabled: item not loaded on server — check the server log";
        public const string Unreachable = "Masterkey disabled: cannot reach Masterkey server mod";
        public const string ShootingMissing = "Masterkey unavailable: shooting patches failed to load (MK-C010)";
        public const string CoreMissing = "Masterkey behaviour NOT active — do not switch to the Masterkey in raid (MK-C011)";
        public const string AnimationMissing = "Masterkey animations unavailable (MK-C012)";
        public const string RuntimeError = "Masterkey error — disabled for this session. Press Ctrl+Shift+F9 to save diagnostics.";

        public static string Incompatible(string name, string detail) => $"Masterkey: {name} is not supported; {detail}";

        public static string DiagnosticsSaved(string path) => $"Masterkey diagnostics saved: {path}";

        /// <summary>寫 diag 失敗時通知原因。</summary>
        public static string DiagnosticsFailed(string reason) => $"Masterkey diagnostics failed: {reason}";

        /// <summary>群組套用後的通知（<see cref="GroupStateMachine.NoticeCode"/>）。MK-C013 只記錄，回傳 null。</summary>
        public static string? ForGroupNotice(string code)
        {
            switch (code)
            {
                case "MK-C010": return ShootingMissing;
                case "MK-C011": return CoreMissing;
                case "MK-C012": return AnimationMissing;
                default: return null;
            }
        }
    }
}

using System;

namespace Masterkey.Logic.Framework
{
    public enum GateKind { Ok, BuildMismatch, SptMismatch, SptUnknown }

    public sealed class GateResult
    {
        public GateResult(GateKind kind, string? code, string message, string sptVersion)
        {
            Kind = kind;
            Code = code;
            Message = message;
            SptVersion = sptVersion;
        }

        public GateKind Kind { get; }

        /// <summary>Ok 時為 null；否則 MK-C001 或 MK-C005。</summary>
        public string? Code { get; }

        /// <summary>Ok 時為 log 行；否則為通知文字。</summary>
        public string Message { get; }

        /// <summary>解析後的 SPT 版本（去掉 <c>+commit</c>），無法判斷時為 <c>unknown</c>。</summary>
        public string SptVersion { get; }
    }

    /// <summary>版本守門。依序檢查 client build、SPT 版本，以第一個不符的項目為準。</summary>
    public static class VersionGateLogic
    {
        public static GateResult Evaluate(int? clientBuild, string? sptVersion)
        {
            var spt = Normalize(sptVersion);
            if (clientBuild != Texts.RequiredClientBuild)
            {
                var shown = clientBuild.HasValue ? clientBuild.Value.ToString() : "unknown";
                return new GateResult(GateKind.BuildMismatch, "MK-C001", Texts.BuildMismatch(shown), spt ?? "unknown");
            }
            if (spt == null) return new GateResult(GateKind.SptUnknown, "MK-C005", Texts.SptMismatch("unknown"), "unknown");
            if (!IsSupportedSpt(spt)) return new GateResult(GateKind.SptMismatch, "MK-C005", Texts.SptMismatch(spt), spt);
            return new GateResult(GateKind.Ok, null, "ok", spt);
        }

        /// <summary>支援範圍含兩端；逐段以數字比較。</summary>
        private static bool IsSupportedSpt(string version) =>
            Version.TryParse(version, out var v) && v >= new Version(Texts.MinSptVersion) && v <= new Version(Texts.MaxSptVersion);

        /// <summary>
        /// client build 取 exe 版本資源中二進位欄位的第 4 段（<c>FilePrivatePart</c>）。
        /// 不用版本字串：遊戲內的 Mono 讀字串時會少最後一個字元，<c>0.16.9.40743</c> 變成 <c>0.16.9.4074</c>
        /// （BepInEx 的 <c>Running under Unity v0.16.9.4074</c> 也是同一個問題）。二進位欄位為 0 時才退回字串。
        /// </summary>
        public static int? ClientBuildFrom(int filePrivatePart, string? fileVersion)
        {
            if (filePrivatePart > 0) return filePrivatePart;
            var parts = (fileVersion ?? "").Trim().Split('.');
            return int.TryParse(parts[parts.Length - 1], out var build) && build > 0 ? build : (int?)null;
        }

        /// <summary><c>4.1.3+aab4874c</c> → <c>4.1.3</c>；不是三段數字時回傳 null。</summary>
        public static string? Normalize(string? version)
        {
            if (string.IsNullOrWhiteSpace(version)) return null;
            var core = version!.Trim().Split('+')[0];
            var parts = core.Split('.');
            if (parts.Length != 3) return null;
            foreach (var p in parts)
            {
                if (p.Length == 0) return null;
                foreach (var c in p)
                    if (c < '0' || c > '9') return null;
            }
            return core;
        }
    }
}

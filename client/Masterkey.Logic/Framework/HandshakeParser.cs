using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Masterkey.Logic.Framework
{
    /// <summary>握手回應內容。</summary>
    public sealed class HandshakeConfig
    {
        public int Protocol { get; set; }
        public string ModVersion { get; set; } = "";
        public bool Injected { get; set; }
        public bool UninstallMode { get; set; }
        public string MasterkeyId { get; set; } = "";
        public int TubeCapacity { get; set; }
        public int ChamberCapacity { get; set; }
        public string EmptyReloadMode { get; set; } = "";

        /// <summary>動畫不可用時的計時器；舊 server 沒有這些欄位時用預設值。</summary>
        public double PumpSeconds { get; set; } = 0.6;

        public double JamClearSeconds { get; set; } = 2.2;

        public double ShellSeconds { get; set; } = 0.55;

        /// <summary>歸零距離（m），缺少時 25。</summary>
        public double ZeroDistanceM { get; set; } = 25;
        public double VelocityPercent { get; set; }
        public double ShotgunDispersionMultiplier { get; set; }

        /// <summary>
        /// Masterkey 的霰彈散布（870 原廠槍管 × 倍率）。原生在 launcher 沒有槍管子物品時讀 ghost 的整數欄位，
        /// client 以此值覆寫 <c>Launcher.ShotgunDispersionBase</c>。null：舊 server 或沒有注入，不覆寫。
        /// </summary>
        public double? ShotgunDispersion { get; set; }
        public IReadOnlyDictionary<string, string> Decisions { get; set; } = new Dictionary<string, string>();
    }

    public sealed class HandshakeResult
    {
        private HandshakeResult(HandshakeConfig? config, string? code, string detail, string notice)
        {
            Config = config;
            Code = code;
            Detail = detail;
            Notice = notice;
        }

        public HandshakeConfig? Config { get; }

        /// <summary>null 表示 Ready；否則為 MK-C002 或 MK-C003。</summary>
        public string? Code { get; }

        /// <summary>寫進 log 的原因。</summary>
        public string Detail { get; }

        /// <summary>給玩家的通知文字；Ready 時為空字串。</summary>
        public string Notice { get; }

        public bool Ready => Code == null;

        public static HandshakeResult Ok(HandshakeConfig config) => new HandshakeResult(config, null, "ready", "");

        public static HandshakeResult Fail(string code, string detail, HandshakeConfig? config = null, string? notice = null) =>
            new HandshakeResult(config, code, detail, notice ?? DefaultNotice(code));

        private static string DefaultNotice(string code)
        {
            switch (code)
            {
                case "MK-C003": return Texts.NotInjected;
                case "MK-C004": return Texts.Unreachable;
                default: return Texts.VersionMismatch("unknown", "unknown");
            }
        }
    }

    /// <summary>握手回應的驗證規則。</summary>
    public static class HandshakeParser
    {
        public const int Protocol = 1;

        private static readonly Regex Hex24 = new Regex("^[0-9a-f]{24}$", RegexOptions.CultureInvariant);

        public static HandshakeResult Parse(string? json, string clientVersion)
        {
            JObject root;
            try
            {
                root = JObject.Parse(json ?? "");
            }
            catch (JsonException e)
            {
                // 格式錯誤視為協定不符。
                return HandshakeResult.Fail("MK-C002", "malformed response: " + e.Message);
            }

            HandshakeConfig config;
            try
            {
                config = Read(root);
            }
            catch (Exception e) when (e is JsonException || e is FormatException || e is InvalidCastException || e is ArgumentException)
            {
                return HandshakeResult.Fail("MK-C002", "malformed response: " + e.Message);
            }

            if (config.Protocol != Protocol)
                return HandshakeResult.Fail("MK-C002", $"protocol {config.Protocol}, client expects {Protocol}", config);
            var serverMajor = Major(config.ModVersion);
            var clientMajor = Major(clientVersion);
            if (serverMajor == null || clientMajor == null || serverMajor != clientMajor)
                return HandshakeResult.Fail("MK-C002", $"server {config.ModVersion}, client {clientVersion}", config);
            // 未注入時 server 不一定給得出 ID，所以先判斷注入。
            if (!config.Injected)
                return HandshakeResult.Fail("MK-C003", "item not injected on the server", config);
            if (!Hex24.IsMatch(config.MasterkeyId))
                return HandshakeResult.Fail("MK-C002", $"ids.masterkey '{config.MasterkeyId}' is not 24 hex digits", config);
            return HandshakeResult.Ok(config);
        }

        private static HandshakeConfig Read(JObject root)
        {
            var decisions = new Dictionary<string, string>();
            if (root["decisions"] is JObject d)
                foreach (var p in d.Properties()) decisions[p.Name] = (string?)p.Value ?? "";
            return new HandshakeConfig
            {
                Protocol = Required<int>(root, "protocol"),
                ModVersion = Required<string>(root, "modVersion"),
                Injected = Required<bool>(root, "injected"),
                UninstallMode = (bool?)root["uninstallMode"] ?? false,
                MasterkeyId = (string?)root["ids"]?["masterkey"] ?? "",
                TubeCapacity = (int?)root["feed"]?["tubeCapacity"] ?? 0,
                ChamberCapacity = (int?)root["feed"]?["chamberCapacity"] ?? 0,
                EmptyReloadMode = (string?)root["feed"]?["emptyReloadMode"] ?? "",
                PumpSeconds = (double?)root["feed"]?["pumpSeconds"] ?? 0.6,
                JamClearSeconds = (double?)root["feed"]?["jamClearSeconds"] ?? 2.2,
                ShellSeconds = (double?)root["feed"]?["shellSeconds"] ?? 0.55,
                VelocityPercent = (double?)root["firing"]?["velocityPercent"] ?? 0,
                ShotgunDispersionMultiplier = (double?)root["firing"]?["shotgunDispersionMultiplier"] ?? 1,
                ZeroDistanceM = (double?)root["firing"]?["zeroDistanceM"] ?? 25,
                ShotgunDispersion = (double?)root["firing"]?["shotgunDispersion"] is double sd && sd > 0 ? sd : (double?)null,
                Decisions = decisions,
            };
        }

        private static T Required<T>(JObject root, string key)
        {
            var token = root[key];
            if (token == null || token.Type == JTokenType.Null) throw new FormatException($"missing '{key}'");
            return token.ToObject<T>()!;
        }

        /// <summary>semver 主版本號；不是 <c>x.y.z</c> 形式時回傳 null。</summary>
        public static int? Major(string? version)
        {
            if (string.IsNullOrEmpty(version)) return null;
            var core = version!.Split('+', '-')[0];
            var parts = core.Split('.');
            if (parts.Length != 3) return null;
            foreach (var p in parts)
                if (!int.TryParse(p, out _)) return null;
            return int.Parse(parts[0]);
        }
    }
}

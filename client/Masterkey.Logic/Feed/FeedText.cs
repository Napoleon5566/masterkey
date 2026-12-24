using System;

namespace Masterkey.Logic.Feed
{
    /// <summary>
    /// 剩餘子彈的顯示方式（client 設定 <c>Hud.Style</c>）。
    /// <c>Native</c>（預設）：比照原生，沒有 HUD，檢查彈藥依技能估算。<c>Masterkey</c>：常駐 HUD（另需 Hud.Enabled），檢查彈藥顯示膛與彈倉的精確數量。
    /// </summary>
    public enum HudStyle { Native, Masterkey }

    /// <summary>
    /// HUD 與檢查彈藥的顯示文字（HudPresenter 的純邏輯部分）。
    /// 膛只有 Live 計為 1；Spent 與 Empty 都是 0，彈種顯示 <c>—</c>。
    /// tube 是有彈的格數，不是最大格號；膛的彈種只看 CHAMBER。
    /// </summary>
    public static class FeedText
    {
        public const string None = "—";

        public static int ChamberCount(FeedState s) => s.Chamber.Kind == ChamberKind.Live ? 1 : 0;

        /// <summary>HUD：<c>MK {c}+{t}  {ammoShort}</c>。<paramref name="shortName"/> 由彈藥模板取得已翻譯的簡稱。</summary>
        public static string Hud(FeedState s, Func<string, string?> shortName) =>
            $"MK {ChamberCount(s)}+{s.Tube.Count}  {ChamberAmmo(s, shortName)}";

        /// <summary>檢查彈藥的說明文字：<c>Chamber {c} / Tube {t}: {ammoName}</c>。</summary>
        public static string CheckAmmo(FeedState s, Func<string, string?> name) =>
            $"Chamber {ChamberCount(s)} / Tube {s.Tube.Count}: {ChamberAmmo(s, name)}";

        /// <summary>檢查彈藥顯示的總數與上限（原生面板的主文字）。</summary>
        public static (int Count, int Max) Totals(FeedState s, FeedConfig cfg) =>
            (ChamberCount(s) + s.Tube.Count, cfg.ChamberCapacity + cfg.TubeCapacity);

        /// <summary>
        /// <c>Hud.Style = Native</c> 的檢查彈藥：比照原生 870 的 <c>CheckAmmo</c>，
        /// 只算彈倉（不含膛），上限是彈倉容量，熟練度是玩家的彈匣技能，說明文字是下一發（彈倉頂端）的彈種，
        /// 用一般武器的估算顯示（不是折疊機構武器）。回傳的 <c>NextTpl</c> 為 null 時原生不顯示說明文字。
        /// </summary>
        public static (int Count, int Max, int Mastering, string? NextTpl, bool Folding) NativeCheck(FeedState s, FeedConfig cfg, int magDrillsMastering) =>
            (s.Tube.Count, cfg.TubeCapacity, magDrillsMastering, s.Tube.Count > 0 ? s.Tube[s.Tube.Count - 1].AmmoTpl : null, false);

        private static string ChamberAmmo(FeedState s, Func<string, string?> lookup)
        {
            if (s.Chamber.Kind != ChamberKind.Live || s.Chamber.Round == null) return None;
            var text = lookup(s.Chamber.Round.AmmoTpl);
            return string.IsNullOrEmpty(text) ? s.Chamber.Round.AmmoTpl : text!;
        }
    }
}

namespace Masterkey.Logic.Feed
{
    /// <summary>Diagnostics 的 <c>feedSnapshot</c>（FeedState，在 raid 中且手上是 Masterkey 時）。</summary>
    public static class FeedSnapshot
    {
        public static System.Text.Json.Nodes.JsonObject ToJson(FeedState s)
        {
            System.Text.Json.Nodes.JsonNode Round(Round r) => new System.Text.Json.Nodes.JsonObject { ["itemId"] = r.ItemId, ["ammoTpl"] = r.AmmoTpl };
            var chamber = new System.Text.Json.Nodes.JsonObject { ["kind"] = s.Chamber.Kind.ToString() };
            if (s.Chamber.Round != null)
            {
                chamber["itemId"] = s.Chamber.Round.ItemId;
                chamber["ammoTpl"] = s.Chamber.Round.AmmoTpl;
            }
            var action = new System.Text.Json.Nodes.JsonObject { ["kind"] = s.Action.GetType().Name.Replace("Action", "") };
            switch (s.Action)
            {
                case Pumping p:
                    action["long"] = p.Long;
                    action["resume"] = p.Resume?.ToString();
                    break;
                case Reloading r:
                    action["stopRequested"] = r.StopRequested;
                    break;
                case Malfunction m:
                    action["malfunction"] = m.Kind.ToString();
                    break;
            }
            return new System.Text.Json.Nodes.JsonObject
            {
                ["chamber"] = chamber,
                ["tube"] = new System.Text.Json.Nodes.JsonArray(System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(s.Tube, Round))),
                ["action"] = action,
                ["pendingDiscard"] = s.PendingDiscard,
            };
        }
    }
}

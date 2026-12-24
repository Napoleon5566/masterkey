using System.Collections.Generic;

namespace Masterkey.Logic.Animation
{
    /// <summary>client 依 state 進度觸發的時間點。不是動畫事件：遊戲收到不認得的事件會記 FATAL。</summary>
    public enum AnimMark { EjectCasing, PumpCommitted, ShellInserted }

    public sealed record MarkSpec(AnimMark Mark, float NormalizedTime);

    public sealed record AnimStateSpec(string Name, int ShortNameHash, float LengthSec, IReadOnlyList<MarkSpec> Marks);

    /// <summary>
    /// 自建 controller 中 Masterkey 自己的手部層狀態。值與 <c>tools/anim/masterkey_states.json</c>
    /// （經 controller_spec.py 寫進 AnimControllerSpec.json 的 <c>masterkey</c>）相同，由 Logic 測試比對。
    /// </summary>
    public static class MasterkeyAnim
    {
        public const string Layer = "Hands";
        public const string TriggerPump = "MK_Pump";
        public const string TriggerPumpAds = "MK_PumpAds";
        public const string TriggerReloadStart = "MK_ReloadStart";
        public const string TriggerShellIn = "MK_ShellIn";
        public const string TriggerCancel = "MK_Cancel";

        /// <summary>事件未在動畫長度 + 0.2 秒內到達時逾時（MK-C041）。</summary>
        public const double TimeoutMarginSec = 0.2;

        public static readonly AnimStateSpec Pump = new AnimStateSpec("MK PUMP", -1826054871, 0.8f,
            new[] { new MarkSpec(AnimMark.EjectCasing, 0.447f), new MarkSpec(AnimMark.PumpCommitted, 0.653f) });

        /// <summary>開鏡時的泵動：不收槍，瞄準鏡不動。時間點與 <see cref="Pump"/> 相同。</summary>
        public static readonly AnimStateSpec PumpAds = new AnimStateSpec("MK PUMP ADS", -1963738407, 0.8f,
            new[] { new MarkSpec(AnimMark.EjectCasing, 0.447f), new MarkSpec(AnimMark.PumpCommitted, 0.653f) });

        public static readonly AnimStateSpec ReloadStart = new AnimStateSpec("MK RELOAD START", 1392189876, 0.667f, new MarkSpec[0]);

        public static readonly AnimStateSpec ShellIn = new AnimStateSpec("MK SHELL IN", -1518648350, 1.0f,
            new[] { new MarkSpec(AnimMark.ShellInserted, 0.579f) });

        /// <summary>
        /// 與 <see cref="ShellIn"/> 相同，下一發輪流播放。不能自我轉換：每個狀態只有一個事件元件、只記一個上次進度，
        /// 自我轉換時新舊兩輪交替更新，聲音重複觸發。
        /// </summary>
        public static readonly AnimStateSpec ShellIn2 = new AnimStateSpec("MK SHELL IN 2", -1625865246, 1.0f,
            new[] { new MarkSpec(AnimMark.ShellInserted, 0.579f) });

        public static readonly AnimStateSpec ReloadEnd = new AnimStateSpec("MK RELOAD END", 2004011302, 0.333f, new MarkSpec[0]);

        public static readonly IReadOnlyList<AnimStateSpec> All = new[] { Pump, PumpAds, ReloadStart, ShellIn, ShellIn2, ReloadEnd };

        /// <summary>下一發要播的逐發裝填狀態：目前（或轉換中的下一個）是 A 就播 B，否則播 A。</summary>
        public static AnimStateSpec NextShell(AnimSample now) =>
            now.CurrentHash == ShellIn.ShortNameHash || now.NextHash == ShellIn.ShortNameHash ? ShellIn2 : ShellIn;

        public static readonly IReadOnlyList<string> Triggers = new[] { TriggerPump, TriggerPumpAds, TriggerReloadStart, TriggerShellIn, TriggerCancel };

        /// <summary>
        /// 泵動動畫還沒播完時不接受扳機。PumpCommitted 時膛已上好，但手還在收回待機位置；
        /// 這時擊發，遊戲由 MK PUMP → FIRE 的 0 秒轉換直接切狀態，手一幀跳 25～29 cm。
        /// 進入泵動的轉換中、或泵動狀態的標準化時間 &lt; 1 時為 true；<paramref name="sincePumpSec"/> 超過動畫長度 + 逾時寬限時一律 false（動畫卡住也不會鎖死扳機）。
        /// </summary>
        public static bool BlocksTrigger(AnimSample now, double sincePumpSec)
        {
            if (sincePumpSec < 0 || sincePumpSec > Pump.LengthSec + TimeoutMarginSec) return false;
            if (IsPump(now.NextHash)) return true;
            return IsPump(now.CurrentHash) && now.CurrentNt < 1f;
        }

        private static bool IsPump(int hash) => hash != 0 && (hash == Pump.ShortNameHash || hash == PumpAds.ShortNameHash);

        /// <summary>這個 state 是不是 Masterkey 自己的狀態。</summary>
        public static bool IsMasterkeyState(int shortNameHash)
        {
            foreach (var s in All)
                if (s.ShortNameHash == shortNameHash) return true;
            return false;
        }
    }
}

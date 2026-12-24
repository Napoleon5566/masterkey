using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using Masterkey.Client.Feed;
using Masterkey.Client.Framework;
using Masterkey.Client.Patches.Feed;
using Masterkey.Logic.Feed;
using Masterkey.Logic.Framework;
using UnityEngine;

namespace Masterkey.Client.Hud
{
    /// <summary>
    /// Hud 群組：Masterkey 為作用中武器（launcher 模式）時，在螢幕角落顯示 <c>MK {c}+{t}  {ammoShort}</c>
    ///。文字由 Logic 的 <see cref="FeedText"/> 組成；位置、大小、開關依 ClientConfig 的 Hud.*。
    /// 每幀在 Update 取狀態，OnGUI 只畫字串。
    /// </summary>
    public sealed class HudPresenter
    {
        private readonly Runtime _runtime;
        private readonly FeedBridge _bridge;
        private FeedState? _rendered;
        private string? _text;
        private GUIStyle? _style;

        public HudPresenter(Runtime runtime, FeedBridge bridge)
        {
            _runtime = runtime;
            _bridge = bridge;
        }

        public void Update()
        {
            _text = null;
            if (!_runtime.Settings.HudEnabled || !_runtime.Groups.IsOn(GroupId.Hud)) return;
            Guard.Postfix(GroupId.Hud, () =>
            {
                var player = Singleton<GameWorld>.Instance?.MainPlayer;
                if (player == null || !(player.HandsController is Player.FirearmController controller) || !controller.IsInLauncherMode()) return;
                var config = _runtime.Config;
                var launcher = controller.UnderbarrelWeapon;
                if (config == null || launcher == null || launcher.TemplateId.ToString() != config.MasterkeyId) return;
                var state = _bridge.Peek(controller);
                if (!ReferenceEquals(state, _rendered) || _textCache == null)
                {
                    var chambered = launcher.Chamber.ContainedItem as Ammo;
                    _textCache = FeedText.Hud(state, tpl => chambered != null && chambered.StringTemplateId == tpl ? chambered.ShortName.Localized() : null);
                    _rendered = state;
                }
                _text = _textCache;
            });
        }

        private string? _textCache;
        private int _preparedSize = -1;

        private static readonly string HudCharacters = BuildHudCharacters();

        private static string BuildHudCharacters()
        {
            var chars = new System.Text.StringBuilder("—");
            for (var c = ' '; c <= '~'; c++) chars.Append(c);
            return chars.ToString();
        }

        public void OnGUI()
        {
            // 樣式在第一次 OnGUI（主選單）就建立，不等到 raid 中第一次切換（避免卡頓）。
            _style ??= new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold };
            var scale = _runtime.Settings.HudScale;
            var fontSize = Mathf.RoundToInt(18 * scale);
            if (fontSize != _preparedSize)
            {
                // 動態字型第一次以這個大小畫字時要即時產生字形，會卡一幀；在主選單先產生 HUD 會用到的 ASCII 字元。
                (_style.font ?? GUI.skin.font)?.RequestCharactersInTexture(HudCharacters, fontSize, FontStyle.Bold);
                _preparedSize = fontSize;
            }
            var text = _text;
            if (text == null) return;
            _style.fontSize = fontSize;
            var size = _style.CalcSize(new GUIContent(text));
            const float margin = 24f;
            float x, y;
            switch (_runtime.Settings.HudAnchor)
            {
                case HudAnchor.BottomLeft:
                    x = margin;
                    y = Screen.height - size.y - margin;
                    break;
                case HudAnchor.TopRight:
                    x = Screen.width - size.x - margin;
                    y = margin;
                    break;
                default:
                    x = Screen.width - size.x - margin;
                    y = Screen.height - size.y - margin * 5; // 讓開原生右下角的武器資訊
                    break;
            }
            var rect = new Rect(x, y, size.x, size.y);
            var shadow = new Rect(x + 1, y + 1, size.x, size.y);
            var color = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.8f);
            GUI.Label(shadow, text, _style);
            GUI.color = color;
            GUI.Label(rect, text, _style);
        }
    }
}

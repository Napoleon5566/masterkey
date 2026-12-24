namespace Masterkey.Logic.Framework
{
    /// <summary>
    /// 主選單通知的時機：主選單畫面要「目前」可見，而且已連續可見一段時間才顯示，
    /// 避免在載入畫面或淡入時顯示而被玩家錯過。<c>MenuUI</c> 在載入前置畫面時就已建立
    /// （<c>TarkovApplication.cs:1703</c>、<c>:1731</c>），不能當作主選單已顯示的依據。
    /// 離開主選單（例如進 raid）後重新計時，排隊中的通知等回到主選單才顯示。
    /// </summary>
    public sealed class MenuVisibleGate
    {
        public const double DefaultStableSeconds = 1.5;

        private readonly double _stableSeconds;
        private double? _since;

        public MenuVisibleGate(double stableSeconds = DefaultStableSeconds)
        {
            _stableSeconds = stableSeconds;
        }

        /// <summary>每幀呼叫；回傳現在是否可以顯示主選單通知。</summary>
        public bool Update(bool menuVisible, double now)
        {
            if (!menuVisible)
            {
                _since = null;
                return false;
            }
            if (_since == null) _since = now;
            return now - _since.Value >= _stableSeconds;
        }
    }
}

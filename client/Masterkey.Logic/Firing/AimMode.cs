namespace Masterkey.Logic.Firing
{
    /// <summary>
    /// 瞄準方式（client 設定 <c>Aim.Mode</c>）。
    /// <list type="bullet">
    /// <item><c>M203</c>（預設）：比照原生 M203，用 Masterkey 自己的 <c>mod_aim_camera</c>（位置同原生 M203）。</item>
    /// <item><c>MainSight</c>：用主槍目前的瞄具。</item>
    /// </list>
    /// </summary>
    public enum AimMode { M203, MainSight }

    public static class AimSights
    {
        /// <summary>
        /// launcher 模式收集瞄準點時，是否要改收主槍瞄具（FiringSights 暫時視為非 launcher 模式）。
        /// 只有本機玩家、下掛是 Masterkey、而且設定為 MainSight 時才改；其他情況照原生。
        /// </summary>
        public static bool UseMainSights(AimMode mode, bool launcherMode, bool localPlayer, bool underbarrelIsMasterkey) =>
            mode == AimMode.MainSight && launcherMode && localPlayer && underbarrelIsMasterkey;
    }
}

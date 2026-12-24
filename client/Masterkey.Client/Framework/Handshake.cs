using System;
using System.Text;
using System.Threading.Tasks;
using Masterkey.Logic.Framework;
using SPTushonka.Common.Http;

namespace Masterkey.Client.Framework
{
    /// <summary>
    /// 在背景執行緒向 server 的握手 route 取設定，結果排回主執行緒。不在 Awake 同步等待。
    /// 自建 <c>retries = 0</c> 的 SPT HTTP client：SPT 預設的立即重試會打亂 1、2、4 秒的間隔。
    /// </summary>
    public sealed class Handshake : IHandshake
    {
        public const string Route = "/masterkey/v1/config";

        private readonly ClientLog _log;
        private int _started;

        public Handshake(ClientLog log)
        {
            _log = log;
        }

        public void Begin(Action<HandshakeConfig> onReady, Action<HandshakeResult> onFail)
        {
            // 同時只有一次握手；失敗後只能由 StartupSequence.RetryHandshake（玩家按 Retry）重新開始。
            if (System.Threading.Interlocked.Exchange(ref _started, 1) == 1) return;
            Task.Run(async () =>
            {
                HandshakeResult result;
                try
                {
                    var http = new SPTushonka.Common.Http.Client(RequestHandler.Host, RequestHandler.SessionId, 0);
                    result = await HandshakeRunner.RunAsync(
                        async () => Encoding.UTF8.GetString(await http.GetAsync(Route).ConfigureAwait(false)),
                        seconds => Task.Delay(TimeSpan.FromSeconds(seconds)),
                        MasterkeyPlugin.Version).ConfigureAwait(false);
                }
                catch (Exception e)
                {
                    result = HandshakeResult.Fail("MK-C004", "handshake crashed: " + e);
                }
                System.Threading.Interlocked.Exchange(ref _started, 0);
                MainThread.Post(() =>
                {
                    if (result.Ready) onReady(result.Config!);
                    else onFail(result);
                });
            });
            _log.Debug("handshake started");
        }
    }
}

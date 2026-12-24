using System;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Masterkey.Logic.Framework
{
    /// <summary>
    /// 首次請求加 3 次重試，間隔 1、2、4 秒；全部失敗為 MK-C004。
    /// 收到有效回應後依 <see cref="HandshakeParser"/> 判定，MK-C002、MK-C003 不重試。
    /// </summary>
    public static class HandshakeRunner
    {
        public static readonly double[] RetryDelaysSeconds = { 1, 2, 4 };

        /// <param name="fetch">取回應本文；連線失敗時拋出例外。</param>
        /// <param name="delaySeconds">等待；測試用假時鐘。</param>
        public static async Task<HandshakeResult> RunAsync(Func<Task<string>> fetch, Func<double, Task> delaySeconds, string clientVersion)
        {
            var last = "";
            for (var attempt = 0; attempt <= RetryDelaysSeconds.Length; attempt++)
            {
                if (attempt > 0) await delaySeconds(RetryDelaysSeconds[attempt - 1]).ConfigureAwait(false);
                string body;
                try
                {
                    body = await fetch().ConfigureAwait(false);
                }
                catch (Exception e)
                {
                    last = $"attempt {attempt + 1}: {e.GetType().Name}: {e.Message}";
                    continue;
                }
                if (IsSptError(body, out var error))
                {
                    last = $"attempt {attempt + 1}: {error}";
                    continue;
                }
                var result = HandshakeParser.Parse(body, clientVersion);
                if (result.Code == "MK-C002")
                    return HandshakeResult.Fail("MK-C002", result.Detail, result.Config, Texts.VersionMismatch(ServerVersion(body) ?? "unknown", clientVersion));
                return result;
            }
            return HandshakeResult.Fail("MK-C004", "no answer after 4 attempts; last " + last);
        }

        /// <summary>
        /// SPT 對不存在的 route 回 HTTP 200 與錯誤封包 <c>{"err":404,"errmsg":"UNHANDLED RESPONSE: …","data":null}</c>
        /// （server `SptHttpListener.cs:224`），等同 404：server 沒有載入 Masterkey 模組。
        /// </summary>
        public static bool IsSptError(string? body, out string message)
        {
            message = "";
            try
            {
                if (!(JToken.Parse(body ?? "") is JObject root) || root["protocol"] != null) return false;
                var err = root["err"];
                if (err == null || err.Type == JTokenType.Null) return false;
                var code = err.Type == JTokenType.Integer ? err.Value<long>().ToString() : err.ToString();
                if (code == "0" || code == "None") return false;
                message = $"server error {code}: {(string?)root["errmsg"]}";
                return true;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        private static string? ServerVersion(string body)
        {
            try
            {
                return JToken.Parse(body) is JObject root ? (string?)root["modVersion"] : null;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}

using Masterkey.Core.Handshake;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Utils;

namespace Masterkey.Server.Http;

/// <summary>
/// <c>GET /masterkey/v1/config</c>：client 握手。
/// 註冊方式同 SPT 的 BundleStaticRouter：DI 會把所有 StaticRouter 子類別注入 HttpRouter。
/// 階段 1 失敗時照樣回應，<c>injected = false</c>，讓 client 顯示 MK-C003 而不是連線失敗。
/// </summary>
[Injectable(TypePriority = OnLoadOrder.Routers)]
public class ConfigRoute(JsonUtil jsonUtil, MasterkeyState state) : StaticRouter(jsonUtil,
[
    new RouteAction<EmptyRequestData>(HandshakeResponse.Route,
        (_, _, _, _, _) => new ValueTask<string>(HandshakeResponse.Build(state.Injected, state.Config, Metadata.ModVersion, state.Injected ? state.ShotgunDispersion : null))),
]);

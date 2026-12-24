using System.Text.Json;
using Masterkey.Core;
using Masterkey.Server;
using Masterkey.Server.Http;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;
using Xunit;

namespace Masterkey.Server.Tests;

/// <summary>握手 route 經由 SPT 的 StaticRouter 回應（不啟動 server）。</summary>
public class ConfigRouteTests
{
    private static async Task<JsonElement> Get(MasterkeyState state)
    {
        var route = new ConfigRoute(new JsonUtil(Array.Empty<IJsonConverterRegistrator>()), state);
        var result = await route.HandleStaticAsync("/masterkey/v1/config", null, new MongoId(ModIds.Masterkey), "");
        return JsonDocument.Parse(Assert.IsType<string>(result)).RootElement;
    }

    [Fact]
    public async Task Answers_with_the_mod_version_and_injection_state()
    {
        var root = await Get(new MasterkeyState { Injected = true });
        Assert.Equal(1, root.GetProperty("protocol").GetInt32());
        Assert.Equal(Metadata.ModVersion, root.GetProperty("modVersion").GetString());
        Assert.True(root.GetProperty("injected").GetBoolean());
        Assert.Equal(ModIds.Masterkey, root.GetProperty("ids").GetProperty("masterkey").GetString());
    }

    [Fact] // server 端：未注入時照樣回應，讓 client 顯示 MK-C003
    public async Task Answers_when_the_item_was_not_injected()
    {
        var root = await Get(new MasterkeyState { Injected = false });
        Assert.False(root.GetProperty("injected").GetBoolean());
    }

    [Fact]
    public async Task Reads_the_state_on_every_request()
    {
        var state = new MasterkeyState { Injected = false };
        var route = new ConfigRoute(new JsonUtil(Array.Empty<IJsonConverterRegistrator>()), state);
        state.Injected = true;
        var result = (string)await route.HandleStaticAsync("/masterkey/v1/config", null, new MongoId(ModIds.Masterkey), "");
        Assert.True(JsonDocument.Parse(result).RootElement.GetProperty("injected").GetBoolean());
    }
}

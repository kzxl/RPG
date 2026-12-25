using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Configuration;
using Rpg.Api.Auth;
using Rpg.Api.Endpoints;
using Rpg.Api.Services;
using Rpg.Application.Channels;
using Rpg.Application.Contracts;
using Xunit;

namespace Rpg.Api.Tests;

public sealed class ApiTestFactory : WebApplicationFactory<Program>, IDisposable
{
    public string TempDbPath { get; } = Path.Combine(Path.GetTempPath(), $"rpg_api_test_{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = $"Data Source={TempDbPath}",
                ["Jwt:SigningKey"] = "integration-test-secret-signing-key-32chars-minimum!!"
            });
        });
    }

    public new void Dispose()
    {
        base.Dispose();
        foreach (string suffix in new[] { "", "-wal", "-shm" })
        {
            string p = TempDbPath + suffix;
            try { if (File.Exists(p)) File.Delete(p); } catch { }
        }
    }
}

public sealed class ApiEndToEndTests : IClassFixture<ApiTestFactory>
{
    private readonly ApiTestFactory _factory;

    public ApiEndToEndTests(ApiTestFactory factory)
    {
        _factory = factory;
    }

    private async Task<AuthResponse> RegisterAndLoginAsync(HttpClient client, string prefix)
    {
        string suffix = Guid.NewGuid().ToString("N")[..6];
        var reg = new RegisterRequest($"{prefix}_{suffix}", $"{prefix}_{suffix}@example.com", "StrongPass!123");
        var res = await client.PostAsJsonAsync("/api/v1/auth/register", reg);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var auth = await res.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(auth);
        Assert.False(string.IsNullOrEmpty(auth!.AccessToken));
        Assert.False(string.IsNullOrEmpty(auth.RefreshToken));
        return auth;
    }

    [Fact]
    public async Task Health_Catalog_Locale_And_Assets_AreAccessible()
    {
        using var client = _factory.CreateClient();

        var health = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);

        var catalog = await client.GetAsync("/api/v1/catalog");
        Assert.Equal(HttpStatusCode.OK, catalog.StatusCode);
        using var catDoc = JsonDocument.Parse(await catalog.Content.ReadAsStringAsync());
        Assert.True(catDoc.RootElement.GetProperty("skills").GetArrayLength() >= 10);
        Assert.True(catDoc.RootElement.GetProperty("maps").GetArrayLength() >= 3);

        var locale = await client.GetAsync("/api/v1/locale/vi");
        Assert.Equal(HttpStatusCode.OK, locale.StatusCode);

        var unauthChars = await client.GetAsync("/api/v1/characters");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthChars.StatusCode);

        var asset = await client.GetAsync("/assets/sprites/combatants/HERO_ASHWALKER.png");
        Assert.Equal(HttpStatusCode.OK, asset.StatusCode);
    }

    [Fact]
    public async Task Auth_Refresh_Character_Progression_Save_And_UserIsolation()
    {
        using var clientA = _factory.CreateClient();
        using var clientB = _factory.CreateClient();

        var authA = await RegisterAndLoginAsync(clientA, "heroA");
        var authB = await RegisterAndLoginAsync(clientB, "heroB");

        // Refresh rotates token cleanly
        var refreshRes = await clientA.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(authA.RefreshToken));
        Assert.Equal(HttpStatusCode.OK, refreshRes.StatusCode);
        var refreshed = await refreshRes.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(refreshed);
        Assert.NotEqual(authA.RefreshToken, refreshed!.RefreshToken);

        clientA.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", refreshed.AccessToken);
        clientB.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", authB.AccessToken);

        // Create Sandbox Lv.24 character
        var createRes = await clientA.PostAsJsonAsync("/api/v1/characters",
            new CreateCharacterRequest("AshVanguard", "ASSASSIN", SandboxLevel24: true));
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
        var created = await createRes.Content.ReadFromJsonAsync<CharacterSummaryDto>();
        Assert.NotNull(created);
        Assert.Equal(24, created!.Level);

        // Enter world instance
        var enterRes = await clientA.PostAsJsonAsync("/api/v1/instances/enter", new EnterInstanceRequest(created.Id));
        Assert.Equal(HttpStatusCode.OK, enterRes.StatusCode);
        var enter = await enterRes.Content.ReadFromJsonAsync<EnterWorldResponse>();
        Assert.NotNull(enter);
        Assert.True(enter!.MapTerrain.Width > 0);
        Assert.Equal(24, enter.Build.Level);

        // Cross-user isolation: User B cannot enter User A's character or access instance
        var hijackEnter = await clientB.PostAsJsonAsync("/api/v1/instances/enter", new EnterInstanceRequest(created.Id));
        Assert.Equal(HttpStatusCode.Forbidden, hijackEnter.StatusCode);

        var hijackState = await clientB.GetAsync($"/api/v1/instances/{enter.InstanceId}/state");
        Assert.Equal(HttpStatusCode.Forbidden, hijackState.StatusCode);

        // Travel to AR04 Hub and save
        var wpRes = await clientA.PostAsJsonAsync(
            $"/api/v1/instances/{enter.InstanceId}/world/waypoint",
            new WaypointRequest("AR04", 1));
        Assert.Equal(HttpStatusCode.OK, wpRes.StatusCode);

        var saveRes = await clientA.PostAsync($"/api/v1/instances/{enter.InstanceId}/save", null);
        Assert.Equal(HttpStatusCode.OK, saveRes.StatusCode);

        // Verify persisted area in character list
        var listA = await clientA.GetFromJsonAsync<List<CharacterSummaryDto>>("/api/v1/characters");
        Assert.NotNull(listA);
        Assert.Contains(listA!, c => c.Id == created.Id && c.CurrentAreaId == "AR04");

        // User A allocates attribute (sandbox Lv.24 character must have unspent points)
        Assert.True(enter.Build.UnspentAttributePoints > 0);
        var attrRes = await clientA.PostAsJsonAsync(
            $"/api/v1/instances/{enter.InstanceId}/progression/allocate-attribute",
            new AllocateAttributeRequest("dex", 1));
        Assert.Equal(HttpStatusCode.OK, attrRes.StatusCode);
    }

    [Fact]
    public async Task SignalR_JoinInstance_MoveTo_CastSkill_StreamsWorldTicks()
    {
        using var client = _factory.CreateClient();
        var auth = await RegisterAndLoginAsync(client, "realtime");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        var createRes = await client.PostAsJsonAsync("/api/v1/characters",
            new CreateCharacterRequest("StormBlade", "ARCANIST", SandboxLevel24: true));
        var created = await createRes.Content.ReadFromJsonAsync<CharacterSummaryDto>();
        Assert.NotNull(created);

        var enterRes = await client.PostAsJsonAsync("/api/v1/instances/enter", new EnterInstanceRequest(created!.Id));
        var enter = await enterRes.Content.ReadFromJsonAsync<EnterWorldResponse>();
        Assert.NotNull(enter);

        var mapReceived = new TaskCompletionSource<MapTerrainSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var tickReceived = new TaskCompletionSource<WorldTickSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var hub = new HubConnectionBuilder()
            .WithUrl($"http://localhost/hubs/game?access_token={Uri.EscapeDataString(auth.AccessToken)}", o =>
            {
                o.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
            })
            .Build();

        hub.On<MapTerrainSnapshot>("MapTerrain", snap => mapReceived.TrySetResult(snap));
        hub.On<WorldTickSnapshot>("WorldTick", snap => tickReceived.TrySetResult(snap));

        await hub.StartAsync();
        await hub.InvokeAsync("JoinInstance", enter!.InstanceId);

        var map = await mapReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var tick = await tickReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(enter.MapTerrain.AreaId, map.AreaId);
        Assert.Equal(enter.InstanceId, tick.InstanceId);

        // Send MoveTo and CastSkill commands and ensure later ticks advance cleanly
        await hub.InvokeAsync("MoveTo", enter.InstanceId, tick.Player.Position.X + 2f, tick.Player.Position.Y);
        await hub.InvokeAsync("CastSkill", enter.InstanceId, 1, null, null);
        await Task.Delay(250);

        var stateRes = await client.GetFromJsonAsync<EnterWorldResponse>($"/api/v1/instances/{enter.InstanceId}/state");
        Assert.NotNull(stateRes);
        Assert.True(stateRes!.WorldTick.ServerTick > tick.ServerTick);
    }

    [Fact]
    public async Task Channels_SharedMapSeed_MultiPlayerPresence_SwitchChannel_And_Chat()
    {
        using var clientA = _factory.CreateClient();
        using var clientB = _factory.CreateClient();

        var authA = await RegisterAndLoginAsync(clientA, "chA");
        var authB = await RegisterAndLoginAsync(clientB, "chB");
        clientA.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", authA.AccessToken);
        clientB.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", authB.AccessToken);

        // 1. Channel listing
        var channels = await clientA.GetFromJsonAsync<List<ChannelSummaryDto>>("/api/v1/channels");
        Assert.NotNull(channels);
        Assert.True(channels!.Count >= 4);

        // 2. Both players create Lv.24 characters (spawn in AR01) and enter ch-01
        var charA = await (await clientA.PostAsJsonAsync("/api/v1/characters",
            new CreateCharacterRequest("AlphaHero", "ASSASSIN", SandboxLevel24: true))).Content.ReadFromJsonAsync<CharacterSummaryDto>();
        var charB = await (await clientB.PostAsJsonAsync("/api/v1/characters",
            new CreateCharacterRequest("BetaHero", "VANGUARD", SandboxLevel24: true))).Content.ReadFromJsonAsync<CharacterSummaryDto>();
        Assert.NotNull(charA);
        Assert.NotNull(charB);

        var enterA = await (await clientA.PostAsJsonAsync("/api/v1/instances/enter",
            new EnterInstanceRequest(charA!.Id, "ch-01"))).Content.ReadFromJsonAsync<EnterWorldResponse>();
        var enterB = await (await clientB.PostAsJsonAsync("/api/v1/instances/enter",
            new EnterInstanceRequest(charB!.Id, "ch-01"))).Content.ReadFromJsonAsync<EnterWorldResponse>();
        Assert.NotNull(enterA);
        Assert.NotNull(enterB);

        // Returning/unlocked Lv.24 characters enter in their last unlocked shared town sanctuary
        Assert.Equal("ch-01", enterA!.Channel.Id);
        Assert.Equal("ch-01", enterB!.Channel.Id);
        Assert.True(enterA.MapTerrain.IsTown);
        Assert.True(enterB.MapTerrain.IsTown);
        Assert.False(enterA.MapTerrain.IsPrivateInstance);

        // Travel both players to wild field map AR01 -> isolated per solo player/party (realm-isolated instancing)
        var fieldA = await (await clientA.PostAsJsonAsync(
            $"/api/v1/instances/{enterA.InstanceId}/world/waypoint",
            new WaypointRequest("AR01", 1))).Content.ReadFromJsonAsync<ActionWorldResponse>();
        var fieldB = await (await clientB.PostAsJsonAsync(
            $"/api/v1/instances/{enterB.InstanceId}/world/waypoint",
            new WaypointRequest("AR01", 1))).Content.ReadFromJsonAsync<ActionWorldResponse>();
        Assert.NotNull(fieldA);
        Assert.NotNull(fieldB);
        Assert.True(fieldA!.MapTerrain.IsPrivateInstance);
        Assert.True(fieldB!.MapTerrain.IsPrivateInstance);
        Assert.NotEqual(fieldA.MapTerrain.AreaSeed, fieldB.MapTerrain.AreaSeed);
        Assert.DoesNotContain(fieldA.WorldTick.OtherPlayers ?? [], p => p.CharacterId == charB.Id);

        // Travel both players to Town sanctuary AR04 -> shared channel town seed & mutual presence
        var townA = await (await clientA.PostAsJsonAsync(
            $"/api/v1/instances/{enterA.InstanceId}/world/waypoint",
            new WaypointRequest("AR04", 1))).Content.ReadFromJsonAsync<ActionWorldResponse>();
        var townB = await (await clientB.PostAsJsonAsync(
            $"/api/v1/instances/{enterB.InstanceId}/world/waypoint",
            new WaypointRequest("AR04", 1))).Content.ReadFromJsonAsync<ActionWorldResponse>();
        Assert.NotNull(townA);
        Assert.NotNull(townB);
        Assert.Equal(townA!.MapTerrain.AreaSeed, townB!.MapTerrain.AreaSeed);
        Assert.False(townA.MapTerrain.IsPrivateInstance);

        var chAfterJoin = await clientA.GetFromJsonAsync<List<ChannelSummaryDto>>("/api/v1/channels");
        var ch01 = chAfterJoin!.First(c => c.Id == "ch-01");
        Assert.True(ch01.OnlinePlayers >= 2);
        Assert.True(ch01.AreaPopulation.TryGetValue("AR04", out int ar04Pop) && ar04Pop >= 2);

        // 3. Connect both over SignalR -> A sees B in OtherPlayers & receives B's chat
        var seenOther = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var chatReceived = new TaskCompletionSource<ChannelChatMessageDto>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var hubA = new HubConnectionBuilder()
            .WithUrl($"http://localhost/hubs/game?access_token={Uri.EscapeDataString(authA.AccessToken)}", o =>
            {
                o.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
            })
            .Build();
        await using var hubB = new HubConnectionBuilder()
            .WithUrl($"http://localhost/hubs/game?access_token={Uri.EscapeDataString(authB.AccessToken)}", o =>
            {
                o.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
            })
            .Build();

        hubA.On<WorldTickSnapshot>("WorldTick", snap =>
        {
            if (snap.OtherPlayers != null && snap.OtherPlayers.Any(p => p.CharacterId == charB.Id))
                seenOther.TrySetResult(true);
        });
        hubB.On<ChannelChatMessageDto>("ChatMessage", msg =>
        {
            if (msg.Message == "Hello Hearthfall!")
                chatReceived.TrySetResult(msg);
        });

        await hubA.StartAsync();
        await hubB.StartAsync();
        await hubA.InvokeAsync("JoinInstance", enterA.InstanceId);
        await hubB.InvokeAsync("JoinInstance", enterB.InstanceId);

        Assert.True(await seenOther.Task.WaitAsync(TimeSpan.FromSeconds(5)));

        await hubA.InvokeAsync("SendChat", enterA.InstanceId, "Hello Hearthfall!", "Channel");
        var receivedChat = await chatReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("ch-01", receivedChat.ChannelId);
        Assert.Equal("AlphaHero", receivedChat.SenderName);

        // 4. Player B switches to ch-02 -> different AreaSeed & disappears from A's OtherPlayers
        var switchRes = await clientB.PostAsJsonAsync(
            $"/api/v1/instances/{enterB.InstanceId}/channel/switch",
            new SwitchChannelRequest("ch-02"));
        Assert.Equal(HttpStatusCode.OK, switchRes.StatusCode);
        var switched = await switchRes.Content.ReadFromJsonAsync<SwitchChannelResponse>();
        Assert.NotNull(switched);
        Assert.Equal("ch-02", switched!.Channel.Id);
        Assert.NotEqual(townA.MapTerrain.AreaSeed, switched.MapTerrain.AreaSeed);

        var stateA = await clientA.GetFromJsonAsync<EnterWorldResponse>($"/api/v1/instances/{enterA.InstanceId}/state");
        Assert.DoesNotContain(stateA!.WorldTick.OtherPlayers ?? [], p => p.CharacterId == charB.Id);
    }
}

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Rpg.Api.Auth;
using Rpg.Api.Endpoints;
using Rpg.Api.Services;
using Rpg.Application.Contracts;
using Xunit;

namespace Rpg.Api.Tests;

public sealed class LoginAndRespawnApiTests : IClassFixture<ApiTestFactory>
{
    private readonly ApiTestFactory _factory;

    public LoginAndRespawnApiTests(ApiTestFactory factory)
    {
        _factory = factory;
    }

    private async Task<HttpClient> CreateAuthenticatedClientAsync(string prefix)
    {
        var client = _factory.CreateClient();
        string suffix = Guid.NewGuid().ToString("N")[..6];
        var res = await client.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterRequest($"{prefix}_{suffix}", $"{prefix}_{suffix}@example.com", "StrongPass!123"));
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var auth = (await res.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return client;
    }

    [Fact]
    public async Task EnterWorld_AfterDeath_RevivesAtFullHealthInLastTown_ForHotAndColdRelogin()
    {
        using var client = await CreateAuthenticatedClientAsync("relog");
        var ch = (await (await client.PostAsJsonAsync("/api/v1/characters",
            new CreateCharacterRequest("RelogHero", "ASSASSIN", SandboxLevel24: true)))
            .Content.ReadFromJsonAsync<CharacterSummaryDto>())!;

        var firstEnter = (await (await client.PostAsJsonAsync("/api/v1/instances/enter",
            new EnterInstanceRequest(ch.Id, "ch-01")))
            .Content.ReadFromJsonAsync<EnterWorldResponse>())!;

        // Visit AR15 so it becomes the last visited town, then enter combat zone AR02 and die.
        var toTown = await client.PostAsJsonAsync(
            $"/api/v1/instances/{firstEnter.InstanceId}/world/waypoint",
            new WaypointRequest("AR15", 1));
        Assert.Equal(HttpStatusCode.OK, toTown.StatusCode);

        var toField = await client.PostAsJsonAsync(
            $"/api/v1/instances/{firstEnter.InstanceId}/world/waypoint",
            new WaypointRequest("AR02", 1));
        Assert.Equal(HttpStatusCode.OK, toField.StatusCode);

        var instances = _factory.Services.GetRequiredService<GameInstanceManager>();
        var actor = instances.GetActorByCharacterId(ch.Id);
        Assert.NotNull(actor);
        await actor!.ExecuteAsync(s =>
        {
            s.Player.ApplyDamage(s.Player.MaxHealth + 999f);
            actor.MarkDirty();
            return true;
        });

        // Hot re-enter (cached live actor path) must revive and move to AR15 at full HP.
        var hotEnter = (await (await client.PostAsJsonAsync("/api/v1/instances/enter",
            new EnterInstanceRequest(ch.Id, "ch-01")))
            .Content.ReadFromJsonAsync<EnterWorldResponse>())!;
        Assert.Equal("AR15", hotEnter.MapTerrain.AreaId);
        Assert.Equal("AR15", hotEnter.Build.LastTownAreaId);
        Assert.True(hotEnter.WorldTick.Player.IsAlive);
        Assert.Equal(hotEnter.WorldTick.Player.MaxHealth, hotEnter.WorldTick.Player.Health, 1);
        Assert.Equal(hotEnter.WorldTick.Player.MaxMana, hotEnter.WorldTick.Player.Mana, 1);

        // Move back to AR02, kill player, evict instance to simulate cold reload.
        var backToField = await client.PostAsJsonAsync(
            $"/api/v1/instances/{hotEnter.InstanceId}/world/waypoint",
            new WaypointRequest("AR02", 1));
        Assert.Equal(HttpStatusCode.OK, backToField.StatusCode);

        await actor.ExecuteAsync(s =>
        {
            s.Player.ApplyDamage(s.Player.MaxHealth + 999f);
            actor.MarkDirty();
            return true;
        });
        await instances.EvictCharacterIfActiveAsync(ch.Id, saveBeforeEvict: true);

        // Cold re-enter must also revive and return to AR15 at full HP.
        var coldEnter = (await (await client.PostAsJsonAsync("/api/v1/instances/enter",
            new EnterInstanceRequest(ch.Id, "ch-01")))
            .Content.ReadFromJsonAsync<EnterWorldResponse>())!;
        Assert.Equal("AR15", coldEnter.MapTerrain.AreaId);
        Assert.Equal("AR15", coldEnter.Build.LastTownAreaId);
        Assert.True(coldEnter.WorldTick.Player.IsAlive);
        Assert.Equal(coldEnter.WorldTick.Player.MaxHealth, coldEnter.WorldTick.Player.Health, 1);
        Assert.Equal(coldEnter.WorldTick.Player.MaxMana, coldEnter.WorldTick.Player.Mana, 1);
    }

    [Fact]
    public async Task RespawnInTown_Endpoint_RevivesDeadPlayerInLastTownAtFullResources()
    {
        using var client = await CreateAuthenticatedClientAsync("rsptown");
        var ch = (await (await client.PostAsJsonAsync("/api/v1/characters",
            new CreateCharacterRequest("TownRespawnHero", "VANGUARD", SandboxLevel24: true)))
            .Content.ReadFromJsonAsync<CharacterSummaryDto>())!;

        var enter = (await (await client.PostAsJsonAsync("/api/v1/instances/enter",
            new EnterInstanceRequest(ch.Id, "ch-01")))
            .Content.ReadFromJsonAsync<EnterWorldResponse>())!;

        var toTown = await client.PostAsJsonAsync(
            $"/api/v1/instances/{enter.InstanceId}/world/waypoint",
            new WaypointRequest("AR04", 1));
        Assert.Equal(HttpStatusCode.OK, toTown.StatusCode);

        var toField = await client.PostAsJsonAsync(
            $"/api/v1/instances/{enter.InstanceId}/world/waypoint",
            new WaypointRequest("AR01", 1));
        Assert.Equal(HttpStatusCode.OK, toField.StatusCode);

        var instances = _factory.Services.GetRequiredService<GameInstanceManager>();
        var actor = instances.GetActorByCharacterId(ch.Id);
        Assert.NotNull(actor);
        await actor!.ExecuteAsync(s =>
        {
            s.Player.ApplyDamage(s.Player.MaxHealth + 999f);
            actor.MarkDirty();
            return true;
        });

        var respawnRes = await client.PostAsync($"/api/v1/instances/{enter.InstanceId}/world/respawn-town", null);
        Assert.Equal(HttpStatusCode.OK, respawnRes.StatusCode);
        var body = (await respawnRes.Content.ReadFromJsonAsync<ActionWorldResponse>())!;

        Assert.True(body.Success);
        Assert.Equal("AR04", body.MapTerrain.AreaId);
        Assert.True(body.MapTerrain.IsTown);
        Assert.True(body.WorldTick.Player.IsAlive);
        Assert.Equal(body.WorldTick.Player.MaxHealth, body.WorldTick.Player.Health, 1);
        Assert.Equal(body.WorldTick.Player.MaxMana, body.WorldTick.Player.Mana, 1);
        Assert.Equal("AR04", body.Build.LastTownAreaId);
    }
}

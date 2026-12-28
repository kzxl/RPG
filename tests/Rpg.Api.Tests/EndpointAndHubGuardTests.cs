using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Rpg.Api.Auth;
using Rpg.Api.Endpoints;
using Rpg.Api.Modules.LiveEvents;
using Rpg.Api.Modules.WorldRuntime;
using Rpg.Api.Services;
using Rpg.Application.Channels;
using Rpg.Application.Contracts;
using Xunit;

namespace Rpg.Api.Tests;

public sealed class EndpointAndHubGuardTests : IClassFixture<ApiTestFactory>
{
    private readonly ApiTestFactory _factory;

    [Fact]
    public async Task MoveToBesideClosedCache_OnlyMovesHero()
    {
        var (client, auth) = await RegisterAsync("moveOnly");
        using var disposable = client;
        var created = (await (await client.PostAsJsonAsync("/api/v1/characters",
            new CreateCharacterRequest("GroundWalker", "ARCANIST", SandboxLevel24: true)))
            .Content.ReadFromJsonAsync<CharacterSummaryDto>())!;
        var enter = (await (await client.PostAsJsonAsync("/api/v1/instances/enter", new EnterInstanceRequest(created.Id)))
            .Content.ReadFromJsonAsync<EnterWorldResponse>())!;
        var actor = _factory.Services.GetRequiredService<GameInstanceManager>().GetActorByCharacterId(created.Id)!;
        await actor.ExecuteAsync(s => { s.Player.Position = new System.Numerics.Vector2(6, 2); return true; });
        await using var hub = new HubConnectionBuilder().WithUrl(
            $"http://localhost/hubs/game?access_token={Uri.EscapeDataString(auth.AccessToken)}",
            o => o.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler()).Build();
        await hub.StartAsync();
        await hub.InvokeAsync("JoinInstance", enter.InstanceId);
        await hub.InvokeAsync("MoveTo", enter.InstanceId, 8f, 2f);
        await Task.Delay(350);
        await actor.ExecuteAsync(s => {
            Assert.False(s.IntroSupplyCacheOpened);
            Assert.True(s.Player.Position.X > 6.1f);
            return true;
        });
    }

    [Fact]
    public async Task InteractObject_SupplyCacheInFieldZone_CreditsQuestAndXpOnceAcrossInstances()
    {
        var (client, auth) = await RegisterAsync("cacheZone");
        using var disposable = client;
        var created = (await (await client.PostAsJsonAsync("/api/v1/characters",
            new CreateCharacterRequest("CacheRunner", "ASHWALKER_MALE", SandboxLevel24: false)))
            .Content.ReadFromJsonAsync<CharacterSummaryDto>())!;
        var enter = (await (await client.PostAsJsonAsync("/api/v1/instances/enter", new EnterInstanceRequest(created.Id)))
            .Content.ReadFromJsonAsync<EnterWorldResponse>())!;

        var mgr = _factory.Services.GetRequiredService<GameInstanceManager>();
        var actor = mgr.GetActorByCharacterId(created.Id)!;
        Assert.NotNull(actor.ActiveFieldZoneId);

        long xpBefore = await actor.ExecuteAsync(s =>
        {
            s.Player.Position = new System.Numerics.Vector2(6f, 2f);
            return s.Progression.ExperienceTotal;
        });

        await using var hub = new HubConnectionBuilder().WithUrl(
            $"http://localhost/hubs/game?access_token={Uri.EscapeDataString(auth.AccessToken)}",
            o => o.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler()).Build();
        await hub.StartAsync();
        await hub.InvokeAsync("JoinInstance", enter.InstanceId);

        await hub.InvokeAsync("InteractObject", enter.InstanceId, "AR01_CACHE");

        await actor.ExecuteAsync(s =>
        {
            Assert.Equal(1, s.Quests.States["QST_PROLOGUE_01"].ObjectiveCounts.GetValueOrDefault("OBJ_PRO_CACHE", 0));
            Assert.Contains("LRE013", s.UnlockedLoreIds);
            Assert.Equal(xpBefore + 60, s.Progression.ExperienceTotal);
            return true;
        });
        if (!actor.IsDirty)
        {
            var persistence = _factory.Services.GetRequiredService<CharacterPersistenceService>();
            var saved = await persistence.LoadCharacterAsync(auth.User.Id, created.Id);
            Assert.True(saved.Success && saved.Value != null);
            Assert.Equal(xpBefore + 60, saved.Value!.SaveModel.ExperienceTotal);
        }

        // Create a fresh AR01 zone instance and open the cache again: loot drops in the new zone, but no second XP/quest credit.
        var newInstRes = await client.PostAsJsonAsync(
            $"/api/v1/instances/{enter.InstanceId}/world/new-instance",
            new NewMapInstanceRequest("AR01", 1));
        Assert.Equal(HttpStatusCode.OK, newInstRes.StatusCode);

        await actor.ExecuteAsync(s => { s.Player.Position = new System.Numerics.Vector2(6f, 2f); return true; });
        await hub.InvokeAsync("InteractObject", enter.InstanceId, "AR01_CACHE");

        await actor.ExecuteAsync(s =>
        {
            Assert.Equal(1, s.Quests.States["QST_PROLOGUE_01"].ObjectiveCounts.GetValueOrDefault("OBJ_PRO_CACHE", 0));
            Assert.Equal(xpBefore + 60, s.Progression.ExperienceTotal);
            return true;
        });
    }

    public EndpointAndHubGuardTests(ApiTestFactory factory)
    {
        _factory = factory;
    }

    private async Task<(HttpClient Client, AuthResponse Auth)> RegisterAsync(string prefix)
    {
        var client = _factory.CreateClient();
        string suffix = Guid.NewGuid().ToString("N")[..6];
        var res = await client.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterRequest($"{prefix}_{suffix}", $"{prefix}_{suffix}@example.com", "StrongPass!123"));
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var auth = (await res.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return (client, auth);
    }

    [Fact]
    public async Task UntestedRestEndpoints_WorkEndToEnd_IncludingOpenApiSchema()
    {
        var (client, auth) = await RegisterAsync("restCov");
        using var _ = client;

        // OpenAPI v1 schema check (and deterministic export when EXPORT_OPENAPI=1)
        var swaggerRes = await client.GetAsync("/swagger/v1/swagger.json");
        Assert.Equal(HttpStatusCode.OK, swaggerRes.StatusCode);
        string rawSwagger = await swaggerRes.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(rawSwagger);
        Assert.True(doc.RootElement.GetProperty("paths").TryGetProperty("/api/v1/catalog", out var catPath));
        Assert.Equal(JsonValueKind.Object, catPath.ValueKind);
        if (Environment.GetEnvironmentVariable("EXPORT_OPENAPI") == "1")
        {
            string? repoRoot = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(repoRoot) && !File.Exists(Path.Combine(repoRoot, "Rpg.sln")))
                repoRoot = Path.GetDirectoryName(repoRoot);
            if (!string.IsNullOrEmpty(repoRoot))
            {
                string outPath = Path.Combine(repoRoot, "schemas", "openapi.v1.json");
                Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
                string formatted = JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = true });
                await File.WriteAllTextAsync(outPath, formatted + "\n");
            }
        }

        // /auth/me
        var meRes = await client.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.OK, meRes.StatusCode);
        var profile = (await meRes.Content.ReadFromJsonAsync<UserProfileDto>())!;
        Assert.Equal(auth.User.Id, profile.Id);

        // Create Sandbox Lv.24 character and enter world
        var ch = (await (await client.PostAsJsonAsync("/api/v1/characters",
            new CreateCharacterRequest("RestHero", "ARCANIST", SandboxLevel24: true))).Content.ReadFromJsonAsync<CharacterSummaryDto>())!;
        var enter = (await (await client.PostAsJsonAsync("/api/v1/instances/enter",
            new EnterInstanceRequest(ch.Id, "ch-01"))).Content.ReadFromJsonAsync<EnterWorldResponse>())!;

        // /world/new-instance
        var newInstRes = await client.PostAsJsonAsync(
            $"/api/v1/instances/{enter.InstanceId}/world/new-instance",
            new NewMapInstanceRequest("AR01", 1));
        Assert.Equal(HttpStatusCode.OK, newInstRes.StatusCode);

        // /progression/allocate-passive (pick root node PNS001 or first available)
        var jsonOpts = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
        var catalog = (await client.GetFromJsonAsync<CatalogResponseDto>("/api/v1/catalog", jsonOpts))!;
        Assert.Contains(catalog.CanonicalCurrencies, c => c.IsCraftingOrb);
        Assert.All(catalog.Skills, s => Assert.True(s.RangeMeters > 0));
        Assert.Contains(catalog.Maps, m => m.IsHub);
        var rootPassive = catalog.PassiveNodes.FirstOrDefault(p => string.IsNullOrEmpty(p.PrerequisiteNodeId) && !enter.Build.AllocatedPassiveIds.Contains(p.Id));
        if (rootPassive != null)
        {
            var allocRes = await client.PostAsJsonAsync(
                $"/api/v1/instances/{enter.InstanceId}/progression/allocate-passive",
                new AllocateNodeRequest(rootPassive.Id));
            Assert.True(allocRes.StatusCode is HttpStatusCode.OK or HttpStatusCode.BadRequest);
        }

        // /progression/allocate-fishbone & /refund-fishbone (root node of SKL001)
        var fbRoot = catalog.FishboneNodes.First(f => f.CoreSkillId == "SKL001" && string.IsNullOrEmpty(f.ParentNodeId));
        var fbAlloc = await client.PostAsJsonAsync(
            $"/api/v1/instances/{enter.InstanceId}/progression/allocate-fishbone",
            new AllocateNodeRequest(fbRoot.Id));
        Assert.Equal(HttpStatusCode.OK, fbAlloc.StatusCode);
        var fbRefund = await client.PostAsJsonAsync(
            $"/api/v1/instances/{enter.InstanceId}/progression/refund-fishbone",
            new AllocateNodeRequest(fbRoot.Id));
        Assert.Equal(HttpStatusCode.OK, fbRefund.StatusCode);

        // /skills/slot (re-assign unlocked primary skill + its unlocked compatible supports)
        var currentSlot = enter.Build.SkillBar.First();
        var slotRes = await client.PostAsJsonAsync(
            $"/api/v1/instances/{enter.InstanceId}/skills/slot",
            new AssignSkillSlotRequest(currentSlot.SlotIndex, currentSlot.SkillId, currentSlot.SupportIds));
        Assert.Equal(HttpStatusCode.OK, slotRes.StatusCode);

        // /inventory/attach-component (unequip MainHand, attach first applicable component)
        var uneqRes = await client.PostAsJsonAsync(
            $"/api/v1/instances/{enter.InstanceId}/inventory/unequip",
            new UnequipSlotRequest("MainHand"));
        Assert.Equal(HttpStatusCode.OK, uneqRes.StatusCode);
        var uneqBody = (await uneqRes.Content.ReadFromJsonAsync<ActionBuildResponse>())!;
        var mainHand = uneqBody.Build.BagItems.First();
        var comp = catalog.Components.First(c => c.ApplicableSlots.Contains(mainHand.Slot));
        var attachRes = await client.PostAsJsonAsync(
            $"/api/v1/instances/{enter.InstanceId}/inventory/attach-component",
            new AttachComponentRequest(mainHand.InstanceId, comp.Id));
        Assert.True(attachRes.StatusCode is HttpStatusCode.OK or HttpStatusCode.BadRequest);

        // /market/list + /market/cancel
        var listRes = await client.PostAsJsonAsync(
            $"/api/v1/instances/{enter.InstanceId}/market/list",
            new CreateMarketListingRequest(mainHand.InstanceId, "CUR_SUNDERING_EMBER", 2));
        Assert.Equal(HttpStatusCode.Created, listRes.StatusCode);
        var listings = (await client.GetFromJsonAsync<List<MarketListingDto>>("/api/v1/market"))!;
        var mine = listings.First(l => l.SellerUserId == auth.User.Id && l.Status == "Active");
        Assert.False(string.IsNullOrWhiteSpace(mine.ItemClass));
        Assert.True(mine.RequiredLevel >= 1);
        if (mainHand.AffixLines.Count > 0)
        {
            Assert.NotNull(mine.AffixLines);
            Assert.NotEmpty(mine.AffixLines!);
        }
        var cancelRes = await client.PostAsJsonAsync(
            $"/api/v1/instances/{enter.InstanceId}/market/cancel",
            new CancelMarketListingRequest(mine.Id));
        Assert.Equal(HttpStatusCode.OK, cancelRes.StatusCode);
        var cancelBody = (await cancelRes.Content.ReadFromJsonAsync<EconomyActionResult>(jsonOpts))!;
        var returnedItemId = cancelBody.Build!.BagItems.First(i => i.BaseItemId == mainHand.BaseItemId).InstanceId;

        // /inventory/salvage
        var salvageRes = await client.PostAsJsonAsync(
            $"/api/v1/instances/{enter.InstanceId}/inventory/salvage",
            new SalvageItemRequest(returnedItemId));
        Assert.Equal(HttpStatusCode.OK, salvageRes.StatusCode);

        // /world/town-portal (round-trip AR01 -> AR04 -> AR01 for Sandbox Lv.24)
        var tpHubRes = await client.PostAsJsonAsync(
            $"/api/v1/instances/{enter.InstanceId}/world/town-portal",
            new TownPortalRequest(ReturnToPrevious: false));
        Assert.Equal(HttpStatusCode.OK, tpHubRes.StatusCode);
        var tpHubBody = (await tpHubRes.Content.ReadFromJsonAsync<ActionWorldResponse>(jsonOpts))!;
        Assert.Equal("AR04", tpHubBody.MapTerrain.AreaId);

        var tpBackRes = await client.PostAsJsonAsync(
            $"/api/v1/instances/{enter.InstanceId}/world/town-portal",
            new TownPortalRequest(ReturnToPrevious: true));
        Assert.Equal(HttpStatusCode.OK, tpBackRes.StatusCode);
        var tpBackBody = (await tpBackRes.Content.ReadFromJsonAsync<ActionWorldResponse>(jsonOpts))!;
        Assert.Equal("AR01", tpBackBody.MapTerrain.AreaId);

        // /instances/{id}/chat
        var chatRes = await client.GetAsync($"/api/v1/instances/{enter.InstanceId}/chat");
        Assert.Equal(HttpStatusCode.OK, chatRes.StatusCode);
        Assert.NotNull(await chatRes.Content.ReadFromJsonAsync<List<ChannelChatMessageDto>>());

        // /admin/db/checkpoint & /admin/events/announce
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/v1/admin/dev/promote-self", null)).StatusCode);
        var login = (await (await client.PostAsJsonAsync("/api/v1/auth/login",
            new LoginRequest(auth.User.Username, "StrongPass!123"))).Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);

        var ckptRes = await client.PostAsync("/api/v1/admin/db/checkpoint", null);
        Assert.Equal(HttpStatusCode.OK, ckptRes.StatusCode);
        var ckptBody = (await ckptRes.Content.ReadFromJsonAsync<StatusMessageDto>())!;
        Assert.Equal("ok", ckptBody.Status);

        var annRes = await client.PostAsJsonAsync("/api/v1/admin/events/announce",
            new SystemAnnouncementRequest("Maintenance", "Planned check"));
        Assert.Equal(HttpStatusCode.Accepted, annRes.StatusCode);
        var annBody = (await annRes.Content.ReadFromJsonAsync<StatusMessageDto>())!;
        Assert.Equal("accepted", annBody.Status);

        // DELETE /api/v1/characters/{id}
        var delRes = await client.DeleteAsync($"/api/v1/characters/{ch.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delRes.StatusCode);

        // POST /api/v1/auth/logout invalidates refresh token
        var logoutRes = await client.PostAsJsonAsync("/api/v1/auth/logout", new LogoutRequest(login.RefreshToken));
        Assert.Equal(HttpStatusCode.NoContent, logoutRes.StatusCode);
        var refreshAfterLogout = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(login.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, refreshAfterLogout.StatusCode);
    }

    [Fact]
    public async Task GameHubGuardFilter_RejectsInvalidCoordinates_AndRateLimitsChatBurst()
    {
        var (client, auth) = await RegisterAsync("hubGuard");
        using var _ = client;

        var ch = (await (await client.PostAsJsonAsync("/api/v1/characters",
            new CreateCharacterRequest("GuardHero", "ASSASSIN", SandboxLevel24: true))).Content.ReadFromJsonAsync<CharacterSummaryDto>())!;
        var enter = (await (await client.PostAsJsonAsync("/api/v1/instances/enter",
            new EnterInstanceRequest(ch.Id, "ch-01"))).Content.ReadFromJsonAsync<EnterWorldResponse>())!;

        var guard = _factory.Services.GetRequiredService<GameHubGuardFilter>();
        long invalidBefore = guard.GetMetrics().RejectedInvalidPayloads;
        long rateLimitBefore = guard.GetMetrics().RateLimitedCalls;

        await using var hub = new HubConnectionBuilder()
            .WithUrl($"http://localhost/hubs/game?access_token={Uri.EscapeDataString(auth.AccessToken)}", o =>
            {
                o.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
            })
            .Build();

        await hub.StartAsync();
        await hub.InvokeAsync("JoinInstance", enter.InstanceId);

        // Ping echo RTT probe
        long echo = await hub.InvokeAsync<long>("Ping", 123456L);
        Assert.Equal(123456L, echo);

        // Out-of-range coordinates rejected over SignalR wire
        await Assert.ThrowsAsync<HubException>(() => hub.InvokeAsync("MoveTo", enter.InstanceId, 50_000f, 0f));
        await Assert.ThrowsAsync<HubException>(() => hub.InvokeAsync("MoveTo", enter.InstanceId, -50_000f, 0f));
        Assert.True(guard.GetMetrics().RejectedInvalidPayloads >= invalidBefore + 2);

        // Chat rate limit: 5 per 5s window -> 6th call rejected
        for (int i = 0; i < 5; i++)
        {
            await hub.InvokeAsync("SendChat", enter.InstanceId, $"msg {i}", "Channel");
        }
        var ex = await Assert.ThrowsAsync<HubException>(() => hub.InvokeAsync("SendChat", enter.InstanceId, "msg 6", "Channel"));
        Assert.Contains("rate limit", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(guard.GetMetrics().RateLimitedCalls >= rateLimitBefore + 1);
    }

    [Fact]
    public void SignalRHubOptions_ConfigureClientTimeoutAboveBrowserBackgroundTimerThrottle()
    {
        var opts = _factory.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<HubOptions>>().Value;
        Assert.Equal(TimeSpan.FromSeconds(15), opts.KeepAliveInterval);
        Assert.Equal(TimeSpan.FromSeconds(90), opts.ClientTimeoutInterval);
    }
}

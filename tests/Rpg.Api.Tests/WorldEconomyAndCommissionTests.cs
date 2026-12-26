using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Rpg.Api.Auth;
using Rpg.Api.Endpoints;
using Rpg.Api.Services;
using Rpg.Api.Services.Economy;
using Rpg.Core.Items;
using Xunit;

namespace Rpg.Api.Tests;

public sealed class WorldEconomyAndCommissionTests : IClassFixture<ApiTestFactory>
{
    private readonly ApiTestFactory _factory;

    public WorldEconomyAndCommissionTests(ApiTestFactory factory)
    {
        _factory = factory;
    }

    private async Task<(HttpClient Client, AuthResponse Auth, Guid InstanceId)> CreateWorldPlayerAsync(string prefix)
    {
        var client = _factory.CreateClient();
        string tag = Guid.NewGuid().ToString("N")[..6];
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterRequest($"{prefix}_{tag}", $"{prefix}_{tag}@example.com", "StrongPass!123"));
        Assert.Equal(HttpStatusCode.Created, reg.StatusCode);
        var auth = (await reg.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        var ch = (await (await client.PostAsJsonAsync("/api/v1/characters",
            new CreateCharacterRequest($"Eco{tag}", "ASHWALKER_MALE", SandboxLevel24: true)))
            .Content.ReadFromJsonAsync<CharacterSummaryDto>())!;
        var enter = (await (await client.PostAsJsonAsync("/api/v1/instances/enter",
            new EnterInstanceRequest(ch.Id, "ch-01")))
            .Content.ReadFromJsonAsync<EnterWorldResponse>())!;

        // Move into AR04 town hub for trade tests
        var tp = await client.PostAsJsonAsync($"/api/v1/instances/{enter.InstanceId}/world/waypoint",
            new WaypointRequest("AR04", 1));
        tp.EnsureSuccessStatusCode();

        return (client, auth, enter.InstanceId);
    }

    [Fact]
    public async Task TownTrade_CommissionsEscrow_And_StackableFlameCrystalMarket_WorkEndToEnd()
    {
        var (poster, posterAuth, posterInst) = await CreateWorldPlayerAsync("ecoP");
        var (worker, workerAuth, workerInst) = await CreateWorldPlayerAsync("ecoW");
        using var _1 = poster;
        using var _2 = worker;

        var mgr = _factory.Services.GetRequiredService<GameInstanceManager>();
        var pActor = mgr.GetOwnedActor(posterAuth.User.Id, posterInst).Value!;
        var wActor = mgr.GetOwnedActor(workerAuth.User.Id, workerInst).Value!;

        await pActor.ExecuteAsync(s => { s.CreditFlameDust(1000); return true; });
        await wActor.ExecuteAsync(s => { s.CreditComponent(WorldMaterialIds.AshOre, 10); s.CreditFlameDust(500); return true; });

        // 1. Town trade quotes & buy in AR04
        var board = await poster.GetFromJsonAsync<TownTradeBoardDto>("/api/v1/world-economy/town-trade/AR04");
        Assert.NotNull(board);
        Assert.NotEmpty(board!.Quotes);

        var buyRes = await poster.PostAsJsonAsync($"/api/v1/instances/{posterInst}/world-economy/town-trade",
            new TownTradeRequest("AR04", WorldMaterialIds.EmberHerb, 2, IsBuy: true));
        Assert.Equal(HttpStatusCode.OK, buyRes.StatusCode);

        // 2. Post Commission (escrow), Fulfill by another player, Claim Delivery by poster
        var postRes = await poster.PostAsJsonAsync($"/api/v1/instances/{posterInst}/commissions/post",
            new PostCommissionRequest("AR04", WorldMaterialIds.AshOre, 4, 200));
        Assert.Equal(HttpStatusCode.Created, postRes.StatusCode);

        var openOrders = await worker.GetFromJsonAsync<List<CommissionOrderDto>>("/api/v1/commissions?townAreaId=AR04&status=Open");
        var order = Assert.Single(openOrders!, o => o.EscrowDustAmount == 200 && o.Quantity == 4);

        var fulfillRes = await worker.PostAsync($"/api/v1/instances/{workerInst}/commissions/{order.Id}/fulfill", null);
        Assert.Equal(HttpStatusCode.OK, fulfillRes.StatusCode);

        var claimRes = await poster.PostAsync($"/api/v1/instances/{posterInst}/commissions/claim-deliveries", null);
        Assert.Equal(HttpStatusCode.OK, claimRes.StatusCode);

        int posterOre = await pActor.ExecuteAsync(s => s.ComponentStash.GetValueOrDefault(WorldMaterialIds.AshOre));
        Assert.Equal(4, posterOre);

        // 3. Stackable Market listing priced in CUR_FLAME_CRYSTAL (1 Crystal = 100 Dust)
        var listRes = await worker.PostAsJsonAsync($"/api/v1/instances/{workerInst}/market/list-stackable",
            new CreateStackableMarketListingRequest(WorldMaterialIds.AshOre, 3, FlameCrystalEconomy.IdFlameCrystal, 2));
        Assert.Equal(HttpStatusCode.Created, listRes.StatusCode);

        var market = await poster.GetFromJsonAsync<List<MarketListingDto>>("/api/v1/market?slot=Material&status=Active");
        var stackListing = Assert.Single(market!, m => m.StackMaterialId == WorldMaterialIds.AshOre && m.StackQuantity == 3);

        var buyMkt = await poster.PostAsJsonAsync($"/api/v1/instances/{posterInst}/market/buy",
            new BuyMarketListingRequest(stackListing.Id));
        Assert.Equal(HttpStatusCode.OK, buyMkt.StatusCode);

        int posterOreAfter = await pActor.ExecuteAsync(s => s.ComponentStash.GetValueOrDefault(WorldMaterialIds.AshOre));
        Assert.Equal(7, posterOreAfter);
    }
}

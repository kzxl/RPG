using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Rpg.Api.Services;
using Xunit;

namespace Rpg.Api.Tests;

public sealed class PackageAApiTests
{
    private sealed class TempApiFactory : WebApplicationFactory<Program>
    {
        public string DbPath { get; } = Path.Combine(Path.GetTempPath(), $"rpg_pkga_{Guid.NewGuid():N}.db");

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:DefaultConnection", $"Data Source={DbPath}");
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing) return;
            SqliteConnection.ClearAllPools();
            foreach (string path in new[] { DbPath, DbPath + "-wal", DbPath + "-shm" })
            {
                try { if (File.Exists(path)) File.Delete(path); } catch { }
            }
        }
    }

    [Fact]
    public async Task PackageAEndpoints_Catalog_Crucible_Spire_And_SpireLeaderboard_WorkEndToEnd()
    {
        using var factory = new TempApiFactory();
        using var client = factory.CreateClient();

        // 1. Catalog exposes Codex + Crucible payloads
        var catalog = await client.GetFromJsonAsync<JsonElement>("/api/v1/catalog");
        Assert.Equal(58, catalog.GetProperty("loreEntries").GetArrayLength());
        Assert.Equal(12, catalog.GetProperty("achievements").GetArrayLength());
        Assert.Equal(26, catalog.GetProperty("monsters").GetArrayLength());
        Assert.Equal(8, catalog.GetProperty("crucibleRecipes").GetArrayLength());

        // 2. Register, create character, enter world
        string suffix = Guid.NewGuid().ToString("N")[..8];
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new { username = $"pa_{suffix}", email = $"pa_{suffix}@test.local", password = "Password123!" });
        reg.EnsureSuccessStatusCode();
        var auth = await reg.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.GetProperty("accessToken").GetString());

        var createChar = await client.PostAsJsonAsync("/api/v1/characters", new { name = $"Spire{suffix}", archetype = "ASSASSIN", sandboxLevel24 = true });
        createChar.EnsureSuccessStatusCode();
        var characterId = (await createChar.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var enter = await client.PostAsJsonAsync("/api/v1/instances/enter", new { characterId });
        enter.EnsureSuccessStatusCode();
        var instanceId = (await enter.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("instanceId").GetGuid();

        // 3. Crucible experiment discovers BP_CMP001 & craft forges CMP001
        var expRes = await client.PostAsJsonAsync($"/api/v1/instances/{instanceId}/crafting/crucible/experiment", new
        {
            inputMaterials = new[] { "MAT_IRONSHARD", "MAT_FALLGLASSDUST" }
        });
        expRes.EnsureSuccessStatusCode();
        var expBody = await expRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("BlueprintDiscovered", expBody.GetProperty("outcome").GetString());
        Assert.Equal("BP_CMP001", expBody.GetProperty("blueprintId").GetString());

        var craftRes = await client.PostAsJsonAsync($"/api/v1/instances/{instanceId}/crafting/crucible/craft", new
        {
            blueprintId = "BP_CMP001"
        });
        craftRes.EnsureSuccessStatusCode();

        // 4. Enter Endless Spire floor 1, verify SpireFloor payload, abandon to AR04
        var spireEnter = await client.PostAsJsonAsync($"/api/v1/instances/{instanceId}/spire/enter", new
        {
            advanceNext = false,
            runSeed = 123456UL
        });
        spireEnter.EnsureSuccessStatusCode();
        var spireBody = await spireEnter.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, spireBody.GetProperty("worldTick").GetProperty("spireFloor").GetProperty("floorNumber").GetInt32());

        // Set a recorded highest floor and persist so leaderboard sort=spire returns it
        var instMgr = factory.Services.GetRequiredService<GameInstanceManager>();
        var actor = instMgr.GetActorByCharacterId(characterId)!;
        await actor.ExecuteAsync(s => { s.SpireRun.RestoreHighestFloor(6); actor.MarkDirty(); return true; });
        await instMgr.CheckpointSaveAsync(instanceId, "test_spire", forceImmediate: true);

        var lb = await client.GetFromJsonAsync<JsonElement>("/api/v1/leaderboard?sort=spire&limit=10");
        Assert.True(lb.GetArrayLength() >= 1);
        Assert.Equal(6, lb[0].GetProperty("highestSpireFloor").GetInt32());

        var spireAbandon = await client.PostAsync($"/api/v1/instances/{instanceId}/spire/abandon", null);
        spireAbandon.EnsureSuccessStatusCode();
        var abandonBody = await spireAbandon.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("AR16", abandonBody.GetProperty("mapTerrain").GetProperty("areaId").GetString());
    }
}

using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rpg.Api.Data;
using Rpg.Api.Modules.LiveEvents;
using Rpg.Api.Services;
using Rpg.Application.Contracts;
using Rpg.Application.Party;
using Xunit;

namespace Rpg.Api.Tests;

public sealed class Wave2LiveOpsIntegrationTests
{
    private sealed class TempApiFactory : WebApplicationFactory<Program>
    {
        public string DbPath { get; } = Path.Combine(Path.GetTempPath(), $"rpg_w2_{Guid.NewGuid():N}.db");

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
    public async Task ActiveLiveEvent_PropagatesXpMultiplierToLiveActor_AndShowsInDeepHealth()
    {
        using var factory = new TempApiFactory();
        using var client = factory.CreateClient();

        string suffix = Guid.NewGuid().ToString("N")[..8];
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new { username = $"adm_{suffix}", email = $"adm_{suffix}@test.local", password = "Password123!" });
        reg.EnsureSuccessStatusCode();
        var auth = await reg.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.GetProperty("accessToken").GetString());

        var promote = await client.PostAsync("/api/v1/admin/dev/promote-self", null);
        promote.EnsureSuccessStatusCode();

        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { usernameOrEmail = $"adm_{suffix}", password = "Password123!" });
        login.EnsureSuccessStatusCode();
        var adminAuth = await login.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.GetProperty("accessToken").GetString());

        var createEvt = await client.PostAsJsonAsync("/api/v1/admin/events", new
        {
            code = $"XP2_{suffix}",
            title = "Double XP",
            description = "Wave 2 live modifier test",
            eventType = "BonusXp",
            modifierValue = 2.0f,
            isActive = true
        });
        createEvt.EnsureSuccessStatusCode();

        var createChar = await client.PostAsJsonAsync("/api/v1/characters", new { name = $"Hero{suffix}", archetype = "ASSASSIN", sandboxLevel24 = false });
        createChar.EnsureSuccessStatusCode();
        var characterId = (await createChar.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var enter = await client.PostAsJsonAsync("/api/v1/instances/enter", new { characterId });
        enter.EnsureSuccessStatusCode();

        var instMgr = factory.Services.GetRequiredService<GameInstanceManager>();
        var actor = instMgr.GetActorByCharacterId(characterId);
        Assert.NotNull(actor);
        float mult = await actor!.ExecuteAsync(s => s.GetEffectiveXpMultiplier());
        Assert.Equal(2.0f, mult, 3);

        var health = await client.GetFromJsonAsync<JsonElement>("/api/v1/admin/health/deep");
        var modules = health.GetProperty("modules").EnumerateArray().Select(e => e.GetString()).ToArray();
        Assert.Contains("live-events", modules);
        Assert.Contains("admin-ops", modules);
        Assert.Contains("party", modules);
        Assert.True(health.GetProperty("instances").GetProperty("activeInstances").GetInt32() >= 1);
    }

    [Fact]
    public void PartyCombatCoordinator_UsesSharedZoneRegistryForLeaderSnapshots()
    {
        using var factory = new TempApiFactory();
        _ = factory.CreateClient();

        var coord = factory.Services.GetRequiredService<PartyCombatCoordinator>();
        var sharedZones = factory.Services.GetRequiredService<SharedZoneRegistry>();
        Assert.Same(sharedZones, coord.SharedZones);

        var leaderId = Guid.NewGuid();
        var memberId = Guid.NewGuid();
        var leader = new PartyMemberDto(leaderId, Guid.NewGuid(), "Leader", "VANGUARD", 10, "AR01", 100, 100, true, true);
        var member = new PartyMemberDto(memberId, Guid.NewGuid(), "Member", "ASSASSIN", 10, "AR01", 100, 100, true, false);
        var party = coord.Directory.CreateParty(leader, "ch-1").Value!;
        var invite = coord.Directory.InvitePlayer(leader, memberId, "ch-1").Value!;
        coord.Directory.AcceptInvite(invite.InviteId, member);

        var monster = new MonsterTickDto(Guid.NewGuid(), "MON001", "Ash Ghoul", "NormalMonster", 5, new Vec2Dto(2, 2), 100, 100, false, 0, 0);
        coord.PublishLeaderMonsters(leaderId, "AR01", [monster]);

        var memberView = coord.GetSharedMonstersForMember(memberId, "AR01");
        Assert.NotNull(memberView);
        Assert.Single(memberView!);
        Assert.Equal("MON001", memberView![0].TemplateId);
    }
}

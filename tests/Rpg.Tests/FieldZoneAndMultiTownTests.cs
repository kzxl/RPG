using System.Numerics;
using Rpg.Application.Channels;
using Rpg.Application.Runtime;
using Rpg.Application.Session;
using Rpg.Content;
using Rpg.Core.Common;
using Rpg.Core.Items;
using Rpg.Core.World;
using Xunit;

namespace Rpg.Tests;

public sealed class FieldZoneAndMultiTownTests
{
    [Fact]
    public void MultiTownCatalog_DefinesThreeTowns_FifteenNpcs_AndLoreEntries()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        Assert.Equal(16, catalog.Maps.Count);
        Assert.Equal(15, NpcCatalog.DefaultNpcs.Count);
        Assert.Contains("LRE035", catalog.LoreEntries.Keys);
        Assert.Contains("LRE036", catalog.LoreEntries.Keys);
        Assert.Contains("LRE050", catalog.LoreEntries.Keys);
        Assert.Contains("LRE058", catalog.LoreEntries.Keys);

        foreach (var townId in new[] { "AR04", "AR15", "AR16" })
        {
            Assert.True(catalog.Maps.TryGetValue(townId, out var town), $"Missing town {townId}");
            Assert.True(town.IsTown, $"{townId} must have IsTown == true");
            Assert.Equal(MapLayoutKey.Hub, town.Layout);
        }

        foreach (var fieldId in new[] { "AR01", "AR05", "AR09" })
        {
            Assert.True(catalog.Maps.TryGetValue(fieldId, out var field), $"Missing field {fieldId}");
            Assert.False(field.IsTown, $"{fieldId} must have IsTown == false");
        }

        Assert.Contains(NpcCatalog.DefaultNpcs, n => n.AreaId == "AR04");
        Assert.Contains(NpcCatalog.DefaultNpcs, n => n.AreaId == "AR15");
        Assert.Contains(NpcCatalog.DefaultNpcs, n => n.AreaId == "AR16");
    }

    [Fact]
    public void AllThreeTowns_HaveDistinctLayouts_RegionalWaygates_AndLoreNpcTriggers()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var ar04 = ProceduralMapGenerator.Generate(catalog.Maps["AR04"], 101UL);
        var ar15 = ProceduralMapGenerator.Generate(catalog.Maps["AR15"], 101UL);
        var ar16 = ProceduralMapGenerator.Generate(catalog.Maps["AR16"], 101UL);

        Assert.Contains("Hearthfall", ar04.Interactives.Single(i => i.Id == "SHRINE_HUB_BLESSING").DisplayName);
        Assert.Contains("Ironwatch", ar15.Interactives.Single(i => i.Id == "SHRINE_HUB_BLESSING").DisplayName);
        Assert.Contains("Frosthollow", ar16.Interactives.Single(i => i.Id == "SHRINE_HUB_BLESSING").DisplayName);

        Assert.Equal(MapTileType.Road, ar15.GetTileAtWorld(new Vector2(-2.5f, -0.5f)));
        Assert.Equal(MapTileType.Road, ar16.GetTileAtWorld(new Vector2(3.5f, -5.5f)));
        Assert.Equal(MapTileType.SanctumFloor, ar16.GetTileAtWorld(new Vector2(2.5f, 3.5f)));

        Assert.Contains("AR15", catalog.Quests["QST_ACT1_02"].Rewards.UnlockWaypointIds!);
        Assert.Contains("AR16", catalog.Quests["QST_ACT2_01"].Rewards.UnlockWaypointIds!);

        var session = new GameSessionController(seed: 7777UL);
        session.WorldMap.CompletedActIds.Add("ACT01");
        session.WorldMap.CompletedActIds.Add("ACT02");
        session.EnterArea("AR15", 1);
        Assert.True(session.TryInteractWorldObjectAt(new Vector2(5.2f, 3.2f), out string? screen));
        Assert.Equal("Map", screen);
        Assert.Contains("AR15", session.UnlockedWaypointIds);
        Assert.Contains("AR16", session.UnlockedWaypointIds);
        Assert.Contains("Ironwatch", session.LastStatusToast, StringComparison.OrdinalIgnoreCase);

        Assert.True(session.TalkToNpc("NPC_ELIRA").Success);
        Assert.True(session.TalkToNpc("NPC_KESTREL").Success);
        Assert.True(session.TalkToNpc("NPC_SOREN").Success);
        Assert.True(session.TalkToNpc("NPC_TORVIK").Success);
        Assert.True(session.TalkToNpc("NPC_SELA").Success);
        Assert.True(session.TalkToNpc("NPC_ILVARA_LECTERN").Success);
        Assert.Contains("LRE050", session.UnlockedLoreIds);
        Assert.Contains("LRE051", session.UnlockedLoreIds);
        Assert.Contains("LRE052", session.UnlockedLoreIds);
        Assert.Contains("LRE055", session.UnlockedLoreIds);
        Assert.Contains("LRE056", session.UnlockedLoreIds);
        Assert.Contains("LRE057", session.UnlockedLoreIds);
    }

    [Fact]
    public void TownPortal_RoutesToActTown_WhenUnlocked_AndFallsBackToAR04()
    {
        var session = new GameSessionController(seed: 4242UL);
        session.UnlockedWaypointIds.UnionWith(["AR04", "AR01", "AR02", "AR09"]);

        // Act I field -> AR04 -> AR01
        session.EnterArea("AR01", 1);
        Assert.True(session.TryReturnToHub());
        Assert.Equal("AR04", session.WorldMap.CurrentArea?.Id);
        Assert.True(session.TryReturnFromHubPortal());
        Assert.Equal("AR01", session.WorldMap.CurrentArea?.Id);

        // Act II field falls back to AR04 when AR15 locked
        session.EnterArea("AR02", 1);
        Assert.True(session.TryReturnToHub());
        Assert.Equal("AR04", session.WorldMap.CurrentArea?.Id);
        Assert.True(session.TryReturnFromHubPortal());

        // Act II field -> AR15 -> AR02 when AR15 unlocked
        session.UnlockedWaypointIds.Add("AR15");
        session.EnterArea("AR02", 1);
        Assert.True(session.TryReturnToHub());
        Assert.Equal("AR15", session.WorldMap.CurrentArea?.Id);
        Assert.Contains("Ironwatch", session.LastStatusToast, StringComparison.OrdinalIgnoreCase);
        Assert.True(session.TryReturnFromHubPortal());
        Assert.Equal("AR02", session.WorldMap.CurrentArea?.Id);

        // Act III/Endgame field -> AR16 -> AR09 when AR16 unlocked
        session.UnlockedWaypointIds.Add("AR16");
        session.EnterArea("AR09", 1);
        Assert.True(session.TryReturnToHub());
        Assert.Equal("AR16", session.WorldMap.CurrentArea?.Id);
        Assert.Contains("Frosthollow", session.LastStatusToast, StringComparison.OrdinalIgnoreCase);
        Assert.True(session.TryReturnFromHubPortal());
        Assert.Equal("AR09", session.WorldMap.CurrentArea?.Id);
    }

    [Fact]
    public void ChannelDirectory_IsolatesTownByChannelAndArea_AndFieldByZoneId()
    {
        var dir = new ChannelDirectory();
        var u1 = Guid.NewGuid();
        var u2 = Guid.NewGuid();
        var u3 = Guid.NewGuid();
        var u4 = Guid.NewGuid();
        var c1 = Guid.NewGuid();
        var c2 = Guid.NewGuid();
        var c3 = Guid.NewGuid();
        var c4 = Guid.NewGuid();

        // Town visibility: (ch-01, AR15) sees (ch-01, AR15), NOT (ch-02, AR15) or (ch-01, AR04)
        Assert.True(dir.TryJoinOrMoveChannel("ch-01", c1, u1, "A", "VANGUARD", 10, "AR15", false, out _, out _, isTown: true, fieldZoneId: null));
        Assert.True(dir.TryJoinOrMoveChannel("ch-01", c2, u2, "B", "ARCANIST", 10, "AR15", false, out _, out _, isTown: true, fieldZoneId: null));
        Assert.True(dir.TryJoinOrMoveChannel("ch-02", c3, u3, "C", "ASSASSIN", 10, "AR15", false, out _, out _, isTown: true, fieldZoneId: null));
        Assert.True(dir.TryJoinOrMoveChannel("ch-01", c4, u4, "D", "VANGUARD", 10, "AR04", false, out _, out _, isTown: true, fieldZoneId: null));

        var seenByC1 = dir.GetOtherPlayersInArea("ch-01", "AR15", c1, isTown: true, fieldZoneId: null);
        Assert.Single(seenByC1);
        Assert.Equal(c2, seenByC1[0].CharacterId);

        var seenByC3 = dir.GetOtherPlayersInArea("ch-02", "AR15", c3, isTown: true, fieldZoneId: null);
        Assert.Empty(seenByC3);

        // Field visibility: party shares zoneId, solo player has distinct zoneId
        var partyZone = Guid.NewGuid();
        var soloZone = Guid.NewGuid();
        Assert.True(dir.TryJoinOrMoveChannel("ch-01", c1, u1, "A", "VANGUARD", 10, "AR05", true, out _, out _, isTown: false, fieldZoneId: partyZone));
        Assert.True(dir.TryJoinOrMoveChannel("ch-01", c2, u2, "B", "ARCANIST", 10, "AR05", true, out _, out _, isTown: false, fieldZoneId: partyZone));
        Assert.True(dir.TryJoinOrMoveChannel("ch-01", c3, u3, "C", "ASSASSIN", 10, "AR05", true, out _, out _, isTown: false, fieldZoneId: soloZone));

        var partySeen = dir.GetOtherPlayersInArea("ch-01", "AR05", c1, isTown: false, fieldZoneId: partyZone);
        Assert.Single(partySeen);
        Assert.Equal(c2, partySeen[0].CharacterId);

        var soloSeen = dir.GetOtherPlayersInArea("ch-01", "AR05", c3, isTown: false, fieldZoneId: soloZone);
        Assert.Empty(soloSeen);
    }

    [Fact]
    public async Task FieldZoneRegistry_Enforces15MinTtl_DormantCap_Cooldown_AndPartyTransfer()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var registry = new FieldZoneRegistry(
            emptyRetentionTtl: TimeSpan.FromMinutes(15),
            maxDormantPerOwner: 4,
            newInstanceCooldown: TimeSpan.FromSeconds(3));
        try
        {
            var t0 = DateTimeOffset.UtcNow;
            var charId = Guid.NewGuid();
            var ownerKey = FieldZoneRegistry.BuildOwnerKey(null, charId);

            // Create and bind occupant
            var first = registry.GetOrCreateZone(ownerKey, null, charId, "ch-01", "AR05", 1, catalog, startLoop: false, nowUtc: t0);
            Assert.NotNull(first.Zone);
            Assert.False(first.RejoinedExisting);
            Assert.True(registry.BindCharacterToZone(charId, first.Zone!.ZoneId, Vector2.Zero, t0));
            Assert.False(first.Zone.IsDormant);
            Assert.Null(first.Zone.LastEmptyUtc);

            // Detach -> dormant & LastEmptyUtc stamped
            registry.DetachCharacter(charId, t0);
            Assert.True(first.Zone.IsDormant);
            Assert.Equal(t0, first.Zone.LastEmptyUtc);
            long ticksAtSleep = first.Zone.CompletedTicks;

            // Rejoin at +14 min preserves exact zone
            var rejoin = registry.GetOrCreateZone(ownerKey, null, charId, "ch-01", "AR05", 1, catalog, startLoop: false, nowUtc: t0.AddMinutes(14));
            Assert.True(rejoin.RejoinedExisting);
            Assert.Equal(first.Zone.ZoneId, rejoin.Zone!.ZoneId);
            Assert.Equal(ticksAtSleep, rejoin.Zone.CompletedTicks);

            // At +15m + 1s -> expired & fresh zone created
            var expired = registry.GetOrCreateZone(ownerKey, null, charId, "ch-01", "AR05", 1, catalog, startLoop: false, nowUtc: t0.AddMinutes(15).AddSeconds(1));
            Assert.True(expired.PreviousExpired);
            Assert.NotEqual(first.Zone.ZoneId, expired.Zone!.ZoneId);

            // Cooldown rejects rapid forceNew
            var cdNow = t0.AddMinutes(16);
            var forced1 = registry.GetOrCreateZone(ownerKey, null, charId, "ch-01", "AR05", 1, catalog, forceNew: true, startLoop: false, nowUtc: cdNow);
            Assert.False(forced1.CooldownRejected);
            var forced2 = registry.GetOrCreateZone(ownerKey, null, charId, "ch-01", "AR05", 1, catalog, forceNew: true, startLoop: false, nowUtc: cdNow.AddSeconds(1));
            Assert.True(forced2.CooldownRejected);
            var forced3 = registry.GetOrCreateZone(ownerKey, null, charId, "ch-01", "AR05", 1, catalog, forceNew: true, startLoop: false, nowUtc: cdNow.AddSeconds(3.1));
            Assert.False(forced3.CooldownRejected);
            Assert.NotNull(forced3.Zone);

            // Transfer solo zone to party
            var partyId = Guid.NewGuid();
            registry.TransferOwnerToParty(forced3.Zone!.ZoneId, partyId);
            Assert.Equal(partyId, forced3.Zone.PartyId);
            Assert.Equal(FieldZoneRegistry.BuildOwnerKey(partyId, charId), forced3.Zone.OwnerKey);

            // Cap of 4 dormant zones per owner evicts oldest
            var capOwner = FieldZoneRegistry.BuildOwnerKey(null, Guid.NewGuid());
            for (int i = 0; i < 6; i++)
            {
                registry.GetOrCreateZone(capOwner, null, Guid.NewGuid(), "ch-01", $"AR0{(i % 2) + 5}", 1, catalog, forceNew: true, startLoop: false, ignoreCooldown: true, nowUtc: t0.AddSeconds(i));
            }
            Assert.True(registry.ListZonesForOwner(capOwner, t0.AddSeconds(10)).Count <= 4);

            // Sweep removes expired zones
            await registry.SweepExpiredZonesAsync(cdNow.AddMinutes(20));
            Assert.Empty(registry.ListZonesForOwner(capOwner, cdNow.AddMinutes(20)));
        }
        finally
        {
            await registry.DisposeAllAsync();
        }
    }

    [Fact]
    public async Task SharedFieldZoneActor_ClaimGroundLootIsAtomic_AndSkillImpactUpdatesSnapshot()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        await using var zone = new SharedFieldZoneActor(
            FieldZoneRegistry.BuildOwnerKey(null, Guid.NewGuid()),
            partyId: null,
            ownerCharacterId: Guid.NewGuid(),
            channelId: "ch-01",
            areaId: "AR05",
            tier: 1,
            areaSeed: 987654321UL,
            catalog: catalog);
        zone.StartLoop();

        var item = AffixAndLootGenerator.GenerateItem(
            catalog.BaseItems.Values.First(),
            ItemRarity.Rare,
            5,
            catalog.Affixes.Values.ToList(),
            new SeededRng(77UL));

        var monsterPos = await zone.ExecuteAsync(s =>
        {
            s.GroundLoot.Add(new GroundLootEntry(item, Vector2.Zero));
            return s.ActiveMonsters.First().Combatant.Position;
        });

        var claimantId = Guid.NewGuid();
        Assert.Null(await zone.ClaimGroundLootAsync(item.InstanceId, new Vector2(100, 100), claimantId));
        // Two concurrent claims must succeed exactly once (no dupe)
        var claims = await Task.WhenAll(
            zone.ClaimGroundLootAsync(item.InstanceId, Vector2.Zero, claimantId),
            zone.ClaimGroundLootAsync(item.InstanceId, Vector2.Zero, claimantId));
        Assert.Equal(1, claims.Count(c => c != null));

        // Skill impact damages monster and refreshes LatestSnapshot
        var hit = await zone.ApplySkillImpactAsync(
            monsterPos,
            baseDamage: 25f,
            damageTypeStr: "Physical",
            targetX: monsterPos.X,
            targetY: monsterPos.Y,
            radiusMeters: 3.5f,
            attackerCharacterId: Guid.NewGuid(),
            attackerName: "Tester");
        Assert.True(hit.HitCount >= 1);
        Assert.NotNull(zone.LatestSnapshot);
        Assert.Equal(zone.ZoneId, zone.LatestSnapshot!.ZoneId);
    }

    [Fact]
    public async Task SharedFieldZoneActor_StaysFrozenWhileDormant()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        await using var zone = new SharedFieldZoneActor(
            FieldZoneRegistry.BuildOwnerKey(null, Guid.NewGuid()),
            partyId: null,
            ownerCharacterId: Guid.NewGuid(),
            channelId: "ch-01",
            areaId: "AR05",
            tier: 1,
            areaSeed: 123456UL,
            catalog: catalog);
        zone.StartLoop();
        Assert.True(zone.IsDormant);
        long before = zone.CompletedTicks;
        await Task.Delay(350);
        Assert.Equal(before, zone.CompletedTicks);
    }
}

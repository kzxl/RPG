using System.Numerics;
using Rpg.Core.Combat;
using Rpg.Core.Common;
using Rpg.Core.Events;
using Rpg.Core.Save;
using Rpg.Core.Stats;
using Rpg.Core.World;
using Xunit;

namespace Rpg.Tests;

/// <summary>Wave 1B regressions: map topology, hazard placement, weighted map modifiers, and fog persistence.</summary>
public sealed class Wave1MapAndFogFixesTests
{
    private static readonly ulong[] Seeds = [1UL, 7UL, 42UL, 0x12345678UL, 987654321UL, 0xDEADBEEFUL];

    private static readonly MapInteractiveKind[] ExplorationKinds =
    [
        MapInteractiveKind.DevotionShrine,
        MapInteractiveKind.SecretBarrier,
        MapInteractiveKind.TreasureTrove,
        MapInteractiveKind.FlameVein,
        MapInteractiveKind.HealingWell
    ];

    [Theory]
    [InlineData("AR05")]
    [InlineData("AR14")]
    public void CanyonSplit_PreservesHazardWaterGorgeBetweenBridges(string areaId)
    {
        var session = new GameSessionController();
        var data = session.Catalog.Maps[areaId];
        Assert.Equal(MapLayoutKey.CanyonSplit, data.Layout);

        foreach (ulong seed in Seeds)
        {
            var map = ProceduralMapGenerator.Generate(data, seed);
            string ctx = $"{areaId}/{seed}";

            // Inside the gorge span (X 16..58) the only north-south crossings are the Bridge spans.
            var seen = new HashSet<(int X, int Y)>();
            var queue = new Queue<(int X, int Y)>();
            for (int x = 16; x <= 58; x++)
            {
                for (int y = ProceduralMapGenerator.GridOriginY; y <= -5; y++)
                {
                    if (!IsNonBridgeWalkable(map, x, y)) continue;
                    if (seen.Add((x, y))) queue.Enqueue((x, y));
                }
            }
            while (queue.Count > 0)
            {
                var (cx, cy) = queue.Dequeue();
                Assert.True(cy < 5, $"{ctx}: upper route reaches lower route at ({cx},{cy}) without a bridge");
                foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    int nx = cx + dx, ny = cy + dy;
                    if (nx < 16 || nx > 58 || !IsNonBridgeWalkable(map, nx, ny)) continue;
                    if (seen.Add((nx, ny))) queue.Enqueue((nx, ny));
                }
            }

            // Both bridge spans still stand and no exploration pocket sits inside the gorge band.
            foreach (int bx in new[] { 28, 46 })
                Assert.Equal(MapTileType.Bridge, map.GetTileAtWorld(new Vector2(bx + 0.5f, -3.5f)));
            foreach (var obj in map.Interactives.Where(o => ExplorationKinds.Contains(o.Kind)))
                Assert.False(obj.Position.X is >= 14f and <= 61f && MathF.Abs(obj.Position.Y) <= 6f, $"{ctx}: {obj.Id} inside gorge band");
        }
    }

    [Theory]
    [InlineData("AR03")]
    [InlineData("AR06")]
    [InlineData("AR09")]
    public void ArenaSingle_NeverPlacesSecretWallOrShrineInsideBossSanctum(string areaId)
    {
        var session = new GameSessionController();
        var data = session.Catalog.Maps[areaId];
        Assert.Equal(MapLayoutKey.ArenaSingle, data.Layout);

        foreach (ulong seed in Seeds)
        {
            var map = ProceduralMapGenerator.Generate(data, seed);
            string ctx = $"{areaId}/{seed}";

            for (int x = 12; x <= 72; x++)
                for (int y = -18; y <= 18; y++)
                    Assert.NotEqual(MapTileType.SecretWall, map.GetTileAtWorld(new Vector2(x + 0.5f, y + 0.5f)));

            foreach (var obj in map.Interactives.Where(o => ExplorationKinds.Contains(o.Kind)))
            {
                bool insideSanctum = obj.Position.X >= 12f && obj.Position.X < 73f && obj.Position.Y >= -18f && obj.Position.Y < 19f;
                Assert.False(insideSanctum, $"{ctx}: {obj.Id} at {obj.Position} inside boss sanctum");
            }

            var barrier = map.Interactives.Single(o => o.Kind == MapInteractiveKind.SecretBarrier);
            Assert.Equal(MapTileType.SecretWall, map.GetTileAtWorld(barrier.Position));
            Assert.DoesNotContain(map.Rooms, r => r.RoomTag is "Secret" or "Breather" &&
                r.Center.X >= 12f && r.Center.X <= 72f && MathF.Abs(r.Center.Y) <= 18f);

            for (int x = 10; x <= 11; x++)
                for (int y = -4; y <= 4; y++)
                    Assert.Equal(MapTileType.BossDoor, map.GetTileAtWorld(new Vector2(x + 0.5f, y + 0.5f)));
        }
    }

    [Fact]
    public void LineHazard_HitCheckRespectsLineWidth()
    {
        var fault = new HazardData { Id = "HZ_LINE", Name = "Test Fault", RadiusMeters = 2.0f, LineWidthMeters = 1.5f };
        var zone = new HazardSystem.ActiveHazardZone { Data = fault, Center = new Vector2(10f, 0f), LineAxis = Vector2.UnitX };

        Assert.True(HazardSystem.IsPointInsideZone(zone, new Vector2(10f, 0f)));
        Assert.True(HazardSystem.IsPointInsideZone(zone, new Vector2(11.8f, 0.5f)));  // along the line, inside half-width
        Assert.True(HazardSystem.IsPointInsideZone(zone, new Vector2(8.3f, -0.7f)));
        Assert.False(HazardSystem.IsPointInsideZone(zone, new Vector2(10f, 1.2f)));   // perpendicular, within radius but outside half-width
        Assert.False(HazardSystem.IsPointInsideZone(zone, new Vector2(10f, -1.9f)));
        Assert.False(HazardSystem.IsPointInsideZone(zone, new Vector2(13f, 0f)));     // beyond the segment end cap

        var vertical = new HazardSystem.ActiveHazardZone { Data = fault, Center = new Vector2(10f, 0f), LineAxis = Vector2.UnitY };
        Assert.True(HazardSystem.IsPointInsideZone(vertical, new Vector2(10.5f, 1.8f)));
        Assert.False(HazardSystem.IsPointInsideZone(vertical, new Vector2(11.5f, 0f)));

        var circle = new HazardSystem.ActiveHazardZone { Data = fault with { LineWidthMeters = 0f }, Center = new Vector2(10f, 0f) };
        Assert.True(HazardSystem.IsPointInsideZone(circle, new Vector2(10f, 1.2f)));

        // Tick applies damage only inside the line footprint
        var clock = new GameClock();
        var rng = new SeededRng(5);
        var statuses = new Dictionary<string, Rpg.Core.Status.StatusEffectDefinition>();
        var hazards = new HazardSystem();
        hazards.AddDynamicHazard(fault with { WindupSeconds = 0f, BaseDamage = 600f }, new Vector2(10f, 0f));

        var offLine = new Combatant("Off", CombatantKind.Player, 20) { Position = new Vector2(10f, 1.2f) };
        float hpBefore = offLine.Health;
        hazards.Tick(0.1f, clock, offLine, statuses, new Rpg.Core.Status.DoTManager(), rng);
        Assert.Equal(hpBefore, offLine.Health);

        var onLine = new Combatant("On", CombatantKind.Player, 20) { Position = new Vector2(11.5f, 0.2f) };
        hpBefore = onLine.Health;
        hazards.Tick(0.1f, clock, onLine, statuses, new Rpg.Core.Status.DoTManager(), rng);
        Assert.True(onLine.Health < hpBefore);
    }

    [Theory]
    [InlineData("AR14")]
    [InlineData("AR06")]
    [InlineData("AR09")]
    public void MapAwareHazards_KeepClearOfEntryAndBossGate(string areaId)
    {
        var session = new GameSessionController();
        var data = session.Catalog.Maps[areaId];
        foreach (ulong seed in Seeds)
        {
            var map = ProceduralMapGenerator.Generate(data, seed);
            var hazards = new HazardSystem();
            hazards.InitializeAreaHazards(areaId, session.Catalog.HazardPool, new SeededRng(seed), map);
            Assert.NotEmpty(hazards.Zones);
            var bossDoor = map.BossDoorPosition;
            foreach (var zone in hazards.Zones)
            {
                Assert.True(Vector2.Distance(zone.Center, Vector2.Zero) >= 6f, $"{areaId}/{seed} hazard near entry");
                Assert.True(Vector2.Distance(zone.Center, map.EntryPortalPosition) >= 6f, $"{areaId}/{seed} hazard near spawn");
                if (bossDoor.HasValue) Assert.True(Vector2.Distance(zone.Center, bossDoor.Value) >= 5f, $"{areaId}/{seed} hazard near boss gate");
                Assert.True(map.IsPointWalkable(zone.Center, bossDoorLocked: true), $"{areaId}/{seed} hazard off floor");
            }
        }

        // Legacy positions remain when no map instance is supplied
        var legacy = new HazardSystem();
        legacy.InitializeAreaHazards(areaId, session.Catalog.HazardPool, new SeededRng(3));
        Assert.Equal(new Vector2(12f, 2f), legacy.Zones[0].Center);
    }

    [Fact]
    public void WeightedMapModifierRolls_HonorWeightDeterministically()
    {
        var session = new GameSessionController();
        var catalog = session.Catalog;
        var baseMod = catalog.MapModifierPool.First(m => m.Scope == MapModifierScope.Monster);
        var pool = new List<MapModifierData>
        {
            baseMod with { Id = "W_HEAVY", Weight = 2000 },
            baseMod with { Id = "W_L1", Weight = 1 },
            baseMod with { Id = "W_L2", Weight = 1 },
            baseMod with { Id = "W_L3", Weight = 0 },
            baseMod with { Id = "W_L4", Weight = -5 },
            baseMod with { Id = "W_L5", Weight = 1 }
        };
        var map = catalog.Maps["AR07"];

        int heavyHits = 0;
        var lightHits = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int seed = 1; seed <= 60; seed++)
        {
            var ids = RollIds(catalog, map, pool, (ulong)seed);
            Assert.Equal(2, ids.Count);
            Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
            Assert.Equal(ids, RollIds(catalog, map, pool, (ulong)seed));
            if (ids.Contains("W_HEAVY")) heavyHits++;
            foreach (var id in ids.Where(i => i != "W_HEAVY")) lightHits[id] = lightHits.GetValueOrDefault(id) + 1;
        }

        Assert.True(heavyHits >= 57, $"heavy modifier picked only {heavyHits}/60 times");
        foreach (var id in new[] { "W_L1", "W_L2", "W_L3", "W_L4", "W_L5" })
            Assert.True(lightHits.GetValueOrDefault(id) > 0, $"{id} (weight floor 1) never rolled");
    }

    [Fact]
    public void EndgameMaps_RollAtLeastTwoModifiersScaledByTier_AndExplicitCountOverrides()
    {
        var session = new GameSessionController();
        var catalog = session.Catalog;

        foreach (var areaId in new[] { "AR09", "AR10", "AR11", "AR12", "AR13", "AR14" })
        {
            var map = catalog.Maps[areaId];
            Assert.Equal(MapKind.EndgameMap, map.Kind);
            int cap = Math.Clamp(map.MaxMapModifiers, 0, RuntimeConfig.MaxMapModifiers);
            for (int tier = 1; tier <= 4; tier++)
            {
                var world = Enter(catalog, map, catalog.MapModifierPool, 1000UL + (ulong)tier, tier);
                int expected = Math.Min(cap, Math.Max(2, 1 + tier));
                Assert.True(world.ActiveMapModifiers.Count >= 2, $"{areaId} T{tier}");
                Assert.Equal(expected, world.ActiveMapModifiers.Count);
            }
        }

        Assert.Equal(2, Enter(catalog, catalog.Maps["AR02"], catalog.MapModifierPool, 11UL, 1).ActiveMapModifiers.Count);
        Assert.Equal(3, Enter(catalog, catalog.Maps["AR03"], catalog.MapModifierPool, 11UL, 4).ActiveMapModifiers.Count);
        Assert.Equal(2, Enter(catalog, catalog.Maps["AR08"], catalog.MapModifierPool, 11UL, 1).ActiveMapModifiers.Count);
        Assert.Single(Enter(catalog, catalog.Maps["AR09"], catalog.MapModifierPool, 11UL, 4, explicitCount: 1).ActiveMapModifiers);

        // One-shot pending count is consumed by the next entry only
        var pendingWorld = new WorldMapManager { PendingExplicitModifierCount = 3 };
        EnterWith(pendingWorld, catalog, catalog.Maps["AR10"], catalog.MapModifierPool, 21UL, 1);
        Assert.Equal(3, pendingWorld.ActiveMapModifiers.Count);
        Assert.Null(pendingWorld.PendingExplicitModifierCount);
        EnterWith(pendingWorld, catalog, catalog.Maps["AR10"], catalog.MapModifierPool, 22UL, 1);
        Assert.Equal(2, pendingWorld.ActiveMapModifiers.Count);

        // Endless Spire floor 1 forwards its MapModifierCount (1) instead of the tier-scaled default
        var floor = session.EnterEndlessSpireFloor(runSeed: 0xABCDEFUL);
        Assert.Equal(floor.MapModifierCount, session.WorldMap.ActiveMapModifiers.Count);
        Assert.Null(session.WorldMap.PendingExplicitModifierCount);
    }

    [Fact]
    public void ExploredZoneFog_RoundTripsAcrossSaveAndReload()
    {
        var session = new GameSessionController();
        session.EnterArea("AR01", 1);
        var map = session.WorldMap.CurrentMapInstance!;
        map.RevealAround(new Vector2(30f, 0f), 8f);
        var exploredBefore = map.GetExploredCells();

        var model = session.CaptureSaveModel();
        Assert.True(model.ExploredZoneFog.TryGetValue("AR01", out var keys));
        Assert.Equal(SaveManager.FormatFogDimensionKey(map.Width, map.Height), keys![0]);
        Assert.Equal(exploredBefore.Count, keys.Count - 1);
        Assert.Contains(ZoneFogPersistence.FormatCellKey(exploredBefore[0].X, exploredBefore[0].Y), keys);

        List<string> otherZone = [SaveManager.FormatFogDimensionKey(map.Width, map.Height), "40,10", "41,10"];
        model.ExploredZoneFog["AR02"] = otherZone.ToList();

        var manager = new SaveManager();
        var load = manager.DeserializeFromBytes(manager.SerializeToBytes(model));
        Assert.True(load.Success, load.ErrorMessage);
        Assert.Equal(model.ExploredZoneFog["AR01"], load.Model!.ExploredZoneFog["AR01"]);
        Assert.Equal(otherZone, load.Model.ExploredZoneFog["AR02"]);

        var reloaded = new GameSessionController();
        reloaded.LoadFromSaveModel(load.Model);
        var restoredMap = reloaded.WorldMap.CurrentMapInstance!;
        Assert.Equal("AR01", restoredMap.AreaId);
        foreach (var (x, y) in exploredBefore) Assert.True(restoredMap.Explored[x, y], $"cell {x},{y} lost on reload");

        var second = reloaded.CaptureSaveModel();
        Assert.Equal(otherZone, second.ExploredZoneFog["AR02"]);
        var secondCells = ZoneFogPersistence.RestoreFogCells(second.ExploredZoneFog["AR01"]);
        Assert.True(secondCells.IsSupersetOf(exploredBefore));

        // Mismatched grid dimensions or another area id never restore
        var fresh = ProceduralMapGenerator.Generate(session.Catalog.Maps["AR01"], 77UL);
        var mismatched = new Dictionary<string, List<string>> { ["AR01"] = ["dim:10x10", "40,10"] };
        Assert.Equal(0, SaveManager.RestoreExploredZoneFog(mismatched, fresh));
        Assert.Equal(0, SaveManager.RestoreExploredZoneFog(new Dictionary<string, List<string>> { ["AR02"] = otherZone }, fresh));
        Assert.True(SaveManager.RestoreExploredZoneFog(new Dictionary<string, List<string>> { ["AR01"] = keys }, fresh) > 0);
    }

    [Fact]
    public void SecretRoomDiscovery_ReportsEachSecretRoomOnce()
    {
        var session = new GameSessionController();
        var map = ProceduralMapGenerator.Generate(session.Catalog.Maps["AR01"], 0x12345678UL);
        var secret = map.Rooms.Single(r => r.RoomTag == "Secret");

        // Start from a fully fogged state so the result does not depend on the initial entry reveal radius
        Array.Clear(map.Explored);
        map.DiscoveredRoomIds.Clear();
        var exitReveal = map.RevealAroundAndGetNewSecretRooms(map.ExitPortalPosition, 1f);
        Assert.DoesNotContain(exitReveal, r => r.Index == secret.Index && Vector2.Distance(secret.Center, map.ExitPortalPosition) > 2f);
        var found = map.RevealAroundAndGetNewSecretRooms(secret.Center, 3f);
        Assert.Single(found);
        Assert.Equal(secret.Index, found[0].Index);
        Assert.Contains(map.GetRoomId(secret), map.DiscoveredRoomIds);
        Assert.Empty(map.RevealAroundAndGetNewSecretRooms(secret.Center, 3f));
    }

    private static bool IsNonBridgeWalkable(GeneratedMapInstance map, int worldX, int worldY)
    {
        var tile = map.GetTileAtWorld(new Vector2(worldX + 0.5f, worldY + 0.5f));
        return tile != MapTileType.Bridge && ProceduralMapGenerator.IsWalkableTile(tile);
    }

    private static List<string> RollIds(Rpg.Content.ContentRegistry catalog, MapData map, IReadOnlyList<MapModifierData> pool, ulong seed)
        => Enter(catalog, map, pool, seed, 1).ActiveMapModifiers.Select(m => m.Id).ToList();

    private static WorldMapManager Enter(Rpg.Content.ContentRegistry catalog, MapData map, IReadOnlyList<MapModifierData> pool, ulong seed, int tier, int? explicitCount = null)
    {
        var world = new WorldMapManager();
        EnterWith(world, catalog, map, pool, seed, tier, explicitCount);
        return world;
    }

    private static void EnterWith(WorldMapManager world, Rpg.Content.ContentRegistry catalog, MapData map, IReadOnlyList<MapModifierData> pool, ulong seed, int tier, int? explicitCount = null)
    {
        var clock = new GameClock();
        var player = new Combatant("Explorer", CombatantKind.Player, 20);
        world.EnterArea(map, player, catalog.LootTables, catalog.FrozenMonsters, pool, catalog.MonsterModPool,
            new SpawnSystem(), new SeededRng(seed), new EventBus(clock), tier, explicitModifierCount: explicitCount);
    }
}

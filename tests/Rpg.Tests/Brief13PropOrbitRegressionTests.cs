using System.Numerics;
using Rpg.Application.Session;
using Rpg.Content;
using Rpg.Core.AI;
using Rpg.Core.Combat;
using Rpg.Core.Common;
using Rpg.Core.Events;
using Rpg.Core.Stats;
using Rpg.Core.World;
using Xunit;
using Xunit.Abstractions;

namespace Rpg.Tests;

public sealed class Brief13PropOrbitRegressionTests
{
    private readonly ITestOutputHelper _output;

    public Brief13PropOrbitRegressionTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static (GameSessionController Session, GeneratedMapInstance Map) CreateSyntheticSession(Vector2 startPos, float moveSpeed = 5f)
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var session = new GameSessionController(seed: 1301UL, initializeStarterLoadout: false, catalog)
        {
            ChannelAreaSeedResolver = _ => 42UL
        };
        session.EnterArea("AR01", tier: 1);
        session.ActiveMonsters.Clear();
        session.HazardSystem.Clear();
        var map = session.WorldMap.CurrentMapInstance!;
        for (int gx = 0; gx < map.Width; gx++)
            for (int gy = 0; gy < map.Height; gy++)
                map.Tiles[gx, gy] = MapTileType.Floor;
        map.Props.Clear();
        map.Breakables.Clear();
        map.Interactives.Clear();
        session.Player.Position = startPos;
        session.Player.BaseMoveSpeed = moveSpeed;
        session.MoveTargetWorld = null;
        return (session, map);
    }

    private static void SetWorldWallRect(GeneratedMapInstance map, int minX, int maxX, int minY, int maxY)
    {
        for (int wx = minX; wx <= maxX; wx++)
        {
            for (int wy = minY; wy <= maxY; wy++)
            {
                var (gx, gy) = map.WorldToGrid(new Vector2(wx + 0.5f, wy + 0.5f));
                map.SetTileGrid(gx, gy, MapTileType.Wall);
            }
        }
    }

    private static GeneratedMapInstance CreateFloorMap(int width = 24, int height = 24)
    {
        var tiles = new MapTileType[width, height];
        var explored = new bool[width, height];
        for (int x = 0; x < width; x++)
            for (int y = 0; y < height; y++)
                tiles[x, y] = MapTileType.Floor;

        return new GeneratedMapInstance
        {
            AreaId = "TEST",
            Seed = 13UL,
            Layout = MapLayoutKey.Linear,
            OriginX = -width / 2,
            OriginY = -height / 2,
            Width = width,
            Height = height,
            Tiles = tiles,
            Explored = explored
        };
    }

    [Fact]
    public void AR01_Seed42_DestinationsInsideBlockingProps_ZeroEndless_AndAllStopNearPropEdge()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var session = new GameSessionController(seed: 42UL, initializeStarterLoadout: false, catalog)
        {
            ChannelAreaSeedResolver = _ => 42UL
        };
        session.EnterArea("AR01", tier: 1);
        session.ActiveMonsters.Clear();
        session.HazardSystem.Clear();
        session.Player.BaseMoveSpeed = 5f;

        var map = session.WorldMap.CurrentMapInstance!;
        Assert.Equal(42UL, map.Seed);

        Vector2[] offsets =
        [
            new(0f, 0f),
            new(0.2f, 0.1f),
            new(-0.3f, 0.25f)
        ];

        int totalWalks = 0;
        int endlessCount = 0;
        int maxStepsObserved = 0;
        float maxEdgeClearanceObserved = 0f;
        int farFromEdgeCount = 0;

        foreach (bool anchorAtDest in new[] { false, true })
        {
            int modeTotal = 0;
            int modeEndless = 0;
            int modeMaxSteps = 0;
            float modeMaxEdgeClearance = 0f;
            int modeFarFromEdge = 0;

            foreach (var prop in map.Props)
            {
                if (!prop.BlocksMovement || prop.CollisionRadius <= 0f) continue;
                float combinedR = GeneratedMapInstance.PlayerCollisionRadiusMeters + prop.CollisionRadius;

                foreach (var offset in offsets)
                {
                    var dest = prop.Position + offset;
                    var anchor = anchorAtDest ? dest : prop.Position;
                    for (int a = 0; a < 8; a++)
                    {
                        float ang = a * 0.785f + 0.1f;
                        var start = anchor + new Vector2(MathF.Cos(ang) * 3f, MathF.Sin(ang) * 3f);
                        if (!map.IsFootprintWalkable(start)) continue;

                        modeTotal++;
                        totalWalks++;
                        session.Player.Position = start;
                        session.MoveTargetWorld = dest;

                        int steps = 0;
                        for (; steps < 600 && session.MoveTargetWorld.HasValue; steps++)
                        {
                            // 2 fixed 60Hz ticks == dt 1/30s per step.
                            session.StepSimulationTicks(2);
                            if (session.MoveTargetWorld.HasValue)
                            {
                                // Original requested destination must not be overwritten while walking.
                                Assert.Equal(dest, session.MoveTargetWorld.Value);
                            }
                        }

                        Assert.True(map.IsFootprintWalkable(session.Player.Position),
                            $"Ended on non-walkable position {session.Player.Position} for prop {prop.Id}");

                        if (session.MoveTargetWorld.HasValue)
                        {
                            modeEndless++;
                            endlessCount++;
                        }
                        else
                        {
                            if (steps > modeMaxSteps) modeMaxSteps = steps;
                            if (steps > maxStepsObserved) maxStepsObserved = steps;
                            float distFromCenter = Vector2.Distance(session.Player.Position, prop.Position);
                            float edgeClearance = MathF.Abs(distFromCenter - combinedR);
                            if (edgeClearance > modeMaxEdgeClearance) modeMaxEdgeClearance = edgeClearance;
                            if (edgeClearance > maxEdgeClearanceObserved) maxEdgeClearanceObserved = edgeClearance;
                            if (edgeClearance > 0.35f)
                            {
                                modeFarFromEdge++;
                                farFromEdgeCount++;
                            }
                        }
                    }
                }
            }

            _output.WriteLine(
                $"AR01 seed 42 (anchorAtDest={anchorAtDest}): total={modeTotal}, endless={modeEndless}, maxSteps={modeMaxSteps}, maxEdgeClearance={modeMaxEdgeClearance:F3}m, farFromEdge={modeFarFromEdge}");
        }

        _output.WriteLine(
            $"AR01 seed 42 combined: total={totalWalks}, endless={endlessCount}, maxSteps={maxStepsObserved}, maxEdgeClearance={maxEdgeClearanceObserved:F3}m, farFromEdge={farFromEdgeCount}");

        Assert.True(totalWalks > 0);
        Assert.Equal(0, endlessCount);
        Assert.Equal(0, farFromEdgeCount);
    }

    [Fact]
    public void DestinationInWallBehindProp_StopsAndClearsMoveTarget()
    {
        var (session, map) = CreateSyntheticSession(new Vector2(-3f, 0f), moveSpeed: 5f);
        // Solid wall at X >= 2.
        SetWorldWallRect(map, 2, 12, -10, 10);

        map.Props.Add(new MapPropObject("URN_WALL", "stone_urn", new Vector2(0f, 0f), 1f, BlocksMovement: true, CollisionRadius: 0.7f));

        var wallDest = new Vector2(4f, 0f);
        session.MoveTargetWorld = wallDest;

        int ticks = 0;
        for (; ticks < 600 && session.MoveTargetWorld.HasValue; ticks++)
            session.StepSimulationTicks(1);

        Assert.Null(session.MoveTargetWorld);
        Assert.True(ticks < 300, $"Expected wall-behind-prop walk to stop quickly, took {ticks} ticks.");
        Assert.True(map.IsFootprintWalkable(session.Player.Position));
        Assert.True(session.Player.Position.X > 0.5f, $"Player should advance past prop toward wall, ended at {session.Player.Position}");

        // Harder case: prop embedded near wall so tangent slide bounces against wall instead of hitting blockedCompletely.
        var (bounceSession, bounceMap) = CreateSyntheticSession(new Vector2(-3f, 0f), moveSpeed: 5f);
        SetWorldWallRect(bounceMap, 1, 10, -10, 10);
        bounceMap.Props.Add(new MapPropObject("URN_BOUNCE", "stone_urn", new Vector2(0.4f, 0f), 1f, BlocksMovement: true, CollisionRadius: 0.7f));
        bounceSession.MoveTargetWorld = new Vector2(2.5f, 0f); // inside wall, outside prop circle (dist 2.1 > 1.04)

        int bounceTicks = 0;
        for (; bounceTicks < 600 && bounceSession.MoveTargetWorld.HasValue; bounceTicks++)
            bounceSession.StepSimulationTicks(1);

        Assert.Null(bounceSession.MoveTargetWorld);
        Assert.True(bounceTicks < 240, $"Bouncing wall-behind-prop walk took too long to stop ({bounceTicks} ticks).");
        Assert.True(bounceMap.IsFootprintWalkable(bounceSession.Player.Position));
    }

    [Fact]
    public void TwoTouchingProps_StopCleanlyWhenClickingInsideOrBehindSealedPair()
    {
        var (session, map) = CreateSyntheticSession(new Vector2(-3f, 0f), moveSpeed: 5f);
        // Two touching blocking props (R = 0.7 + 0.34 = 1.04 each; centers 1.4m apart so blocked circles overlap).
        map.Props.Add(new MapPropObject("URN_A", "stone_urn", new Vector2(0f, -0.7f), 1f, BlocksMovement: true, CollisionRadius: 0.7f));
        map.Props.Add(new MapPropObject("URN_B", "stone_urn", new Vector2(0f, 0.7f), 1f, BlocksMovement: true, CollisionRadius: 0.7f));

        // 1. Clicking the unwalkable overlap between two touching props stops cleanly at reachable edge.
        session.MoveTargetWorld = new Vector2(0f, 0f);

        int ticks = 0;
        for (; ticks < 600 && session.MoveTargetWorld.HasValue; ticks++)
            session.StepSimulationTicks(1);

        Assert.Null(session.MoveTargetWorld);
        Assert.True(map.IsFootprintWalkable(session.Player.Position));
        Assert.True(Vector2.Distance(session.Player.Position, Vector2.Zero) <= 1.75f,
            $"Expected player near touching props edge, ended at {session.Player.Position}");

        // 2. Two touching props sealing a walled corridor with destination behind them still stops via no-progress guard.
        SetWorldWallRect(map, -6, 6, 2, 8);
        SetWorldWallRect(map, -6, 6, -8, -3);

        session.Player.Position = new Vector2(-3f, 0f);
        session.MoveTargetWorld = new Vector2(3f, 0f);

        int sealedTicks = 0;
        for (; sealedTicks < 600 && session.MoveTargetWorld.HasValue; sealedTicks++)
            session.StepSimulationTicks(1);

        Assert.Null(session.MoveTargetWorld);
        Assert.True(sealedTicks < 300, $"Sealed two-prop corridor took too long to stop ({sealedTicks} ticks).");
        Assert.True(map.IsFootprintWalkable(session.Player.Position));
    }

    [Fact]
    public void PropAgainstWall_StopsAndClearsMoveTarget()
    {
        var (session, map) = CreateSyntheticSession(new Vector2(-3f, 0f), moveSpeed: 5f);
        SetWorldWallRect(map, 1, 10, -10, 10);

        // Prop pressed directly against wall at X=1.
        map.Props.Add(new MapPropObject("PILLAR_WALL", "ruin_pillar", new Vector2(0.8f, 0f), 1f, BlocksMovement: true, CollisionRadius: 0.7f));

        session.MoveTargetWorld = new Vector2(1.1f, 0f); // overlaps both prop and wall

        int ticks = 0;
        for (; ticks < 600 && session.MoveTargetWorld.HasValue; ticks++)
            session.StepSimulationTicks(1);

        Assert.Null(session.MoveTargetWorld);
        Assert.True(ticks < 300, $"Prop-against-wall walk took too long ({ticks} ticks).");
        Assert.True(map.IsFootprintWalkable(session.Player.Position));
    }

    [Fact]
    public void LegitimateWalkAroundLargestProp_DoesNotTripGuard_AndNewDestinationResetsGuard()
    {
        foreach (float speed in new[] { 4f, 5f })
        {
            var (session, map) = CreateSyntheticSession(new Vector2(-3f, 0f), moveSpeed: speed);
            // Largest standard blocking prop (PropBurntWagon, radius 0.9m -> combined R = 1.24m).
            map.Props.Add(new MapPropObject("WAGON_1", MapBiomePropCatalog.PropBurntWagon, Vector2.Zero, 1f, BlocksMovement: true, CollisionRadius: 0.9f));
            var goal = new Vector2(3f, 0f);
            session.MoveTargetWorld = goal;

            for (int ticks = 0; ticks < 600 && session.MoveTargetWorld.HasValue; ticks++)
                session.StepSimulationTicks(1);

            Assert.Null(session.MoveTargetWorld);
            Assert.True(Vector2.Distance(session.Player.Position, goal) <= 0.15f,
                $"Walk around largest prop at speed={speed} tripped guard early; ended at {session.Player.Position}");
        }

        // Setting a new destination resets any accumulated no-progress time.
        var (resetSession, resetMap) = CreateSyntheticSession(new Vector2(2.4f, 0f), moveSpeed: 5f);
        resetMap.Props.Add(new MapPropObject("WAGON_1", MapBiomePropCatalog.PropBurntWagon, Vector2.Zero, 1f, BlocksMovement: true, CollisionRadius: 0.9f));
        SetWorldWallRect(resetMap, 3, 10, -10, 10);

        resetSession.MoveTargetWorld = new Vector2(6f, 0f); // blocked by wall at X=3
        resetSession.StepSimulationTicks(30); // ~0.5s stalled
        resetSession.MoveTargetWorld = new Vector2(-3f, 0f); // new destination around the wagon

        for (int ticks = 0; ticks < 600 && resetSession.MoveTargetWorld.HasValue; ticks++)
            resetSession.StepSimulationTicks(1);

        Assert.Null(resetSession.MoveTargetWorld);
        Assert.True(Vector2.Distance(resetSession.Player.Position, new Vector2(-3f, 0f)) <= 0.15f,
            $"New destination did not reset stall guard; ended at {resetSession.Player.Position}");
    }

    [Fact]
    public void ClickOnBreakableAndChestBehindUrn_StillArrivesAndInteracts()
    {
        var (session, map) = CreateSyntheticSession(new Vector2(-3f, 0f), moveSpeed: 5f);
        map.Props.Add(new MapPropObject("URN_BLOCK", "stone_urn", new Vector2(0f, 0f), 1f, BlocksMovement: true, CollisionRadius: 0.7f));
        var breakable = new MapBreakableObject { Id = "BRK_BEHIND", BreakableType = MapBiomePropCatalog.BreakCrate, Position = new Vector2(3f, 0f) };
        var chest = new MapInteractiveObject { Id = "CHEST_BEHIND", Kind = MapInteractiveKind.TreasureTrove, Position = new Vector2(3f, 0.2f), DisplayName = "Treasure Trove" };
        map.Breakables.Add(breakable);
        map.Interactives.Add(chest);

        // 1. Breakable behind urn via TryInteractById -> sets MoveTargetWorld -> real session tick walks around urn -> interacts.
        Assert.False(session.TryInteractById("BRK_BEHIND", out _));
        Assert.Equal(breakable.Position, session.MoveTargetWorld);

        for (int ticks = 0; ticks < 600 && session.MoveTargetWorld.HasValue; ticks++)
            session.StepSimulationTicks(1);

        Assert.Null(session.MoveTargetWorld);
        Assert.True(Vector2.Distance(session.Player.Position, breakable.Position) <= 0.2f,
            $"Did not arrive at breakable behind urn; ended at {session.Player.Position}");
        Assert.True(session.TryInteractById("BRK_BEHIND", out _));
        Assert.True(breakable.IsBroken);

        // 2. Chest behind urn via TryInteractById -> walks around urn -> opens chest.
        session.Player.Position = new Vector2(-3f, 0f);
        Assert.False(session.TryInteractById("CHEST_BEHIND", out _));
        Assert.Equal(chest.Position, session.MoveTargetWorld);

        for (int ticks = 0; ticks < 600 && session.MoveTargetWorld.HasValue; ticks++)
            session.StepSimulationTicks(1);

        Assert.Null(session.MoveTargetWorld);
        Assert.True(Vector2.Distance(session.Player.Position, chest.Position) <= 0.2f,
            $"Did not arrive at chest behind urn; ended at {session.Player.Position}");
        Assert.True(session.TryInteractById("CHEST_BEHIND", out _));
        Assert.True(chest.IsActivated);
    }

    [Fact]
    public void ReturningMonster_WithSpawnInsideBlockingProp_SnapsWithoutOrbitingFullMaxReturnDuration()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var map = CreateFloorMap();
        map.Props.Add(new MapPropObject("URN_SPAWN", "stone_urn", Vector2.Zero, 1f, BlocksMovement: true, CollisionRadius: 0.7f));

        var clock = new GameClock();
        var bus = new EventBus(clock);
        var ai = new EnemyAiSystem();
        var rng = new SeededRng(1302UL);

        var player = new Combatant("Hero", CombatantKind.Player, 10) { Position = new Vector2(25f, 0f) };
        var mob = MonsterEntity.CreateScaled(catalog.Monsters["MON001"], 5, Vector2.Zero, 1);
        mob.State = MonsterAiState.Returning;
        mob.Combatant.IsImmuneToDamage = true;
        mob.Combatant.Position = new Vector2(-3f, 0f);

        int ticks = 0;
        int maxExpectedTicks = (int)((RuntimeConfig.MonsterReturnStuckSnapSeconds + 1.5f) / RuntimeConfig.FixedTickDelta);
        for (; ticks < maxExpectedTicks && mob.State == MonsterAiState.Returning; ticks++)
        {
            clock.Advance(RuntimeConfig.FixedTickDelta);
            ai.Tick(
                (float)RuntimeConfig.FixedTickDelta,
                clock,
                player,
                [mob],
                rng,
                bus,
                resolveMove: (from, to) => map.ResolveMovement(from, to),
                findNearestWalkable: (p, r) => map.FindNearestWalkablePosition(p, r));
        }

        Assert.Equal(MonsterAiState.Idle, mob.State);
        Assert.True(map.IsFootprintWalkable(mob.Combatant.Position));
        Assert.True(ticks < maxExpectedTicks, $"Returning monster orbited prop instead of snapping ({ticks} ticks).");
    }

    [Fact]
    public void ChasingMonster_StopsOrbitingBlockedTarget_AndDoesNotFalselyStallWhenKited()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var map = CreateFloorMap(width: 48, height: 48);
        // Solid wall at X >= 1 with prop pressed against it; stationary player stands on the far side of wall+prop.
        for (int gx = 0; gx < map.Width; gx++)
        {
            for (int gy = 0; gy < map.Height; gy++)
            {
                float wx = map.OriginX + gx + 0.5f;
                if (wx >= 1f && wx <= 2f) map.Tiles[gx, gy] = MapTileType.Wall;
            }
        }
        map.Props.Add(new MapPropObject("URN_CHASE", "stone_urn", new Vector2(0.4f, 0f), 1f, BlocksMovement: true, CollisionRadius: 0.7f));

        var clock = new GameClock();
        var bus = new EventBus(clock);
        var ai = new EnemyAiSystem();
        var rng = new SeededRng(1303UL);

        // 1. Far from spawn: chasing a stationary player across a prop+wall barrier triggers leash instead of orbiting.
        var player = new Combatant("Hero", CombatantKind.Player, 10) { Position = new Vector2(3.5f, 0f) };
        var mob = MonsterEntity.CreateScaled(catalog.Monsters["MON001"], 5, new Vector2(-12f, 0f), 1);
        mob.RegisterThreat(player.Id, 20f, 0);
        mob.Combatant.Position = new Vector2(-3f, 0f);

        int leashTicks = (int)(4.0f / RuntimeConfig.FixedTickDelta);
        for (int i = 0; i < leashTicks && mob.State == MonsterAiState.Chase; i++)
        {
            clock.Advance(RuntimeConfig.FixedTickDelta);
            ai.Tick(
                (float)RuntimeConfig.FixedTickDelta,
                clock,
                player,
                [mob],
                rng,
                bus,
                resolveMove: (from, to) => map.ResolveMovement(from, to),
                findNearestWalkable: (p, r) => map.FindNearestWalkablePosition(p, r));
        }

        Assert.Equal(MonsterAiState.Returning, mob.State);

        // 2. Open field kiting: moving player away from monster must NOT trigger false chase-stuck leash.
        var openMap = CreateFloorMap(width: 64, height: 64);
        var kitedPlayer = new Combatant("Kiter", CombatantKind.Player, 10) { Position = new Vector2(4f, 0f) };
        var kitedMob = MonsterEntity.CreateScaled(catalog.Monsters["MON001"], 5, new Vector2(0f, 0f), 2);
        kitedMob.RegisterThreat(kitedPlayer.Id, 20f, 0);
        kitedMob.Combatant.Position = new Vector2(0f, 0f);

        for (int i = 0; i < 180; i++)
        {
            // Player kites slightly faster than monster while staying well within leash radius.
            float step = (kitedMob.Template.MoveSpeedMeters + 0.5f) * (float)RuntimeConfig.FixedTickDelta;
            kitedPlayer.Position = new Vector2(kitedPlayer.Position.X + step, 0f);
            clock.Advance(RuntimeConfig.FixedTickDelta);
            ai.Tick(
                (float)RuntimeConfig.FixedTickDelta,
                clock,
                kitedPlayer,
                [kitedMob],
                rng,
                bus,
                resolveMove: (from, to) => openMap.ResolveMovement(from, to),
                findNearestWalkable: (p, r) => openMap.FindNearestWalkablePosition(p, r));
        }

        Assert.Equal(MonsterAiState.Chase, kitedMob.State);
    }
}

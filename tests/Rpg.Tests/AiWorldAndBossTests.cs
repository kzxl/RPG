using System.Numerics;
using Rpg.Content;
using Rpg.Core.AI;
using Rpg.Core.Combat;
using Rpg.Core.Common;
using Rpg.Core.Events;
using Rpg.Core.Stats;
using Rpg.Core.World;
using Xunit;

namespace Rpg.Tests;

public sealed class AiWorldAndBossTests
{
    [Fact]
    public void A1_A5_A12_A15_AggroLosLeashSpatialGridAndEliteMods()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var clock = new GameClock();
        var bus = new EventBus(clock);
        var ai = new EnemyAiSystem();
        var rng = new SeededRng(505);

        var player = new Combatant("Hero", CombatantKind.Player, 20) { Position = Vector2.Zero };
        var thrall = MonsterEntity.CreateScaled(catalog.Monsters["MON001"], 10, new Vector2(6f, 0f), 1);

        // LOS blocked -> monster stays Idle despite being within its 7m aggro radius (`A1`)
        ai.Tick((float)RuntimeConfig.FixedTickDelta, clock, player, [thrall], rng, bus, hasLineOfSight: (_, _) => false);
        Assert.Equal(MonsterAiState.Idle, thrall.State);

        // Open LOS -> aggroes to Chase
        ai.Tick((float)RuntimeConfig.FixedTickDelta, clock, player, [thrall], rng, bus, hasLineOfSight: (_, _) => true);
        Assert.Equal(MonsterAiState.Chase, thrall.State);

        // Move > 30m from spawn after taking damage -> triggers leash & heals full (`A2`)
        thrall.Combatant.ApplyDamage(thrall.Combatant.MaxHealth * 0.5f);
        thrall.Combatant.Position = new Vector2(50f, 0f);
        for (int i = 0; i < 900 && thrall.State != MonsterAiState.Idle; i++)
        {
            clock.Advance(RuntimeConfig.FixedTickDelta);
            ai.Tick((float)RuntimeConfig.FixedTickDelta, clock, player, [thrall], rng, bus);
        }
        Assert.Equal(MonsterAiState.Idle, thrall.State);
        Assert.Equal(thrall.Combatant.MaxHealth, thrall.Combatant.Health);

        // SpatialHashGrid radius check (`A12`)
        var grid = new SpatialHashGrid(6f);
        grid.Rebuild([thrall]);
        Assert.Single(grid.QueryRadius(thrall.SpawnPosition, 3f));
        Assert.Empty(grid.QueryRadius(new Vector2(100f, 100f), 3f));

        // Elite rolls distinct MonsterMods without duplicates (`A15`)
        var mods = MonsterModRoller.RollForElite(catalog.MonsterMods.Values.ToList(), rng, 3);
        Assert.Equal(3, mods.Count);
        Assert.Equal(3, mods.Select(m => m.Id).Distinct().Count());
    }

    [Fact]
    public void MeleeMonsterAttackCadenceRespectsAttackSpeedInsteadOfChainingBasicAttacks()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var clock = new GameClock();
        var bus = new EventBus(clock);
        var ai = new EnemyAiSystem();
        var rng = new SeededRng(77);

        var player = new Combatant("Hero", CombatantKind.Player, 20) { Position = Vector2.Zero };
        var thrall = MonsterEntity.CreateScaled(catalog.Monsters["MON001"], 10, new Vector2(1f, 0f), 1);
        thrall.RegisterThreat(player.Id, 10f, 0);

        int casts = 0;
        int ticks = (int)(10.0 / RuntimeConfig.FixedTickDelta);
        for (int i = 0; i < ticks; i++)
        {
            clock.Advance(RuntimeConfig.FixedTickDelta);
            casts += ai.Tick((float)RuntimeConfig.FixedTickDelta, clock, player, [thrall], rng, bus)
                .Count(intent => intent.Kind == AiIntentKind.CastIntent);
        }

        Assert.InRange(casts, 4, 8);
        Assert.Equal(1f, thrall.Combatant.Position.X, 3);
    }

    [Fact]
    public void EngagedMonstersSpreadOutInsteadOfStackingOnTheSameSpot()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var clock = new GameClock();
        var bus = new EventBus(clock);
        var ai = new EnemyAiSystem();
        var rng = new SeededRng(5);

        var player = new Combatant("Hero", CombatantKind.Player, 20) { Position = Vector2.Zero };
        var pack = Enumerable.Range(0, 6)
            .Select(i => MonsterEntity.CreateScaled(catalog.Monsters["MON001"], 10, new Vector2(8f, 0f), i + 1))
            .ToList();
        foreach (var m in pack) m.RegisterThreat(player.Id, 10f, 0);

        int ticks = (int)(6.0 / RuntimeConfig.FixedTickDelta);
        for (int i = 0; i < ticks; i++)
        {
            clock.Advance(RuntimeConfig.FixedTickDelta);
            ai.Tick((float)RuntimeConfig.FixedTickDelta, clock, player, pack, rng, bus);
        }

        for (int a = 0; a < pack.Count; a++)
            for (int b = a + 1; b < pack.Count; b++)
                Assert.True(
                    Vector2.Distance(pack[a].Combatant.Position, pack[b].Combatant.Position) >= EnemyAiSystem.MinMonsterSeparationMeters * 0.8f,
                    $"monsters {a} and {b} overlap");
    }

    [Fact]
    public void A9_A11_TAct6_BossMonotonicPhasesPhase3ImmunityCycleAndWipeReset()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var clock = new GameClock();
        var bus = new EventBus(clock);

        var boss = MonsterEntity.CreateScaled(catalog.Monsters["B01"], 10, new Vector2(12f, 0f), 1);
        var ctrl = new BossController(boss.Template.PhaseThresholds);
        ctrl.OnBossAggro(boss, bus);
        Assert.True(ctrl.AreArenaDoorsLocked);
        Assert.Equal(1, ctrl.CurrentPhase);

        // Drop below 66% -> Phase 2; heal back above 80% -> Phase stays 2 (`A10` monotonic)
        boss.Combatant.Health = boss.Combatant.MaxHealth * 0.60f;
        ctrl.Tick(boss, 0.1f, bus);
        Assert.Equal(2, ctrl.CurrentPhase);
        boss.Combatant.Health = boss.Combatant.MaxHealth * 0.85f;
        ctrl.Tick(boss, 0.1f, bus);
        Assert.Equal(2, ctrl.CurrentPhase);

        // Drop below 33% -> Phase 3 enters 10s Immune -> then 5s Vulnerable (`A11`)
        boss.Combatant.Health = boss.Combatant.MaxHealth * 0.30f;
        ctrl.Tick(boss, 0.1f, bus);
        Assert.Equal(3, ctrl.CurrentPhase);
        Assert.True(boss.Combatant.IsImmuneToDamage);

        ctrl.Tick(boss, 10.1f, bus);
        Assert.False(boss.Combatant.IsImmuneToDamage);

        ctrl.Tick(boss, 5.1f, bus);
        Assert.True(boss.Combatant.IsImmuneToDamage);

        // Player wipe resets Boss to Phase 1, full HP, unlocked doors, zero immunity (`T-ACT6`)
        ctrl.ResetOnPlayerWipe(boss, boss.SpawnPosition);
        Assert.Equal(1, ctrl.CurrentPhase);
        Assert.False(ctrl.AreArenaDoorsLocked);
        Assert.False(boss.Combatant.IsImmuneToDamage);
        Assert.Equal(boss.Combatant.MaxHealth, boss.Combatant.Health);
    }

    [Fact]
    public void W1_W12_SpawnClearanceBudgetPauseRespawnAndMapModLifecycle()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var clock = new GameClock();
        var bus = new EventBus(clock);
        var rng = new SeededRng(808);
        var spawner = new SpawnSystem();
        var world = new WorldMapManager();
        var player = new Combatant("Explorer", CombatantKind.Player, 20);

        var entities = world.EnterArea(
            catalog.Maps["AR02"],
            player,
            catalog.LootTables,
            catalog.Monsters,
            catalog.MapModifiers.Values.ToList(),
            catalog.MonsterMods.Values.ToList(),
            spawner,
            rng,
            bus,
            explicitModifiers: [catalog.MapModifiers["MPD01"], catalog.MapModifiers["MPD03"], catalog.MapModifiers["MPD04"]]); // MPD03+MPD04 Frailty additive on player

        // W1: All non-boss spawns >= 8m from player
        Assert.All(entities, e => Assert.True(Vector2.Distance(e.Combatant.Position, player.Position) >= 7.99f));

        // W5 & W6: Player Frailty (`MPD04`) reduced max HP in AR02, then leaves cleanly on exit to AR01
        float hpWithFrailty = player.MaxHealth;
        world.EnterArea(catalog.Maps["AR01"], player, catalog.LootTables, catalog.Monsters, catalog.MapModifiers.Values.ToList(), catalog.MonsterMods.Values.ToList(), spawner, rng, bus);
        Assert.True(player.MaxHealth > hpWithFrailty);

        // W3: Paused clock freezes 10s respawn timer (`RespawnDelaySeconds = 10.0`)
        var victim = spawner.ActiveMonsters.First(m => m.Template.Kind != CombatantKind.Boss);
        victim.Combatant.Health = 0f;
        spawner.OnMonsterKilled(victim, clock);
        clock.IsPaused = true;
        clock.Advance(15.0);
        Assert.Empty(spawner.TickRespawns(clock, player, catalog.Maps["AR01"].RecommendedLevel, world.BuildSummedMonsterModifiers()));

        clock.IsPaused = false;
        clock.Advance(10.5);
        var respawned = spawner.TickRespawns(clock, player, catalog.Maps["AR01"].RecommendedLevel, world.BuildSummedMonsterModifiers());
        Assert.Single(respawned);

        // W11: Achievements fire once and safely ignore unknown IDs
        var tracker = new AchievementTracker(catalog.Achievements.Values);
        tracker.RestoreState(["ACH001", "ACH009", "NON_EXISTENT_MOD_ACHIEVEMENT"]);
        Assert.Equal(2, tracker.UnlockedIds.Count);
        Assert.Empty(tracker.RecordEvent("BossKilled", "B01", 1)); // already unlocked -> never re-fires
    }

    [Fact]
    public void MonsterLeash_ReturningIgnoresDamageAndCc_HealsOnArrival_AndRespectsReAggroGrace()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var clock = new GameClock();
        var bus = new EventBus(clock);
        var ai = new EnemyAiSystem();
        var rng = new SeededRng(101);

        var player = new Combatant("Hero", CombatantKind.Player, 20) { Position = Vector2.Zero };
        var mob = MonsterEntity.CreateScaled(catalog.Monsters["MON001"], 10, new Vector2(5f, 0f), 1);
        mob.RegisterThreat(player.Id, 20f, clock.ElapsedSeconds);
        mob.Combatant.ApplyDamage(mob.Combatant.MaxHealth * 0.4f);
        float hpAtLeash = mob.Combatant.Health;

        // Drag strictly past 18m leash radius
        mob.Combatant.Position = new Vector2(26f, 0f);
        var intents = ai.Tick((float)RuntimeConfig.FixedTickDelta, clock, player, [mob], rng, bus);
        Assert.Equal(MonsterAiState.Returning, mob.State);
        Assert.True(mob.Combatant.IsImmuneToDamage);
        Assert.Contains(intents, i => i.Kind == AiIntentKind.StateTransitionIntent && i.ToState == MonsterAiState.Returning);

        // Returning ignores CC (stun/freeze) and threat/damage
        mob.Combatant.IsStunned = true;
        mob.Combatant.ApplyDamage(500f);
        mob.RegisterThreat(player.Id, 999f, clock.ElapsedSeconds);
        Assert.Equal(hpAtLeash, mob.Combatant.Health);
        float xBefore = mob.Combatant.Position.X;
        clock.Advance(RuntimeConfig.FixedTickDelta);
        ai.Tick((float)RuntimeConfig.FixedTickDelta, clock, player, [mob], rng, bus);
        Assert.Equal(MonsterAiState.Returning, mob.State);
        Assert.True(mob.Combatant.Position.X < xBefore);

        // Complete return to spawn
        mob.Combatant.IsStunned = false;
        for (int i = 0; i < 600 && mob.State == MonsterAiState.Returning; i++)
        {
            clock.Advance(RuntimeConfig.FixedTickDelta);
            ai.Tick((float)RuntimeConfig.FixedTickDelta, clock, player, [mob], rng, bus);
        }
        Assert.Equal(MonsterAiState.Idle, mob.State);
        Assert.False(mob.Combatant.IsImmuneToDamage);
        Assert.Equal(mob.Combatant.MaxHealth, mob.Combatant.Health);

        // Within 1.5s re-aggro grace, passive proximity does not re-aggro
        player.Position = new Vector2(7f, 0f);
        clock.Advance(0.5);
        ai.Tick((float)RuntimeConfig.FixedTickDelta, clock, player, [mob], rng, bus, hasLineOfSight: (_, _) => true);
        Assert.Equal(MonsterAiState.Idle, mob.State);

        // Direct hit immediately breaks grace and re-aggroes
        mob.RegisterThreat(player.Id, 10f, clock.ElapsedSeconds);
        Assert.Equal(MonsterAiState.Chase, mob.State);
    }

    [Fact]
    public void MonsterLeash_WallAwareMovement_AndFailsafeWarpWhenBoxedIn()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var clock = new GameClock();
        var bus = new EventBus(clock);
        var ai = new EnemyAiSystem();
        var rng = new SeededRng(202);

        var player = new Combatant("Hero", CombatantKind.Player, 20) { Position = new Vector2(30f, 0f) };
        var mob = MonsterEntity.CreateScaled(catalog.Monsters["MON001"], 10, Vector2.Zero, 1);
        mob.RegisterThreat(player.Id, 20f, 0);
        mob.Combatant.Position = new Vector2(22f, 0f);

        // Completely boxed in: resolveMove returns current position
        int ticks = (int)((RuntimeConfig.MonsterReturnStuckSnapSeconds + 0.5f) / RuntimeConfig.FixedTickDelta);
        for (int i = 0; i < ticks && mob.State != MonsterAiState.Idle; i++)
        {
            clock.Advance(RuntimeConfig.FixedTickDelta);
            ai.Tick(
                (float)RuntimeConfig.FixedTickDelta,
                clock,
                player,
                [mob],
                rng,
                bus,
                resolveMove: (from, _) => from,
                findNearestWalkable: (p, _) => p);
        }

        Assert.Equal(MonsterAiState.Idle, mob.State);
        Assert.Equal(Vector2.Zero, mob.Combatant.Position);
    }

    [Fact]
    public void MonsterLeash_DisengagesOnTargetSeparationAndNoLos_AndClampsFleeingInsideLeash()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var clock = new GameClock();
        var bus = new EventBus(clock);
        var ai = new EnemyAiSystem();
        var rng = new SeededRng(303);

        // 1. Target separation triggers Returning after NormalDisengageSeconds
        var player = new Combatant("Hero", CombatantKind.Player, 20) { Position = new Vector2(36f, 0f) };
        var mob = MonsterEntity.CreateScaled(catalog.Monsters["MON001"], 10, Vector2.Zero, 1);
        mob.RegisterThreat(player.Id, 20f, 0);
        mob.Combatant.Position = new Vector2(4f, 0f);

        int sepTicks = (int)((RuntimeConfig.NormalDisengageSeconds + 0.5f) / RuntimeConfig.FixedTickDelta);
        for (int i = 0; i < sepTicks && mob.State != MonsterAiState.Returning; i++)
        {
            clock.Advance(RuntimeConfig.FixedTickDelta);
            ai.Tick((float)RuntimeConfig.FixedTickDelta, clock, player, [mob], rng, bus);
        }
        Assert.Equal(MonsterAiState.Returning, mob.State);

        // 2. No-LOS staleness triggers Returning after NormalNoLosLeashSeconds when beyond aggro radius
        var mobNoLos = MonsterEntity.CreateScaled(catalog.Monsters["MON001"], 10, Vector2.Zero, 2);
        player.Position = new Vector2(15f, 0f);
        mobNoLos.RegisterThreat(player.Id, 20f, clock.ElapsedSeconds);
        mobNoLos.Combatant.Position = new Vector2(12f, 0f);
        int noLosTicks = (int)((RuntimeConfig.NormalNoLosLeashSeconds + 0.5f) / RuntimeConfig.FixedTickDelta);
        for (int i = 0; i < noLosTicks && mobNoLos.State != MonsterAiState.Returning; i++)
        {
            clock.Advance(RuntimeConfig.FixedTickDelta);
            ai.Tick((float)RuntimeConfig.FixedTickDelta, clock, player, [mobNoLos], rng, bus, hasLineOfSight: (_, _) => false);
        }
        Assert.Equal(MonsterAiState.Returning, mobNoLos.State);

        // 3. Fleeing monster clamps inside leash instead of self-leashing to full HP
        var fleer = MonsterEntity.CreateScaled(catalog.Monsters["MON002"], 10, Vector2.Zero, 3);
        player.Position = new Vector2(14f, 0f);
        fleer.RegisterThreat(player.Id, 20f, clock.ElapsedSeconds);
        fleer.Combatant.Position = new Vector2(16.5f, 0f);
        fleer.Combatant.Health = fleer.Combatant.MaxHealth * 0.1f;
        fleer.State = MonsterAiState.Retreat;
        fleer.StateRemainingSeconds = 1.5;

        clock.Advance(RuntimeConfig.FixedTickDelta);
        ai.Tick((float)RuntimeConfig.FixedTickDelta, clock, player, [fleer], rng, bus);
        Assert.NotEqual(MonsterAiState.Returning, fleer.State);
        Assert.True(Vector2.Distance(fleer.Combatant.Position, fleer.SpawnPosition) <= fleer.Template.LeashRadiusMeters);
    }

    [Fact]
    public void BossArenaBound_NeverLeashesInsideArena_AndResetsWhenPlayerLeavesOpenRoom()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var clock = new GameClock();
        var bus = new EventBus(clock);
        var ai = new EnemyAiSystem();
        var rng = new SeededRng(404);

        var boss = MonsterEntity.CreateScaled(catalog.Monsters["B01"], 10, new Vector2(42f, 0f), 1);
        var ctrl = new BossController(boss.Template.PhaseThresholds);
        var player = new Combatant("Hero", CombatantKind.Player, 20) { Position = new Vector2(12f, 18f) }; // ~35m from spawn!
        boss.RegisterThreat(player.Id, 50f, 0);
        boss.Combatant.Position = new Vector2(14f, 16f); // >30m from spawn
        ctrl.OnBossAggro(boss, bus);

        // Inside arena: boss never leashes regardless of distance from spawn
        for (int i = 0; i < 60; i++)
        {
            clock.Advance(RuntimeConfig.FixedTickDelta);
            ai.Tick((float)RuntimeConfig.FixedTickDelta, clock, player, [boss], rng, bus, bossController: ctrl, isInsideBossArena: _ => true);
        }
        Assert.NotEqual(MonsterAiState.Returning, boss.State);

        // Outside open boss room for >= BossArenaResetSeconds -> resets via Returning -> BossController.ResetOnPlayerWipe
        boss.Combatant.Health = boss.Combatant.MaxHealth * 0.5f;
        int leaveTicks = (int)((RuntimeConfig.BossArenaResetSeconds + 0.5f) / RuntimeConfig.FixedTickDelta);
        for (int i = 0; i < leaveTicks && boss.State != MonsterAiState.Returning; i++)
        {
            clock.Advance(RuntimeConfig.FixedTickDelta);
            ai.Tick((float)RuntimeConfig.FixedTickDelta, clock, player, [boss], rng, bus, bossController: ctrl, isInsideBossArena: _ => false);
        }
        Assert.Equal(MonsterAiState.Returning, boss.State);

        for (int i = 0; i < 800 && boss.State == MonsterAiState.Returning; i++)
        {
            clock.Advance(RuntimeConfig.FixedTickDelta);
            ai.Tick((float)RuntimeConfig.FixedTickDelta, clock, player, [boss], rng, bus, bossController: ctrl, isInsideBossArena: _ => false);
        }
        Assert.Equal(MonsterAiState.Idle, boss.State);
        Assert.Equal(boss.Combatant.MaxHealth, boss.Combatant.Health);
        Assert.False(ctrl.AreArenaDoorsLocked);
    }

    [Fact]
    public void GameSession_ReturningMonsterClearsDoTs_AndShowsEvadeText()
    {
        var session = new Rpg.Application.Session.GameSessionController(seed: 20261225UL);
        session.EnterArea("AR02", tier: 1);
        var mob = session.ActiveMonsters.First(m => m.Combatant.IsAlive && m.Template.Kind != CombatantKind.Boss);
        mob.SpawnPosition = new Vector2(0f, 0f);
        mob.Combatant.Position = new Vector2(24f, 0f);
        mob.RegisterThreat(session.Player.Id, 20f, session.Clock.ElapsedSeconds);

        var ignite = session.Catalog.StatusEffects["STE001"];
        Assert.True(session.DoTs.ApplyStatus(ignite, session.Player, mob.Combatant, 25f, session.Clock.ElapsedSeconds));
        Assert.NotEmpty(session.DoTs.GetEffectsOnTarget(mob.Combatant.Id));

        session.StepSimulationTicks(2);
        Assert.Equal(MonsterAiState.Returning, mob.State);
        Assert.Empty(session.DoTs.GetEffectsOnTarget(mob.Combatant.Id));
        Assert.True(mob.Combatant.IsImmuneToDamage);
    }
}

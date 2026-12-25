using System.Numerics;
using Rpg.Application.Contracts;
using Rpg.Application.Session;
using Rpg.Content;
using Rpg.Core.AI;
using Rpg.Core.Combat;
using Rpg.Core.Common;
using Rpg.Core.Events;
using Rpg.Core.Stats;
using Rpg.Core.World;
using Xunit;

namespace Rpg.Tests;

/// <summary>
/// Wave 2.1 coverage: variable-size map grids, Crossroads layout, multi-exit hub portals (+ snapshot DTO),
/// unified boss immunity/vulnerable FSM, committed Line/Cone telegraph dodging, and GrantDropTable rewards.
/// </summary>
public sealed class Wave2MapScaleAndBossDepthTests
{
    private const float Dt = (float)RuntimeConfig.FixedTickDelta;

    // ---------------------------------------------------------------- Map scale

    [Theory]
    [InlineData(MapSizePreset.Small, 100, 52)]
    [InlineData(MapSizePreset.Medium, 140, 72)]
    [InlineData(MapSizePreset.Large, 180, 96)]
    public void GridDimensions_ScaleWithSizePreset_AndHubStaysSmall(MapSizePreset preset, int width, int height)
    {
        var dims = ProceduralMapGenerator.GetGridDimensions(preset);
        Assert.Equal(width, dims.Width);
        Assert.Equal(height, dims.Height);
        Assert.Equal(ProceduralMapGenerator.GridOriginX, dims.OriginX);

        var hub = ProceduralMapGenerator.GetGridDimensions(preset, MapLayoutKey.Hub);
        Assert.Equal((100, 52), (hub.Width, hub.Height));
    }

    [Theory]
    [InlineData("AR01", 100, 52)]
    [InlineData("AR02", 140, 72)]
    [InlineData("AR10", 180, 96)]
    [InlineData("AR04", 100, 52)]
    public void GeneratedRuntimeMaps_UseGridOfTheirSizePreset(string areaId, int width, int height)
    {
        var catalog = ContentCatalogLoader.LoadRuntimeCatalog(validate: false, freeze: false);
        var inst = ProceduralMapGenerator.Generate(catalog.Maps[areaId], 0xC0FFEEUL);
        Assert.Equal(width, inst.Width);
        Assert.Equal(height, inst.Height);
        Assert.True(inst.CountWalkableTiles() > 100, $"{areaId} should carve walkable floor.");
    }

    [Fact]
    public void Crossroads_Ar08_GeneratesCentralPlazaWithFourSpokes_Deterministically()
    {
        var catalog = ContentCatalogLoader.LoadRuntimeCatalog(validate: false, freeze: false);
        var map = catalog.Maps["AR08"];
        Assert.Equal(MapLayoutKey.Crossroads, map.Layout);

        var a = ProceduralMapGenerator.Generate(map, 0x5EEDUL);
        var b = ProceduralMapGenerator.Generate(map, 0x5EEDUL);
        Assert.Equal(a.Tiles, b.Tiles);
        Assert.Equal(ProceduralMapGenerator.MediumGridWidth, a.Width);

        var hub = a.Rooms.First(r => r.RoomTag == "CrossroadsHub");
        Assert.True(a.IsFootprintWalkable(hub.Center, bossDoorLocked: false));
        Assert.True(a.IsFootprintWalkable(Vector2.Zero, bossDoorLocked: false));
        Assert.True(a.Rooms.Count(r => r.RoomTag == "SideWing") >= 2);
        Assert.True(a.Rooms.Count(r => r.RoomTag == "Combat") >= 2);
    }

    [Theory]
    [InlineData("AR04")]
    [InlineData("AR15")]
    [InlineData("AR16")]
    public void HubPortals_EveryExitHasDistinctWalkablePortal_ExposedOnSnapshot(string hubId)
    {
        var session = new GameSessionController(seed: 4242UL);
        session.EnterArea(hubId, tier: 1);
        var inst = session.WorldMap.CurrentMapInstance;
        Assert.NotNull(inst);
        var map = session.WorldMap.CurrentArea!;
        var expectedKeys = map.Exits.Select(e => e.ToAreaId).Where(id => !string.IsNullOrEmpty(id)).Distinct().Take(8).ToList();
        Assert.True(expectedKeys.Count > 1, $"{hubId} should be a multi-exit hub.");

        Assert.Equal(expectedKeys.OrderBy(k => k), inst!.ExitPortalPositions.Keys.OrderBy(k => k));
        Assert.Equal(inst.ExitPortalPositions.Count, inst.ExitPortalPositions.Values.Distinct().Count());
        foreach (var (dest, pos) in inst.ExitPortalPositions)
            Assert.True(inst.IsFootprintWalkable(pos, bossDoorLocked: false), $"{hubId} portal to {dest} at {pos} must be walkable.");

        var terrain = GameSnapshotMapper.BuildMapTerrain(session);
        Assert.NotNull(terrain.ExitPortalPositions);
        Assert.Equal(inst.ExitPortalPositions.Count, terrain.ExitPortalPositions!.Count);
        foreach (var (dest, pos) in inst.ExitPortalPositions)
        {
            Assert.True(terrain.ExitPortalPositions.TryGetValue(dest, out var dto));
            Assert.Equal(pos.X, dto!.X, 3);
            Assert.Equal(pos.Y, dto.Y, 3);
        }
    }

    // ---------------------------------------------------------------- Boss FSM

    private static (List<(bool Vulnerable, bool Immune, double CycleElapsed)> Samples, BossController Ctrl) RunPhase3Overlap(bool syncVulnerable)
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var clock = new GameClock();
        var bus = new EventBus(clock);
        var boss = MonsterEntity.CreateScaled(catalog.Monsters["B01"], 10, new Vector2(12f, 0f), 1);
        var ctrl = new BossController(boss.Template.PhaseThresholds);
        var choreo = new BossEncounterChoreographer();
        ctrl.OnBossAggro(boss, bus);
        boss.Combatant.Health = boss.Combatant.MaxHealth * 0.30f;

        var samples = new List<(bool, bool, double)>();
        for (int i = 0; i < (int)(20.0 / Dt); i++)
        {
            clock.Advance(Dt);
            float ratio = boss.Combatant.Health / boss.Combatant.MaxHealth;
            choreo.Tick(ratio, Dt, aliveTransitionAdds: 0);
            if (syncVulnerable) ctrl.IsExternalVulnerableActive = choreo.IsVulnerable;
            ctrl.Tick(boss, Dt, bus);
            samples.Add((choreo.IsVulnerable, boss.Combatant.IsImmuneToDamage, ctrl.Phase3CycleElapsed));
        }
        Assert.Equal(3, ctrl.CurrentPhase);
        return (samples, ctrl);
    }

    [Fact]
    public void BossImmunityCycle_WithoutSync_OverlapsChoreographedVulnerableWindow()
    {
        // Control: proves the scenario actually collides, so the unified test below is meaningful.
        var (samples, _) = RunPhase3Overlap(syncVulnerable: false);
        Assert.Contains(samples, s => s.Vulnerable && s.Immune);
    }

    [Fact]
    public void BossImmunityCycle_YieldsAndPausesDuringChoreographedVulnerableWindow()
    {
        var (samples, ctrl) = RunPhase3Overlap(syncVulnerable: true);

        Assert.Contains(samples, s => s.Vulnerable);
        Assert.Contains(samples, s => s.Immune);
        Assert.DoesNotContain(samples, s => s.Vulnerable && s.Immune);

        // Cycle clock is frozen across every vulnerable tick.
        for (int i = 1; i < samples.Count; i++)
        {
            if (samples[i].Vulnerable)
                Assert.Equal(samples[i - 1].CycleElapsed, samples[i].CycleElapsed, 6);
        }

        // Immunity resumes once the choreographed window closes.
        int lastVuln = samples.FindLastIndex(s => s.Vulnerable);
        Assert.InRange(lastVuln, 0, samples.Count - 2);
        Assert.Contains(samples.Skip(lastVuln + 1), s => s.Immune);

        var boss = MonsterEntity.CreateScaled(SliceCatalogFactory.CreateSliceCatalog().Monsters["B01"], 10, Vector2.Zero, 2);
        ctrl.IsExternalVulnerableActive = true;
        ctrl.ResetOnPlayerWipe(boss, Vector2.Zero);
        Assert.False(ctrl.IsExternalVulnerableActive);
    }

    // ---------------------------------------------------------------- Committed telegraphs

    private static MonsterData MakeCaster(MonsterSkillEntry skill) => new()
    {
        Id = "TST_CASTER",
        Name = "Test Caster",
        Kind = CombatantKind.NormalMonster,
        MaxHealth = 500f,
        BaseDamage = 10f,
        AggroRadiusMeters = 14f,
        LeashRadiusMeters = 40f,
        HasBasicAttack = false,
        SkillEntries = [skill]
    };

    private static (int CastIntents, MonsterEntity Monster) RunCommittedCast(MonsterSkillEntry skill, Vector2 playerStart, Vector2? dodgeTo)
    {
        var clock = new GameClock();
        var bus = new EventBus(clock);
        var ai = new EnemyAiSystem();
        var rng = new SeededRng(2101);
        var player = new Combatant("Hero", CombatantKind.Player, 20) { Position = playerStart };
        var monster = MonsterEntity.CreateScaled(MakeCaster(skill), 5, Vector2.Zero, 1);

        int casts = 0;
        bool dodged = false;
        for (int i = 0; i < 240; i++)
        {
            clock.Advance(Dt);
            var intents = ai.Tick(Dt, clock, player, [monster], rng, bus);
            casts += intents.Count(x => x.Kind == AiIntentKind.CastIntent);
            if (monster.State == MonsterAiState.Windup && !dodged)
            {
                dodged = true;
                Assert.Equal(skill.Shape, monster.TelegraphShape);
                Assert.Equal(playerStart, monster.CommittedTargetPos);
                Assert.Equal(skill.WindupMs / 1000f, monster.TelegraphTotalSeconds, 3);
                if (dodgeTo.HasValue) player.Position = dodgeTo.Value;
            }
            if (intents.Any(x => x.Kind == AiIntentKind.StateTransitionIntent && x.ToState == MonsterAiState.Recovery))
                break;
        }
        Assert.True(dodged, "monster never entered Windup");
        return (casts, monster);
    }

    private static readonly MonsterSkillEntry LineSkill = new()
    {
        SkillId = "TST_LINE", MaxRangeMeters = 6f, IdealRangeMeters = 4f, WindupMs = 600, RecoveryMs = 300,
        CooldownSeconds = 30f, DamageScale = 1f, Shape = TelegraphShape.Line, TelegraphRadiusMeters = 8f, TelegraphWidth = 1.6f
    };

    private static readonly MonsterSkillEntry ConeSkill = new()
    {
        SkillId = "TST_CONE", MaxRangeMeters = 6f, IdealRangeMeters = 4f, WindupMs = 600, RecoveryMs = 300,
        CooldownSeconds = 30f, DamageScale = 1f, Shape = TelegraphShape.Cone, TelegraphRadiusMeters = 6.5f, TelegraphWidth = 60f
    };

    [Fact]
    public void LineTelegraph_IsCommittedAtWindup_AndDodgeablePerpendicularly()
    {
        var (stayCasts, stayMonster) = RunCommittedCast(LineSkill, new Vector2(4f, 0f), dodgeTo: null);
        Assert.Equal(1, stayCasts);
        Assert.Equal(1f, stayMonster.CommittedDirection.X, 3);

        // Sliding further down the committed lane still gets hit; stepping sideways out of the lane dodges.
        var (alongCasts, _) = RunCommittedCast(LineSkill, new Vector2(4f, 0f), dodgeTo: new Vector2(6.5f, 0.3f));
        Assert.Equal(1, alongCasts);
        var (dodgeCasts, dodgeMonster) = RunCommittedCast(LineSkill, new Vector2(4f, 0f), dodgeTo: new Vector2(4f, 2.5f));
        Assert.Equal(0, dodgeCasts);
        Assert.False(dodgeMonster.IsInsideCommittedTelegraph(new Vector2(4f, 2.5f)));
        Assert.True(dodgeMonster.IsInsideCommittedTelegraph(new Vector2(7.5f, -0.7f)));
    }

    [Fact]
    public void ConeTelegraph_IsCommittedAtWindup_AndDodgeablePerpendicularly()
    {
        var (stayCasts, _) = RunCommittedCast(ConeSkill, new Vector2(4f, 0f), dodgeTo: null);
        Assert.Equal(1, stayCasts);

        var (dodgeCasts, monster) = RunCommittedCast(ConeSkill, new Vector2(4f, 0f), dodgeTo: new Vector2(4f, 4f));
        Assert.Equal(0, dodgeCasts);
        Assert.True(monster.IsInsideCommittedTelegraph(new Vector2(5f, 1f)));
        Assert.False(monster.IsInsideCommittedTelegraph(new Vector2(4f, 4f)));
        Assert.False(monster.IsInsideCommittedTelegraph(new Vector2(7f, 0f)));
    }

    [Fact]
    public void LegacyCircleAttack_StaysResponsiveAroundTheCaster()
    {
        var circle = LineSkill with { SkillId = "TST_CIRCLE", Shape = TelegraphShape.Circle, MaxRangeMeters = 2.5f, IdealRangeMeters = 2f, TelegraphRadiusMeters = 0f, TelegraphWidth = 0f };
        var (casts, monster) = RunCommittedCast(circle, new Vector2(2f, 0f), dodgeTo: new Vector2(0f, 2f));
        Assert.Equal(1, casts);
        Assert.Equal(EnemyAiSystem.ComputeHitReachMeters(circle), monster.TelegraphRadius, 3);
    }

    [Fact]
    public void MonsterTickSnapshot_ExposesCommittedTelegraphGeometry()
    {
        var session = new GameSessionController(seed: 777UL);
        session.EnterArea("AR06", tier: 1);
        var boss = Assert.Single(session.ActiveMonsters, m => m.Template.Id == "B02");
        session.Player.Position = boss.Combatant.Position + new Vector2(4f, 0f);
        boss.PendingSkill = LineSkill;
        boss.State = MonsterAiState.Windup;
        boss.StateRemainingSeconds = 0.4;
        boss.CommitTelegraph(LineSkill, session.Player.Position);

        var tick = GameSnapshotMapper.BuildWorldTick(session, Guid.NewGuid(), Guid.NewGuid(), includeExplored: false);
        var dto = Assert.Single(tick.Monsters, m => m.Id == boss.Combatant.Id);
        Assert.Equal("Line", dto.TelegraphShape);
        Assert.Equal(8f, dto.TelegraphRadius, 3);
        Assert.Equal(1.6f, dto.TelegraphWidth, 3);
        Assert.NotNull(dto.TelegraphDirection);
        Assert.Equal(1f, dto.TelegraphDirection!.X, 3);
        Assert.Equal(0.6f, dto.TelegraphTotalSeconds, 3);
    }

    // ---------------------------------------------------------------- Boss data & rewards

    [Fact]
    public void BossMovesets_HaveDistinctPhase2AndPhase3Skills_AndDistinctPhase3Hazards()
    {
        var catalog = ContentCatalogLoader.LoadRuntimeCatalog(validate: true, freeze: false);
        foreach (string bossId in new[] { "B02", "B03", "B04", "B05", "B06", "SB01", "SB02" })
        {
            var boss = catalog.Monsters[bossId];
            var p2 = boss.SkillEntries.Where(s => s.UnlockPhase == 2).ToList();
            var p3 = boss.SkillEntries.Where(s => s.UnlockPhase == 3).ToList();
            Assert.NotEmpty(p2);
            Assert.NotEmpty(p3);
            Assert.Empty(p2.Select(s => s.SkillId).Intersect(p3.Select(s => s.SkillId)));
            Assert.All(boss.SkillEntries, s => Assert.True(s.WindupMs >= 600, $"{bossId} {s.SkillId} windup {s.WindupMs}"));
            Assert.Contains(boss.SkillEntries, s => s.Shape != TelegraphShape.Circle);
            Assert.True(boss.PhaseThresholds.Count >= 2, $"{bossId} needs a third phase.");

            var enc = Assert.Single(catalog.BossEncounters.Values, e => e.BossMonsterId == bossId);
            var p2Script = Assert.Single(enc.PhaseScripts, s => s.Phase == 2);
            var p3Script = Assert.Single(enc.PhaseScripts, s => s.Phase == 3);
            Assert.NotEqual(p2Script.HazardId, p3Script.HazardId);
            Assert.True(catalog.Hazards.ContainsKey(p3Script.HazardId));
            Assert.False(string.IsNullOrEmpty(enc.BonusDropTableId));
            Assert.True(catalog.DropTables.ContainsKey(enc.BonusDropTableId!), $"{enc.Id} bonus table {enc.BonusDropTableId} missing.");
        }

        var bossP3Hazards = new[] { "B02", "B03", "B04", "B05", "B06" }
            .Select(id => catalog.BossEncounters.Values.Single(e => e.BossMonsterId == id).PhaseScripts.Single(s => s.Phase == 3).HazardId)
            .ToList();
        Assert.Equal(bossP3Hazards.Count, bossP3Hazards.Distinct().Count());
    }

    [Fact]
    public void SliceCatalogEncounters_MatchRuntimeDataHazardsAndBonusTables()
    {
        var slice = SliceCatalogFactory.CreateSliceCatalog();
        var runtime = ContentCatalogLoader.LoadRuntimeCatalog(validate: false, freeze: false);
        foreach (var enc in slice.BossEncounters.Values)
        {
            var data = runtime.BossEncounters[enc.Id];
            Assert.Equal(enc.BonusDropTableId, data.BonusDropTableId);
            Assert.Equal(enc.PhaseScripts.Select(p => (p.Phase, p.HazardId)), data.PhaseScripts.Select(p => (p.Phase, p.HazardId)));
            Assert.Equal(enc.OnKillEffects.Select(e => e.Kind), data.OnKillEffects.Select(e => e.Kind));
        }
    }

    private static int KillB02AndCountComponents(BossEncounterData? overrideEncounter)
    {
        var catalog = ContentCatalogLoader.LoadRuntimeCatalog(validate: false, freeze: false);
        if (overrideEncounter != null) catalog.BossEncounters[overrideEncounter.Id] = overrideEncounter;
        catalog.Freeze();

        var session = new GameSessionController(seed: 90210UL, catalog: catalog);
        session.EnterArea("AR06", tier: 1);
        session.ComponentStash.Clear();
        var boss = Assert.Single(session.ActiveMonsters, m => m.Template.Id == "B02");
        boss.Combatant.ApplyDamage(boss.Combatant.MaxHealth + 100f);
        session.StepSimulationTicks(1);
        Assert.Contains("B02_DEFEATED", session.StoryFlags);
        return session.ComponentStash.Values.Sum();
    }

    [Fact]
    public void GrantDropTable_OnKillEffectAndBonusTable_EmitExtraBossLoot()
    {
        var baseline = ContentCatalogLoader.LoadRuntimeCatalog(validate: false, freeze: false).BossEncounters["ENC_B02"];
        var none = baseline with { BonusDropTableId = null, OnKillEffects = baseline.OnKillEffects.Where(e => e.Kind != BossOnKillEffectKind.GrantDropTable).ToList() };
        var viaEffect = none with
        {
            OnKillEffects = [.. none.OnKillEffects, new BossOnKillEffectDef(BossOnKillEffectKind.GrantDropTable, RefId: DropTableCatalogFactory.IdComponentPool)]
        };
        var viaEffectAndBonus = viaEffect with { BonusDropTableId = DropTableCatalogFactory.IdComponentPool };

        int withoutBonus = KillB02AndCountComponents(none);
        int withEffect = KillB02AndCountComponents(viaEffect);
        int deduped = KillB02AndCountComponents(viaEffectAndBonus);

        Assert.True(withEffect > withoutBonus, $"GrantDropTable should add components ({withoutBonus} -> {withEffect}).");
        Assert.Equal(withEffect, deduped); // same table from effect + bonus id is granted once
    }
}

using System.Numerics;
using Rpg.Application.Contracts;
using Rpg.Application.Runtime;
using Rpg.Application.Session;
using Rpg.Content;
using Rpg.Core.AI;
using Rpg.Core.Stats;
using Rpg.Core.World;
using Xunit;

namespace Rpg.Tests;

public sealed class HitFeedbackAndZoneReachTests
{
    [Fact]
    public void SharedFieldZone_IsWithinMonsterDamageReach_UsesEventRadiusPlusSyncAllowance()
    {
        var src = new Vector2(10f, 10f);
        // Melee hit reach 2.4m + 0.5m sync allowance = 2.9m
        Assert.True(SharedFieldZoneActor.IsWithinMonsterDamageReach(src + new Vector2(2.4f, 0f), src, 2.4f));
        Assert.True(SharedFieldZoneActor.IsWithinMonsterDamageReach(src + new Vector2(2.85f, 0f), src, 2.4f));
        Assert.False(SharedFieldZoneActor.IsWithinMonsterDamageReach(src + new Vector2(3.1f, 0f), src, 2.4f));
        Assert.False(SharedFieldZoneActor.IsWithinMonsterDamageReach(src + new Vector2(15.0f, 0f), src, 2.4f));

        // Legacy fallback when RadiusMeters <= 0 still caps at 20m
        Assert.True(SharedFieldZoneActor.IsWithinMonsterDamageReach(src + new Vector2(19.5f, 0f), src, 0f));
        Assert.False(SharedFieldZoneActor.IsWithinMonsterDamageReach(src + new Vector2(20.5f, 0f), src, 0f));
    }

    [Fact]
    public async Task SharedFieldZoneActor_DispatchesMonsterDamageOnlyWithinReachPlusAllowance()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var nearId = Guid.NewGuid();
        var farId = Guid.NewGuid();
        var hitCharIds = new List<Guid>();

        await using var zone = new SharedFieldZoneActor(
            FieldZoneRegistry.BuildOwnerKey(null, nearId),
            partyId: null,
            ownerCharacterId: nearId,
            channelId: "ch-01",
            areaId: "AR05",
            tier: 1,
            areaSeed: 551234UL,
            catalog: catalog);
        zone.OnOccupantDamaged = (charId, _) => hitCharIds.Add(charId);
        zone.StartLoop();

        var sourcePos = new Vector2(20f, 20f);
        zone.JoinOccupant(farId, sourcePos + new Vector2(8f, 0f));

        var meleeEvt = new GameSessionController.ExternalPlayerDamageEvent(
            RawDamage: 25f,
            DamageType: DamageType.Physical,
            IsAttack: true,
            IsHazard: false,
            IsVolatileBurst: false,
            SourceName: "Ash Thrall",
            SkillId: EnemyAiSystem.BasicMeleeSkillId,
            SourceLevel: 1,
            SourcePosition: sourcePos,
            RadiusMeters: 2.4f);

        // Only occupant is 8m away: must NOT be hit by a 2.4m melee attack (even though < 20m).
        await zone.ExecuteAsync(session =>
        {
            session.ExternalPlayerDamageSink?.Invoke(meleeEvt);
            return true;
        });
        Assert.Empty(hitCharIds);

        // Occupant within 2.4m + 0.5m sync allowance DOES get hit.
        zone.JoinOccupant(nearId, sourcePos + new Vector2(2.7f, 0f));
        await zone.ExecuteAsync(session =>
        {
            session.ExternalPlayerDamageSink?.Invoke(meleeEvt);
            return true;
        });
        Assert.Single(hitCharIds);
        Assert.Equal(nearId, hitCharIds[0]);
    }

    [Fact]
    public void ApplyExternalDamage_RejectsMonsterAttackBeyondRadiusPlusSyncAllowance()
    {
        var session = new GameSessionController(seed: 101UL);
        session.EnterArea("AR01", 1);
        session.Player.IsImmuneToDamage = false;
        session.Player.Position = new Vector2(10f, 10f);
        float initialHp = session.Player.Health;

        var outOfReach = new GameSessionController.ExternalPlayerDamageEvent(
            RawDamage: 40f,
            DamageType: DamageType.Physical,
            IsAttack: true,
            IsHazard: false,
            IsVolatileBurst: false,
            SourceName: "Ash Thrall",
            SkillId: EnemyAiSystem.BasicMeleeSkillId,
            SourceLevel: 1,
            SourcePosition: new Vector2(16f, 10f),
            RadiusMeters: 2.4f);
        session.ApplyExternalDamage(outOfReach);
        Assert.Equal(initialHp, session.Player.Health);
    }

    [Fact]
    public void SnapshotMapper_PopulatesMonsterTelegraphReach_HazardTotalsAndZoneIndices()
    {
        var session = new GameSessionController(seed: 202UL);
        session.EnterArea("AR01", 1);

        var monster = session.ActiveMonsters.First(m => m.Combatant.IsAlive);
        var meleeSkill = new MonsterSkillEntry
        {
            SkillId = EnemyAiSystem.BasicMeleeSkillId,
            MaxRangeMeters = 1.8f,
            WindupMs = 400,
            DamageScale = 1f,
            DamageType = DamageType.Physical
        };
        monster.State = MonsterAiState.Windup;
        monster.PendingSkill = meleeSkill;
        monster.StateRemainingSeconds = 0.25;

        var hz = session.Catalog.Hazards.Values.First();
        session.HazardSystem.Clear();
        session.HazardSystem.AddDynamicHazard(hz, new Vector2(4f, 4f));
        session.HazardSystem.AddDynamicHazard(hz, new Vector2(10f, 10f));
        session.HazardSystem.Zones[0].CycleElapsed = hz.WindupSeconds * 0.5;
        session.HazardSystem.Zones[1].CycleElapsed = hz.WindupSeconds + hz.ActiveSeconds * 0.5;

        var tick = GameSnapshotMapper.BuildWorldTick(session, Guid.NewGuid(), session.Player.Id, includeExplored: false, "ch-01");
        var mappedMonster = tick.Monsters.Single(m => m.Id == monster.Combatant.Id);
        Assert.Equal(EnemyAiSystem.ComputeHitReachMeters(meleeSkill), mappedMonster.TelegraphRadiusMeters, 3);

        Assert.NotNull(tick.ActiveHazards);
        Assert.Equal(2, tick.ActiveHazards!.Count);
        Assert.NotEqual(tick.ActiveHazards[0].ZoneIndex, tick.ActiveHazards[1].ZoneIndex);
        Assert.Equal(hz.WindupSeconds, tick.ActiveHazards[0].PhaseTotalSeconds, 3);
        Assert.Equal(hz.ActiveSeconds, tick.ActiveHazards[1].PhaseTotalSeconds, 3);
    }

    [Fact]
    public void SnapshotMapper_PopulatesVisualPingGeometry_AndStaggersLightningBoltNumbers()
    {
        var session = new GameSessionController(seed: 303UL);
        session.EnterArea("AR01", 1);
        session.Player.Mana = session.Player.MaxMana;

        var target = session.ActiveMonsters.First(m => m.Combatant.IsAlive);
        target.Combatant.Position = session.Player.Position + new Vector2(3f, 0f);
        target.Combatant.AddTemporaryModifier(new Rpg.Core.Modifiers.Modifier
        {
            Id = "TEST_HP",
            Type = ModifierType.Health,
            Mode = ModifierMode.Added,
            AppliesTo = "All",
            Value = 50000f
        });
        target.Combatant.RecomputeStats(preserveRatios: false);
        target.Combatant.Health = target.Combatant.MaxHealth;

        // SKL009 Chaos Wave (Line: 8.5m length, 2.0m width)
        session.SkillBar[1] = ("SKL009", []);
        session.VisualPings.Clear();
        var lineRes = session.CastSlotSkillAtTarget(1, target.Combatant.Position, standStill: true);
        Assert.True(lineRes.Success);
        var lineTick = GameSnapshotMapper.BuildWorldTick(session, Guid.NewGuid(), session.Player.Id, false, "ch-01");
        var linePing = Assert.Single(lineTick.VisualPings, p => p.SkillId == "SKL009");
        Assert.Equal(8.5f, linePing.RangeMeters, 2);
        Assert.Equal(2.0f, linePing.LineWidthMeters, 2);

        // SKL008 Acid Spray (Cone: 6.5m length, 60 deg)
        session.Player.Mana = session.Player.MaxMana;
        session.SkillBar[2] = ("SKL008", []);
        session.VisualPings.Clear();
        var coneRes = session.CastSlotSkillAtTarget(2, target.Combatant.Position, standStill: true);
        Assert.True(coneRes.Success);
        var coneTick = GameSnapshotMapper.BuildWorldTick(session, Guid.NewGuid(), session.Player.Id, false, "ch-01");
        var conePing = Assert.Single(coneTick.VisualPings, p => p.SkillId == "SKL008");
        Assert.Equal(6.5f, conePing.RangeMeters, 2);
        Assert.Equal(60f, conePing.ConeAngleDegrees, 2);

        // SKL001 Fireball (Projectile: effective aim radius >= 2.6m)
        session.Player.Mana = session.Player.MaxMana;
        session.SkillBar[3] = ("SKL001", []);
        session.VisualPings.Clear();
        var fbRes = session.CastSlotSkillAtTarget(3, target.Combatant.Position, standStill: true);
        Assert.True(fbRes.Success);
        var fbTick = GameSnapshotMapper.BuildWorldTick(session, Guid.NewGuid(), session.Player.Id, false, "ch-01");
        var fbPing = Assert.Single(fbTick.VisualPings, p => p.SkillId == "SKL001");
        Assert.True(fbPing.RadiusMeters >= 2.6f, $"Expected Fireball ping radius >= 2.6m, got {fbPing.RadiusMeters}");

        // SKL003 Lightning Bolt (3 multihits staggered by 0.3s starting at 0.05s)
        session.Player.Mana = session.Player.MaxMana;
        session.SkillBar[4] = ("SKL003", []);
        session.FloatingNumbers.Clear();
        var lbRes = session.CastSlotSkillAtTarget(4, target.Combatant.Position, standStill: true);
        Assert.True(lbRes.Success);
        Assert.Equal(3, lbRes.Hits.Count);
        var delays = session.FloatingNumbers.Select(f => f.DelaySeconds).OrderBy(d => d).ToList();
        Assert.Equal(3, delays.Count);
        Assert.Equal(0.05f, delays[0], 2);
        Assert.Equal(0.35f, delays[1], 2);
        Assert.Equal(0.65f, delays[2], 2);
    }

    [Fact]
    public void VolatileDeathBurst_EmitsShortBurstPingOnDetonation()
    {
        var session = new GameSessionController(seed: 404UL);
        session.EnterArea("AR01", 1);
        var monster = session.ActiveMonsters.First(m => m.Combatant.IsAlive);
        monster.AppliedModIds.Add("MM05");
        monster.Combatant.Health = 0f;
        session.VisualPings.Clear();

        session.StepSimulationTicks(1);
        Assert.Contains(session.VisualPings, p => p.SkillId == "VOLATILE_DEATH" && !p.IsBeneficial && MathF.Abs(p.RadiusMeters - 3.6f) < 0.01f);

        // Advance past the 0.9s detonation delay (55 ticks @ 60Hz ≈ 0.917s) -> short VOLATILE_BURST ping emitted
        session.StepSimulationTicks(55);
        Assert.Contains(session.VisualPings, p => p.SkillId == "VOLATILE_BURST" && !p.IsBeneficial && MathF.Abs(p.RadiusMeters - 3.6f) < 0.01f && p.TotalSeconds <= 0.4f);
    }

    [Fact]
    public void MultihitCastFeedback_FloatingNumbersSumToActualDamageDealt_WhenBestiaryBonusActive()
    {
        var session = new GameSessionController(seed: 505UL);
        session.EnterArea("AR01", 1);
        session.Player.Mana = session.Player.MaxMana;

        var target = session.ActiveMonsters.First(m => m.Combatant.IsAlive);
        target.Combatant.Position = session.Player.Position + new Vector2(3f, 0f);
        target.Combatant.AddTemporaryModifier(new Rpg.Core.Modifiers.Modifier
        {
            Id = "TEST_MULTIHIT_HP",
            Type = ModifierType.Health,
            Mode = ModifierMode.Added,
            AppliesTo = "All",
            Value = 50000f
        });
        target.Combatant.RecomputeStats(preserveRatios: false);
        target.Combatant.Health = target.Combatant.MaxHealth;

        // Unlock max bestiary mastery damage bonus against this monster template.
        for (int k = 0; k < 50; k++)
            session.BestiaryMastery.RecordKill(target.Template.Id);
        Assert.NotEmpty(session.BestiaryMastery.GetModifiersAgainst(target.Template.Id));

        float hpBefore = target.Combatant.Health;
        session.SkillBar[4] = ("SKL003", []); // Lightning Bolt: 3 multihits
        session.FloatingNumbers.Clear();
        var res = session.CastSlotSkillAtTarget(4, target.Combatant.Position, standStill: true);
        Assert.True(res.Success);
        Assert.Equal(3, res.Hits.Count);
        Assert.Equal(3, session.FloatingNumbers.Count);

        float actualDamageDealt = hpBefore - target.Combatant.Health;
        static float ParseShownDamage(string text)
        {
            string digits = new(text.Where(c => char.IsDigit(c) || c == '.').ToArray());
            return float.Parse(digits, System.Globalization.CultureInfo.InvariantCulture);
        }

        float shownSum = session.FloatingNumbers.Sum(f => ParseShownDamage(f.Text));
        // Each of the 3 numbers rounds to nearest integer (:F0), so total rounding error is <= 1.5.
        Assert.InRange(MathF.Abs(shownSum - actualDamageDealt), 0f, 1.5f);

        // Hits 1 and 2 must NOT have bonusFactor multiplied onto their floating numbers.
        for (int i = 1; i < res.Hits.Count; i++)
        {
            float shown = ParseShownDamage(session.FloatingNumbers[i].Text);
            Assert.InRange(MathF.Abs(shown - res.Hits[i].FinalDamage), 0f, 0.51f);
        }
    }
}

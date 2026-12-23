using Rpg.Content;
using Rpg.Core.AI;
using Rpg.Core.Combat;
using Rpg.Core.Common;
using Rpg.Core.Events;
using Rpg.Core.Items;
using Rpg.Core.Progression;
using Rpg.Core.Save;
using Rpg.Core.Skills;
using Rpg.Core.Stats;
using Rpg.Core.Status;
using Rpg.Core.World;

namespace Rpg.Application.Session;

public sealed partial class GameSessionController
{
    private int _flaskChargeKillCounter;
    private readonly HashSet<Guid> _summonedMinionIds = [];
    private readonly HashSet<Guid> _hymnBuffedIds = [];
    private readonly List<PendingDeathBurst> _pendingDeathBursts = [];

    private sealed record PendingDeathBurst(
        System.Numerics.Vector2 Position,
        float RadiusMeters,
        float BaseDamage,
        DamageType DamageType,
        float RemainingSeconds,
        string Label);

    public SkillExecutionResult CastSlotSkillOnTarget(int slotIndex, Guid? targetMonsterId, System.Numerics.Vector2? fallbackWorldMeters = null, bool standStill = false)
    {
        System.Numerics.Vector2? aim = fallbackWorldMeters;
        if (targetMonsterId.HasValue)
        {
            var monster = ActiveMonsters.FirstOrDefault(m => m.Combatant.Id == targetMonsterId.Value && m.Combatant.IsAlive);
            if (monster != null) aim = monster.Combatant.Position;
        }
        return CastSlotSkillAtTarget(slotIndex, aim, standStill);
    }

    public SkillExecutionResult CastSlotSkillAtTarget(int slotIndex, System.Numerics.Vector2? targetWorldMeters = null, bool standStill = false)
    {
        if (!SkillBar.TryGetValue(slotIndex, out var entry) || !Catalog.Skills.TryGetValue(entry.SkillId, out var skill))
            return new SkillExecutionResult { Success = false, FailureReason = "Empty skill slot." };

        var sups = entry.SupportIds.Where(Catalog.Supports.ContainsKey).Select(id => Catalog.Supports[id]).ToList();
        var equippedGems = GetEquippedGemComponents();
        var aliveMonsters = ActiveMonsters.Where(m => m.Combatant.IsAlive).ToList();
        var nearest = aliveMonsters
            .OrderBy(m => System.Numerics.Vector2.DistanceSquared(m.Combatant.Position, targetWorldMeters ?? Player.Position))
            .FirstOrDefault();

        float maxRange = SkillExecutor.ResolveCastRangeMeters(skill);
        bool isMelee = skill.Tags.Any(t => t.Equals("Melee", StringComparison.OrdinalIgnoreCase));
        var aimPos = targetWorldMeters ?? nearest?.Combatant.Position ?? (Player.Position + new System.Numerics.Vector2(MathF.Min(3f, maxRange), 0f));

        if (targetWorldMeters.HasValue)
        {
            float dist = System.Numerics.Vector2.Distance(Player.Position, targetWorldMeters.Value);
            if (isMelee && !standStill && dist > maxRange)
            {
                bool clickedNearMonster = aliveMonsters.Any(m =>
                    System.Numerics.Vector2.DistanceSquared(m.Combatant.Position, targetWorldMeters.Value) <= 2.4f * 2.4f);
                if (clickedNearMonster)
                {
                    MoveTargetWorld = targetWorldMeters.Value;
                    LastStatusToast = "Moving into range...";
                    return new SkillExecutionResult { Success = false, FailureReason = "Moving into melee range." };
                }
            }
            aimPos = SkillExecutor.ClampTargetToRange(Player.Position, targetWorldMeters.Value, maxRange);
        }

        var candidates = aliveMonsters.Select(m => m.Combatant).ToList();

        var composed = SkillComposer.Compose(skill, sups, Player, Equipment.GetEquippedWeaponAverageDamage(), FishboneTree, equippedGems);
        if (UseCastWindup && composed.EffectiveCastTime > 0f)
        {
            if (!SkillExecutor.BeginCast(Player, skill, sups, aimPos, Clock, out string failureReason, FishboneTree, equippedGems))
            {
                LastStatusToast = $"{Loc.Key(skill.Name)}: {failureReason}";
                return new SkillExecutionResult { Success = false, FailureReason = failureReason };
            }

            LastStatusToast = $"Channeling {Loc.Key(skill.Name)} ({composed.EffectiveCastTime:F2}s)...";
            return new SkillExecutionResult { Success = true };
        }

        var res = SkillExecutor.Execute(
            Player,
            skill,
            sups,
            candidates,
            aimPos,
            Clock,
            Rng,
            DoTs,
            Events,
            Catalog.StatusEffects,
            Equipment.GetEquippedWeaponAverageDamage(),
            skipCastWindup: true,
            FishboneTree,
            equippedGems);

        if (!res.Success)
        {
            LastStatusToast = $"{Loc.Key(skill.Name)}: {res.FailureReason}";
            return res;
        }

        ApplySkillExecutionFeedback(skill, composed, aimPos, res);
        return res;
    }

    private void ApplySkillExecutionFeedback(SkillData skill, ComposedSkill composed, System.Numerics.Vector2 aimPos, SkillExecutionResult res)
    {
        if (string.Equals(skill.Id, "SKL001", StringComparison.OrdinalIgnoreCase))
            UnlockManualLore("LRE013");

        var hitPositions = res.AffectedTargetIds
            .Select(id => ActiveMonsters.FirstOrDefault(m => m.Combatant.Id == id)?.Combatant.Position ?? aimPos)
            .ToList();
        bool snapsToTarget = skill.Targeting is SkillTargeting.Projectile or SkillTargeting.SingleTarget;
        var impactPos = snapsToTarget && hitPositions.Count > 0 ? hitPositions[0] : aimPos;
        TryShatterBreakablesAlongImpact(Player.Position, impactPos, composed.EffectiveAreaOfEffect);
        float impactDelay = SkillPresentationTiming.ImpactDelaySeconds(skill, System.Numerics.Vector2.Distance(Player.Position, impactPos));
        float pingSeconds = MathF.Max(0.75f, impactDelay + 0.4f);

        VisualPings.Add(new SkillVisualPing(
            impactPos,
            MathF.Max(1.6f, composed.EffectiveAreaOfEffect),
            composed.EffectiveDamageType,
            IsBeneficial: true,
            RemainingSeconds: pingSeconds,
            TotalSeconds: pingSeconds,
            SkillId: skill.Id,
            OriginMeters: Player.Position,
            ImpactDelaySeconds: impactDelay,
            HitTargetIds: res.AffectedTargetIds.ToList(),
            HitPositions: hitPositions,
            AnyCritical: res.Hits.Any(h => h.IsCritical),
            Sequence: ++_visualSequence));

        for (int i = 0; i < res.AffectedTargetIds.Count; i++)
        {
            Guid tid = res.AffectedTargetIds[i];
            var targetMonster = ActiveMonsters.FirstOrDefault(m => m.Combatant.Id == tid);
            if (targetMonster == null) continue;

            targetMonster.RegisterThreat(Player.Id, 25f, Clock.ElapsedSeconds);
            if (targetMonster.Template.Kind == CombatantKind.Boss)
            {
                WorldMap.CurrentBossController?.OnBossAggro(targetMonster, Events);
                AnnounceBossAggro(targetMonster);
            }

            if (i < res.Hits.Count)
            {
                var h = res.Hits[i];
                float bonusFactor = 1f;
                if (!h.Immune && h.FinalDamage > 0f)
                {
                    if (targetMonster.Template.Kind == CombatantKind.Boss && ActiveBossChoreographer?.IsVulnerable == true)
                        bonusFactor *= 1.25f;
                    var bestiaryMods = BestiaryMastery.GetModifiersAgainst(targetMonster.Template.Id);
                    if (bestiaryMods.Count > 0)
                    {
                        float inc = bestiaryMods.Where(x => x.Mode == ModifierMode.Increased).Sum(x => x.Value);
                        float more = bestiaryMods.Where(x => x.Mode == ModifierMode.More).Aggregate(1f, (acc, x) => acc * (1f + x.Value));
                        bonusFactor *= (1f + inc) * more;
                    }
                    if (bonusFactor > 1.001f && targetMonster.Combatant.IsAlive)
                    {
                        bool wasAlive = targetMonster.Combatant.IsAlive;
                        targetMonster.Combatant.ApplyDamage(h.FinalDamage * (bonusFactor - 1f));
                        if (wasAlive && !targetMonster.Combatant.IsAlive)
                        {
                            Events.Publish(new CombatEvent(CombatEventKind.OnKill, Player.Id, targetMonster.Combatant.Id, h.FinalDamage * bonusFactor, h.Type, RefId: skill.Id, MonsterId: targetMonster.Template.Id), Player, targetMonster.Combatant);
                        }
                    }
                }
                float displayed = h.FinalDamage * bonusFactor;
                AddFloatingNumber(
                    h.Immune ? "IMMUNE" : h.IsCritical ? $"CRIT {displayed:F0}!" : $"{displayed:F0}",
                    targetMonster.Combatant.Position + new System.Numerics.Vector2(Rng.NextRange(-0.4f, 0.4f), -0.8f),
                    h.IsCritical,
                    isDot: false,
                    isImmune: h.Immune,
                    delaySeconds: impactDelay);
            }
        }

        HandleDefeatedMonsters();
        LastStatusToast = $"Cast {Loc.Key(skill.Name)}";
    }

    internal bool ShatterBreakable(MapBreakableObject breakable)
    {
        if (breakable.IsBroken) return false;
        breakable.IsBroken = true;
        int dust = Rng.NextInt(4, 13);
        FlameDustBalance += dust;
        if (Rng.NextInt(0, 100) < 20) GrantFlaskCharge(1);
        if (Rng.NextInt(0, 100) < 12)
        {
            string material = Rng.NextInt(0, 2) == 0 ? "MAT_IRONSHARD" : "MAT_FALLGLASSDUST";
            ComponentStash[material] = ComponentStash.GetValueOrDefault(material) + 1;
        }
        AddFloatingNumber($"+{dust} Dust", breakable.Position, isCritical: false, isDot: false, isImmune: false);
        RecordAudioVfx("SFX_HIT_PHYS");
        return true;
    }

    internal int TryShatterBreakablesAlongImpact(System.Numerics.Vector2 origin, System.Numerics.Vector2 impactPos, float radiusMeters)
    {
        if (WorldMap.CurrentMapInstance is not { Breakables.Count: > 0 } inst) return 0;

        static float DistanceToSegmentSquared(System.Numerics.Vector2 point, System.Numerics.Vector2 start, System.Numerics.Vector2 end)
        {
            var delta = end - start;
            float lengthSquared = delta.LengthSquared();
            float t = lengthSquared <= 0.0001f ? 0f : Math.Clamp(System.Numerics.Vector2.Dot(point - start, delta) / lengthSquared, 0f, 1f);
            return System.Numerics.Vector2.DistanceSquared(point, start + delta * t);
        }

        float impactRadiusSq = MathF.Pow(MathF.Max(2.2f, radiusMeters + 0.8f), 2f);
        int shattered = 0;
        foreach (var b in inst.Breakables.Where(b => !b.IsBroken &&
                     (System.Numerics.Vector2.DistanceSquared(b.Position, impactPos) <= impactRadiusSq ||
                      DistanceToSegmentSquared(b.Position, origin, impactPos) <= 1.25f * 1.25f)))
        {
            if (ShatterBreakable(b)) shattered++;
        }
        if (shattered > 0) BumpBuildVersion();
        return shattered;
    }

    public int TickRealTime(float deltaSeconds)
    {
        if (!IsRealTimeMode || !Player.IsAlive || Clock.IsPaused || deltaSeconds <= 0f) return 0;

        _realTimeAccumulator += deltaSeconds;
        int ticks = 0;
        double fixedDt = RuntimeConfig.FixedTickDelta;
        while (_realTimeAccumulator + 1e-6 >= fixedDt && ticks < 5)
        {
            _realTimeAccumulator = Math.Max(0.0, _realTimeAccumulator - fixedDt);
            ticks++;
        }

        if (ticks > 0)
        {
            StepSimulationTicks(ticks);
        }
        return ticks;
    }

    public void StepSimulationTicks(int tickCount = 30)
    {
        if (Clock.IsPaused) return;
        float dt = (float)RuntimeConfig.FixedTickDelta;
        var combatantMap = new Dictionary<Guid, Combatant> { [Player.Id] = Player };
        foreach (var m in ActiveMonsters) combatantMap[m.Combatant.Id] = m.Combatant;

        for (int t = 0; t < tickCount; t++)
        {
            Clock.Advance(dt);

            if (RespawnGraceUntilSeconds > 0 && Clock.ElapsedSeconds >= RespawnGraceUntilSeconds) ClearRespawnGrace();

            if (MoveTargetWorld.HasValue && Player.IsAlive && !Player.IsStunned && !Player.IsFrozen)
            {
                var prevPos = Player.Position;
                var toDest = MoveTargetWorld.Value - prevPos;
                float step = Player.BaseMoveSpeed * dt;
                var candidate = toDest.Length() <= step
                    ? MoveTargetWorld.Value
                    : prevPos + System.Numerics.Vector2.Normalize(toDest) * step;

                var resolved = ResolveMapMovement(prevPos, candidate);
                Player.Position = resolved;
                if (System.Numerics.Vector2.DistanceSquared(resolved, prevPos) > 0.00001f &&
                    Player.IsImmuneToDamage &&
                    RespawnGraceUntilSeconds > 0)
                {
                    ClearRespawnGrace();
                }
                WorldMap.CurrentMapInstance?.RevealAround(Player.Position);

                bool blockedCompletely = System.Numerics.Vector2.DistanceSquared(resolved, prevPos) < 0.00001f;
                if (toDest.Length() <= step || blockedCompletely)
                {
                    MoveTargetWorld = null;
                }
            }

            var activeCast = SkillExecutor.GetActiveCast(Player.Id);
            if (activeCast != null)
            {
                var aliveTargets = ActiveMonsters.Where(m => m.Combatant.IsAlive).Select(m => m.Combatant).ToList();
                var castRes = SkillExecutor.TickCastAndExecuteIfReady(
                    Player,
                    aliveTargets,
                    Clock,
                    Rng,
                    DoTs,
                    Events,
                    Catalog.StatusEffects,
                    Equipment.GetEquippedWeaponAverageDamage());
                if (castRes.Success)
                {
                    var castComposed = SkillComposer.Compose(activeCast.Skill, activeCast.Supports, Player, Equipment.GetEquippedWeaponAverageDamage(), activeCast.FishboneTree, activeCast.SocketedGems);
                    ApplySkillExecutionFeedback(activeCast.Skill, castComposed, activeCast.TargetPosition, castRes);
                }
                else if (castRes.Interrupted)
                {
                    LastStatusToast = $"{Loc.Key(activeCast.Skill.Name)}: {castRes.FailureReason}";
                }
            }

            Player.TickRegeneration(Clock.ElapsedSeconds, dt);
            foreach (var m in ActiveMonsters)
            {
                if (m.Combatant.IsAlive) m.Combatant.TickRegeneration(Clock.ElapsedSeconds, dt);
            }

            DoTs.Tick(dt, combatantMap, Events);
            HazardSystem.Tick(dt, Clock, Player, Catalog.StatusEffects, DoTs, Rng);
            HandleDefeatedMonsters();

            var activeBoss = ActiveMonsters.FirstOrDefault(m =>
                m.Template.Kind == CombatantKind.Boss &&
                m.Combatant.IsAlive &&
                (m.State != MonsterAiState.Idle || m.Combatant.Health < m.Combatant.MaxHealth));
            if (activeBoss != null)
            {
                AnnounceBossAggro(activeBoss);
                int aliveTransitionAdds = ActiveMonsters.Count(a => a.Combatant.IsAlive && _transitionAddIds.Contains(a.Combatant.Id));
                var bossActions = TickBossChoreography(activeBoss, dt, aliveTransitionAdds);
                foreach (var act in bossActions)
                {
                    if (act.Kind == BossTransitionActionKind.SpawnArenaHazard)
                    {
                        var hz = Catalog.Hazards.TryGetValue(act.RefId, out var hFound)
                            ? hFound
                            : Catalog.Hazards.Values.FirstOrDefault();
                        if (hz != null) HazardSystem.AddDynamicHazard(hz, activeBoss.Combatant.Position);
                    }
                    else if (act.Kind == BossTransitionActionKind.SpawnAddWave && act.Count > 0)
                    {
                        int currentAdds = ActiveMonsters.Count(a => a.Combatant.IsAlive && a.Template.Kind != CombatantKind.Boss);
                        int toSpawn = Math.Min(act.Count, Math.Max(0, 6 - currentAdds));
                        var combined = Catalog.GetCombinedMonsters();
                        if (toSpawn > 0 && (combined.TryGetValue(act.RefId, out var addTmpl) || (addTmpl = combined.Values.FirstOrDefault(x => x.Kind != CombatantKind.Boss)) != null))
                        {
                            var mapMods = WorldMap.BuildSummedMonsterModifiers();
                            for (int ai = 0; ai < toSpawn; ai++)
                            {
                                float ang = ai * (MathF.Tau / toSpawn);
                                var pos = ResolveMapMovement(activeBoss.Combatant.Position, activeBoss.Combatant.Position + new System.Numerics.Vector2(MathF.Cos(ang) * 2.8f, MathF.Sin(ang) * 2.8f));
                                var add = MonsterEntity.CreateScaled(addTmpl, Math.Max(1, WorldMap.EffectiveMonsterLevel), pos, 9800 + (int)(Clock.TickCount % 1000) + ai, mapMods);
                                _transitionAddIds.Add(add.Combatant.Id);
                                ActiveMonsters.Add(add);
                                combatantMap[add.Combatant.Id] = add.Combatant;
                            }
                        }
                    }
                    else if (act.Kind == BossTransitionActionKind.TriggerEnrage && _enragedBossIds.Add(activeBoss.Combatant.Id))
                    {
                        activeBoss.Combatant.AddTemporaryModifier(new Rpg.Core.Modifiers.Modifier
                        {
                            Id = "BOSS_ENRAGE",
                            Type = ModifierType.DamageMultiplier,
                            Mode = ModifierMode.More,
                            Value = BossEncounterChoreographer.DefaultEnrageBonus
                        });
                        activeBoss.Combatant.RecomputeStats(preserveRatios: true);
                    }
                }
            }

            var intents = EnemyAi.Tick(dt, Clock, Player, ActiveMonsters, Rng, Events, hasLineOfSight: HasMapLineOfSight, bossController: WorldMap.CurrentBossController);
            foreach (var intent in intents)
            {
                if (intent.Kind != AiIntentKind.CastIntent || intent.Skill == null) continue;
                var attacker = ActiveMonsters.FirstOrDefault(m => m.Combatant.Id == intent.MonsterId);
                if (attacker == null || !attacker.Combatant.IsAlive) continue;

                // Support/Buffer skill (MON009 Choir Cantor): grants non-stacking ward & haste to nearby allies.
                if (string.Equals(intent.Skill.SkillId, "MS_CHOIR_HYMN", StringComparison.OrdinalIgnoreCase))
                {
                    var allies = ActiveMonsters
                        .Where(a => a.Combatant.IsAlive &&
                                    a.Template.Kind != CombatantKind.Boss &&
                                    System.Numerics.Vector2.DistanceSquared(a.Combatant.Position, attacker.Combatant.Position) <= 7.0f * 7.0f)
                        .OrderBy(a => System.Numerics.Vector2.DistanceSquared(a.Combatant.Position, attacker.Combatant.Position))
                        .Take(4)
                        .ToList();
                    if (allies.Count == 0) allies.Add(attacker);

                    int buffed = 0;
                    foreach (var ally in allies)
                    {
                        if (_hymnBuffedIds.Add(ally.Combatant.Id))
                        {
                            ally.Combatant.AddTemporaryModifier(new Rpg.Core.Modifiers.Modifier
                            {
                                Id = "CHOIR_HYMN_WARD",
                                Type = ModifierType.AllElementalResistance,
                                Mode = ModifierMode.Added,
                                AppliesTo = "All",
                                Value = 15f
                            });
                            ally.Combatant.AddTemporaryModifier(new Rpg.Core.Modifiers.Modifier
                            {
                                Id = "CHOIR_HYMN_HASTE",
                                Type = ModifierType.AttackSpeed,
                                Mode = ModifierMode.Increased,
                                AppliesTo = "Attack",
                                Value = 0.15f
                            });
                            ally.Combatant.RecomputeStats(preserveRatios: true);
                            buffed++;
                        }
                    }

                    VisualPings.Add(new SkillVisualPing(
                        attacker.Combatant.Position, 7.0f, DamageType.Fire, IsBeneficial: true,
                        0.75f, 0.75f, SkillId: "MS_CHOIR_HYMN", OriginMeters: attacker.Combatant.Position));
                    AddFloatingNumber(
                        buffed > 0 ? $"+WARD ({buffed})" : "+WARD",
                        attacker.Combatant.Position + new System.Numerics.Vector2(0f, -0.9f),
                        isCritical: false, isDot: false, isImmune: false);
                    continue;
                }

                // Summoner skill (MON010 Ossuary Weaver): raises weakened MON001 thrall with strict cap.
                if (string.Equals(intent.Skill.SkillId, "MS_OSSUARY_RAISE", StringComparison.OrdinalIgnoreCase))
                {
                    _summonedMinionIds.RemoveWhere(id => !ActiveMonsters.Any(x => x.Combatant.Id == id && x.Combatant.IsAlive));
                    int nearbySummoned = ActiveMonsters.Count(x =>
                        x.Combatant.IsAlive &&
                        _summonedMinionIds.Contains(x.Combatant.Id) &&
                        System.Numerics.Vector2.DistanceSquared(x.Combatant.Position, attacker.Combatant.Position) <= 16.0f * 16.0f);

                    if (_summonedMinionIds.Count < 4 && nearbySummoned < 2 && Catalog.Monsters.TryGetValue("MON001", out var thrallTemplate))
                    {
                        float ang = Rng.NextFloat() * MathF.Tau;
                        var spawnPos = ResolveMapMovement(
                            attacker.Combatant.Position,
                            attacker.Combatant.Position + new System.Numerics.Vector2(MathF.Cos(ang) * 2.2f, MathF.Sin(ang) * 2.2f));
                        int minionLevel = Math.Max(1, WorldMap.EffectiveMonsterLevel - 2);
                        var minion = MonsterEntity.CreateScaled(
                            thrallTemplate, minionLevel, spawnPos, 9500 + (int)(Clock.TickCount % 1000),
                            WorldMap.BuildSummedMonsterModifiers());
                        minion.RewardExperienceMultiplier = 0.25f;
                        minion.RewardLootMultiplier = 0f;
                        minion.RegisterThreat(Player.Id, 10f, Clock.ElapsedSeconds);
                        _summonedMinionIds.Add(minion.Combatant.Id);
                        ActiveMonsters.Add(minion);
                        combatantMap[minion.Combatant.Id] = minion.Combatant;

                        VisualPings.Add(new SkillVisualPing(
                            spawnPos, 1.8f, DamageType.Chaos, IsBeneficial: false,
                            0.65f, 0.65f, SkillId: "MS_OSSUARY_RAISE", OriginMeters: attacker.Combatant.Position));
                        AddFloatingNumber("RAISE!", spawnPos + new System.Numerics.Vector2(0f, -0.8f), isCritical: false, isDot: false, isImmune: false);
                    }
                    continue;
                }

                if (Player.IsImmuneToDamage) continue;

                // Gap-closer lunge/charge skills advance the monster physically toward the player before striking.
                if (intent.Skill.SkillId is "MS_HOUND_LUNGE" or "MS_SHARD_EXECUTE" or "MS_PHALANX_CHARGE")
                {
                    var delta = Player.Position - attacker.Combatant.Position;
                    float curDist = delta.Length();
                    if (curDist > 1.2f)
                    {
                        float stepDist = MathF.Min(3.5f, curDist - 1.1f);
                        var lungeTarget = attacker.Combatant.Position + (delta / curDist) * stepDist;
                        attacker.Combatant.Position = ResolveMapMovement(attacker.Combatant.Position, lungeTarget);
                    }
                }

                // Belt-and-suspenders distance & line-of-sight gate at impact resolution.
                float impactDist = System.Numerics.Vector2.Distance(attacker.Combatant.Position, Player.Position);
                if (impactDist > EnemyAiSystem.ComputeHitReachMeters(intent.Skill) ||
                    !HasMapLineOfSight(attacker.Combatant.Position, Player.Position))
                {
                    continue;
                }

                // Emit a visible projectile/spell ping for ranged monster attacks so origin is clear.
                if (intent.Skill.MaxRangeMeters >= 4.0f)
                {
                    VisualPings.Add(new SkillVisualPing(
                        Player.Position, 1.0f, intent.Skill.DamageType, IsBeneficial: false,
                        0.35f, 0.35f, SkillId: intent.Skill.SkillId, OriginMeters: attacker.Combatant.Position));
                }

                float hitDmg = attacker.Template.BaseDamage * intent.Skill.DamageScale;
                var enemyHit = DamagePipeline.CalculateHit(
                    attacker.Combatant,
                    Player,
                    new HitRequest { BaseDamage = hitDmg, DamageType = intent.Skill.DamageType, IsAttack = true },
                    Rng);

                if (enemyHit.HitConfirmed && enemyHit.FinalDamage > 0f)
                {
                    Player.MarkDamageTaken(Clock.ElapsedSeconds);
                    Player.ApplyDamage(enemyHit.FinalDamage);
                    WorldMap.TookDamageInCurrentArea = true;
                    AddFloatingNumber(
                        $"-{enemyHit.FinalDamage:F0}",
                        Player.Position + new System.Numerics.Vector2(0f, -0.7f),
                        enemyHit.IsCritical,
                        isDot: false,
                        isImmune: false);

                    // Leech drain skill (MON011 Grave Leech): heals attacker on confirmed hit.
                    if (string.Equals(intent.Skill.SkillId, "MS_LEECH_BITE", StringComparison.OrdinalIgnoreCase))
                    {
                        float heal = MathF.Min(attacker.Combatant.MaxHealth * 0.08f, enemyHit.FinalDamage * 0.5f);
                        float prevHp = attacker.Combatant.Health;
                        attacker.Combatant.Health = MathF.Min(attacker.Combatant.MaxHealth, attacker.Combatant.Health + heal);
                        float actualHeal = attacker.Combatant.Health - prevHp;
                        if (actualHeal >= 1f)
                        {
                            AddFloatingNumber(
                                $"+{actualHeal:F0}",
                                attacker.Combatant.Position + new System.Numerics.Vector2(0f, -0.8f),
                                isCritical: false, isDot: false, isImmune: false);
                        }
                    }
                }
            }

            if ((Clock.TickCount % 30) == 15)
            {
                foreach (var m in ActiveMonsters)
                {
                    if (!m.Combatant.IsAlive) continue;
                    float dps = DoTs.GetTotalDoTDps(m.Combatant.Id);
                    if (dps > 0.5f)
                    {
                        AddFloatingNumber(
                            m.Combatant.IsImmuneToDamage ? "IMMUNE" : $"{dps * 0.5f:F0} DoT",
                            m.Combatant.Position + new System.Numerics.Vector2(0.3f, -1.1f),
                            isCritical: false,
                            isDot: true,
                            isImmune: m.Combatant.IsImmuneToDamage);
                    }
                }
            }

            HandleDefeatedMonsters();
            TickPendingDeathBursts(dt);

            var respawned = SpawnSystem.TickRespawns(Clock, Player, WorldMap.EffectiveMonsterLevel, WorldMap.BuildSummedMonsterModifiers(), WorldMap.CurrentMapInstance, Catalog.MonsterMods.Values.ToList(), Rng);
            if (respawned.Count > 0)
            {
                ActiveMonsters.AddRange(respawned);
                foreach (var r in respawned) { combatantMap[r.Combatant.Id] = r.Combatant; if (r.RarePack != null) ActiveRarePacks[r.Combatant.Id] = r.RarePack; }
            }

            AdvanceTransientVisuals(dt);
        }
    }

    private void AdvanceTransientVisuals(float dt)
    {
        for (int i = FloatingNumbers.Count - 1; i >= 0; i--)
        {
            var fn = FloatingNumbers[i];
            if (fn.DelaySeconds > 0f)
            {
                fn.DelaySeconds -= dt;
                continue;
            }
            fn.RemainingSeconds -= dt;
            fn.WorldPosition += new System.Numerics.Vector2(0f, -0.9f * dt);
            if (fn.RemainingSeconds <= 0f) FloatingNumbers.RemoveAt(i);
        }

        for (int i = VisualPings.Count - 1; i >= 0; i--)
        {
            var vp = VisualPings[i];
            float rem = vp.RemainingSeconds - dt;
            if (rem <= 0f) VisualPings.RemoveAt(i);
            else VisualPings[i] = vp with { RemainingSeconds = rem };
        }
    }

    internal void TickPendingDeathBursts(float dt)
    {
        for (int i = _pendingDeathBursts.Count - 1; i >= 0; i--)
        {
            var burst = _pendingDeathBursts[i];
            float rem = burst.RemainingSeconds - dt;
            if (rem > 0f)
            {
                _pendingDeathBursts[i] = burst with { RemainingSeconds = rem };
                continue;
            }

            _pendingDeathBursts.RemoveAt(i);
            if (!Player.IsAlive || Player.IsImmuneToDamage) continue;
            if (System.Numerics.Vector2.Distance(Player.Position, burst.Position) > burst.RadiusMeters) continue;

            float resPct = Player.Derived.Resistances.TryGetValue(burst.DamageType, out float r) ? r : 0f;
            float dmg = MathF.Max(1f, burst.BaseDamage * (1f - Math.Clamp(resPct / 100f, -1f, 0.75f)));
            Player.MarkDamageTaken(Clock.ElapsedSeconds);
            Player.ApplyDamage(dmg);
            WorldMap.TookDamageInCurrentArea = true;
            AddFloatingNumber(
                $"-{dmg:F0}",
                Player.Position + new System.Numerics.Vector2(0f, -0.7f),
                isCritical: true, isDot: false, isImmune: false);
        }
    }

    private void AddFloatingNumber(string text, System.Numerics.Vector2 worldPos, bool isCritical, bool isDot, bool isImmune, float delaySeconds = 0f)
    {
        while (FloatingNumbers.Count >= 30)
        {
            FloatingNumbers.RemoveAt(0);
        }
        int idx = _floatingStagger++;
        var stagger = new System.Numerics.Vector2(((idx % 5) - 2) * 0.55f, -(idx % 4) * 0.52f);
        FloatingNumbers.Add(new FloatingDamageTextEntry
        {
            Text = text,
            WorldPosition = worldPos + stagger,
            IsCritical = isCritical,
            IsDot = isDot,
            IsImmune = isImmune,
            RemainingSeconds = 1.6f,
            TotalSeconds = 1.6f,
            DelaySeconds = delaySeconds
        });
    }


    internal void HandleDefeatedMonsters()
    {
        float lootMult = MathF.Max(1f, WorldMap.RareAndUniqueWeightMultiplier);
        int areaLevel = Math.Max(1, WorldMap.EffectiveMonsterLevel);
        int minIlvl = Math.Max(1, WorldMap.MinimumLootItemLevel);

        foreach (var m in ActiveMonsters)
        {
            if (m.Combatant.IsAlive || m.State == MonsterAiState.Dead) continue;
            m.State = MonsterAiState.Dead;
            m.DeadAtSeconds = Clock.ElapsedSeconds;
            _summonedMinionIds.Remove(m.Combatant.Id);
            _hymnBuffedIds.Remove(m.Combatant.Id);

            if (m.Template.Tags.Contains("Volatile", StringComparer.OrdinalIgnoreCase) ||
                m.AppliedModIds.Contains("MM05", StringComparer.OrdinalIgnoreCase))
            {
                var burstType = m.Template.Tags.Contains("Acid", StringComparer.OrdinalIgnoreCase)
                    ? DamageType.Acid
                    : DamageType.Fire;
                float burstDmg = m.Template.BaseDamage * MonsterEntity.ComputeLevelDmgScale(m.Combatant.Level) * 1.15f;
                const float delaySeconds = 0.9f;
                const float radiusMeters = 3.6f;
                _pendingDeathBursts.Add(new PendingDeathBurst(
                    m.Combatant.Position, radiusMeters, burstDmg, burstType, delaySeconds, "VOLATILE!"));
                VisualPings.Add(new SkillVisualPing(
                    m.Combatant.Position, radiusMeters, burstType, IsBeneficial: false,
                    delaySeconds, delaySeconds, SkillId: "VOLATILE_DEATH", OriginMeters: m.Combatant.Position));
                AddFloatingNumber("VOLATILE!", m.Combatant.Position + new System.Numerics.Vector2(0f, -0.9f), isCritical: true, isDot: false, isImmune: false);
            }
            foreach (var lore in Catalog.LoreEntries.Values)
            {
                if (lore.UnlockEvent == "MonsterKilled" && lore.UnlockRefId.Equals(m.Template.Id, StringComparison.OrdinalIgnoreCase))
                    UnlockedLoreIds.Add(lore.Id);
            }
            GrantXpWithEventBonus((long)Math.Round(m.Template.ExperienceReward * m.RewardExperienceMultiplier, MidpointRounding.AwayFromZero));
            if (++_flaskChargeKillCounter >= 3)
            {
                _flaskChargeKillCounter = 0;
                GrantFlaskCharge(1);
            }

            if (m.Template.Kind == CombatantKind.Boss)
            {
                bool firstKill = !WorldMap.KilledBossIds.Contains(m.Template.Id);
                WorldMap.CurrentBossController?.Tick(m, 0f, Events);
                WorldMap.OnBossKilled(m.Template.Id, Player);
                ApplyBossEncounterOnKillEffects(m.Template.Id);
                foreach (var grant in Quests.RecordProgress(QuestObjectiveKind.KillBoss, m.Template.Id, 1, m.Template.Tags, Progression.Level))
                    ApplyQuestRewards(grant);
                var bossCtx = new ResolvedDropContext(
                    m.Template.Id, "Boss", areaLevel, WorldMap.CurrentEndgameTier,
                    firstKill, AllowMythic: true, LootMultiplier: lootMult,
                    ComponentDropMultiplier: GetEffectiveComponentDropMultiplier());
                var bossDrop = DropTableResolver.ResolveTable(Rpg.Content.DropTableCatalogFactory.IdMonsterBoss, Catalog.DropTables, bossCtx, Rng);
                EmitResolvedDrops(m.Template.Id, m.Combatant.Position, bossDrop, _cachedBaseItems, _cachedAffixes, _cachedUniques, _cachedGemPool, areaLevel, minIlvl, guaranteedBossRelic: true);
                continue;
            }

            SpawnSystem.OnMonsterKilled(m, Clock);
            bool isMiniBoss = m.Template.Id.StartsWith("SB", StringComparison.OrdinalIgnoreCase);
            foreach (var grant in Quests.RecordProgress(isMiniBoss ? QuestObjectiveKind.KillBoss : QuestObjectiveKind.KillMonster, m.Template.Id, 1, m.Template.Tags, Progression.Level))
                ApplyQuestRewards(grant);
            if (m.Template.Tags.Count > 0)
            {
                foreach (var grant in Quests.RecordProgress(QuestObjectiveKind.KillByTag, m.Template.Id, 1, m.Template.Tags, Progression.Level))
                    ApplyQuestRewards(grant);
            }
            string rankTableId = isMiniBoss
                ? Rpg.Content.DropTableCatalogFactory.IdMonsterMiniBoss
                : m.Rarity == MonsterRarity.Rare || m.Template.Kind == CombatantKind.EliteMonster
                    ? Rpg.Content.DropTableCatalogFactory.IdMonsterElite
                    : Rpg.Content.DropTableCatalogFactory.IdMonsterNormal;

            var mobCtx = new ResolvedDropContext(
                m.Template.Id, isMiniBoss ? "MiniBoss" : m.Template.Kind.ToString(),
                areaLevel, WorldMap.CurrentEndgameTier, IsFirstKill: false,
                AllowMythic: isMiniBoss && areaLevel >= 12,
                LootMultiplier: m.Rarity == MonsterRarity.Normal && m.Template.Kind != CombatantKind.EliteMonster ? lootMult : lootMult * m.RewardLootMultiplier,
                ComponentDropMultiplier: GetEffectiveComponentDropMultiplier());
            var mobDrop = DropTableResolver.ResolveTable(rankTableId, Catalog.DropTables, mobCtx, Rng);
            EmitResolvedDrops(
                m.Template.Id,
                m.Combatant.Position,
                mobDrop,
                _cachedBaseItems,
                _cachedAffixes,
                _cachedUniques,
                _cachedGemPool,
                areaLevel,
                minIlvl,
                guaranteedBossRelic: isMiniBoss || m.Template.Kind == CombatantKind.EliteMonster,
                rarityTableId: rankTableId);
        }
        CheckAndCompleteSpireFloorIfCleared();
    }

    private void EmitResolvedDrops(
        string monsterId,
        System.Numerics.Vector2 pos,
        ResolvedDropResult drop,
        IReadOnlyList<BaseItemData> bases,
        IReadOnlyList<AffixData> affixes,
        IReadOnlyList<UniqueItemData> uniques,
        IReadOnlyList<string> gemPool,
        int areaLevel,
        int minIlvl,
        bool guaranteedBossRelic,
        string? rarityTableId = null)
    {
        float lootMult = MathF.Max(1f, WorldMap.RareAndUniqueWeightMultiplier);
        int wCommon = 450, wMagic = 420, wRare = 125, wUnique = 5;
        if (rarityTableId != null && Catalog.DropTables.TryGetValue(rarityTableId, out var rTable) &&
            (rTable.CommonWeight + rTable.MagicWeight + rTable.RareWeight + rTable.UniqueWeight) > 0)
        {
            wCommon = rTable.CommonWeight;
            wMagic = rTable.MagicWeight;
            wRare = rTable.RareWeight;
            wUnique = rTable.UniqueWeight;
        }

        foreach (string uRef in drop.UniqueIds)
        {
            UniqueItemData? uDef = uRef == "BOSS_RESTRICTED"
                ? uniques.FirstOrDefault(u => u.DropRestrictionRefId == monsterId) ?? uniques.FirstOrDefault()
                : uRef == "RANDOM_UNIQUE"
                    ? (uniques.Count > 0 ? uniques[Rng.NextInt(0, uniques.Count)] : null)
                    : uniques.FirstOrDefault(u => u.Id == uRef);
            if (uDef != null && Catalog.BaseItems.TryGetValue(uDef.BaseItemId, out var uBase))
            {
                GroundLoot.Add(new GroundLootEntry(
                    AffixAndLootGenerator.GenerateItem(uBase, ItemRarity.Unique, Math.Max(areaLevel, uDef.RequiredItemLevel), affixes, Rng, uDef),
                    pos + new System.Numerics.Vector2(Rng.NextRange(-1f, 1f), Rng.NextRange(-0.5f, 0.5f))));
                AddFloatingNumber("UNIQUE DROP!", pos, isCritical: true, isDot: false, isImmune: false);
            }
        }

        foreach (string baseRoll in drop.BaseItemOrRarityRolls)
        {
            if (baseRoll is "RARE_BOSS")
            {
                var baseDef = bases[Rng.NextInt(0, bases.Count)];
                GroundLoot.Add(new GroundLootEntry(
                    AffixAndLootGenerator.GenerateItem(baseDef, ItemRarity.Rare, Math.Max(1, areaLevel + 2), affixes, Rng),
                    pos + new System.Numerics.Vector2(Rng.NextRange(-1f, 1f), Rng.NextRange(-0.5f, 0.5f))));
            }
            else if (baseRoll is "RARE_LEVEL_APPROPRIATE")
            {
                var rareBase = AffixAndLootGenerator.SelectLevelAppropriateBase(bases, areaLevel, Rng);
                GroundLoot.Add(new GroundLootEntry(
                    AffixAndLootGenerator.GenerateItem(rareBase, ItemRarity.Rare, minIlvl + 1, affixes, Rng),
                    pos + new System.Numerics.Vector2(-0.3f, 0.2f)));
            }
            else if (baseRoll == "LEVEL_APPROPRIATE")
            {
                var rarity = AffixAndLootGenerator.RollRarity(
                    Rng,
                    wCommon,
                    wMagic,
                    (int)MathF.Round(wRare * lootMult),
                    (int)MathF.Round(wUnique * lootMult));
                DropRolledItem(rarity, pos, bases, affixes, uniques, areaLevel, minIlvl);
            }
            else if (Catalog.BaseItems.TryGetValue(baseRoll, out var explicitBase))
            {
                GroundLoot.Add(new GroundLootEntry(
                    AffixAndLootGenerator.GenerateItem(explicitBase, ItemRarity.Rare, minIlvl, affixes, Rng),
                    pos + new System.Numerics.Vector2(Rng.NextRange(-0.6f, 0.6f), Rng.NextRange(-0.4f, 0.4f))));
            }
        }

        foreach (string gemRef in drop.GemIds)
        {
            string gemId = gemRef == "RANDOM_GEM"
                ? (gemPool.Count > 0 ? gemPool[Rng.NextInt(0, gemPool.Count)] : "SKL001")
                : gemRef;
            if (Catalog.Skills.ContainsKey(gemId) && !Progression.UnlockedSkillIds.Contains(gemId))
            {
                Progression.UnlockedSkillIds.Add(gemId);
                BumpBuildVersion();
                LastStatusToast = $"Unlocked Skill Gem: {Loc.Key(Catalog.Skills[gemId].Name)}";
            }
            else if (Catalog.Supports.ContainsKey(gemId) && !Progression.UnlockedSupportIds.Contains(gemId))
            {
                Progression.UnlockedSupportIds.Add(gemId);
                BumpBuildVersion();
                LastStatusToast = $"Unlocked Support Gem: {Loc.Key(Catalog.Supports[gemId].Name)}";
            }
        }

        if (drop.AshmarkedRelicIds.Count > 0)
        {
            string relicRef = drop.AshmarkedRelicIds[0];
            ItemInstance? relic = relicRef == "MATCH_MONSTER"
                ? TryRollMonsterInfrequentDrop(monsterId, areaLevel, guaranteedForBoss: guaranteedBossRelic)
                : Catalog.MonsterInfrequents.TryGetValue(relicRef, out var mi) && Catalog.BaseItems.TryGetValue(mi.BaseItemId, out var miBase)
                    ? HybridCraftingAndComponentSystem.CreateMonsterInfrequentItem(mi, miBase, areaLevel, affixes, Rng)
                    : null;
            if (relic != null)
                GroundLoot.Add(new GroundLootEntry(relic, pos + new System.Numerics.Vector2(0.4f, -0.5f)));
        }

        var grantedLabels = new List<string>();
        foreach (var (orb, count) in drop.Currencies)
        {
            CurrencyStash[orb] = CurrencyStash.GetValueOrDefault(orb, 0) + count;
            BumpBuildVersion();
            string curLabel = CurrencyAliasResolver.GetDisplayName(orb.ToString());
            grantedLabels.Add($"+{count} {curLabel}");
            if (orb is CurrencyOrbType.Chaos or CurrencyOrbType.Exalted)
                AddFloatingNumber($"+{count} {curLabel}", Player.Position, isCritical: true, isDot: false, isImmune: false);
        }
        foreach (var (cid, count) in drop.Components)
        {
            ComponentStash[cid] = ComponentStash.GetValueOrDefault(cid, 0) + count;
            string compName = Catalog.Components.TryGetValue(cid, out var cDef) ? cDef.Name : cid;
            grantedLabels.Add($"+{count} {compName}");
            AddFloatingNumber($"+{count} {compName}", Player.Position, isCritical: false, isDot: true, isImmune: false);
        }
        if (grantedLabels.Count > 0)
            LastStatusToast = $"Loot: {string.Join(", ", grantedLabels)}";
    }

    private void DropRolledItem(
        ItemRarity rarity,
        System.Numerics.Vector2 pos,
        IReadOnlyList<BaseItemData> bases,
        IReadOnlyList<AffixData> affixes,
        IReadOnlyList<UniqueItemData> uniques,
        int areaLevel,
        int minIlvl)
    {
        if (rarity == ItemRarity.Unique && uniques.Count > 0)
        {
            var eligibleUniques = uniques.Where(u => u.RequiredItemLevel <= areaLevel + 5).ToList();
            var uDef = (eligibleUniques.Count > 0 ? eligibleUniques : uniques)[Rng.NextInt(0, eligibleUniques.Count > 0 ? eligibleUniques.Count : uniques.Count)];
            if (Catalog.BaseItems.TryGetValue(uDef.BaseItemId, out var uBase))
            {
                GroundLoot.Add(new GroundLootEntry(
                    AffixAndLootGenerator.GenerateItem(uBase, ItemRarity.Unique, Math.Max(areaLevel, uDef.RequiredItemLevel), affixes, Rng, uDef),
                    pos));
                AddFloatingNumber("UNIQUE DROP!", pos, isCritical: true, isDot: false, isImmune: false);
                return;
            }
            rarity = ItemRarity.Rare;
        }
        var selectedBase = AffixAndLootGenerator.SelectLevelAppropriateBase(bases, areaLevel, Rng);
        var rolled = AffixAndLootGenerator.GenerateItem(selectedBase, rarity, minIlvl, affixes, Rng);
        GroundLoot.Add(new GroundLootEntry(rolled, pos));
    }

    private void ApplyBossEncounterOnKillEffects(string bossMonsterId)
    {
        var encounter = Catalog.BossEncounters.Values.FirstOrDefault(e =>
            e.BossMonsterId.Equals(bossMonsterId, StringComparison.OrdinalIgnoreCase));
        if (encounter == null) return;

        foreach (var eff in encounter.OnKillEffects)
        {
            switch (eff.Kind)
            {
                case BossOnKillEffectKind.CompleteAct when !string.IsNullOrEmpty(eff.RefId):
                    WorldMap.CompletedActIds.Add(eff.RefId);
                    break;
                case BossOnKillEffectKind.UnlockEndgameTiers when eff.Value > 0:
                    WorldMap.UnlockEndgameTiers(eff.Value);
                    break;
                case BossOnKillEffectKind.UnlockWaypoints when eff.RefIds is { Count: > 0 }:
                    UnlockedWaypointIds.UnionWith(eff.RefIds);
                    break;
                case BossOnKillEffectKind.SetStoryFlag when !string.IsNullOrEmpty(eff.RefId):
                    StoryFlags.Add(eff.RefId);
                    break;
            }
        }
    }

    public bool HasMapLineOfSight(System.Numerics.Vector2 from, System.Numerics.Vector2 to)
    {
        if (WorldMap.CurrentMapInstance != null)
        {
            return WorldMap.CurrentMapInstance.HasLineOfSight(from, to, WorldMap.IsBossDoorLocked);
        }
        return true;
    }

    public System.Numerics.Vector2 ResolveMapMovement(System.Numerics.Vector2 from, System.Numerics.Vector2 to)
    {
        if (WorldMap.CurrentMapInstance != null)
        {
            return WorldMap.CurrentMapInstance.ResolveMovement(from, to, WorldMap.IsBossDoorLocked);
        }
        return ClampArenaPosition(to);
    }

    private static System.Numerics.Vector2 ClampArenaPosition(System.Numerics.Vector2 pos)
        => new(Math.Clamp(pos.X, -3.5f, 64f), Math.Clamp(pos.Y, -8.2f, 8.2f));
}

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
    private double _lastHazardFloatingAtSeconds = -10.0;
    private readonly Combatant _externalAttackerScratch = new("Enemy", CombatantKind.NormalMonster, 1);
    private readonly HashSet<Guid> _summonedMinionIds = [];
    private readonly HashSet<Guid> _hymnBuffedIds = [];
    private readonly HashSet<Guid> _warBannerAuraBuffedIds = [];
    private readonly HashSet<Guid> _sanctuaryAuraBuffedIds = [];
    private readonly List<PendingDeathBurst> _pendingDeathBursts = [];
    private const int MonsterAuraPulseIntervalTicks = 60;
    private const float MonsterAuraRadiusMeters = 6.0f;

    public sealed record MirroredSkillCastPrep(
        bool Success,
        string? FailureReason,
        Combatant? CasterSnapshot,
        SkillData? Skill,
        ComposedSkill? Composed,
        System.Numerics.Vector2 AimPosition,
        float WeaponAverageDamage);

    public MirroredSkillCastPrep PrepareAndConsumeMirroredSkillCast(
        int slotIndex,
        System.Numerics.Vector2? targetWorldMeters,
        bool standStill = false,
        bool targetIsMonster = false)
    {
        if (!TryResolveSlotSkill(slotIndex, out var skill, out var sups))
            return new MirroredSkillCastPrep(false, "Empty skill slot.", null, null, null, default, 0f);

        bool isBasic = slotIndex == BasicAttack.SlotIndex;
        var equippedGems = GetEquippedGemComponents();
        float weaponAvg = Equipment.GetEquippedWeaponAverageDamage();
        var composed = SkillComposer.Compose(skill, sups, Player, weaponAvg, FishboneTree, equippedGems);
        float maxRange = SkillExecutor.ResolveCastRangeMeters(skill);
        bool isMelee = skill.Tags.Any(t => t.Equals("Melee", StringComparison.OrdinalIgnoreCase));
        var aimPos = targetWorldMeters ?? (Player.Position + new System.Numerics.Vector2(MathF.Min(3f, maxRange), 0f));

        if (targetWorldMeters.HasValue)
        {
            float dist = System.Numerics.Vector2.Distance(Player.Position, targetWorldMeters.Value);
            if (isBasic && dist > maxRange + BasicAttackRangeSlackMeters)
                return new MirroredSkillCastPrep(false, "OutOfRange", null, null, null, aimPos, weaponAvg);
            if (isMelee && !standStill && targetIsMonster && dist > maxRange)
            {
                MoveTargetWorld = targetWorldMeters.Value;
                SetStatusToast("Moving into range...", new Rpg.Application.Contracts.StatusToastDto("toast.skill.moving_into_range"));
                return new MirroredSkillCastPrep(false, "Moving into melee range.", null, null, null, aimPos, weaponAvg);
            }
            aimPos = SkillExecutor.ClampTargetToRange(Player.Position, targetWorldMeters.Value, maxRange);
        }

        var res = SkillExecutor.Execute(
            Player,
            skill,
            sups,
            Array.Empty<Combatant>(),
            aimPos,
            Clock,
            Rng,
            DoTs,
            Events,
            Catalog.StatusEffects,
            weaponAvg,
            skipCastWindup: true,
            FishboneTree,
            equippedGems);

        if (!res.Success)
        {
            if (!isBasic) SetStatusToast($"{Loc.Key(skill.Name)}: {res.FailureReason}", BuildSkillFailureToast(skill, res.FailureReason));
            return new MirroredSkillCastPrep(false, res.FailureReason, null, null, null, aimPos, weaponAvg);
        }

        if (string.Equals(skill.Id, "SKL001", StringComparison.OrdinalIgnoreCase))
            UnlockManualLore("LRE013");

        if (!isBasic)
        {
            string skillName = Loc.Key(skill.Name);
            SetStatusToast($"Cast {skillName}", new Rpg.Application.Contracts.StatusToastDto("toast.skill.cast", [new(skillName, skill.Name)]));
        }
        return new MirroredSkillCastPrep(true, null, Player.CreateCombatSnapshot(), skill, composed, aimPos, weaponAvg);
    }

    public SkillExecutionResult ExecuteExternalSkillCast(
        Combatant casterSnapshot,
        SkillData skill,
        ComposedSkill composed,
        System.Numerics.Vector2 aimPos,
        float weaponAverageDamage,
        Guid? targetMonsterId = null)
    {
        var aliveMonsters = ActiveMonsters.Where(m => m.Combatant.IsAlive).ToList();
        if (targetMonsterId.HasValue)
        {
            var explicitTarget = aliveMonsters.FirstOrDefault(m => m.Combatant.Id == targetMonsterId.Value);
            if (explicitTarget != null) aimPos = explicitTarget.Combatant.Position;
        }

        float maxRange = SkillExecutor.ResolveCastRangeMeters(skill);
        aimPos = SkillExecutor.ClampTargetToRange(casterSnapshot.Position, aimPos, maxRange);

        var res = SkillExecutor.ExecuteComposedAgainstTargets(
            casterSnapshot,
            skill,
            composed,
            aliveMonsters.Select(m => m.Combatant).ToList(),
            aimPos,
            Clock,
            Rng,
            DoTs,
            Events,
            Catalog.StatusEffects,
            weaponAverageDamage);

        ApplySkillExecutionFeedback(skill, composed, aimPos, res, originOverride: casterSnapshot.Position, casterIdOverride: casterSnapshot.Id);
        return res;
    }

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

    private const float BasicAttackRangeSlackMeters = 0.75f;

    public SkillData BasicAttackSkill => BasicAttack.For(Equipment.GetEquipped(ItemSlot.MainHand));

    /// <summary>Slot <see cref="BasicAttack.SlotIndex"/> is the weapon basic attack; other slots read the skill bar.</summary>
    public bool TryResolveSlotSkill(int slotIndex, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out SkillData? skill, out List<SupportData> supports)
    {
        supports = [];
        if (slotIndex == BasicAttack.SlotIndex)
        {
            skill = BasicAttackSkill;
            return true;
        }
        if (!SkillBar.TryGetValue(slotIndex, out var entry) || !Catalog.Skills.TryGetValue(entry.SkillId, out skill))
        {
            skill = null;
            return false;
        }
        supports = entry.SupportIds.Where(Catalog.Supports.ContainsKey).Select(id => Catalog.Supports[id]).ToList();
        return true;
    }

    public SkillExecutionResult CastSlotSkillAtTarget(int slotIndex, System.Numerics.Vector2? targetWorldMeters = null, bool standStill = false)
    {
        if (!TryResolveSlotSkill(slotIndex, out var skill, out var sups))
            return new SkillExecutionResult { Success = false, FailureReason = "Empty skill slot." };

        bool isBasic = slotIndex == BasicAttack.SlotIndex;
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
            if (isBasic && dist > maxRange + BasicAttackRangeSlackMeters)
                return new SkillExecutionResult { Success = false, FailureReason = "OutOfRange" };
            if (isMelee && !standStill && dist > maxRange)
            {
                bool clickedNearMonster = aliveMonsters.Any(m =>
                    System.Numerics.Vector2.DistanceSquared(m.Combatant.Position, targetWorldMeters.Value) <= 2.4f * 2.4f);
                if (clickedNearMonster)
                {
                    MoveTargetWorld = targetWorldMeters.Value;
                    SetStatusToast("Moving into range...", new Rpg.Application.Contracts.StatusToastDto("toast.skill.moving_into_range"));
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
                SetStatusToast($"{Loc.Key(skill.Name)}: {failureReason}", BuildSkillFailureToast(skill, failureReason));
                return new SkillExecutionResult { Success = false, FailureReason = failureReason };
            }

            string chSkillName = Loc.Key(skill.Name);
            string chSeconds = $"{composed.EffectiveCastTime:F2}";
            SetStatusToast(
                $"Channeling {chSkillName} ({chSeconds}s)...",
                new Rpg.Application.Contracts.StatusToastDto("toast.skill.channeling", [new(chSkillName, skill.Name), new(chSeconds)]));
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
            if (!isBasic) SetStatusToast($"{Loc.Key(skill.Name)}: {res.FailureReason}", BuildSkillFailureToast(skill, res.FailureReason));
            return res;
        }

        ApplySkillExecutionFeedback(skill, composed, aimPos, res);
        return res;
    }

    private void ApplySkillExecutionFeedback(
        SkillData skill,
        ComposedSkill composed,
        System.Numerics.Vector2 aimPos,
        SkillExecutionResult res,
        System.Numerics.Vector2? originOverride = null,
        Guid? casterIdOverride = null)
    {
        var originPos = originOverride ?? Player.Position;
        var casterId = casterIdOverride ?? Player.Id;

        if (!originOverride.HasValue && string.Equals(skill.Id, "SKL001", StringComparison.OrdinalIgnoreCase))
            UnlockManualLore("LRE013");

        var hitPositions = res.AffectedTargetIds
            .Select(id => ActiveMonsters.FirstOrDefault(m => m.Combatant.Id == id)?.Combatant.Position ?? aimPos)
            .ToList();
        bool snapsToTarget = skill.Targeting is SkillTargeting.Projectile or SkillTargeting.SingleTarget;
        var impactPos = snapsToTarget && hitPositions.Count > 0 ? hitPositions[0] : aimPos;
        TryShatterBreakablesAlongImpact(originPos, impactPos, composed.EffectiveAreaOfEffect);
        float maxRange = SkillExecutor.ResolveCastRangeMeters(skill);
        float effectiveRadius = skill.Targeting is SkillTargeting.SingleTarget or SkillTargeting.Projectile
            ? MathF.Max(2.6f, composed.EffectiveAreaOfEffect)
            : MathF.Max(1.6f, composed.EffectiveAreaOfEffect);
        float rangeMeters = skill.Targeting is SkillTargeting.Line or SkillTargeting.Cone
            ? MathF.Max(1.6f, maxRange)
            : maxRange;
        float lineWidthMeters = skill.Targeting == SkillTargeting.Line
            ? MathF.Max(1.0f, skill.LineWidth > 0f ? skill.LineWidth : RuntimeConfig.DefaultSkillLineWidthMeters)
            : 0f;
        float coneAngleDegrees = skill.Targeting == SkillTargeting.Cone
            ? MathF.Max(50f, skill.ConeAngleDegrees)
            : 0f;
        float impactDelay = SkillPresentationTiming.ImpactDelaySeconds(skill, System.Numerics.Vector2.Distance(originPos, impactPos));
        float multihitSpan = Math.Max(0, skill.MultihitCount - 1) * skill.MultihitInterval;
        float pingSeconds = MathF.Max(0.75f, impactDelay + multihitSpan + 0.4f);

        VisualPings.Add(new SkillVisualPing(
            impactPos,
            effectiveRadius,
            composed.EffectiveDamageType,
            IsBeneficial: true,
            RemainingSeconds: pingSeconds,
            TotalSeconds: pingSeconds,
            SkillId: skill.Id,
            OriginMeters: originPos,
            ImpactDelaySeconds: impactDelay,
            HitTargetIds: res.AffectedTargetIds.ToList(),
            HitPositions: hitPositions,
            AnyCritical: res.Hits.Any(h => h.IsCritical),
            Sequence: ++_visualSequence,
            RangeMeters: rangeMeters,
            LineWidthMeters: lineWidthMeters,
            ConeAngleDegrees: coneAngleDegrees));

        var monstersById = new Dictionary<Guid, MonsterEntity>(res.AffectedTargetIds.Count);
        foreach (Guid tid in res.AffectedTargetIds)
        {
            var targetMonster = ActiveMonsters.FirstOrDefault(m => m.Combatant.Id == tid);
            if (targetMonster == null) continue;
            monstersById[tid] = targetMonster;

            targetMonster.RegisterThreat(casterId, 25f, Clock.ElapsedSeconds);
            if (targetMonster.Template.Kind == CombatantKind.Boss)
            {
                WorldMap.CurrentBossController?.OnBossAggro(targetMonster, Events);
                AnnounceBossAggro(targetMonster);
            }
        }

        for (int i = 0; i < res.Hits.Count; i++)
        {
            var h = res.Hits[i];
            Guid tid = h.TargetId != Guid.Empty
                ? h.TargetId
                : (i < res.AffectedTargetIds.Count ? res.AffectedTargetIds[i] : Guid.Empty);
            if (tid == Guid.Empty || !monstersById.TryGetValue(tid, out var targetMonster)) continue;

            float appliedBonusDamage = 0f;
            if (!h.Immune && h.FinalDamage > 0f)
            {
                float bonusFactor = 1f;
                if (targetMonster.Template.Kind == CombatantKind.Boss && ActiveBossChoreographer?.IsVulnerable == true)
                    bonusFactor *= 1.25f;
                var bestiaryMods = BestiaryMastery.GetModifiersAgainst(targetMonster.Template.Id)
                    .Concat(BestiaryMastery.GetFamilyModifiersAgainst(targetMonster.Template.Id))
                    .ToList();
                if (bestiaryMods.Count > 0)
                {
                    float inc = bestiaryMods.Where(x => x.Mode == ModifierMode.Increased).Sum(x => x.Value);
                    float more = bestiaryMods.Where(x => x.Mode == ModifierMode.More).Aggregate(1f, (acc, x) => acc * (1f + x.Value));
                    bonusFactor *= (1f + inc) * more;
                }
                if (h.MultihitIndex == 0 && bonusFactor > 1.001f && targetMonster.Combatant.IsAlive)
                {
                    bool wasAlive = targetMonster.Combatant.IsAlive;
                    appliedBonusDamage = h.FinalDamage * (bonusFactor - 1f);
                    targetMonster.Combatant.ApplyDamage(appliedBonusDamage);
                    if (wasAlive && !targetMonster.Combatant.IsAlive)
                    {
                        Events.Publish(new CombatEvent(CombatEventKind.OnKill, casterId, targetMonster.Combatant.Id, h.FinalDamage + appliedBonusDamage, h.Type, RefId: skill.Id, MonsterId: targetMonster.Template.Id), Player, targetMonster.Combatant);
                    }
                }
            }
            float displayed = h.FinalDamage + appliedBonusDamage;
            float hitDelay = impactDelay + h.MultihitIndex * skill.MultihitInterval;
            var hitFloat = h.Immune
                ? (targetMonster.State == MonsterAiState.Returning
                    ? new Rpg.Application.Contracts.StatusToastDto("float.evade")
                    : new Rpg.Application.Contracts.StatusToastDto("float.immune"))
                : h.IsCritical
                    ? new Rpg.Application.Contracts.StatusToastDto("float.crit_dmg", [new($"{displayed:F0}")])
                    : null;
            AddFloatingNumber(
                h.Immune ? (targetMonster.State == MonsterAiState.Returning ? "EVADE" : "IMMUNE") : h.IsCritical ? $"CRIT {displayed:F0}!" : $"{displayed:F0}",
                targetMonster.Combatant.Position + new System.Numerics.Vector2(Rng.NextRange(-0.4f, 0.4f), -0.8f),
                h.IsCritical,
                isDot: false,
                isImmune: h.Immune,
                delaySeconds: hitDelay,
                structured: hitFloat);
        }

        HandleDefeatedMonsters();
        if (!BasicAttack.IsBasicAttack(skill.Id))
        {
            string castName = Loc.Key(skill.Name);
            SetStatusToast($"Cast {castName}", new Rpg.Application.Contracts.StatusToastDto("toast.skill.cast", [new(castName, skill.Name)]));
        }
    }

    internal bool ShatterBreakable(MapBreakableObject breakable)
    {
        if (breakable.IsBroken) return false;
        breakable.IsBroken = true;
        int dust = Rng.NextInt(4, 13);
        int flaskCharges = Rng.NextInt(0, 100) < 20 ? 1 : 0;
        string? material = Rng.NextInt(0, 100) < 12
            ? (Rng.NextInt(0, 2) == 0 ? "MAT_IRONSHARD" : "MAT_FALLGLASSDUST")
            : null;

        if (ExternalKillRewardSink != null)
        {
            var comps = new Dictionary<string, int>(StringComparer.Ordinal);
            if (material != null) comps[material] = 1;
            ExternalKillRewardSink(new ExternalKillRewardEvent(
                MonsterTemplateId: string.Empty,
                IsBoss: false,
                IsMiniBoss: false,
                MonsterTags: [],
                XpReward: 0,
                MonsterLevel: 0,
                Position: breakable.Position,
                Currencies: new Dictionary<CurrencyOrbType, int>(),
                Components: comps,
                UnlockedGemIds: [],
                UnlockedLoreIds: [],
                FlameDust: dust,
                FlaskCharges: flaskCharges));
        }
        else
        {
            FlameDustBalance += dust;
            if (flaskCharges > 0) GrantFlaskCharge(flaskCharges);
            if (material != null)
            {
                ComponentStash[material] = ComponentStash.GetValueOrDefault(material) + 1;
            }
        }

        AddFloatingNumber(
            $"+{dust} Dust",
            breakable.Position,
            isCritical: false,
            isDot: false,
            isImmune: false,
            structured: new Rpg.Application.Contracts.StatusToastDto("float.flame_dust", [new(dust.ToString())]));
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
                const float moveProgressImprovementMeters = 0.05f;
                const float defaultMaxBlockingPropRadiusMeters = 0.9f;

                var prevPos = Player.Position;
                var rawDest = MoveTargetWorld.Value;
                var map = WorldMap.CurrentMapInstance;
                bool bossDoorLocked = WorldMap.IsBossDoorLocked;

                var effectiveDest = rawDest;
                if (map != null && map.TryResolveBlockedPropStopPoint(prevPos, rawDest, bossDoorLocked, out var propStop))
                {
                    effectiveDest = propStop;
                }

                if (float.IsPositiveInfinity(_moveTargetBestDist))
                {
                    _moveTargetBestDist = System.Numerics.Vector2.Distance(prevPos, rawDest);
                }

                var toDest = effectiveDest - prevPos;
                float distToEffective = toDest.Length();
                float step = Player.BaseMoveSpeed * dt;
                var candidate = distToEffective <= step
                    ? effectiveDest
                    : prevPos + (toDest / distToEffective) * step;

                var resolved = ResolveMapMovement(prevPos, candidate);
                Player.Position = resolved;
                float movedSq = System.Numerics.Vector2.DistanceSquared(resolved, prevPos);
                if (movedSq > 0.00001f &&
                    Player.IsImmuneToDamage &&
                    RespawnGraceUntilSeconds > 0)
                {
                    ClearRespawnGrace();
                }
                map?.RevealAround(Player.Position);

                float distToRawAfter = System.Numerics.Vector2.Distance(resolved, rawDest);
                if (distToRawAfter < _moveTargetBestDist - moveProgressImprovementMeters)
                {
                    _moveTargetBestDist = distToRawAfter;
                    _moveTargetNoProgressSeconds = 0f;
                }
                else
                {
                    _moveTargetNoProgressSeconds += dt;
                }

                bool blockedCompletely = movedSq < 0.00001f;
                bool arrived = distToEffective <= step;
                bool stalled = false;
                if (!arrived && !blockedCompletely && _moveTargetNoProgressSeconds > 0f)
                {
                    float maxPropRadius = MathF.Max(defaultMaxBlockingPropRadiusMeters, map?.GetMaxBlockingPropCollisionRadius() ?? 0f);
                    float halfCircumference = MathF.PI * (maxPropRadius + GeneratedMapInstance.PlayerCollisionRadiusMeters);
                    float stallTimeoutSeconds = MathF.Max(0.5f, halfCircumference / MathF.Max(1.0f, Player.BaseMoveSpeed));
                    stalled = _moveTargetNoProgressSeconds >= stallTimeoutSeconds;
                }

                if (arrived || blockedCompletely || stalled)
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
                    SetStatusToast($"{Loc.Key(activeCast.Skill.Name)}: {castRes.FailureReason}", BuildSkillFailureToast(activeCast.Skill, castRes.FailureReason));
                }
            }

            if (IsMirroredFieldSession)
            {
                Player.TickRegeneration(Clock.ElapsedSeconds, dt);
                DoTs.Tick(dt, combatantMap, Events);
                TickWorldEconomy(dt);
                AdvanceTransientVisuals(dt);
                continue;
            }

            Player.TickRegeneration(Clock.ElapsedSeconds, dt);
            TickWorldEconomy(dt);
            foreach (var m in ActiveMonsters)
            {
                if (m.Combatant.IsAlive) m.Combatant.TickRegeneration(Clock.ElapsedSeconds, dt);
            }

            DoTs.Tick(dt, combatantMap, Events);
            Action<HazardData, System.Numerics.Vector2, float>? hazardHook = ExternalPlayerDamageSink == null
                ? null
                : (hz, center, hzDt) => ExternalPlayerDamageSink(new ExternalPlayerDamageEvent(
                    RawDamage: hz.BaseDamage * hzDt,
                    DamageType: hz.DamageType,
                    IsAttack: false,
                    IsHazard: true,
                    IsVolatileBurst: false,
                    SourceName: hz.Name,
                    SkillId: hz.Id,
                    SourceLevel: Math.Max(1, WorldMap.EffectiveMonsterLevel),
                    SourcePosition: center,
                    MaxEhpFraction: hz.TickDpsMaxEhpFraction * hzDt,
                    StatusId: hz.StatusId,
                    StatusDurationSeconds: hz.StatusDurationSeconds,
                    RadiusMeters: hz.RadiusMeters));
            HazardSystem.Tick(dt, Clock, Player, Catalog.StatusEffects, DoTs, Rng, hazardHook);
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
                        var combined = Catalog.FrozenMonsters;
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

            // Unified boss FSM: a choreographed vulnerable window pauses the Phase 3 immune cycle (no overlap).
            if (WorldMap.CurrentBossController is { } bossCtrl)
                bossCtrl.IsExternalVulnerableActive = activeBoss != null && ActiveBossChoreographer?.IsVulnerable == true;

            var intents = EnemyAi.Tick(
                dt,
                Clock,
                Player,
                ActiveMonsters,
                Rng,
                Events,
                hasLineOfSight: HasMapLineOfSight,
                bossController: WorldMap.CurrentBossController,
                resolveMove: ResolveMapMovement,
                findNearestWalkable: (p, r) => WorldMap.CurrentMapInstance?.FindNearestWalkablePosition(p, r, WorldMap.IsBossDoorLocked) ?? p,
                isInsideBossArena: IsPositionInBossArena);
            foreach (var intent in intents)
            {
                if ((intent.Kind == AiIntentKind.StateTransitionIntent && intent.ToState == MonsterAiState.Returning) ||
                    intent.Kind == AiIntentKind.LeashResetIntent)
                {
                    DoTs.ClearTarget(intent.MonsterId);
                    bool wasSummoned = _summonedMinionIds.Remove(intent.MonsterId);
                    bool wasTransitionAdd = _transitionAddIds.Remove(intent.MonsterId);
                    if (wasSummoned || wasTransitionAdd)
                    {
                        var minion = ActiveMonsters.FirstOrDefault(m => m.Combatant.Id == intent.MonsterId);
                        if (minion != null)
                        {
                            minion.Combatant.Health = 0f;
                            minion.State = MonsterAiState.Dead;
                            ActiveMonsters.Remove(minion);
                            combatantMap.Remove(minion.Combatant.Id);
                        }
                    }
                    continue;
                }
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
                        isCritical: false, isDot: false, isImmune: false,
                        structured: buffed > 0
                            ? new Rpg.Application.Contracts.StatusToastDto("float.ward_count", [new(buffed.ToString())])
                            : new Rpg.Application.Contracts.StatusToastDto("float.ward"));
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
                        AddFloatingNumber(
                            "RAISE!",
                            spawnPos + new System.Numerics.Vector2(0f, -0.8f),
                            isCritical: false, isDot: false, isImmune: false,
                            structured: new Rpg.Application.Contracts.StatusToastDto("float.raise"));
                    }
                    continue;
                }

                if (Player.IsImmuneToDamage) continue;

                // Gap-closer lunge/charge skills advance the monster physically toward the player before striking.
                bool committedDirectional = attacker.HasDirectionalTelegraph && ReferenceEquals(attacker.CommittedSkill, intent.Skill);
                if (intent.Skill.SkillId is "MS_HOUND_LUNGE" or "MS_SHARD_EXECUTE" or "MS_PHALANX_CHARGE")
                {
                    if (committedDirectional)
                    {
                        // Committed charges travel along the snapshotted direction, never homing onto the target.
                        float along = Math.Clamp(System.Numerics.Vector2.Dot(Player.Position - attacker.CommittedOrigin, attacker.CommittedDirection), 0f, attacker.TelegraphRadius);
                        float stepDist = MathF.Min(3.5f, MathF.Max(0f, along - 1.1f));
                        if (stepDist > 0.01f)
                            attacker.Combatant.Position = ResolveMapMovement(attacker.Combatant.Position, attacker.CommittedOrigin + attacker.CommittedDirection * stepDist);
                    }
                    else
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
                }

                // Belt-and-suspenders geometry & line-of-sight gate at impact resolution.
                bool insideGeometry = committedDirectional
                    ? attacker.IsInsideCommittedTelegraph(Player.Position)
                    : System.Numerics.Vector2.Distance(attacker.Combatant.Position, Player.Position) <= EnemyAiSystem.ComputeHitReachMeters(intent.Skill);
                var losOrigin = committedDirectional ? attacker.CommittedOrigin : attacker.Combatant.Position;
                if (!insideGeometry || !HasMapLineOfSight(losOrigin, Player.Position))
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
                if (ExternalPlayerDamageSink != null)
                {
                    ExternalPlayerDamageSink(new ExternalPlayerDamageEvent(
                        RawDamage: hitDmg,
                        DamageType: intent.Skill.DamageType,
                        IsAttack: true,
                        IsHazard: false,
                        IsVolatileBurst: false,
                        SourceName: attacker.Combatant.Name,
                        SkillId: intent.Skill.SkillId,
                        SourceLevel: attacker.Combatant.Level,
                        SourcePosition: attacker.Combatant.Position,
                        RadiusMeters: EnemyAiSystem.ComputeHitReachMeters(intent.Skill)));

                    if (string.Equals(intent.Skill.SkillId, "MS_LEECH_BITE", StringComparison.OrdinalIgnoreCase))
                    {
                        float heal = MathF.Min(attacker.Combatant.MaxHealth * 0.06f, hitDmg * 0.35f);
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
                    continue;
                }

                var enemyHit = DamagePipeline.CalculateHit(
                    attacker.Combatant,
                    Player,
                    new HitRequest { BaseDamage = hitDmg, DamageType = intent.Skill.DamageType, IsAttack = true },
                    Rng);

                if (enemyHit.HitConfirmed && enemyHit.FinalDamage > 0f)
                {
                    Player.MarkDamageTaken(Clock.ElapsedSeconds);
                    Player.ApplyDamage(enemyHit.FinalDamage);
                    string? hitStatusId = attacker.AppliedModIds.Contains("MM07") || attacker.AppliedModIds.Contains("MM25") ? "STE002" : attacker.AppliedModIds.Contains("MM21") ? "STE004" : attacker.AppliedModIds.Contains("MM22") ? "STE008" : attacker.AppliedModIds.Contains("MM23") ? "STE006" : null;
                    if (hitStatusId != null && Catalog.StatusEffects.TryGetValue(hitStatusId, out var hitStatus))
                    {
                        float ailmentDps = hitStatus.Category == Rpg.Core.Status.StatusCategory.DamageOverTime
                            ? MathF.Max(hitStatus.BaseDps, enemyHit.FinalDamage * MathF.Max(0.20f, hitStatus.AilmentShare))
                            : 0f;
                        DoTs.ApplyStatus(hitStatus, attacker.Combatant, Player, ailmentDps, Clock.ElapsedSeconds, hitStatusId == "STE002" ? 3.5f : hitStatusId == "STE004" ? 4f : 3f);
                    }
                    if (attacker.AppliedModIds.Contains("MM24")) attacker.Combatant.Health = MathF.Min(attacker.Combatant.MaxHealth, attacker.Combatant.Health + MathF.Min(attacker.Combatant.MaxHealth * 0.05f, enemyHit.FinalDamage * 0.35f));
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
                            isImmune: m.Combatant.IsImmuneToDamage,
                            structured: m.Combatant.IsImmuneToDamage
                                ? new Rpg.Application.Contracts.StatusToastDto("float.immune")
                                : new Rpg.Application.Contracts.StatusToastDto("float.dot_dmg", [new($"{dps * 0.5f:F0}")]));
                    }
                }
            }

            if ((Clock.TickCount % MonsterAuraPulseIntervalTicks) == 30)
            {
                PulseMonsterModAuras();
            }

            HandleDefeatedMonsters();
            TickPendingDeathBursts(dt);

            var respawned = SpawnSystem.TickRespawns(Clock, Player, WorldMap.EffectiveMonsterLevel, WorldMap.BuildSummedMonsterModifiers(), WorldMap.CurrentMapInstance, Catalog.MonsterModPool, Rng);
            if (respawned.Count > 0)
            {
                ActiveMonsters.AddRange(respawned);
                foreach (var r in respawned) { combatantMap[r.Combatant.Id] = r.Combatant; if (r.RarePack != null) ActiveRarePacks[r.Combatant.Id] = r.RarePack; }
            }

            AdvanceTransientVisuals(dt);
        }
    }

    /// <summary>
    /// Periodic aura pulse for MM26 (War-Banner Aura) and MM27 (Sanctuary Aura) carriers.
    /// Grants nearby alive allies a single non-stacking temporary buff per aura kind; dedup is tracked per ally Id.
    /// </summary>
    private void PulseMonsterModAuras()
    {
        const float radiusSq = MonsterAuraRadiusMeters * MonsterAuraRadiusMeters;
        foreach (var carrier in ActiveMonsters)
        {
            if (!carrier.Combatant.IsAlive) continue;
            bool warBanner = carrier.AppliedModIds.Contains("MM26");
            bool sanctuary = carrier.AppliedModIds.Contains("MM27");
            if (!warBanner && !sanctuary) continue;

            foreach (var ally in ActiveMonsters)
            {
                if (ReferenceEquals(ally, carrier) || !ally.Combatant.IsAlive) continue;
                if (System.Numerics.Vector2.DistanceSquared(ally.Combatant.Position, carrier.Combatant.Position) > radiusSq) continue;
                bool changed = (warBanner && TryGrantWarBannerAura(ally.Combatant)) | (sanctuary && TryGrantSanctuaryAura(ally.Combatant));
                if (changed) ally.Combatant.RecomputeStats(preserveRatios: true);
            }
        }
    }

    private bool TryGrantWarBannerAura(Combatant ally)
    {
        if (!_warBannerAuraBuffedIds.Add(ally.Id)) return false;
        ally.AddTemporaryModifier(new Rpg.Core.Modifiers.Modifier { Id = "AURA_MM26_DMG", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Increased, AppliesTo = "Attack", Value = 0.10f });
        ally.AddTemporaryModifier(new Rpg.Core.Modifiers.Modifier { Id = "AURA_MM26_HASTE", Type = ModifierType.AttackSpeed, Mode = ModifierMode.Increased, AppliesTo = "Attack", Value = 0.08f });
        return true;
    }

    private bool TryGrantSanctuaryAura(Combatant ally)
    {
        if (!_sanctuaryAuraBuffedIds.Add(ally.Id)) return false;
        ally.AddTemporaryModifier(new Rpg.Core.Modifiers.Modifier { Id = "AURA_MM27_RES", Type = ModifierType.AllElementalResistance, Mode = ModifierMode.Added, AppliesTo = "All", Value = 10f });
        ally.AddTemporaryModifier(new Rpg.Core.Modifiers.Modifier { Id = "AURA_MM27_PHYS", Type = ModifierType.PhysicalResistance, Mode = ModifierMode.Added, AppliesTo = "Physical", Value = 8f });
        return true;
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
            VisualPings.Add(new SkillVisualPing(
                burst.Position, burst.RadiusMeters, burst.DamageType, IsBeneficial: false,
                0.28f, 0.28f, SkillId: "VOLATILE_BURST", OriginMeters: burst.Position));
            if (ExternalPlayerDamageSink != null)
            {
                ExternalPlayerDamageSink(new ExternalPlayerDamageEvent(
                    RawDamage: burst.BaseDamage,
                    DamageType: burst.DamageType,
                    IsAttack: false,
                    IsHazard: false,
                    IsVolatileBurst: true,
                    SourceName: burst.Label,
                    SkillId: "VOLATILE_DEATH",
                    SourceLevel: Math.Max(1, WorldMap.EffectiveMonsterLevel),
                    SourcePosition: burst.Position,
                    RadiusMeters: burst.RadiusMeters));
                continue;
            }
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

    public void ApplyExternalDamage(ExternalPlayerDamageEvent evt)
    {
        if (!Player.IsAlive || Player.IsImmuneToDamage || Clock.IsPaused) return;

        if (evt.IsHazard)
        {
            if (evt.RadiusMeters > 0f && System.Numerics.Vector2.Distance(Player.Position, evt.SourcePosition) > evt.RadiusMeters)
                return;

            float dmg = 0f;
            if (evt.MaxEhpFraction > 0f)
            {
                dmg = Player.Derived.EffectiveHealthPool * evt.MaxEhpFraction;
            }
            else if (evt.RawDamage > 0f)
            {
                _externalAttackerScratch.Name = evt.SourceName ?? "Hazard";
                _externalAttackerScratch.Level = Player.Level;
                var hzHit = DamagePipeline.CalculateHit(
                    _externalAttackerScratch,
                    Player,
                    new HitRequest { BaseDamage = evt.RawDamage, DamageType = evt.DamageType, IsAttack = false },
                    Rng);
                dmg = hzHit.FinalDamage;
            }

            if (dmg > 0f)
            {
                Player.MarkDamageTaken(Clock.ElapsedSeconds);
                Player.ApplyDamage(dmg);
                WorldMap.TookDamageInCurrentArea = true;
                if (Clock.ElapsedSeconds - _lastHazardFloatingAtSeconds >= 0.5)
                {
                    _lastHazardFloatingAtSeconds = Clock.ElapsedSeconds;
                    AddFloatingNumber(
                        $"-{MathF.Max(1f, dmg):F0}",
                        Player.Position + new System.Numerics.Vector2(0f, -0.7f),
                        isCritical: false, isDot: true, isImmune: false);
                }
            }

            if (!string.IsNullOrEmpty(evt.StatusId) &&
                Catalog.StatusEffects.TryGetValue(evt.StatusId, out var statusDef))
            {
                _externalAttackerScratch.Name = evt.SourceName ?? "Hazard";
                _externalAttackerScratch.Level = Player.Level;
                DoTs.ApplyStatus(statusDef, _externalAttackerScratch, Player, statusDef.BaseDps, Clock.ElapsedSeconds, evt.StatusDurationSeconds);
            }
            return;
        }

        if (evt.IsVolatileBurst)
        {
            if (evt.RadiusMeters > 0f && System.Numerics.Vector2.Distance(Player.Position, evt.SourcePosition) > evt.RadiusMeters)
                return;

            float resPct = Player.Derived.Resistances.TryGetValue(evt.DamageType, out float r) ? r : 0f;
            float dmg = MathF.Max(1f, evt.RawDamage * (1f - Math.Clamp(resPct / 100f, -1f, 0.75f)));
            Player.MarkDamageTaken(Clock.ElapsedSeconds);
            Player.ApplyDamage(dmg);
            WorldMap.TookDamageInCurrentArea = true;
            AddFloatingNumber(
                $"-{dmg:F0}",
                Player.Position + new System.Numerics.Vector2(0f, -0.7f),
                isCritical: true, isDot: false, isImmune: false);
            return;
        }

        if (evt.IsAttack && evt.RawDamage > 0f)
        {
            if (evt.RadiusMeters > 0f &&
                System.Numerics.Vector2.Distance(Player.Position, evt.SourcePosition) > evt.RadiusMeters + Rpg.Application.Runtime.SharedFieldZoneActor.MonsterDamageSyncAllowanceMeters)
                return;

            _externalAttackerScratch.Name = evt.SourceName ?? "Enemy";
            _externalAttackerScratch.Level = Math.Max(1, evt.SourceLevel);
            _externalAttackerScratch.Position = evt.SourcePosition;
            var enemyHit = DamagePipeline.CalculateHit(
                _externalAttackerScratch,
                Player,
                new HitRequest { BaseDamage = evt.RawDamage, DamageType = evt.DamageType, IsAttack = true },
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
            }
        }
    }

    public void ApplyExternalKillReward(ExternalKillRewardEvent reward, bool isPartyShare)
    {
        if (reward.XpReward > 0)
        {
            long xp = isPartyShare ? (long)Math.Max(1, Math.Round(reward.XpReward * 1.15)) : reward.XpReward;
            GrantXpWithEventBonus(xp);
        }

        if (reward.FlameDust > 0)
        {
            FlameDustBalance += reward.FlameDust;
            BumpBuildVersion();
            AddFloatingNumber(
                $"+{reward.FlameDust} Dust",
                reward.Position,
                isCritical: false,
                isDot: false,
                isImmune: false,
                structured: new Rpg.Application.Contracts.StatusToastDto("float.flame_dust", [new(reward.FlameDust.ToString())]));
        }

        if (reward.FlaskCharges > 0)
        {
            GrantFlaskCharge(reward.FlaskCharges);
        }

        foreach (var loreId in reward.UnlockedLoreIds)
        {
            UnlockedLoreIds.Add(loreId);
        }
        ProcessAchievementAndLoreRewards();

        if (!string.IsNullOrEmpty(reward.MonsterTemplateId))
        {
            if (++_flaskChargeKillCounter >= 3)
            {
                _flaskChargeKillCounter = 0;
                GrantFlaskCharge(1);
            }
            RestoreVigor(reward.IsBoss ? VigorConstants.KillBossRecharge : reward.IsMiniBoss ? VigorConstants.KillEliteRecharge : VigorConstants.KillMonsterRecharge);

            if (reward.IsBoss)
            {
                WorldMap.OnBossKilled(reward.MonsterTemplateId, Player);
                ApplyBossEncounterOnKillEffects(reward.MonsterTemplateId);
                foreach (var grant in Quests.RecordProgress(QuestObjectiveKind.KillBoss, reward.MonsterTemplateId, 1, reward.MonsterTags, Progression.Level))
                    ApplyQuestRewards(grant);
            }
            else
            {
                foreach (var grant in Quests.RecordProgress(reward.IsMiniBoss ? QuestObjectiveKind.KillBoss : QuestObjectiveKind.KillMonster, reward.MonsterTemplateId, 1, reward.MonsterTags, Progression.Level))
                    ApplyQuestRewards(grant);
                if (reward.MonsterTags.Count > 0)
                {
                    foreach (var grant in Quests.RecordProgress(QuestObjectiveKind.KillByTag, reward.MonsterTemplateId, 1, reward.MonsterTags, Progression.Level))
                        ApplyQuestRewards(grant);
                }
            }
        }

        foreach (var gemId in reward.UnlockedGemIds)
        {
            if (Catalog.Skills.ContainsKey(gemId) && !Progression.UnlockedSkillIds.Contains(gemId))
            {
                Progression.UnlockedSkillIds.Add(gemId);
                BumpBuildVersion();
                string gName = Loc.Key(Catalog.Skills[gemId].Name);
                SetStatusToast($"Unlocked Skill Gem: {gName}", new Rpg.Application.Contracts.StatusToastDto("toast.skill.unlocked_skill_gem", [new(gName, Catalog.Skills[gemId].Name)]));
            }
            else if (Catalog.Supports.ContainsKey(gemId) && !Progression.UnlockedSupportIds.Contains(gemId))
            {
                Progression.UnlockedSupportIds.Add(gemId);
                BumpBuildVersion();
                string sName = Loc.Key(Catalog.Supports[gemId].Name);
                SetStatusToast($"Unlocked Support Gem: {sName}", new Rpg.Application.Contracts.StatusToastDto("toast.skill.unlocked_support_gem", [new(sName, Catalog.Supports[gemId].Name)]));
            }
        }

        var grants = new List<(int Count, string Name, string Key)>();
        foreach (var (orb, count) in reward.Currencies)
        {
            if (count <= 0) continue;
            CurrencyStash[orb] = CurrencyStash.GetValueOrDefault(orb, 0) + count;
            BumpBuildVersion();
            var (curLabel, curKey) = ResolveStashRewardLabelAndKey(orb.ToString());
            grants.Add((count, curLabel, curKey));
            if (orb is CurrencyOrbType.Chaos or CurrencyOrbType.Exalted)
                AddFloatingNumber(
                    $"+{count} {curLabel}",
                    Player.Position,
                    isCritical: true, isDot: false, isImmune: false,
                    structured: new Rpg.Application.Contracts.StatusToastDto("float.loot_grant", [new(count.ToString()), new(curLabel, curKey)]));
        }

        foreach (var (cid, count) in reward.Components)
        {
            if (count <= 0) continue;
            ComponentStash[cid] = ComponentStash.GetValueOrDefault(cid, 0) + count;
            var (compName, compKey) = ResolveStashRewardLabelAndKey(cid);
            grants.Add((count, compName, compKey));
            AddFloatingNumber(
                $"+{count} {compName}",
                Player.Position,
                isCritical: false, isDot: true, isImmune: false,
                structured: new Rpg.Application.Contracts.StatusToastDto("float.loot_grant", [new(count.ToString()), new(compName, compKey)]));
        }

        if (grants.Count > 0)
            SetLootGrantToast(grants);
    }

    private void AddFloatingNumber(
        string text,
        System.Numerics.Vector2 worldPos,
        bool isCritical,
        bool isDot,
        bool isImmune,
        float delaySeconds = 0f,
        Rpg.Application.Contracts.StatusToastDto? structured = null)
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
            DelaySeconds = delaySeconds,
            Structured = structured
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
            _warBannerAuraBuffedIds.Remove(m.Combatant.Id);
            _sanctuaryAuraBuffedIds.Remove(m.Combatant.Id);

            var deathMod = ResolveOnDeathExplosionMod(m.AppliedModIds);
            if (deathMod?.OnDeathHazardId is { Length: > 0 } deathHazardId && Catalog.Hazards.TryGetValue(deathHazardId, out var deathHazard))
                HazardSystem.AddDynamicHazard(deathHazard, m.Combatant.Position);
            if (m.Template.Tags.Contains("Volatile", StringComparer.OrdinalIgnoreCase) || deathMod != null)
            {
                bool acidTemplate = m.Template.Tags.Contains("Acid", StringComparer.OrdinalIgnoreCase);
                var burstType = deathMod?.OnDeathExplosionDamageType ?? (acidTemplate ? DamageType.Acid : DamageType.Fire);
                float burstMultiplier = deathMod?.OnDeathExplosionMultiplier ?? VolatileDeathBurstMultiplier;
                float radiusMeters = deathMod?.OnDeathExplosionRadiusMeters ?? VolatileDeathBurstRadiusMeters;
                float burstDmg = m.Template.BaseDamage * MonsterEntity.ComputeLevelDmgScale(m.Combatant.Level) * burstMultiplier;
                const float delaySeconds = 0.9f;
                _pendingDeathBursts.Add(new PendingDeathBurst(
                    m.Combatant.Position, radiusMeters, burstDmg, burstType, delaySeconds, "VOLATILE!"));
                VisualPings.Add(new SkillVisualPing(
                    m.Combatant.Position, radiusMeters, burstType, IsBeneficial: false,
                    delaySeconds, delaySeconds, SkillId: "VOLATILE_DEATH", OriginMeters: m.Combatant.Position));
                AddFloatingNumber(
                    "VOLATILE!",
                    m.Combatant.Position + new System.Numerics.Vector2(0f, -0.9f),
                    isCritical: true, isDot: false, isImmune: false,
                    structured: new Rpg.Application.Contracts.StatusToastDto("float.volatile"));
            }
            var unlockedLoreIds = new List<string>();
            foreach (var lore in Catalog.LoreEntries.Values)
            {
                if (lore.UnlockEvent == "MonsterKilled" && lore.UnlockRefId.Equals(m.Template.Id, StringComparison.OrdinalIgnoreCase))
                {
                    unlockedLoreIds.Add(lore.Id);
                    if (ExternalKillRewardSink == null) UnlockedLoreIds.Add(lore.Id);
                }
            }
            long xpReward = (long)Math.Round(m.Template.ExperienceReward * m.RewardExperienceMultiplier, MidpointRounding.AwayFromZero);
            if (ExternalKillRewardSink == null)
            {
                GrantXpWithEventBonus(xpReward);
                if (++_flaskChargeKillCounter >= 3)
                {
                    _flaskChargeKillCounter = 0;
                    GrantFlaskCharge(1);
                }
                RestoreVigor(m.Template.Kind == CombatantKind.Boss ? VigorConstants.KillBossRecharge : m.Template.Kind == CombatantKind.EliteMonster ? VigorConstants.KillEliteRecharge : VigorConstants.KillMonsterRecharge);
            }

            if (m.Template.Kind == CombatantKind.Boss)
            {
                bool firstKill = !WorldMap.KilledBossIds.Contains(m.Template.Id);
                WorldMap.CurrentBossController?.Tick(m, 0f, Events);
                WorldMap.OnBossKilled(m.Template.Id, Player);
                var bonusDropTables = ApplyBossEncounterOnKillEffects(m.Template.Id);
                if (ExternalKillRewardSink == null)
                {
                    foreach (var grant in Quests.RecordProgress(QuestObjectiveKind.KillBoss, m.Template.Id, 1, m.Template.Tags, Progression.Level))
                        ApplyQuestRewards(grant);
                }
                var bossCtx = new ResolvedDropContext(
                    m.Template.Id, "Boss", areaLevel, WorldMap.CurrentEndgameTier,
                    firstKill, AllowMythic: true, LootMultiplier: lootMult,
                    ComponentDropMultiplier: GetEffectiveComponentDropMultiplier());
                var bossDrop = DropTableResolver.ResolveTable(Rpg.Content.DropTableCatalogFactory.IdMonsterBoss, Catalog.DropTables, bossCtx, Rng);
                var bossRewards = EmitResolvedDrops(m.Template.Id, m.Combatant.Position, bossDrop, _cachedBaseItems, _cachedAffixes, _cachedUniques, _cachedGemPool, areaLevel, minIlvl, guaranteedBossRelic: true);
                EmitBossBonusDropTables(bonusDropTables, m, bossCtx, areaLevel, minIlvl, bossRewards.Currencies, bossRewards.Components, bossRewards.UnlockedGemIds);
                ExternalKillRewardSink?.Invoke(new ExternalKillRewardEvent(
                    m.Template.Id, IsBoss: true, IsMiniBoss: false, m.Template.Tags,
                    xpReward, m.Combatant.Level, m.Combatant.Position,
                    bossRewards.Currencies, bossRewards.Components, bossRewards.UnlockedGemIds, unlockedLoreIds));
                continue;
            }

            SpawnSystem.OnMonsterKilled(m, Clock);
            bool isMiniBoss = m.Template.Id.StartsWith("SB", StringComparison.OrdinalIgnoreCase);
            if (ExternalKillRewardSink == null)
            {
                foreach (var grant in Quests.RecordProgress(isMiniBoss ? QuestObjectiveKind.KillBoss : QuestObjectiveKind.KillMonster, m.Template.Id, 1, m.Template.Tags, Progression.Level))
                    ApplyQuestRewards(grant);
                if (m.Template.Tags.Count > 0)
                {
                    foreach (var grant in Quests.RecordProgress(QuestObjectiveKind.KillByTag, m.Template.Id, 1, m.Template.Tags, Progression.Level))
                        ApplyQuestRewards(grant);
                }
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
            var mobRewards = EmitResolvedDrops(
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
            ExternalKillRewardSink?.Invoke(new ExternalKillRewardEvent(
                m.Template.Id, IsBoss: false, IsMiniBoss: isMiniBoss, m.Template.Tags,
                xpReward, m.Combatant.Level, m.Combatant.Position,
                mobRewards.Currencies, mobRewards.Components, mobRewards.UnlockedGemIds, unlockedLoreIds));
        }
        CheckAndCompleteSpireFloorIfCleared();
        if (ExternalKillRewardSink == null) ProcessAchievementAndLoreRewards();
    }

    private const float VolatileDeathBurstMultiplier = 1.15f;
    private const float VolatileDeathBurstRadiusMeters = 3.6f;

    /// <summary>First applied monster mod (in application order) that defines a data-driven on-death burst.</summary>
    public MonsterModData? ResolveOnDeathExplosionMod(IEnumerable<string> appliedModIds)
    {
        foreach (string id in appliedModIds)
        {
            if (Catalog.MonsterMods.TryGetValue(id, out var mod) &&
                mod.OnDeathExplosionMultiplier > 0f &&
                mod.OnDeathExplosionRadiusMeters > 0f)
            {
                return mod;
            }
        }
        return null;
    }

    /// <summary>
    /// Grants unclaimed achievement rewards and Lore Codex milestone rewards. Each grant is guarded by a
    /// StoryFlags claim flag, so repeated calls and save/reload never double-grant.
    /// </summary>
    public void ProcessAchievementAndLoreRewards()
    {
        // Bonus XP can level the player up and unlock further achievements (e.g. LevelReached),
        // so re-evaluate until stable. Bounded: each pass claims at least one flag from a finite set.
        bool grantedAny = false;
        for (int pass = 0; pass < 8; pass++)
        {
            if (!GrantPendingAchievementAndLoreRewards()) break;
            grantedAny = true;
        }
        if (grantedAny) BumpBuildVersion();
    }

    private bool GrantPendingAchievementAndLoreRewards()
    {
        bool granted = false;
        var achievementGrants = AchievementRewardEvaluator.EvaluateUnclaimed(
            Achievements.UnlockedIds.ToList(), Catalog.Achievements, StoryFlags);
        foreach (var (achievementId, flagId, grant) in achievementGrants)
        {
            if (!StoryFlags.Add(flagId)) continue;
            granted = true;
            if (grant.FlameDust > 0) FlameDustBalance += grant.FlameDust;
            if (grant.BonusXp > 0) GrantXpWithEventBonus(grant.BonusXp);
            string? achKey = Catalog.Achievements.TryGetValue(achievementId, out var def) ? def.NameKey : null;
            string name = achKey != null ? Loc.Key(achKey) : achievementId;
            SetStatusToast(
                $"Achievement: {name} (+{grant.FlameDust} Dust, +{grant.BonusXp} XP)",
                new Rpg.Application.Contracts.StatusToastDto(
                    "toast.achievement.unlocked_reward",
                    [new(name, achKey), new(grant.FlameDust.ToString()), new(grant.BonusXp.ToString())]));
        }

        foreach (var milestone in LoreCodexRewardEvaluator.EvaluateNewMilestones(UnlockedLoreIds.Count, StoryFlags))
        {
            if (!StoryFlags.Add(milestone.FlagId)) continue;
            granted = true;
            if (milestone.FlameDust > 0) FlameDustBalance += milestone.FlameDust;
            if (milestone.BonusXp > 0) GrantXpWithEventBonus(milestone.BonusXp);
            if (milestone.BonusPassivePoints > 0) Progression.GrantBonusPassivePoints(milestone.BonusPassivePoints);
            SetStatusToast(
                $"Lore Codex: {milestone.RequiredCount} entries (+{milestone.FlameDust} Dust, +{milestone.BonusXp} XP)",
                new Rpg.Application.Contracts.StatusToastDto(
                    "toast.lore.milestone_reward",
                    [new(milestone.RequiredCount.ToString()), new(milestone.FlameDust.ToString()), new(milestone.BonusXp.ToString())]));
        }

        return granted;
    }

    private (Dictionary<CurrencyOrbType, int> Currencies, Dictionary<string, int> Components, List<string> UnlockedGemIds) EmitResolvedDrops(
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
        var currenciesOut = new Dictionary<CurrencyOrbType, int>();
        var componentsOut = new Dictionary<string, int>(StringComparer.Ordinal);
        var gemIdsOut = new List<string>();
        float lootMult = MathF.Max(1f, WorldMap.RareAndUniqueWeightMultiplier);
        int wCommon = 600, wMagic = 300, wRare = 95, wUnique = 5;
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
                AddFloatingNumber(
                    "UNIQUE DROP!",
                    pos,
                    isCritical: true, isDot: false, isImmune: false,
                    structured: new Rpg.Application.Contracts.StatusToastDto("float.unique_drop"));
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
            gemIdsOut.Add(gemId);
            if (ExternalKillRewardSink == null)
            {
                if (Catalog.Skills.ContainsKey(gemId) && !Progression.UnlockedSkillIds.Contains(gemId))
                {
                    Progression.UnlockedSkillIds.Add(gemId);
                    BumpBuildVersion();
                    string gName = Loc.Key(Catalog.Skills[gemId].Name);
                    SetStatusToast($"Unlocked Skill Gem: {gName}", new Rpg.Application.Contracts.StatusToastDto("toast.skill.unlocked_skill_gem", [new(gName, Catalog.Skills[gemId].Name)]));
                }
                else if (Catalog.Supports.ContainsKey(gemId) && !Progression.UnlockedSupportIds.Contains(gemId))
                {
                    Progression.UnlockedSupportIds.Add(gemId);
                    BumpBuildVersion();
                    string sName = Loc.Key(Catalog.Supports[gemId].Name);
                    SetStatusToast($"Unlocked Support Gem: {sName}", new Rpg.Application.Contracts.StatusToastDto("toast.skill.unlocked_support_gem", [new(sName, Catalog.Supports[gemId].Name)]));
                }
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

        var grants = new List<(int Count, string Name, string Key)>();
        foreach (var (orb, count) in drop.Currencies)
        {
            currenciesOut[orb] = currenciesOut.GetValueOrDefault(orb, 0) + count;
            if (ExternalKillRewardSink == null)
            {
                CurrencyStash[orb] = CurrencyStash.GetValueOrDefault(orb, 0) + count;
                BumpBuildVersion();
                var (curLabel, curKey) = ResolveStashRewardLabelAndKey(orb.ToString());
                grants.Add((count, curLabel, curKey));
                if (orb is CurrencyOrbType.Chaos or CurrencyOrbType.Exalted)
                    AddFloatingNumber(
                        $"+{count} {curLabel}",
                        Player.Position,
                        isCritical: true, isDot: false, isImmune: false,
                        structured: new Rpg.Application.Contracts.StatusToastDto("float.loot_grant", [new(count.ToString()), new(curLabel, curKey)]));
            }
        }
        foreach (var (cid, count) in drop.Components)
        {
            componentsOut[cid] = componentsOut.GetValueOrDefault(cid, 0) + count;
            if (ExternalKillRewardSink == null)
            {
                ComponentStash[cid] = ComponentStash.GetValueOrDefault(cid, 0) + count;
                var (compName, compKey) = ResolveStashRewardLabelAndKey(cid);
                grants.Add((count, compName, compKey));
                AddFloatingNumber(
                    $"+{count} {compName}",
                    Player.Position,
                    isCritical: false, isDot: true, isImmune: false,
                    structured: new Rpg.Application.Contracts.StatusToastDto("float.loot_grant", [new(count.ToString()), new(compName, compKey)]));
            }
        }
        if (ExternalKillRewardSink == null && grants.Count > 0)
            SetLootGrantToast(grants);

        return (currenciesOut, componentsOut, gemIdsOut);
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
                AddFloatingNumber(
                    "UNIQUE DROP!",
                    pos,
                    isCritical: true, isDot: false, isImmune: false,
                    structured: new Rpg.Application.Contracts.StatusToastDto("float.unique_drop"));
                return;
            }
            rarity = ItemRarity.Rare;
        }
        var selectedBase = AffixAndLootGenerator.SelectLevelAppropriateBase(bases, areaLevel, Rng);
        var rolled = AffixAndLootGenerator.GenerateItem(selectedBase, rarity, minIlvl, affixes, Rng);
        GroundLoot.Add(new GroundLootEntry(rolled, pos));
    }

    /// <summary>
    /// Applies progression on-kill effects and returns the distinct bonus drop table ids granted by
    /// <see cref="BossOnKillEffectKind.GrantDropTable"/> effects plus the encounter's <c>BonusDropTableId</c>.
    /// Only tables present in the catalog are returned; the caller resolves and emits them.
    /// </summary>
    private IReadOnlyList<string> ApplyBossEncounterOnKillEffects(string bossMonsterId)
    {
        var encounter = Catalog.BossEncounters.Values.FirstOrDefault(e =>
            e.BossMonsterId.Equals(bossMonsterId, StringComparison.OrdinalIgnoreCase));
        if (encounter == null) return [];

        var grantedTables = new List<string>();
        void Grant(string? tableId)
        {
            if (!string.IsNullOrEmpty(tableId) &&
                Catalog.DropTables.ContainsKey(tableId) &&
                !grantedTables.Contains(tableId, StringComparer.Ordinal))
            {
                grantedTables.Add(tableId);
            }
        }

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
                case BossOnKillEffectKind.GrantDropTable:
                    Grant(eff.RefId);
                    if (eff.RefIds is { Count: > 0 })
                        foreach (string refId in eff.RefIds) Grant(refId);
                    break;
            }
        }

        Grant(encounter.BonusDropTableId);
        return grantedTables;
    }

    private void EmitBossBonusDropTables(
        IReadOnlyList<string> tableIds,
        MonsterEntity boss,
        ResolvedDropContext ctx,
        int areaLevel,
        int minIlvl,
        Dictionary<CurrencyOrbType, int> currencies,
        Dictionary<string, int> components,
        List<string> gemIds)
    {
        foreach (string tableId in tableIds)
        {
            var bonusDrop = DropTableResolver.ResolveTable(tableId, Catalog.DropTables, ctx, Rng);
            var bonus = EmitResolvedDrops(boss.Template.Id, boss.Combatant.Position, bonusDrop, _cachedBaseItems, _cachedAffixes, _cachedUniques, _cachedGemPool, areaLevel, minIlvl, guaranteedBossRelic: false);
            foreach (var (orb, count) in bonus.Currencies) currencies[orb] = currencies.GetValueOrDefault(orb) + count;
            foreach (var (cid, count) in bonus.Components) components[cid] = components.GetValueOrDefault(cid) + count;
            gemIds.AddRange(bonus.UnlockedGemIds);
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

    private bool IsPositionInBossArena(System.Numerics.Vector2 pos)
    {
        if (WorldMap.IsBossDoorLocked || WorldMap.CurrentMapInstance == null) return true;
        var bossRoom = WorldMap.CurrentMapInstance.Rooms
            .FirstOrDefault(r => string.Equals(r.RoomTag, "Boss", StringComparison.OrdinalIgnoreCase));
        if (bossRoom == null) return true;

        const float buffer = 6.0f;
        return MathF.Abs(pos.X - bossRoom.Center.X) <= bossRoom.HalfExtents.X + buffer &&
               MathF.Abs(pos.Y - bossRoom.Center.Y) <= bossRoom.HalfExtents.Y + buffer;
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

using System.Numerics;
using Rpg.Core.Combat;
using Rpg.Core.Common;
using Rpg.Core.Events;
using Rpg.Core.Items;
using Rpg.Core.Modifiers;
using Rpg.Core.Stats;
using Rpg.Core.Status;

namespace Rpg.Core.Skills;

/// <summary>
/// Synchronous skill execution engine (`07` §6, `11` §4.5, `24` N-2 / K-8).
/// </summary>
public sealed class SkillExecutor
{
    private readonly Dictionary<(Guid CasterId, string SkillId), double> _cooldownReadyAt = new();
    private readonly Dictionary<Guid, CastState> _activeCasts = new();

    public bool IsOnCooldown(Guid casterId, string skillId, double nowSeconds)
        => _cooldownReadyAt.TryGetValue((casterId, skillId), out double readyAt) && nowSeconds < readyAt;

    public float GetCooldownRemaining(Guid casterId, string skillId, double nowSeconds)
        => _cooldownReadyAt.TryGetValue((casterId, skillId), out double readyAt) ? MathF.Max(0f, (float)(readyAt - nowSeconds)) : 0f;

    public CastState? GetActiveCast(Guid casterId)
        => _activeCasts.TryGetValue(casterId, out var c) ? c : null;

    /// <summary>
    /// Interrupts any active windup cast on Stun/Freeze (`11` §4.5): zero Mana spent and zero full cooldown triggered.
    /// </summary>
    public bool TryInterruptCast(Combatant caster, double nowSeconds)
    {
        if (!_activeCasts.Remove(caster.Id)) return false;
        caster.CastLockoutUntil = nowSeconds + RuntimeConfig.CastInterruptRecoverySeconds;
        return true;
    }

    public bool BeginCast(
        Combatant caster,
        SkillData skill,
        IReadOnlyList<SupportData> supports,
        Vector2 targetPosition,
        GameClock clock,
        out string failureReason,
        FishboneSkillTree? fishboneTree = null,
        IReadOnlyList<ItemComponentData>? socketedGems = null)
    {
        failureReason = string.Empty;
        if (!caster.IsAlive || caster.IsStunned || caster.IsFrozen)
        {
            failureReason = "Cannot cast while dead or crowd-controlled.";
            return false;
        }

        if (clock.ElapsedSeconds < caster.CastLockoutUntil)
        {
            failureReason = "In interrupt recovery lockout.";
            return false;
        }

        if (_activeCasts.ContainsKey(caster.Id))
        {
            failureReason = "Already casting a skill.";
            return false;
        }

        if (caster.Level < skill.RequiredLevel ||
            caster.Derived.Strength < skill.RequiredStrength ||
            caster.Derived.Dexterity < skill.RequiredDexterity ||
            caster.Derived.Intelligence < skill.RequiredIntelligence)
        {
            failureReason = "Attribute or level requirements not met.";
            return false;
        }

        var composed = SkillComposer.Compose(skill, supports, caster, 0f, fishboneTree, socketedGems);
        if (IsOnCooldown(caster.Id, skill.Id, clock.ElapsedSeconds))
        {
            failureReason = $"Skill {skill.Id} is on cooldown ({GetCooldownRemaining(caster.Id, skill.Id, clock.ElapsedSeconds):F2}s).";
            return false;
        }

        var resourceType = ResolveResourceType(caster, skill);
        if (!HasEnoughResource(caster, resourceType, composed.EffectiveResourceCost))
        {
            failureReason = $"Insufficient {resourceType} (need {composed.EffectiveResourceCost:F1}).";
            return false;
        }

        float castTime = ResolveCastTime(caster, composed);
        if (castTime <= 0f)
        {
            return true; // instant skill should execute directly via Execute()
        }

        _activeCasts[caster.Id] = new CastState
        {
            Skill = skill,
            Supports = supports,
            FishboneTree = fishboneTree,
            SocketedGems = socketedGems,
            StartedAt = clock.ElapsedSeconds,
            CompletesAt = clock.ElapsedSeconds + castTime,
            TargetPosition = targetPosition
        };
        return true;
    }

    /// <summary>`KeystoneRule.LifeAsResourceCost`: Mana-costed skills spend Life instead.</summary>
    public static Stats.ResourceType ResolveResourceType(Combatant caster, SkillData skill)
        => skill.ResourceType == Stats.ResourceType.Mana && caster.HasKeystone(Modifiers.KeystoneRule.LifeAsResourceCost)
            ? Stats.ResourceType.Life
            : skill.ResourceType;

    /// <summary>`KeystoneRule.NoCooldownDoubleCastTime`: cooldowns are removed, cast time doubles.</summary>
    public static float ResolveCastTime(Combatant caster, ComposedSkill composed)
        => caster.HasKeystone(Modifiers.KeystoneRule.NoCooldownDoubleCastTime) ? composed.EffectiveCastTime * 2f : composed.EffectiveCastTime;

    public static float ResolveCooldown(Combatant caster, ComposedSkill composed)
        => caster.HasKeystone(Modifiers.KeystoneRule.NoCooldownDoubleCastTime) ? 0f : composed.EffectiveCooldown;

    public SkillExecutionResult TickCastAndExecuteIfReady(
        Combatant caster,
        IReadOnlyList<Combatant> targets,
        GameClock clock,
        SeededRng rng,
        DoTManager dotManager,
        EventBus events,
        IReadOnlyDictionary<string, StatusEffectDefinition> statusCatalog,
        float weaponAverageDamage = 0f)
    {
        if (!_activeCasts.TryGetValue(caster.Id, out var cast))
        {
            return new SkillExecutionResult { Success = false, FailureReason = "No active cast." };
        }

        if (caster.IsStunned || caster.IsFrozen || !caster.IsAlive)
        {
            TryInterruptCast(caster, clock.ElapsedSeconds);
            return new SkillExecutionResult
            {
                Success = false,
                Interrupted = true,
                FailureReason = "Cast interrupted by CC; 0 Mana spent and 0 Cooldown triggered."
            };
        }

        if (clock.ElapsedSeconds < cast.CompletesAt)
        {
            return new SkillExecutionResult { Success = false, FailureReason = "Cast still charging." };
        }

        _activeCasts.Remove(caster.Id);
        return Execute(caster, cast.Skill, cast.Supports, targets, cast.TargetPosition, clock, rng, dotManager, events, statusCatalog, weaponAverageDamage, skipCastWindup: true, cast.FishboneTree, cast.SocketedGems);
    }

    public static float ResolveCastRangeMeters(SkillData skill)
    {
        if (skill.CastRangeMeters > 0f) return skill.CastRangeMeters;
        if (skill.Tags.Any(t => t.Equals("Melee", StringComparison.OrdinalIgnoreCase))) return 3.5f;
        if (skill.Targeting is SkillTargeting.Cone or SkillTargeting.Line) return 6.5f;
        return 11.5f;
    }

    public static Vector2 ClampTargetToRange(Vector2 casterPosition, Vector2 targetPosition, float maxRange)
    {
        var delta = targetPosition - casterPosition;
        float distSq = delta.LengthSquared();
        if (distSq <= maxRange * maxRange || distSq < 1e-6f) return targetPosition;
        float dist = MathF.Sqrt(distSq);
        return casterPosition + (delta / dist) * maxRange;
    }

    public SkillExecutionResult Execute(
        Combatant caster,
        SkillData skill,
        IReadOnlyList<SupportData> supports,
        IReadOnlyList<Combatant> candidateTargets,
        Vector2 targetPosition,
        GameClock clock,
        SeededRng rng,
        DoTManager dotManager,
        EventBus events,
        IReadOnlyDictionary<string, StatusEffectDefinition> statusCatalog,
        float weaponAverageDamage = 0f,
        bool skipCastWindup = false,
        FishboneSkillTree? fishboneTree = null,
        IReadOnlyList<ItemComponentData>? socketedGems = null)
    {
        if (!caster.IsAlive || caster.IsStunned || caster.IsFrozen)
        {
            return new SkillExecutionResult { Success = false, FailureReason = "Caster cannot act." };
        }

        var composed = SkillComposer.Compose(skill, supports, caster, weaponAverageDamage, fishboneTree, socketedGems);
        if (IsOnCooldown(caster.Id, skill.Id, clock.ElapsedSeconds))
        {
            return new SkillExecutionResult { Success = false, FailureReason = "OnCooldown" };
        }

        var resourceType = ResolveResourceType(caster, skill);
        if (!HasEnoughResource(caster, resourceType, composed.EffectiveResourceCost))
        {
            return new SkillExecutionResult { Success = false, FailureReason = $"Insufficient{resourceType}" };
        }

        // Commit resource & cooldown now that cast point succeeded (`11` §4.5)
        SpendResource(caster, resourceType, composed.EffectiveResourceCost);
        float cooldown = ResolveCooldown(caster, composed);
        if (cooldown > 0f)
        {
            _cooldownReadyAt[(caster.Id, skill.Id)] = clock.ElapsedSeconds + cooldown;
        }
        caster.MarkCombatAction(clock.ElapsedSeconds);

        events.Publish(new CombatEvent(CombatEventKind.OnStart, caster.Id, caster.Id, RefId: skill.Id), caster, caster);

        bool isAttack = skill.Tags.Contains("Attack", StringComparer.OrdinalIgnoreCase);
        float baseHit = skill.BaseDamage + (isAttack ? weaponAverageDamage * skill.WeaponDamageMultiplier : 0f);
        var result = new SkillExecutionResult
        {
            Success = true,
            ResourceSpent = composed.EffectiveResourceCost,
            CooldownApplied = cooldown
        };

        if (!string.IsNullOrEmpty(skill.SummonId))
        {
            result.SpawnedSummonIds.Add(skill.SummonId);
        }

        // Apply self-targeted effects once per cast even if zero enemies are in range.
        ApplySkillEffects(caster, caster, skill, composed, baseHit, clock, dotManager, statusCatalog, result, selfOnly: true);

        ResolveTargetsAndHits(caster, skill, composed, candidateTargets, targetPosition, clock, rng, dotManager, events, statusCatalog, weaponAverageDamage, result);

        events.Publish(new CombatEvent(CombatEventKind.OnEnd, caster.Id, caster.Id, RefId: skill.Id), caster, caster);
        return result;
    }

    public SkillExecutionResult ExecuteComposedAgainstTargets(
        Combatant caster,
        SkillData skill,
        ComposedSkill composed,
        IReadOnlyList<Combatant> candidateTargets,
        Vector2 targetPosition,
        GameClock clock,
        SeededRng rng,
        DoTManager dotManager,
        EventBus events,
        IReadOnlyDictionary<string, StatusEffectDefinition> statusCatalog,
        float weaponAverageDamage = 0f)
    {
        var result = new SkillExecutionResult { Success = true };
        ResolveTargetsAndHits(caster, skill, composed, candidateTargets, targetPosition, clock, rng, dotManager, events, statusCatalog, weaponAverageDamage, result);
        return result;
    }

    private static void ResolveTargetsAndHits(
        Combatant caster,
        SkillData skill,
        ComposedSkill composed,
        IReadOnlyList<Combatant> candidateTargets,
        Vector2 targetPosition,
        GameClock clock,
        SeededRng rng,
        DoTManager dotManager,
        EventBus events,
        IReadOnlyDictionary<string, StatusEffectDefinition> statusCatalog,
        float weaponAverageDamage,
        SkillExecutionResult result)
    {
        bool isAttack = skill.Tags.Contains("Attack", StringComparer.OrdinalIgnoreCase);
        bool isSpell = skill.Tags.Contains("Spell", StringComparer.OrdinalIgnoreCase);
        bool isArea = skill.Tags.Contains("Area", StringComparer.OrdinalIgnoreCase);

        // `Slice 2A` Physical/Attack axis: weapon damage enters the Physical channel before skill conversions,
        // so STR/Physical/Conversion affixes scale it. Pure spells (WeaponDamageMultiplier == 0) are unchanged.
        float weaponPhysical = ResolveWeaponPhysicalDamage(skill, isAttack, weaponAverageDamage);
        float baseHit = skill.BaseDamage + weaponPhysical;
        var hitModifiers = BuildHitModifiers(composed.CombinedModifiers, weaponPhysical);
        var conversionOverrides = skill.ConversionOverrides.Count > 0 ? skill.ConversionOverrides : null;

        float maxRange = ResolveCastRangeMeters(skill);
        var clampedTargetPos = ClampTargetToRange(caster.Position, targetPosition, maxRange);
        var selectedTargets = SelectTargets(caster, skill, composed.EffectiveAreaOfEffect, composed.EffectiveProjectileCount, composed.EffectivePierceCount, clampedTargetPos, candidateTargets, maxRange);

        int hitLoops = Math.Max(1, skill.MultihitCount);
        foreach (var target in selectedTargets)
        {
            result.AffectedTargetIds.Add(target.Id);
            if (!target.IsAlive) continue;

            float preModBaseForEffects = baseHit;
            float maxHitDamageOnTarget = 0f;
            bool anyCritOnTarget = false;
            for (int hitIdx = 0; hitIdx < hitLoops; hitIdx++)
            {
                if (!target.IsAlive) break;

                if (baseHit > 0f)
                {
                    var hitReq = new HitRequest
                    {
                        BaseDamage = skill.BaseDamage,
                        DamageType = composed.EffectiveDamageType,
                        IsAttack = isAttack,
                        IsSpell = isSpell,
                        IsArea = isArea,
                        Tags = skill.Tags,
                        ConversionOverrides = conversionOverrides,
                        ExtraModifiers = hitModifiers
                    };

                    var evalContext = BuildEvalContext(caster, target, dotManager, clock.ElapsedSeconds);
                    var hit = DamagePipeline.CalculateHit(caster, target, hitReq, rng, evalContext);
                    hit.TargetId = target.Id;
                    hit.MultihitIndex = hitIdx;
                    preModBaseForEffects = hit.BaseDamage;
                    result.Hits.Add(hit);

                    if (hit.HitConfirmed)
                    {
                        if (hit.IsCritical)
                        {
                            anyCritOnTarget = true;
                            caster.MarkCriticalHit(clock.ElapsedSeconds);
                        }
                        maxHitDamageOnTarget = MathF.Max(maxHitDamageOnTarget, hit.FinalDamage);
                        target.MarkDamageTaken(clock.ElapsedSeconds);
                        if (!hit.Immune && hit.FinalDamage > 0f)
                        {
                            bool wasAlive = target.IsAlive;
                            target.ApplyDamage(hit.FinalDamage);

                            events.Publish(new CombatEvent(CombatEventKind.OnHit, caster.Id, target.Id, hit.FinalDamage, hit.Type, hit.IsCritical, RefId: skill.Id, MonsterId: target.ContentId), caster, target);
                            if (hit.IsCritical)
                            {
                                events.Publish(new CombatEvent(CombatEventKind.OnCritical, caster.Id, target.Id, hit.FinalDamage, hit.Type, true, RefId: skill.Id, MonsterId: target.ContentId), caster, target);
                            }
                            events.Publish(new CombatEvent(CombatEventKind.OnDamageTaken, target.Id, caster.Id, hit.FinalDamage, hit.Type, MonsterId: target.ContentId), target, caster);

                            if (wasAlive && !target.IsAlive)
                            {
                                events.Publish(new CombatEvent(CombatEventKind.OnKill, caster.Id, target.Id, hit.FinalDamage, hit.Type, RefId: skill.Id, MonsterId: target.ContentId), caster, target);
                            }
                        }
                    }
                }
            }

            // Apply authored target-scoped skill effects on live targets
            if (target.IsAlive)
            {
                var effectContext = new EffectApplicationContext
                {
                    HitBaseDamage = preModBaseForEffects,
                    HitFinalDamage = maxHitDamageOnTarget,
                    SourceHitWasCritical = anyCritOnTarget,
                    SkillDamageType = composed.EffectiveDamageType,
                    ExtraModifiers = composed.CombinedModifiers,
                    EvalContext = BuildEvalContext(caster, target, dotManager, clock.ElapsedSeconds),
                    Rng = rng
                };
                ApplyEffects(caster, target, skill.Effects, effectContext, clock, dotManager, statusCatalog, result, selfOnly: false);
            }
        }
    }

    /// <summary>Weapon damage routed into the Physical channel for Attack skills with a positive weapon multiplier.</summary>
    public static float ResolveWeaponPhysicalDamage(SkillData skill, bool isAttack, float weaponAverageDamage)
        => isAttack && skill.WeaponDamageMultiplier > 0f && weaponAverageDamage > 0f
            ? weaponAverageDamage * skill.WeaponDamageMultiplier
            : 0f;

    private static IReadOnlyList<Modifier> BuildHitModifiers(IReadOnlyList<Modifier> combined, float weaponPhysical)
    {
        if (weaponPhysical <= 0f) return combined;
        var list = new List<Modifier>(combined.Count + 1);
        list.AddRange(combined);
        list.Add(new Modifier
        {
            Id = "WEAPON_PHYS_BASE",
            Type = ModifierType.DamageAdded,
            Mode = ModifierMode.Added,
            AppliesTo = nameof(DamageType.Physical),
            Value = weaponPhysical
        });
        return list;
    }

    /// <summary>Builds the conditional-modifier context for <paramref name="caster"/> hitting <paramref name="target"/>.</summary>
    public static ModifierEvalContext BuildEvalContext(Combatant caster, Combatant target, DoTManager dotManager, double nowSeconds)
        => dotManager.BuildEvalContext(target.Id, caster.LifeRatio, caster.HasRecentlyCrit(nowSeconds));

    /// <summary>
    /// Legacy-compatible wrapper applying a skill's authored effects (self-only or target-only pass).
    /// </summary>
    public static void ApplySkillEffects(
        Combatant caster,
        Combatant target,
        SkillData skill,
        ComposedSkill composed,
        float hitBaseDamage,
        GameClock clock,
        DoTManager dotManager,
        IReadOnlyDictionary<string, StatusEffectDefinition> statusCatalog,
        SkillExecutionResult result,
        bool selfOnly)
    {
        var ctx = new EffectApplicationContext
        {
            HitBaseDamage = hitBaseDamage,
            SkillDamageType = composed.EffectiveDamageType,
            ExtraModifiers = composed.CombinedModifiers
        };
        ApplyEffects(caster, target, skill.Effects, ctx, clock, dotManager, statusCatalog, result, selfOnly);
    }

    /// <summary>
    /// Shared effect applicator used by skills and <c>TriggerRuntime</c>: honors `AilmentChance` (rolled on the
    /// context <c>SeededRng</c>; Guaranteed effects and critical hits always apply), `AilmentEffect` magnitude,
    /// Freeze duration scaling vs target max life (capped per rarity), and the DoT/ailment keystones.
    /// </summary>
    /// <param name="selfOnly">true = self/summon effects only; false = target effects only; null = every effect.</param>
    public static void ApplyEffects(
        Combatant caster,
        Combatant target,
        IReadOnlyList<SkillEffectDef> effects,
        EffectApplicationContext context,
        GameClock clock,
        DoTManager dotManager,
        IReadOnlyDictionary<string, StatusEffectDefinition> statusCatalog,
        SkillExecutionResult? result,
        bool? selfOnly)
    {
        foreach (var eff in effects)
        {
            bool isSelfEffect = eff.Target == EffectTarget.Self || eff.Kind == EffectKind.Summon;
            if (selfOnly.HasValue && isSelfEffect != selfOnly.Value) continue;

            if (eff.Kind == EffectKind.Summon && !string.IsNullOrEmpty(eff.MonsterId))
            {
                result?.SpawnedSummonIds.Add(eff.MonsterId);
                continue;
            }

            Combatant effTarget = eff.Target == EffectTarget.Self ? caster : target;
            switch (eff.Kind)
            {
                case EffectKind.RemoveStatus:
                    if (!string.IsNullOrEmpty(eff.StatusId))
                        dotManager.RemoveStatus(effTarget, eff.StatusId);
                    continue;
                case EffectKind.Heal:
                    if (eff.Amount > 0f && effTarget.IsAlive)
                        effTarget.Health = MathF.Min(effTarget.MaxHealth, effTarget.Health + eff.Amount);
                    continue;
                case EffectKind.GrantResource:
                    if (eff.Amount > 0f && effTarget.IsAlive)
                        effTarget.Mana = MathF.Min(effTarget.MaxMana, effTarget.Mana + eff.Amount);
                    continue;
                case EffectKind.Move:
                case EffectKind.ModifyStat:
                case EffectKind.PlayFeedback:
                    // Handled by caller/controller hooks when wired; no-op in pure combat hit resolution.
                    continue;
            }

            if (eff.Kind != EffectKind.ApplyStatus || string.IsNullOrEmpty(eff.StatusId)) continue;
            if (!statusCatalog.TryGetValue(eff.StatusId, out var statusDef)) continue;

            Combatant statusTarget = eff.Target == EffectTarget.Self ? caster : target;
            bool isAilment = statusTarget.Id != caster.Id &&
                             statusDef.Category is StatusCategory.DamageOverTime or StatusCategory.CrowdControl;

            if (!RollApplication(caster, eff, statusDef, context))
            {
                continue;
            }

            // `KeystoneRule.IgniteInheritsSkillDamageType`: converted skills (e.g. FB_SKL001_L3 Chaos Fireball)
            // ignite with the skill's effective damage type, scaling with that type's DoT multiplier.
            if (statusDef.Id == IgniteStatusId &&
                caster.HasKeystone(KeystoneRule.IgniteInheritsSkillDamageType) &&
                statusDef.DamageType != context.SkillDamageType)
            {
                statusDef = statusDef with { DamageType = context.SkillDamageType };
            }

            float magnitude = isAilment ? ResolveAilmentMagnitude(caster, statusDef, context) : 1f;

            float dps = 0f;
            if (statusDef.Category == StatusCategory.DamageOverTime)
            {
                bool useHitAilment = statusDef.AilmentShare > 0f && statusDef.BaseDps <= 0f;
                float sourceBase = useHitAilment ? context.HitBaseDamage : statusDef.BaseDps;
                dps = DamagePipeline.CalculateDoTDps(
                    sourceBase,
                    statusDef.AilmentShare,
                    useHitAilment,
                    statusDef.DamageType,
                    caster,
                    statusTarget,
                    context.ExtraModifiers,
                    context.EvalContext,
                    context.SourceHitWasCritical);
            }

            float? durationOverride = eff.DurationSeconds > 0f ? eff.DurationSeconds : null;
            bool durationScaled = false;
            if (isAilment && IsFreezeStatus(statusDef))
            {
                durationOverride = DoTManager.ResolveFreezeDuration(
                    durationOverride ?? statusDef.DurationSeconds,
                    context.HitFinalDamage,
                    statusTarget.MaxHealth,
                    statusTarget.Kind,
                    magnitude);
                durationScaled = true;
            }

            bool applied = dotManager.ApplyStatus(
                statusDef,
                caster,
                statusTarget,
                dps,
                clock.ElapsedSeconds,
                durationOverride,
                ailmentEffectMultiplier: isAilment && !durationScaled ? magnitude : 1f,
                durationAlreadyScaled: durationScaled);
            if (applied)
            {
                result?.AppliedStatusIds.Add(statusDef.Id);
            }
        }
    }

    public const string IgniteStatusId = "STE001";
    public const string FreezeStatusId = "STE005";

    /// <summary>Default per-hit ailment chance used when a non-guaranteed effect authors no explicit chance.</summary>
    public const float DefaultNonGuaranteedAilmentChance = 0.25f;

    private static bool IsFreezeStatus(StatusEffectDefinition def) => def.Id == FreezeStatusId || def.AppliesFreeze;

    /// <summary>
    /// Resolves whether an ApplyStatus effect lands. Guaranteed (<c>ApplyChance &gt;= 1</c>) effects and critical hits always apply.
    /// Otherwise chance = (base + Σ Added AilmentChance) × (1 + Σ Increased − Σ Reduced), rolled on the context <c>SeededRng</c>.
    /// </summary>
    public static bool RollApplication(Combatant caster, SkillEffectDef eff, StatusEffectDefinition statusDef, EffectApplicationContext context)
    {
        if (eff.ApplyChance >= 1f || context.SourceHitWasCritical) return true;

        float chance = ResolveAilmentChance(caster, eff, statusDef, context);
        if (chance >= 1f) return true;
        if (chance <= 0f) return false;
        if (context.Rng == null) return chance >= 0.5f;
        return context.Rng.NextFloat() < chance;
    }

    public static float ResolveAilmentChance(Combatant caster, SkillEffectDef eff, StatusEffectDefinition statusDef, EffectApplicationContext context)
    {
        float baseChance = eff.ApplyChance > 0f ? eff.ApplyChance : DefaultNonGuaranteedAilmentChance;
        float added = 0f;
        float inc = 0f;
        foreach (var mod in EnumerateAilmentMods(caster, context, ModifierType.AilmentChance, statusDef))
        {
            switch (mod.Mode)
            {
                case ModifierMode.Added: added += mod.Value > 1f ? mod.Value / 100f : mod.Value; break;
                case ModifierMode.Increased:
                case ModifierMode.More: inc += mod.Value; break;
                case ModifierMode.Reduced:
                case ModifierMode.Less: inc -= mod.Value; break;
            }
        }

        return Math.Clamp((baseChance + added) * MathF.Max(0f, 1f + inc), 0f, 1f);
    }

    /// <summary>
    /// Ailment magnitude multiplier: (1 + Σ Increased AilmentEffect − Σ Reduced) × Π More/Less, doubled on critical hits
    /// under `KeystoneRule.CritsDoubleAilments`.
    /// </summary>
    public static float ResolveAilmentMagnitude(Combatant caster, StatusEffectDefinition statusDef, EffectApplicationContext context)
    {
        float inc = 0f;
        float more = 1f;
        foreach (var mod in EnumerateAilmentMods(caster, context, ModifierType.AilmentEffect, statusDef))
        {
            switch (mod.Mode)
            {
                case ModifierMode.Added:
                case ModifierMode.Increased: inc += mod.Value; break;
                case ModifierMode.Reduced: inc -= mod.Value; break;
                case ModifierMode.More: more *= 1f + mod.Value; break;
                case ModifierMode.Less: more *= MathF.Max(0f, 1f - mod.Value); break;
            }
        }

        float magnitude = MathF.Max(0f, 1f + inc) * more;
        if (context.SourceHitWasCritical && caster.HasKeystone(KeystoneRule.CritsDoubleAilments))
        {
            magnitude *= 2f;
        }

        return magnitude;
    }

    private static List<Modifier> EnumerateAilmentMods(Combatant caster, EffectApplicationContext context, ModifierType type, StatusEffectDefinition statusDef)
    {
        string[] categories = ["All", "Ailment", statusDef.Id, statusDef.DamageType.ToString()];
        var pool = ModifierEngine.ResolveConditional(caster.GetActiveModifiers(), context.EvalContext);
        pool.AddRange(ModifierEngine.ResolveConditional(context.ExtraModifiers, context.EvalContext));
        var matches = new List<Modifier>();
        foreach (var mod in pool)
        {
            if (mod.Type != type) continue;
            if (!ModifierEngine.MatchesCategory(mod.AppliesTo, categories)) continue;
            matches.Add(mod);
        }

        return matches;
    }

    private static List<Combatant> SelectTargets(
        Combatant caster,
        SkillData skill,
        float effectiveAoe,
        int projectileCount,
        int pierceCount,
        Vector2 targetPos,
        IReadOnlyList<Combatant> candidates,
        float maxRange)
    {
        var alive = candidates.Where(c => c.Id != caster.Id && c.IsAlive).ToList();
        if (alive.Count == 0) return alive;

        int maxProjTargets = Math.Max(1, projectileCount + pierceCount);
        float maxRangeSq = (maxRange + 1.5f) * (maxRange + 1.5f);
        float aimRadius = MathF.Max(2.6f, effectiveAoe);
        float aoeRadius = MathF.Max(1.6f, effectiveAoe);
        float coneRange = MathF.Max(1.6f, maxRange);

        switch (skill.Targeting)
        {
            case SkillTargeting.SingleTarget:
            case SkillTargeting.Projectile:
                return alive
                    .Where(c => Vector2.DistanceSquared(c.Position, caster.Position) <= maxRangeSq &&
                                Vector2.Distance(c.Position, targetPos) <= aimRadius)
                    .OrderBy(c => Vector2.DistanceSquared(c.Position, targetPos))
                    .Take(maxProjTargets)
                    .ToList();
            case SkillTargeting.Area:
            case SkillTargeting.AoECircle:
                return alive
                    .Where(c => Vector2.Distance(c.Position, targetPos) <= aoeRadius)
                    .ToList();
            case SkillTargeting.Line:
                {
                    var aimDir = targetPos - caster.Position;
                    float len = aimDir.Length();
                    Vector2 normAim = len > 0.01f ? aimDir / len : Vector2.UnitX;
                    float lineLen = MathF.Max(1.6f, MathF.Min(maxRange, len > 0.01f ? MathF.Max(maxRange, len) : maxRange));
                    float halfWidth = MathF.Max(0.5f, (skill.LineWidth > 0f ? skill.LineWidth : RuntimeConfig.DefaultSkillLineWidthMeters) * 0.5f);
                    return alive.Where(c =>
                    {
                        var rel = c.Position - caster.Position;
                        float along = Vector2.Dot(rel, normAim);
                        if (along < -0.5f || along > lineLen) return false;
                        float perpSq = MathF.Max(0f, rel.LengthSquared() - along * along);
                        return perpSq <= halfWidth * halfWidth;
                    }).ToList();
                }
            case SkillTargeting.Cone:
                {
                    var aimDir = targetPos - caster.Position;
                    bool hasAimDir = aimDir.LengthSquared() > 0.01f;
                    Vector2 normAim = hasAimDir ? Vector2.Normalize(aimDir) : Vector2.Zero;
                    float halfAngleDeg = MathF.Max(25f, skill.ConeAngleDegrees * 0.5f);
                    float cosThreshold = MathF.Cos(halfAngleDeg * (MathF.PI / 180f));
                    return alive.Where(c =>
                    {
                        var rel = c.Position - caster.Position;
                        float dist = rel.Length();
                        if (dist > coneRange) return false;
                        if (!hasAimDir || dist <= 1.6f) return true;
                        return Vector2.Dot(rel / dist, normAim) >= cosThreshold;
                    }).ToList();
                }
            default:
                return alive;
        }
    }

    private static bool HasEnoughResource(Combatant caster, Stats.ResourceType type, float cost) => type switch
    {
        Stats.ResourceType.Mana => caster.Mana >= cost,
        Stats.ResourceType.Energy => caster.Energy >= cost,
        Stats.ResourceType.Life => caster.Health > cost,
        _ => true
    };

    private static void SpendResource(Combatant caster, Stats.ResourceType type, float cost)
    {
        switch (type)
        {
            case Stats.ResourceType.Mana:
                caster.Mana = MathF.Max(0f, caster.Mana - cost);
                break;
            case Stats.ResourceType.Energy:
                caster.Energy = MathF.Max(0f, caster.Energy - cost);
                break;
            case Stats.ResourceType.Life:
                caster.Health = MathF.Max(1f, caster.Health - cost);
                break;
        }
    }
}

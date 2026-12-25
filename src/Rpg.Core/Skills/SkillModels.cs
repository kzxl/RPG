using System.Numerics;
using Rpg.Core.Items;
using Rpg.Core.Modifiers;
using Rpg.Core.Stats;

namespace Rpg.Core.Skills;

public enum SkillTargeting
{
    SingleTarget,
    Area,
    Projectile,
    AoECircle,
    Line,
    Cone
}

public enum EffectKind
{
    Damage,
    ApplyStatus,
    RemoveStatus,
    Heal,
    GrantResource,
    Summon,
    Move,
    ModifyStat,
    PlayFeedback
}

public enum EffectTarget
{
    Self,
    EventTarget,
    Area
}

public sealed record SkillEffectDef
{
    public EffectKind Kind { get; init; }
    public EffectTarget Target { get; init; } = EffectTarget.EventTarget;
    public string StatusId { get; init; } = string.Empty;
    public DamageType DamageType { get; init; } = DamageType.Fire;
    public float Amount { get; init; }
    public float DurationSeconds { get; init; }
    public string MonsterId { get; init; } = string.Empty;
    public int Count { get; init; } = 1;

    /// <summary>
    /// Base application chance for ApplyStatus effects (0..1). Values &gt;= 1 are Guaranteed (legacy default, no roll).
    /// Non-guaranteed effects roll on <c>SeededRng</c> after <c>ModifierType.AilmentChance</c> scaling; critical hits always apply.
    /// </summary>
    public float ApplyChance { get; init; } = 1f;
}

public sealed record SkillData
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public IReadOnlyList<string> Tags { get; init; } = [];
    public int RequiredLevel { get; init; } = 1;
    public int RequiredStrength { get; init; }
    public int RequiredDexterity { get; init; }
    public int RequiredIntelligence { get; init; }
    public float BaseDamage { get; init; }
    public float WeaponDamageMultiplier { get; init; }
    public DamageType DamageType { get; init; } = DamageType.Fire;
    public float ResourceCost { get; init; }
    public ResourceType ResourceType { get; init; } = ResourceType.Mana;
    public float Cooldown { get; init; }
    public float CastTime { get; init; }
    public SkillTargeting Targeting { get; init; } = SkillTargeting.SingleTarget;
    public float CastRangeMeters { get; init; }
    public float AreaOfEffect { get; init; } = 1.0f;
    public float ProjectileSpeed { get; init; }
    public int ProjectileCount { get; init; } = 1;
    public int PierceCount { get; init; }
    public float ConeAngleDegrees { get; init; } = 60f;
    public float LineWidth { get; init; } = 1.5f;
    public int MultihitCount { get; init; } = 1;
    public float MultihitInterval { get; init; }
    public string SummonId { get; init; } = string.Empty;
    public float SummonDuration { get; init; }
    public IReadOnlyList<SkillEffectDef> Effects { get; init; } = [];
    public IReadOnlyList<string> SupportedModifiers { get; init; } = [];

    /// <summary>
    /// Skill-intrinsic damage conversions applied after weapon damage enters the Physical channel (`11` §2.3).
    /// </summary>
    public IReadOnlyList<Combat.ModifierEntryOverride> ConversionOverrides { get; init; } = [];
}

/// <summary>Trigger timing parsed from <see cref="SupportData.ExecutionBehavior"/>.</summary>
public enum SupportTriggerKind
{
    None,
    OnHit,
    OnCrit,
    OnKill
}

public sealed record SupportData
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public IReadOnlyList<string> RequiredTags { get; init; } = [];
    public IReadOnlyList<string> ExcludedTags { get; init; } = [];
    public IReadOnlyList<Modifier> Modifiers { get; init; } = [];
    public string ExecutionBehavior { get; init; } = "OnCast";

    /// <summary>
    /// When true, <see cref="ExecutionBehavior"/> (`OnHit`/`OnCrit`/`OnKill`) auto-casts the linked skill via <c>TriggerRuntime</c>.
    /// Modifier-timing supports (e.g. penetration applied `OnHit`) keep this false.
    /// </summary>
    public bool IsTriggerSupport { get; init; }

    /// <summary>Minimum seconds between automatic casts of the linked skill (0 = max(skill cooldown, 0.25s)).</summary>
    public float TriggerCooldownSeconds { get; init; }

    public SupportTriggerKind ResolveTriggerKind() => !IsTriggerSupport ? SupportTriggerKind.None : ExecutionBehavior?.Trim() switch
    {
        "OnHit" => SupportTriggerKind.OnHit,
        "OnCrit" or "OnCritical" => SupportTriggerKind.OnCrit,
        "OnKill" => SupportTriggerKind.OnKill,
        _ => SupportTriggerKind.None
    };
}

public sealed record SkillCompatibilityResult(bool IsCompatible, string FailureReason = "", string FailingTag = "");

public sealed class ComposedSkill
{
    public required SkillData BaseSkill { get; init; }
    public IReadOnlyList<SupportData> Supports { get; init; } = [];
    public IReadOnlyList<Modifier> CombinedModifiers { get; init; } = [];
    public float EffectiveResourceCost { get; init; }
    public float EffectiveCooldown { get; init; }
    public float EffectiveCastTime { get; init; }
    public float EffectiveAreaOfEffect { get; init; }
    public int EffectiveProjectileCount { get; init; } = 1;
    public int EffectivePierceCount { get; init; }
    public DamageType EffectiveDamageType { get; init; } = DamageType.Fire;
    public int AllocatedFishboneRanks { get; init; }
    public int ActiveGemSocketCount { get; init; }
    public float PreviewEstimatedDps { get; init; }
}

public sealed class SkillExecutionResult
{
    public bool Success { get; init; }
    public bool Interrupted { get; init; }
    public string FailureReason { get; init; } = string.Empty;
    public float ResourceSpent { get; init; }
    public float CooldownApplied { get; init; }
    public List<Combat.HitResult> Hits { get; } = [];
    public List<Guid> AffectedTargetIds { get; } = [];
    public List<string> SpawnedSummonIds { get; } = [];
    public List<string> AppliedStatusIds { get; } = [];
}

/// <summary>
/// Per-application inputs for <c>SkillExecutor.ApplyEffects</c> (skills and <c>TriggerRuntime</c>).
/// </summary>
public sealed record EffectApplicationContext
{
    /// <summary>Pre-modifier hit base snapshot for hit-based ailments (`11` §6.2).</summary>
    public float HitBaseDamage { get; init; }

    /// <summary>Largest post-mitigation hit dealt to the target (Freeze duration scaling).</summary>
    public float HitFinalDamage { get; init; }
    public bool SourceHitWasCritical { get; init; }

    /// <summary>Effective (post-conversion) skill damage type.</summary>
    public DamageType SkillDamageType { get; init; } = DamageType.Fire;
    public IReadOnlyList<Modifier> ExtraModifiers { get; init; } = [];
    public ModifierEvalContext? EvalContext { get; init; }

    /// <summary>Deterministic RNG for non-guaranteed ailment rolls; null = deterministic threshold.</summary>
    public Common.SeededRng? Rng { get; init; }
}

public sealed record CastState
{
    public required SkillData Skill { get; init; }
    public IReadOnlyList<SupportData> Supports { get; init; } = [];
    public FishboneSkillTree? FishboneTree { get; init; }
    public IReadOnlyList<ItemComponentData>? SocketedGems { get; init; }
    public double StartedAt { get; init; }
    public double CompletesAt { get; init; }
    public Vector2 TargetPosition { get; init; }
}

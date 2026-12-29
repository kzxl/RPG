using Rpg.Core.Stats;

namespace Rpg.Core.Combat;

public sealed class HitResult
{
    public DamageType Type { get; init; }
    public float BaseDamage { get; init; }
    public float FinalDamage { get; init; }
    public bool HitConfirmed { get; init; }
    public bool Immune { get; init; }
    public bool IsBlocked { get; init; }
    public bool IsCritical { get; init; }
    public float CriticalMultiplier { get; init; } = 1.0f;
    public float HitChance { get; init; } = 100f;
    public float BlockChanceRolled { get; init; }
    public Guid TargetId { get; set; }
    public int MultihitIndex { get; set; }
    public List<string> AppliedStatusIds { get; } = [];
    public IReadOnlyDictionary<DamageType, float> ChannelBreakdown { get; init; } = new Dictionary<DamageType, float>();
}

public sealed record HitRequest
{
    public float BaseDamage { get; init; }
    public DamageType DamageType { get; init; } = DamageType.Physical;
    public bool IsAttack { get; init; }
    public bool IsSpell { get; init; }
    public bool IsArea { get; init; }
    public IReadOnlyList<string> Tags { get; init; } = [];
    public IReadOnlyList<ModifierEntryOverride>? ConversionOverrides { get; init; }
    public IReadOnlyList<Modifiers.Modifier> ExtraModifiers { get; init; } = [];
}

public sealed record ModifierEntryOverride(DamageType From, DamageType To, float Ratio);

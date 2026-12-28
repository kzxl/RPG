using Rpg.Core.Stats;

namespace Rpg.Core.Modifiers;

/// <summary>
/// Single atomic modifier matching `05` §8.1 and `11` §1.2.
/// </summary>
public sealed record Modifier
{
    public string Id { get; init; } = string.Empty;
    public ModifierType Type { get; init; }
    public ModifierMode Mode { get; init; } = ModifierMode.Increased;
    public string AppliesTo { get; init; } = "All";
    public float Value { get; init; }
    public int Priority { get; init; }
    public string Description { get; init; } = string.Empty;

    /// <summary>
    /// Optional activation condition evaluated by <see cref="ModifierEngine"/> against a <see cref="ModifierEvalContext"/>.
    /// Null/empty = always active. Supported forms: <c>TargetHasStatus:&lt;id&gt;</c>, <c>WhileLowLife</c>,
    /// <c>PerStack:&lt;id&gt;</c> (value scales per target stack), <c>RecentlyCrit</c>.
    /// </summary>
    public string? Condition { get; init; }

    /// <summary>Rule-changing keystone flags granted while this modifier is active (passives, unique items).</summary>
    public KeystoneRule Keystone { get; init; }
}

/// <summary>
/// Rule-changing build keystones (`Slice 2A`). Granted by passive nodes, unique items, or explicit combatant flags.
/// </summary>
[Flags]
public enum KeystoneRule
{
    None = 0,
    DoTCanCrit = 1,
    CritsDoubleAilments = 2,
    LifeAsResourceCost = 4,
    NoCooldownDoubleCastTime = 8,
    IgniteInheritsSkillDamageType = 16
}

/// <summary>
/// Lightweight evaluation context for conditional modifiers (`Slice 2A`).
/// </summary>
public sealed record ModifierEvalContext
{
    public IReadOnlyCollection<string> TargetStatusIds { get; init; } = [];
    public IReadOnlyDictionary<string, int> TargetStatusStacks { get; init; } = new Dictionary<string, int>(StringComparer.Ordinal);
    public float CasterLifeRatio { get; init; } = 1f;
    public bool RecentlyCrit { get; init; }

    public static ModifierEvalContext Neutral { get; } = new();
}

using Rpg.Core.Stats;

namespace Rpg.Core.Modifiers;

/// <summary>
/// Evaluates stacked modifiers strictly following `11` §1.3:
/// (Base + Added) * (1 + ΣIncreased - ΣReduced) * Π(1 + More_i) * Π(1 - Less_j).
/// </summary>
public static class ModifierEngine
{
    public static bool MatchesCategory(string? modifierAppliesTo, ReadOnlySpan<string> targetCategories)
    {
        if (string.IsNullOrWhiteSpace(modifierAppliesTo) ||
            string.Equals(modifierAppliesTo, "All", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (var category in targetCategories)
        {
            if (string.Equals(modifierAppliesTo, category, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static float Aggregate(
        float baseValue,
        IEnumerable<Modifier> modifiers,
        ModifierType targetType,
        params string[] targetCategories)
        => Aggregate(baseValue, modifiers, targetType, null, targetCategories);

    /// <summary>
    /// Context-aware aggregation: conditional modifiers are evaluated against <paramref name="context"/>
    /// (a null context keeps every conditional modifier inactive; unconditional modifiers always apply).
    /// </summary>
    public static float Aggregate(
        float baseValue,
        IEnumerable<Modifier> modifiers,
        ModifierType targetType,
        ModifierEvalContext? context,
        params string[] targetCategories)
    {
        float added = 0f;
        float increased = 0f;
        float reduced = 0f;
        float moreProduct = 1f;
        float lessProduct = 1f;

        foreach (var mod in modifiers)
        {
            if (!IsMatchingType(mod.Type, targetType))
            {
                continue;
            }

            if (targetCategories.Length > 0 && !MatchesCategory(mod.AppliesTo, targetCategories))
            {
                continue;
            }

            float scale = ConditionScale(mod, context);
            if (scale <= 0f)
            {
                continue;
            }

            float value = mod.Value * scale;
            switch (mod.Mode)
            {
                case ModifierMode.Added:
                    added += value;
                    break;
                case ModifierMode.Increased:
                    increased += value;
                    break;
                case ModifierMode.Reduced:
                    reduced += value;
                    break;
                case ModifierMode.More:
                    moreProduct *= 1f + value;
                    break;
                case ModifierMode.Less:
                    lessProduct *= MathF.Max(0f, 1f - value);
                    break;
            }
        }

        float incFactor = MathF.Max(0f, 1f + increased - reduced);
        return (baseValue + added) * incFactor * moreProduct * lessProduct;
    }

    public static float SumValues(
        IEnumerable<Modifier> modifiers,
        ModifierType targetType,
        params string[] targetCategories)
        => SumValues(modifiers, targetType, null, targetCategories);

    public static float SumValues(
        IEnumerable<Modifier> modifiers,
        ModifierType targetType,
        ModifierEvalContext? context,
        params string[] targetCategories)
    {
        float total = 0f;
        foreach (var mod in modifiers)
        {
            if (!IsMatchingType(mod.Type, targetType))
            {
                continue;
            }

            if (targetCategories.Length > 0 && !MatchesCategory(mod.AppliesTo, targetCategories))
            {
                continue;
            }

            float scale = ConditionScale(mod, context);
            if (scale <= 0f)
            {
                continue;
            }

            float signed = mod.Mode is ModifierMode.Reduced or ModifierMode.Less ? -mod.Value : mod.Value;
            total += signed * scale;
        }

        return total;
    }

    /// <summary>Low-life threshold for the <c>WhileLowLife</c> condition (strictly below 35% life).</summary>
    public const float LowLifeThreshold = 0.35f;

    public static bool IsConditional(Modifier mod) => !string.IsNullOrWhiteSpace(mod.Condition);

    /// <summary>
    /// Returns the activation scale of a modifier: 1 for unconditional/active, 0 for inactive,
    /// and the live stack count for <c>PerStack:&lt;statusId&gt;</c>.
    /// </summary>
    public static float ConditionScale(Modifier mod, ModifierEvalContext? context)
    {
        string? condition = mod.Condition;
        if (string.IsNullOrWhiteSpace(condition)) return 1f;
        if (context == null) return 0f;

        condition = condition.Trim();
        int sep = condition.IndexOf(':');
        string head = sep >= 0 ? condition[..sep].Trim() : condition;
        string arg = sep >= 0 ? condition[(sep + 1)..].Trim() : string.Empty;

        if (head.Equals("TargetHasStatus", StringComparison.OrdinalIgnoreCase))
        {
            return arg.Length > 0 && HasStatus(context, arg) ? 1f : 0f;
        }

        if (head.Equals("PerStack", StringComparison.OrdinalIgnoreCase))
        {
            return arg.Length > 0 ? StackCount(context, arg) : 0f;
        }

        if (head.Equals("WhileLowLife", StringComparison.OrdinalIgnoreCase))
        {
            return context.CasterLifeRatio < LowLifeThreshold ? 1f : 0f;
        }

        if (head.Equals("RecentlyCrit", StringComparison.OrdinalIgnoreCase))
        {
            return context.RecentlyCrit ? 1f : 0f;
        }

        return 0f;
    }

    /// <summary>
    /// Resolves conditional modifiers into a flat, unconditional list: inactive ones are dropped and
    /// <c>PerStack</c> values are pre-multiplied by the live stack count. Unconditional modifiers pass through unchanged.
    /// </summary>
    public static List<Modifier> ResolveConditional(IEnumerable<Modifier> modifiers, ModifierEvalContext? context)
    {
        var resolved = new List<Modifier>();
        foreach (var mod in modifiers)
        {
            if (!IsConditional(mod))
            {
                resolved.Add(mod);
                continue;
            }

            float scale = ConditionScale(mod, context);
            if (scale <= 0f) continue;
            resolved.Add(mod with { Value = mod.Value * scale, Condition = null });
        }

        return resolved;
    }

    /// <summary>OR-combines the keystone flags of every unconditional modifier in the list.</summary>
    public static KeystoneRule ResolveKeystones(IEnumerable<Modifier> modifiers)
    {
        var rules = KeystoneRule.None;
        foreach (var mod in modifiers)
        {
            if (mod.Keystone != KeystoneRule.None && !IsConditional(mod))
            {
                rules |= mod.Keystone;
            }
        }

        return rules;
    }

    private static bool HasStatus(ModifierEvalContext context, string statusId)
    {
        foreach (var id in context.TargetStatusIds)
        {
            if (string.Equals(id, statusId, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return StackCount(context, statusId) > 0f;
    }

    private static float StackCount(ModifierEvalContext context, string statusId)
    {
        foreach (var kv in context.TargetStatusStacks)
        {
            if (string.Equals(kv.Key, statusId, StringComparison.OrdinalIgnoreCase)) return MathF.Max(0f, kv.Value);
        }

        return 0f;
    }

    private static bool IsMatchingType(ModifierType modifierType, ModifierType targetType)
    {
        if (modifierType == targetType)
        {
            return true;
        }

        // `11` §1.2: AllElementalResistance expands equally across Physical through Chaos at aggregation time.
        return modifierType == ModifierType.AllElementalResistance && targetType is
            ModifierType.PhysicalResistance or
            ModifierType.FireResistance or
            ModifierType.ColdResistance or
            ModifierType.LightningResistance or
            ModifierType.AcidResistance or
            ModifierType.ChaosResistance;
    }

    public static ModifierType ToResistanceModifierType(DamageType type) => type switch
    {
        DamageType.Physical => ModifierType.PhysicalResistance,
        DamageType.Fire => ModifierType.FireResistance,
        DamageType.Cold => ModifierType.ColdResistance,
        DamageType.Lightning => ModifierType.LightningResistance,
        DamageType.Acid => ModifierType.AcidResistance,
        DamageType.Chaos => ModifierType.ChaosResistance,
        _ => ModifierType.PhysicalResistance
    };
}

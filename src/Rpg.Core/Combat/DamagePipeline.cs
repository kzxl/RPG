using Rpg.Core.Common;
using Rpg.Core.Modifiers;
using Rpg.Core.Stats;

namespace Rpg.Core.Combat;

/// <summary>
/// Canonical deterministic damage & ailment pipeline implementing `06A` §3.2 and `11` §2–§6.
/// </summary>
public static class DamagePipeline
{
    public static HitResult CalculateHit(ICombatant attacker, ICombatant defender, HitRequest request, SeededRng rng)
        => CalculateHit(attacker, defender, request, rng, null);

    /// <summary>
    /// Context-aware hit resolution: conditional modifiers (`TargetHasStatus`, `WhileLowLife`, `PerStack`, `RecentlyCrit`)
    /// are resolved against <paramref name="evalContext"/>; a null context keeps them inactive (100% legacy behavior).
    /// </summary>
    public static HitResult CalculateHit(ICombatant attacker, ICombatant defender, HitRequest request, SeededRng rng, ModifierEvalContext? evalContext)
    {
        // 1. Immunity short-circuit (boss phase 3 channel per `15` §7.4)
        if (defender.IsImmuneToDamage)
        {
            return new HitResult
            {
                Type = request.DamageType,
                BaseDamage = request.BaseDamage,
                FinalDamage = 0f,
                HitConfirmed = true,
                Immune = true,
                HitChance = 100f
            };
        }

        // 2. Hit confirmation (`11` §3.1, D-C14: attacks roll vs Evasion, spells always hit)
        float hitChance = 100f;
        if (request.IsAttack)
        {
            hitChance = DerivedStats.CalculateHitChance(attacker.Accuracy, defender.Evasion);
            if (rng.NextFloat() * 100f >= hitChance)
            {
                return new HitResult
                {
                    Type = request.DamageType,
                    BaseDamage = request.BaseDamage,
                    FinalDamage = 0f,
                    HitConfirmed = false,
                    HitChance = hitChance
                };
            }
        }

        // Gather attacker modifiers + skill/support extra modifiers (conditional ones resolved against evalContext).
        // Hit-scoped mods = skill/support extras + active conditional attacker mods (never baked into derived crit/pen stats).
        var attackerMods = attacker.GetActiveModifiers();
        var mods = new List<Modifier>(attackerMods.Count + request.ExtraModifiers.Count);
        var hitScopedMods = new List<Modifier>(request.ExtraModifiers.Count);
        foreach (var mod in attackerMods)
        {
            if (!ModifierEngine.IsConditional(mod))
            {
                mods.Add(mod);
                continue;
            }

            float scale = ModifierEngine.ConditionScale(mod, evalContext);
            if (scale <= 0f) continue;
            var resolvedMod = mod with { Value = mod.Value * scale, Condition = null };
            mods.Add(resolvedMod);
            hitScopedMods.Add(resolvedMod);
        }

        var extraMods = ModifierEngine.ResolveConditional(request.ExtraModifiers, evalContext);
        mods.AddRange(extraMods);
        hitScopedMods.AddRange(extraMods);

        var categoryTags = BuildCategoryTags(request);

        // 3. Base Damage + flat Added per channel; snapshot pre-modifier base for ailments (`11` §6.2, D-C19)
        Span<float> channels = stackalloc float[6];
        channels.Clear();

        float basePrimaryAdded = 0f;
        for (int ch = 0; ch < 6; ch++)
        {
            var chType = (DamageType)ch;
            string chName = chType.ToString();
            float added = 0f;
            foreach (var mod in mods)
            {
                if (mod.Type == ModifierType.DamageAdded && mod.Mode == ModifierMode.Added &&
                    (string.Equals(mod.AppliesTo, chName, StringComparison.OrdinalIgnoreCase) ||
                     (chType == request.DamageType && ModifierEngine.MatchesCategory(mod.AppliesTo, categoryTags))))
                {
                    added += mod.Value;
                }
            }

            float rawCh = (chType == request.DamageType ? request.BaseDamage : 0f) + added;
            channels[ch] = MathF.Max(0f, rawCh);
            basePrimaryAdded += channels[ch];
        }

        float preModifierBase = basePrimaryAdded;

        // 4. More/Less × Increased/Reduced per channel (`11` §2.2, D-C03)
        for (int ch = 0; ch < 6; ch++)
        {
            if (channels[ch] <= 0f) continue;
            var chType = (DamageType)ch;
            var chTags = new string[categoryTags.Length + 1];
            categoryTags.CopyTo(chTags, 0);
            chTags[categoryTags.Length] = chType.ToString();

            // DamageMultiplier scaling only (DamageAdded was already applied cleanly above)
            channels[ch] = ApplyMultiplierOnly(channels[ch], mods, chTags);
        }

        // 5. 6-channel Damage Conversion in order Physical -> Lightning -> Cold -> Fire -> Acid -> Chaos (`11` §2.3, D-C16)
        ApplyConversions(channels, mods, request.ConversionOverrides);

        // 6. Resistance & Penetration per channel (`11` §5, D-C07/C08/C09)
        bool defenderIsPlayer = defender.Kind == CombatantKind.Player;
        float capMin = defenderIsPlayer ? RuntimeConfig.PlayerResistanceMin : RuntimeConfig.EnemyResistanceMin;
        float capMax = defenderIsPlayer ? RuntimeConfig.PlayerResistanceMax : RuntimeConfig.EnemyResistanceMax;

        float totalPostResist = 0f;
        float highestChannelDamage = -1f;
        DamageType primaryType = request.DamageType;
        var breakdown = new Dictionary<DamageType, float>();

        for (int ch = 0; ch < 6; ch++)
        {
            float portion = channels[ch];
            if (portion <= 0f) continue;

            var chType = (DamageType)ch;
            float res = Math.Clamp(defender.GetResistance(chType), capMin, capMax);
            float maxPen = chType == DamageType.Physical ? RuntimeConfig.PhysicalPenetrationMax : RuntimeConfig.ElementalPenetrationMax;
            float extraPen = 0f;
            if (hitScopedMods.Count > 0)
            {
                extraPen = ModifierEngine.Aggregate(0f, hitScopedMods, ModifierType.ResistancePenetration, chType.ToString(), "All");
            }
            float pen = Math.Clamp(attacker.GetPenetration(chType) + extraPen, 0f, maxPen);
            float effRes = Math.Clamp(res - pen, capMin, capMax);

            float mitigated = portion * (100f / (100f + effRes));
            if (chType == DamageType.Physical && defender.Armour > 0f)
            {
                float armourDr = DerivedStats.CalculateArmourPhysicalReduction(defender.Armour, attacker.Level);
                mitigated *= 1f - armourDr;
            }
            breakdown[chType] = mitigated;
            totalPostResist += mitigated;

            if (mitigated > highestChannelDamage)
            {
                highestChannelDamage = mitigated;
                primaryType = chType;
            }
        }

        float damage = totalPostResist;

        // 7. Critical Strike BEFORE Block (`11` §4.4, §9 step 8, [X40])
        float extraCritAdded = 0f;
        float extraCritInc = 0f;
        float extraCritMore = 1f;
        float extraCritMult = 0f;
        if (hitScopedMods.Count > 0)
        {
            foreach (var mod in hitScopedMods)
            {
                if (mod.Type == ModifierType.CriticalChance && ModifierEngine.MatchesCategory(mod.AppliesTo, categoryTags))
                {
                    float vPercent = mod.Value <= 1f && mod.Mode == ModifierMode.Added ? mod.Value * 100f : mod.Value;
                    switch (mod.Mode)
                    {
                        case ModifierMode.Added: extraCritAdded += vPercent; break;
                        case ModifierMode.Increased: extraCritInc += mod.Value; break;
                        case ModifierMode.Reduced: extraCritInc -= mod.Value; break;
                        case ModifierMode.More: extraCritMore *= 1f + mod.Value; break;
                        case ModifierMode.Less: extraCritMore *= MathF.Max(0f, 1f - mod.Value); break;
                    }
                }
                else if (mod.Type == ModifierType.CriticalMultiplier && ModifierEngine.MatchesCategory(mod.AppliesTo, categoryTags))
                {
                    extraCritMult += mod.Mode is ModifierMode.Reduced or ModifierMode.Less ? -mod.Value : mod.Value;
                }
            }
        }
        float rawCritChance = Math.Clamp((attacker.CritChance + extraCritAdded) * MathF.Max(0f, 1f + extraCritInc) * extraCritMore, 0f, 100f);
        float effCrit = Math.Clamp(rawCritChance * (1f - Math.Clamp(defender.CritAvoidance, 0f, 1f)), 0f, 100f);
        bool isCrit = effCrit > 0f && rng.NextFloat() * 100f < effCrit;
        float appliedCritMult = 1.0f;
        if (isCrit)
        {
            appliedCritMult = MathF.Max(1.0f, attacker.CritMultiplier + extraCritMult);
            damage *= appliedCritMult;
        }

        // 8. Block (`11` §3.2, D-C15)
        float blockChance = Math.Clamp(defender.BlockChance, 0f, RuntimeConfig.MaxBlockChance);
        float blockRoll = rng.NextFloat() * 100f;
        bool isBlocked = blockChance > 0f && blockRoll < blockChance;
        if (isBlocked)
        {
            float blockEff = Math.Clamp(defender.BlockEffectiveness, 0f, RuntimeConfig.MaxBlockEffectiveness);
            damage *= 1f - (blockEff / 100f);
        }

        return new HitResult
        {
            Type = primaryType,
            BaseDamage = preModifierBase,
            FinalDamage = damage,
            HitConfirmed = true,
            IsCritical = isCrit,
            CriticalMultiplier = appliedCritMult,
            IsBlocked = isBlocked,
            HitChance = hitChance,
            BlockChanceRolled = blockChance,
            ChannelBreakdown = breakdown
        };
    }

    /// <summary>
    /// Computes canonical snapshotted DoT DPS (`11` §6.2.1 & §6.2.2, D-C19, D-C20, T18–T22).
    /// Zero hit-damage double-dipping: hit ailments use pre-modifier HitDamageBase * ailmentFraction.
    /// </summary>
    public static float CalculateDoTDps(
        float baseDpsOrHitBase,
        float ailmentFraction,
        bool isHitAilment,
        DamageType dotDamageType,
        ICombatant attacker,
        ICombatant defender,
        IReadOnlyList<Modifier>? extraModifiers = null,
        ModifierEvalContext? evalContext = null,
        bool sourceHitWasCritical = false,
        SeededRng? critRng = null)
    {
        float startBase = isHitAilment ? baseDpsOrHitBase * ailmentFraction : baseDpsOrHitBase;
        if (startBase <= 0f) return 0f;

        var mods = ModifierEngine.ResolveConditional(attacker.GetActiveModifiers(), evalContext);
        var resolvedExtras = extraModifiers != null ? ModifierEngine.ResolveConditional(extraModifiers, evalContext) : new List<Modifier>();
        mods.AddRange(resolvedExtras);

        string dotTypeName = dotDamageType.ToString();

        // Additive elemental/DoT-type group (DamageMultiplier matching the DoT element or "All") + More/Less factors
        float elemInc = 0f;
        float elemMore = 1f;
        float dotInc = 0f;
        float dotMore = 1f;
        float dotMultSum = 0f;

        foreach (var mod in mods)
        {
            if (mod.Type == ModifierType.DamageMultiplier &&
                (string.Equals(mod.AppliesTo, dotTypeName, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(mod.AppliesTo, "All", StringComparison.OrdinalIgnoreCase)))
            {
                switch (mod.Mode)
                {
                    case ModifierMode.Increased: elemInc += mod.Value; break;
                    case ModifierMode.Reduced: elemInc -= mod.Value; break;
                    case ModifierMode.More: elemMore *= 1f + mod.Value; break;
                    case ModifierMode.Less: elemMore *= MathF.Max(0f, 1f - mod.Value); break;
                }
            }
            else if (mod.Type == ModifierType.DamageOverTime &&
                     (string.Equals(mod.AppliesTo, "All", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(mod.AppliesTo, "Damage", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(mod.AppliesTo, dotTypeName, StringComparison.OrdinalIgnoreCase)))
            {
                switch (mod.Mode)
                {
                    case ModifierMode.Increased: dotInc += mod.Value; break;
                    case ModifierMode.Reduced: dotInc -= mod.Value; break;
                    case ModifierMode.More: dotMore *= 1f + mod.Value; break;
                    case ModifierMode.Less: dotMore *= MathF.Max(0f, 1f - mod.Value); break;
                }
            }
            else if (mod.Type == ModifierType.DamageOverTimeMultiplier &&
                     (string.Equals(mod.AppliesTo, dotTypeName, StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(mod.AppliesTo, "All", StringComparison.OrdinalIgnoreCase)))
            {
                dotMultSum += mod.Mode is ModifierMode.Reduced or ModifierMode.Less ? -mod.Value : mod.Value;
            }
        }

        float elemFactor = MathF.Max(0f, 1f + elemInc) * elemMore;
        float dotGroupFactor = MathF.Max(0f, 1f + dotInc) * dotMore;
        float dotMultFactor = 1f + Math.Clamp(dotMultSum, RuntimeConfig.DoTMultiplierMin, RuntimeConfig.DoTMultiplierMax);

        bool defenderIsPlayer = defender.Kind == CombatantKind.Player;
        float capMin = defenderIsPlayer ? RuntimeConfig.PlayerResistanceMin : RuntimeConfig.EnemyResistanceMin;
        float capMax = defenderIsPlayer ? RuntimeConfig.PlayerResistanceMax : RuntimeConfig.EnemyResistanceMax;
        float res = Math.Clamp(defender.GetResistance(dotDamageType), capMin, capMax);
        float maxPen = dotDamageType == DamageType.Physical ? RuntimeConfig.PhysicalPenetrationMax : RuntimeConfig.ElementalPenetrationMax;
        float pen = Math.Clamp(attacker.GetPenetration(dotDamageType), 0f, maxPen);
        float effRes = Math.Clamp(res - pen, capMin, capMax);

        float critFactor = ResolveDoTCritFactor(attacker, resolvedExtras, sourceHitWasCritical, critRng);
        return startBase * elemFactor * dotGroupFactor * dotMultFactor * critFactor * (100f / (100f + effRes));
    }

    /// <summary>
    /// `KeystoneRule.DoTCanCrit`: a DoT snapshotted from a critical hit (or a successful deterministic crit roll
    /// on <paramref name="critRng"/>) is multiplied by the attacker's critical multiplier. Without the keystone the factor is 1.
    /// </summary>
    public static float ResolveDoTCritFactor(ICombatant attacker, IReadOnlyList<Modifier> skillExtraMods, bool sourceHitWasCritical, SeededRng? critRng)
    {
        if (attacker is not Combatant c || !c.HasKeystone(KeystoneRule.DoTCanCrit)) return 1f;

        bool crit = sourceHitWasCritical;
        if (!crit && critRng != null)
        {
            float chance = Math.Clamp(attacker.CritChance, 0f, 100f);
            crit = chance > 0f && critRng.NextFloat() * 100f < chance;
        }

        if (!crit) return 1f;

        // Derived CritMultiplier already folds in sheet mods (e.g. PNS070B); add skill/support extras like CalculateHit.
        float extraMult = 0f;
        foreach (var mod in skillExtraMods)
        {
            if (mod.Type != ModifierType.CriticalMultiplier) continue;
            extraMult += mod.Mode is ModifierMode.Reduced or ModifierMode.Less ? -mod.Value : mod.Value;
        }

        return MathF.Max(1f, attacker.CritMultiplier + extraMult);
    }

    private static float ApplyMultiplierOnly(float baseVal, IReadOnlyList<Modifier> mods, ReadOnlySpan<string> tags)
    {
        float inc = 0f;
        float red = 0f;
        float more = 1f;
        float less = 1f;

        foreach (var mod in mods)
        {
            if (mod.Type != ModifierType.DamageMultiplier) continue;
            if (!ModifierEngine.MatchesCategory(mod.AppliesTo, tags)) continue;

            switch (mod.Mode)
            {
                case ModifierMode.Increased: inc += mod.Value; break;
                case ModifierMode.Reduced: red += mod.Value; break;
                case ModifierMode.More: more *= 1f + mod.Value; break;
                case ModifierMode.Less: less *= MathF.Max(0f, 1f - mod.Value); break;
            }
        }

        return baseVal * more * less * MathF.Max(0f, 1f + inc - red);
    }

    private static void ApplyConversions(
        Span<float> channels,
        IReadOnlyList<Modifier> mods,
        IReadOnlyList<ModifierEntryOverride>? overrides)
    {
        Span<float> matrix = stackalloc float[36];
        matrix.Clear();

        if (overrides != null)
        {
            foreach (var ov in overrides)
            {
                if ((int)ov.To > (int)ov.From && ov.Ratio > 0f)
                {
                    matrix[(int)ov.From * 6 + (int)ov.To] += ov.Ratio;
                }
            }
        }

        foreach (var mod in mods)
        {
            if (mod.Type != ModifierType.DamageConversion || mod.Value <= 0f) continue;
            var parts = ParseConversionPair(mod.AppliesTo);
            if (parts.Length == 2 &&
                Enum.TryParse<DamageType>(parts[0], true, out var from) &&
                Enum.TryParse<DamageType>(parts[1], true, out var to) &&
                (int)to > (int)from)
            {
                matrix[(int)from * 6 + (int)to] += mod.Value;
            }
        }

        for (int from = 0; from < 5; from++)
        {
            float srcAmount = channels[from];
            if (srcAmount <= 0f) continue;

            float sumRatio = 0f;
            for (int to = from + 1; to < 6; to++)
            {
                sumRatio += MathF.Max(0f, matrix[from * 6 + to]);
            }

            if (sumRatio <= 0f) continue;
            float norm = sumRatio > 1.0f ? 1.0f / sumRatio : 1.0f;

            for (int to = from + 1; to < 6; to++)
            {
                float ratio = matrix[from * 6 + to] * norm;
                if (ratio <= 0f) continue;
                float moved = srcAmount * ratio;
                channels[from] -= moved;
                channels[to] += moved;
            }
        }
    }

    /// <summary>
    /// Parses a conversion key in either "From->To" or "FromTo" form (case-insensitive).
    /// </summary>
    private static string[] ParseConversionPair(string? appliesTo)
    {
        if (string.IsNullOrWhiteSpace(appliesTo)) return [];

        var parts = appliesTo.Split("->", StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 2) return parts;

        int idx = appliesTo.IndexOf("To", StringComparison.OrdinalIgnoreCase);
        if (idx <= 0 || idx + 2 >= appliesTo.Length) return [];
        return [appliesTo[..idx].Trim(), appliesTo[(idx + 2)..].Trim()];
    }

    private static string[] BuildCategoryTags(HitRequest request)
    {
        var tags = new List<string>(request.Tags.Count + 4) { "All" };
        if (request.IsAttack) tags.Add("Attack");
        if (request.IsSpell) tags.Add("Spell");
        if (request.IsArea) tags.Add("Area");
        foreach (var tag in request.Tags)
        {
            if (!tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
            {
                tags.Add(tag);
            }
        }
        return [.. tags];
    }
}

using Rpg.Core.Common;
using Rpg.Core.Modifiers;

namespace Rpg.Core.Items;

public sealed record CraftingActionResult(bool Success, string Message);

/// <summary>
/// Crafting &amp; socket system:
/// - 6 Crafting Currency Orbs (Transmutation, Alteration, Regal, Alchemy, Chaos, Exalted) preserving Ashmarked Relic implicits &amp; attached components.
/// - Component socketing onto matching item slots.
/// - Monster Infrequent (MI) drop assembly combining iconic MI implicits with Rare affixes.
/// </summary>
public static class HybridCraftingAndComponentSystem
{
    public const int MaxRarePrefixes = 3;
    public const int MaxRareSuffixes = 3;

    public static (bool CanApply, string Reason) CanApplyOrb(
        ItemInstance item,
        CurrencyOrbType orb,
        IReadOnlyList<CraftingOrbRuleDef>? rules = null)
    {
        if (item.Rarity == ItemRarity.Unique)
            return (false, "Cannot craft Unique items with crafting currencies.");

        var rule = ResolveRule(orb, rules);
        if (rule == null)
            return (false, "Unsupported crafting currency.");

        if (item.Rarity != rule.RequiredRarity)
            return (false, $"{rule.DisplayName} requires a {rule.RequiredRarity} item.");

        if (rule.AddSingleAffixCount > 0 && !rule.ClearExistingAffixes && rule.ResultRarity == ItemRarity.Rare)
        {
            if (item.Prefixes.Count >= rule.MaxRareAffixesPerSide && item.Suffixes.Count >= rule.MaxRareAffixesPerSide)
                return (false, $"Item already has maximum Rare affixes ({rule.MaxRareAffixesPerSide} Prefixes + {rule.MaxRareAffixesPerSide} Suffixes).");
        }
        return (true, string.Empty);
    }

    public static CraftingActionResult ApplyCurrencyOrb(
        ItemInstance item,
        CurrencyOrbType orb,
        IReadOnlyList<AffixData> affixPool,
        SeededRng rng,
        IReadOnlyList<CraftingOrbRuleDef>? rules = null)
    {
        var (canApply, reason) = CanApplyOrb(item, orb, rules);
        if (!canApply)
            return new CraftingActionResult(false, reason);

        var rule = ResolveRule(orb, rules)!;
        var usedStatGroups = BuildUsedStatGroups(item, affixPool);

        var prevPrefixes = item.Prefixes.ToList();
        var prevSuffixes = item.Suffixes.ToList();
        var prevRarity = item.Rarity;

        if (rule.ClearExistingAffixes)
        {
            item.Prefixes.Clear();
            item.Suffixes.Clear();
            usedStatGroups.Clear();
            item.Rarity = rule.ResultRarity;
            RollMultipleAffixes(item, affixPool, AffixSlotKind.Prefix, rule.TargetPrefixes, rule.MinTier, rule.MaxTier, usedStatGroups, rng);
            RollMultipleAffixes(item, affixPool, AffixSlotKind.Suffix, rule.TargetSuffixes, rule.MinTier, rule.MaxTier, usedStatGroups, rng);
            if (item.Prefixes.Count == 0 && item.Suffixes.Count == 0 && (rule.TargetPrefixes > 0 || rule.TargetSuffixes > 0))
            {
                item.Prefixes.Clear();
                item.Prefixes.AddRange(prevPrefixes);
                item.Suffixes.Clear();
                item.Suffixes.AddRange(prevSuffixes);
                item.Rarity = prevRarity;
                return new CraftingActionResult(false, $"No eligible affixes available for {rule.DisplayName}.");
            }
        }
        else
        {
            item.Rarity = rule.ResultRarity;
            for (int i = 0; i < rule.AddSingleAffixCount; i++)
            {
                if (!TryRollIntoOpenRareSlot(item, affixPool, rule.MinTier, rule.MaxTier, usedStatGroups, rng))
                {
                    item.Prefixes.Clear();
                    item.Prefixes.AddRange(prevPrefixes);
                    item.Suffixes.Clear();
                    item.Suffixes.AddRange(prevSuffixes);
                    item.Rarity = prevRarity;
                    return new CraftingActionResult(false, $"No eligible open affix available for {rule.DisplayName}.");
                }
            }
        }

        if (!rule.PreserveAshmarkedRelic)
        {
            item.IsMonsterInfrequent = false;
            item.MonsterInfrequentId = null;
            item.MonsterInfrequentModifiers.Clear();
        }
        if (!rule.PreserveComponent)
        {
            item.AttachedComponentId = null;
            item.AttachedComponentName = null;
            item.ComponentModifiers.Clear();
        }

        item.DisplayName = BuildDisplayName(item);
        return new CraftingActionResult(true, $"Applied {rule.DisplayName} -> {item.DisplayName} [{item.Rarity}].");
    }

    private static CraftingOrbRuleDef? ResolveRule(CurrencyOrbType orb, IReadOnlyList<CraftingOrbRuleDef>? rules)
        => (rules ?? ItemRulesCatalog.CreateDefault().CraftingRules).FirstOrDefault(r => r.OrbType == orb);

    public static bool CanAttachComponent(ItemInstance item, ItemComponentData component)
    {
        return component.ApplicableSlots.Count == 0 || component.ApplicableSlots.Contains(item.BaseItem.Slot);
    }

    public static CraftingActionResult AttachComponent(ItemInstance item, ItemComponentData component)
    {
        if (!CanAttachComponent(item, component))
            return new CraftingActionResult(false, $"{component.Name} cannot be attached to {item.BaseItem.Slot} items.");

        item.AttachedComponentId = component.Id;
        item.AttachedComponentName = component.Name;
        item.ComponentModifiers.Clear();

        for (int i = 0; i < component.Modifiers.Count; i++)
        {
            item.ComponentModifiers.Add(component.Modifiers[i] with
            {
                Id = $"CMP_{component.Id}_{i}"
            });
        }

        return new CraftingActionResult(true, $"Socketed {component.Name} into {item.DisplayName}.");
    }

    public static ItemInstance CreateMonsterInfrequentItem(
        MonsterInfrequentData mi,
        BaseItemData baseItem,
        int itemLevel,
        IReadOnlyList<AffixData> affixPool,
        SeededRng rng)
    {
        var item = new ItemInstance
        {
            BaseItem = baseItem,
            Rarity = ItemRarity.Rare,
            ItemLevel = Math.Max(1, itemLevel),
            IsMonsterInfrequent = true,
            MonsterInfrequentId = mi.Id,
            FlavorText = mi.FlavorText
        };

        for (int i = 0; i < mi.ImplicitModifiers.Count; i++)
        {
            item.MonsterInfrequentModifiers.Add(mi.ImplicitModifiers[i] with
            {
                Id = $"MI_{mi.Id}_{i}"
            });
        }

        var usedStatGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        RollMultipleAffixes(item, affixPool, AffixSlotKind.Prefix, 2, 1, 2, usedStatGroups, rng);
        RollMultipleAffixes(item, affixPool, AffixSlotKind.Suffix, 2, 1, 2, usedStatGroups, rng);

        item.DisplayName = BuildDisplayName(item, mi.Name);
        return item;
    }

    public static string BuildDisplayName(ItemInstance item, string? miBaseName = null)
    {
        string generated = AffixAndLootGenerator.BuildGeneratedName(item);
        if (!item.IsMonsterInfrequent)
            return generated;

        if (!string.IsNullOrWhiteSpace(miBaseName))
            return $"[MI] {miBaseName} ({generated})";

        return generated.StartsWith("[MI] ", StringComparison.Ordinal) ? generated : $"[MI] {generated}";
    }

    private static HashSet<string> BuildUsedStatGroups(ItemInstance item, IReadOnlyList<AffixData> affixPool)
    {
        var groups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rolled in item.Prefixes.Concat(item.Suffixes))
        {
            var def = affixPool.FirstOrDefault(a => a.Id == rolled.AffixId);
            groups.Add(def != null && !string.IsNullOrWhiteSpace(def.StatGroup) ? def.StatGroup : rolled.AffixId);
        }
        return groups;
    }

    private static bool TryRollIntoOpenRareSlot(
        ItemInstance item,
        IReadOnlyList<AffixData> affixPool,
        int minTierNum,
        int maxTierNum,
        HashSet<string> usedStatGroups,
        SeededRng rng)
    {
        bool canPrefix = item.Prefixes.Count < MaxRarePrefixes;
        bool canSuffix = item.Suffixes.Count < MaxRareSuffixes;
        if (!canPrefix && !canSuffix)
            return false;

        AffixSlotKind primarySlot = (!canSuffix || (canPrefix && rng.NextInt(0, 2) == 0))
            ? AffixSlotKind.Prefix
            : AffixSlotKind.Suffix;

        if (TryRollOneAffix(item, affixPool, primarySlot, minTierNum, maxTierNum, usedStatGroups, rng))
            return true;

        AffixSlotKind secondarySlot = primarySlot == AffixSlotKind.Prefix ? AffixSlotKind.Suffix : AffixSlotKind.Prefix;
        bool canSecondary = secondarySlot == AffixSlotKind.Prefix ? canPrefix : canSuffix;
        return canSecondary && TryRollOneAffix(item, affixPool, secondarySlot, minTierNum, maxTierNum, usedStatGroups, rng);
    }

    private static void RollMultipleAffixes(
        ItemInstance item,
        IReadOnlyList<AffixData> affixPool,
        AffixSlotKind slot,
        int count,
        int minTierNum,
        int maxTierNum,
        HashSet<string> usedStatGroups,
        SeededRng rng)
    {
        for (int i = 0; i < count; i++)
        {
            if (!TryRollOneAffix(item, affixPool, slot, minTierNum, maxTierNum, usedStatGroups, rng))
                break;
        }
    }

    private static bool TryRollOneAffix(
        ItemInstance item,
        IReadOnlyList<AffixData> pool,
        AffixSlotKind slot,
        int minTierNum,
        int maxTierNum,
        HashSet<string> usedStatGroups,
        SeededRng rng)
    {
        var candidates = pool.Where(a =>
            a.Slot == slot &&
            !usedStatGroups.Contains(a.StatGroup) &&
            (a.Tags.Count == 0 || a.Tags.Any(t => item.BaseItem.AffixTags.Contains(t, StringComparer.OrdinalIgnoreCase))))
            .ToList();

        if (candidates.Count == 0)
            candidates = pool.Where(a => a.Slot == slot && !usedStatGroups.Contains(a.StatGroup)).ToList();

        if (candidates.Count == 0)
            return false;

        int totalWeight = candidates.Sum(c => Math.Max(1, c.Weight));
        int roll = rng.NextInt(0, totalWeight);
        AffixData chosen = candidates[0];
        foreach (var c in candidates)
        {
            int w = Math.Max(1, c.Weight);
            if (roll < w) { chosen = c; break; }
            roll -= w;
        }

        var eligibleTier = SelectWeightedTier(chosen, item.ItemLevel, minTierNum, maxTierNum, rng);
        if (eligibleTier == null)
            return false;

        string groupKey = string.IsNullOrWhiteSpace(chosen.StatGroup) ? chosen.Id : chosen.StatGroup;
        usedStatGroups.Add(groupKey);
        AddRolledAffix(item, chosen, eligibleTier, rng);
        return true;
    }

    private static RolledAffixInstance AddRolledAffix(ItemInstance item, AffixData affix, AffixTierData tier, SeededRng rng)
    {
        float rolledVal = MathF.Round(rng.NextRange(tier.Min, tier.Max), 3);
        if (tier.Max >= 2f) rolledVal = MathF.Round(rolledVal);

        var targetList = affix.Slot == AffixSlotKind.Prefix ? item.Prefixes : item.Suffixes;
        var rolled = new RolledAffixInstance(
            affix.Id,
            affix.DisplayName,
            affix.Slot,
            affix.Scope,
            tier.TierNumber,
            affix.ModifierTemplate with
            {
                Id = $"MOD_{affix.Id}_{targetList.Count}",
                Value = rolledVal
            });
        targetList.Add(rolled);
        return rolled;
    }

    // ---------------------------------------------------------------------
    // Weighted tier rolling
    // ---------------------------------------------------------------------

    /// <summary>
    /// Relative weight of a tier for the given item level. Lower-quality tiers (higher TierNumber) carry a larger
    /// base weight; T1/T2 gain weight as the item level exceeds the tier's required item level, so top tiers become
    /// chaseable rather than guaranteed. All values are integers (deterministic, no float drift).
    /// </summary>
    public static int GetTierRollWeight(AffixTierData tier, int itemLevel)
    {
        int overLevel = Math.Max(0, itemLevel - tier.ItemLevel);
        return tier.TierNumber switch
        {
            <= 1 => Math.Max(10, 10 + overLevel),
            2 => 25 + overLevel / 2,
            3 => 45,
            _ => 60
        };
    }

    /// <summary>
    /// Selects a tier inside [minTierNum, maxTierNum] whose required item level is met, using
    /// <see cref="GetTierRollWeight"/> weights drawn from <paramref name="rng"/>. Falls back to the worst tier in the
    /// window (or the worst tier overall) when the item level is too low, consuming no RNG in that case.
    /// </summary>
    public static AffixTierData? SelectWeightedTier(AffixData affix, int itemLevel, int minTierNum, int maxTierNum, SeededRng rng)
    {
        if (affix.Tiers.Count == 0)
            return null;

        var eligible = affix.Tiers
            .Where(t => t.ItemLevel <= itemLevel && t.TierNumber >= minTierNum && t.TierNumber <= maxTierNum)
            .OrderBy(t => t.TierNumber)
            .ToList();

        if (eligible.Count == 0)
        {
            return affix.Tiers.Where(t => t.TierNumber >= minTierNum && t.TierNumber <= maxTierNum).OrderByDescending(t => t.TierNumber).FirstOrDefault()
                ?? affix.Tiers.OrderByDescending(t => t.TierNumber).First();
        }

        if (eligible.Count == 1)
            return eligible[0];

        int total = 0;
        foreach (var t in eligible) total += GetTierRollWeight(t, itemLevel);
        int roll = rng.NextInt(0, total);
        foreach (var t in eligible)
        {
            int w = GetTierRollWeight(t, itemLevel);
            if (roll < w) return t;
            roll -= w;
        }
        return eligible[^1];
    }

    // ---------------------------------------------------------------------
    // Annul / lock-aware reforge / targeted Flame Dust bench
    // ---------------------------------------------------------------------

    /// <summary>
    /// Removes exactly one random unlocked affix. Ashmarked Relic implicits and the socketed component are preserved.
    /// </summary>
    public static AnnulAffixResult AnnulRandomAffix(ItemInstance item, SeededRng rng, bool lockPrefixes = false, bool lockSuffixes = false)
    {
        if (item.Rarity == ItemRarity.Unique)
            return new AnnulAffixResult(false, "Cannot annul affixes on Unique items.", null);

        var candidates = new List<RolledAffixInstance>();
        if (!lockPrefixes) candidates.AddRange(item.Prefixes);
        if (!lockSuffixes) candidates.AddRange(item.Suffixes);

        if (candidates.Count == 0)
            return new AnnulAffixResult(false, "No unlocked affix available to annul.", null);

        var removed = candidates[rng.NextInt(0, candidates.Count)];
        if (removed.Slot == AffixSlotKind.Prefix) item.Prefixes.Remove(removed);
        else item.Suffixes.Remove(removed);

        item.DisplayName = BuildDisplayName(item);
        return new AnnulAffixResult(true, $"Annulled {removed.DisplayName} (T{removed.TierNumber}) from {item.DisplayName}.", removed);
    }

    /// <summary>
    /// Sundering-Ember-style reforge of a Rare item that keeps the locked affix side(s) intact.
    /// Locking both sides is rejected. On failure the item is left unchanged.
    /// </summary>
    public static CraftingActionResult ReforgeRespectingLocks(
        ItemInstance item,
        IReadOnlyList<AffixData> affixPool,
        SeededRng rng,
        bool lockPrefixes = false,
        bool lockSuffixes = false,
        IReadOnlyList<CraftingOrbRuleDef>? rules = null)
    {
        if (lockPrefixes && lockSuffixes)
            return new CraftingActionResult(false, "Cannot reforge with both affix sides locked.");

        var (canApply, reason) = CanApplyOrb(item, CurrencyOrbType.Chaos, rules);
        if (!canApply)
            return new CraftingActionResult(false, reason);

        var rule = ResolveRule(CurrencyOrbType.Chaos, rules)!;
        var prevPrefixes = item.Prefixes.ToList();
        var prevSuffixes = item.Suffixes.ToList();

        if (!lockPrefixes) item.Prefixes.Clear();
        if (!lockSuffixes) item.Suffixes.Clear();
        var usedStatGroups = BuildUsedStatGroups(item, affixPool);

        int rolled = 0;
        if (!lockPrefixes)
        {
            RollMultipleAffixes(item, affixPool, AffixSlotKind.Prefix, rule.TargetPrefixes, rule.MinTier, rule.MaxTier, usedStatGroups, rng);
            rolled += item.Prefixes.Count;
        }
        if (!lockSuffixes)
        {
            RollMultipleAffixes(item, affixPool, AffixSlotKind.Suffix, rule.TargetSuffixes, rule.MinTier, rule.MaxTier, usedStatGroups, rng);
            rolled += item.Suffixes.Count;
        }

        int expected = (lockPrefixes ? 0 : rule.TargetPrefixes) + (lockSuffixes ? 0 : rule.TargetSuffixes);
        if (rolled == 0 && expected > 0)
        {
            item.Prefixes.Clear();
            item.Prefixes.AddRange(prevPrefixes);
            item.Suffixes.Clear();
            item.Suffixes.AddRange(prevSuffixes);
            return new CraftingActionResult(false, $"No eligible affixes available for {rule.DisplayName}.");
        }

        item.DisplayName = BuildDisplayName(item);
        string lockText = lockPrefixes ? " (prefixes locked)" : lockSuffixes ? " (suffixes locked)" : string.Empty;
        return new CraftingActionResult(true, $"Applied {rule.DisplayName}{lockText} -> {item.DisplayName} [{item.Rarity}].");
    }

    /// <summary>
    /// Flame Dust bench: adds the exact chosen affix at <paramref name="targetTier"/> without wiping existing affixes.
    /// The tier must lie within the bench window (T<see cref="TargetedCraftBestTier"/>–T<see cref="TargetedCraftWorstTier"/>)
    /// and its item-level requirement must be met. Dust is debited only on success; on failure neither the item nor
    /// the balance is mutated.
    /// </summary>
    public static TargetedCraftResult CraftTargetedAffix(
        ItemInstance item,
        AffixData affix,
        int targetTier,
        long dustCost,
        ref long flameDustBalance,
        SeededRng rng)
    {
        if (item.Rarity == ItemRarity.Unique)
            return TargetedCraftResult.Fail("Cannot bench-craft Unique items.");
        if (item.Rarity == ItemRarity.Common)
            return TargetedCraftResult.Fail("Bench crafting requires a Magic or Rare item.");
        if (dustCost < 0)
            return TargetedCraftResult.Fail("Dust cost cannot be negative.");
        if (targetTier < TargetedCraftBestTier || targetTier > TargetedCraftWorstTier)
            return TargetedCraftResult.Fail($"Bench can only craft tiers T{TargetedCraftBestTier}-T{TargetedCraftWorstTier}.");

        var tier = affix.Tiers.FirstOrDefault(t => t.TierNumber == targetTier);
        if (tier == null)
            return TargetedCraftResult.Fail($"{affix.DisplayName} has no T{targetTier}.");
        if (tier.ItemLevel > item.ItemLevel)
            return TargetedCraftResult.Fail($"T{targetTier} {affix.DisplayName} requires item level {tier.ItemLevel}.");

        if (affix.Tags.Count > 0 && !affix.Tags.Any(t => item.BaseItem.AffixTags.Contains(t, StringComparer.OrdinalIgnoreCase)))
            return TargetedCraftResult.Fail($"{affix.DisplayName} cannot roll on {item.BaseItem.Slot} items.");

        var sideList = affix.Slot == AffixSlotKind.Prefix ? item.Prefixes : item.Suffixes;
        int sideCap = affix.Slot == AffixSlotKind.Prefix ? MaxRarePrefixes : MaxRareSuffixes;
        if (sideList.Count >= sideCap)
            return TargetedCraftResult.Fail($"No open {affix.Slot} slot.");

        bool alreadyPresent = item.Prefixes.Concat(item.Suffixes).Any(a =>
            string.Equals(a.AffixId, affix.Id, StringComparison.OrdinalIgnoreCase));
        if (alreadyPresent)
            return TargetedCraftResult.Fail($"Item already has a {affix.DisplayName} modifier.");

        if (flameDustBalance < dustCost)
            return TargetedCraftResult.Fail($"Insufficient Flame Dust ({flameDustBalance}/{dustCost}).");

        flameDustBalance -= dustCost;
        var rolled = AddRolledAffix(item, affix, tier, rng);
        item.DisplayName = BuildDisplayName(item);
        return new TargetedCraftResult(true, $"Bench-crafted T{targetTier} {affix.DisplayName} for {dustCost} Flame Dust.", rolled, dustCost);
    }

    public const int TargetedCraftBestTier = 2;
    public const int TargetedCraftWorstTier = 3;
}

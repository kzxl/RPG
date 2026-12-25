namespace Rpg.Core.Items;

public sealed record RarityAffixRuleDef(
    ItemRarity Rarity,
    int Prefixes,
    int Suffixes,
    int MinTier,
    int MaxTier);

public sealed record CraftingOrbRuleDef(
    string CanonicalId,
    CurrencyOrbType OrbType,
    string DisplayName,
    string Description,
    ItemRarity RequiredRarity,
    ItemRarity ResultRarity,
    bool ClearExistingAffixes,
    int TargetPrefixes,
    int TargetSuffixes,
    int AddSingleAffixCount,
    int MinTier,
    int MaxTier,
    int MaxRareAffixesPerSide = 3,
    bool PreserveAshmarkedRelic = true,
    bool PreserveComponent = true);

/// <summary>Affix-side lock state used by lock-aware crafting operations (annul / reforge).</summary>
public readonly record struct CraftingLockFlags(bool PrefixesLocked, bool SuffixesLocked)
{
    public static CraftingLockFlags None => default;
    public int LockedSideCount => (PrefixesLocked ? 1 : 0) + (SuffixesLocked ? 1 : 0);
}

/// <summary>Outcome of annulling a single affix.</summary>
public sealed record AnnulAffixResult(bool Success, string Message, RolledAffixInstance? RemovedAffix);

/// <summary>Outcome of a Flame Dust targeted bench craft. <see cref="DustCharged"/> is 0 on failure.</summary>
public sealed record TargetedCraftResult(bool Success, string Message, RolledAffixInstance? AddedAffix, long DustCharged)
{
    public static TargetedCraftResult Fail(string message) => new(false, message, null, 0L);
}

public sealed record ItemRulesPack(
    IReadOnlyList<RarityAffixRuleDef> RarityRules,
    IReadOnlyList<CraftingOrbRuleDef> CraftingRules);

public static class ItemRulesCatalog
{
    public static ItemRulesPack CreateDefault() => new(
        RarityRules:
        [
            new(ItemRarity.Common, Prefixes: 2, Suffixes: 1, MinTier: 4, MaxTier: 4),
            new(ItemRarity.Magic, Prefixes: 3, Suffixes: 1, MinTier: 3, MaxTier: 4),
            new(ItemRarity.Rare, Prefixes: 2, Suffixes: 2, MinTier: 1, MaxTier: 2)
        ],
        CraftingRules:
        [
            new(FlameCrystalEconomy.IdKindlingMark, CurrencyOrbType.Transmutation, "Kindling Mark",
                "Upgrades Common gear to Magic (1P + 1S affixes, T2-T4).",
                ItemRarity.Common, ItemRarity.Magic, ClearExistingAffixes: true,
                TargetPrefixes: 1, TargetSuffixes: 1, AddSingleAffixCount: 0, MinTier: 2, MaxTier: 4),
            new(FlameCrystalEconomy.IdCinderwakeSpark, CurrencyOrbType.Alteration, "Cinderwake Spark",
                "Reforges all affixes on a Magic item (1P + 1S, T2-T4).",
                ItemRarity.Magic, ItemRarity.Magic, ClearExistingAffixes: true,
                TargetPrefixes: 1, TargetSuffixes: 1, AddSingleAffixCount: 0, MinTier: 2, MaxTier: 4),
            new(FlameCrystalEconomy.IdAshenSeal, CurrencyOrbType.Regal, "Ashen Seal",
                "Upgrades Magic gear to Rare and adds 1 T1-T2 affix.",
                ItemRarity.Magic, ItemRarity.Rare, ClearExistingAffixes: false,
                TargetPrefixes: 0, TargetSuffixes: 0, AddSingleAffixCount: 1, MinTier: 1, MaxTier: 2),
            new(FlameCrystalEconomy.IdFurnaceBloom, CurrencyOrbType.Alchemy, "Furnace Bloom",
                "Upgrades Common gear directly to Rare (2P + 2S, T1-T3).",
                ItemRarity.Common, ItemRarity.Rare, ClearExistingAffixes: true,
                TargetPrefixes: 2, TargetSuffixes: 2, AddSingleAffixCount: 0, MinTier: 1, MaxTier: 3),
            new(FlameCrystalEconomy.IdSunderingEmber, CurrencyOrbType.Chaos, "Sundering Ember",
                "Reforges all Rare affixes (preserves Ashmarked Relic implicits & socketed Component).",
                ItemRarity.Rare, ItemRarity.Rare, ClearExistingAffixes: true,
                TargetPrefixes: 2, TargetSuffixes: 2, AddSingleAffixCount: 0, MinTier: 1, MaxTier: 3),
            new(FlameCrystalEconomy.IdSovereignBrand, CurrencyOrbType.Exalted, "Sovereign Brand",
                "Augments a Rare item with 1 extra T1-T2 affix (up to 3P + 3S).",
                ItemRarity.Rare, ItemRarity.Rare, ClearExistingAffixes: false,
                TargetPrefixes: 0, TargetSuffixes: 0, AddSingleAffixCount: 1, MinTier: 1, MaxTier: 2)
        ]);
}

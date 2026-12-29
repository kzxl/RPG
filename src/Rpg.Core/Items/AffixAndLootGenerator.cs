using Rpg.Core.Common;

namespace Rpg.Core.Items;

/// <summary>
/// Deterministic affix roller, `[D-I01]` rarity count/tier rules, `[D-I02]` name generator,
/// and weighted loot generator incl. boss guarantees `[D-N05]` (`14` §2–§6).
/// </summary>
public static class AffixAndLootGenerator
{
    public static (int Prefixes, int Suffixes, int MinTier, int MaxTier) GetRarityRules(
        ItemRarity rarity,
        IReadOnlyList<RarityAffixRuleDef>? rules = null)
    {
        var match = rules?.FirstOrDefault(r => r.Rarity == rarity);
        if (match != null)
            return (match.Prefixes, match.Suffixes, match.MinTier, match.MaxTier);

        return rarity switch
        {
            ItemRarity.Common => (2, 1, 4, 4), // D-I01: 3 total (2P + 1S), T4
            ItemRarity.Magic => (3, 1, 3, 4),  // D-I01: 4 total (3P + 1S), T3-T4
            ItemRarity.Rare => (2, 2, 1, 2),   // D-I01: 4 total (2P + 2S), T1-T2
            _ => (0, 0, 1, 4)
        };
    }

    public static ItemInstance GenerateItem(
        BaseItemData baseItem,
        ItemRarity rarity,
        int itemLevel,
        IReadOnlyList<AffixData> affixPool,
        SeededRng rng,
        UniqueItemData? uniqueOverride = null)
    {
        if (rarity == ItemRarity.Unique && uniqueOverride != null)
        {
            var uniqueItem = new ItemInstance
            {
                BaseItem = baseItem,
                Rarity = ItemRarity.Unique,
                ItemLevel = itemLevel,
                UniqueId = uniqueOverride.Id,
                DisplayName = Loc.Key(uniqueOverride.Name),
                FlavorText = Loc.Key(uniqueOverride.FlavorText)
            };
            uniqueItem.UniqueModifiers.AddRange(uniqueOverride.UniqueEffects);
            return uniqueItem;
        }

        var item = new ItemInstance
        {
            BaseItem = baseItem,
            Rarity = rarity,
            ItemLevel = itemLevel
        };

        var (reqPrefixes, reqSuffixes, minTierNum, maxTierNum) = GetRarityRules(rarity);
        var usedStatGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        RollAffixSlot(baseItem, itemLevel, affixPool, AffixSlotKind.Prefix, reqPrefixes, minTierNum, maxTierNum, usedStatGroups, rng, item.Prefixes);
        RollAffixSlot(baseItem, itemLevel, affixPool, AffixSlotKind.Suffix, reqSuffixes, minTierNum, maxTierNum, usedStatGroups, rng, item.Suffixes);

        item.DisplayName = BuildGeneratedName(item);
        return item;
    }

    public static (RolledAffixInstance? TopPrefix, RolledAffixInstance? TopSuffix) SelectDisplayNameAffixes(ItemInstance item)
    {
        if (item.Rarity is ItemRarity.Common or ItemRarity.Unique)
            return (null, null);

        var topPrefix = item.Prefixes
            .OrderBy(p => p.TierNumber)
            .ThenBy(p => p.AffixId, StringComparer.Ordinal)
            .FirstOrDefault();

        var topSuffix = item.Suffixes
            .OrderBy(s => s.TierNumber)
            .ThenBy(s => s.AffixId, StringComparer.Ordinal)
            .FirstOrDefault();

        return (topPrefix, topSuffix);
    }

    public static string BuildGeneratedName(ItemInstance item)
    {
        string baseName = Loc.Key(item.BaseItem.Name);
        if (item.Rarity == ItemRarity.Unique && !string.IsNullOrEmpty(item.DisplayName))
            return item.DisplayName;

        // `14` §4 / [D-I02]: Common items show the plain base name; Magic/Rare assemble Highest-Tier Prefix + Base + Highest-Tier Suffix.
        if (item.Rarity == ItemRarity.Common)
            return baseName;

        var (topPrefix, topSuffix) = SelectDisplayNameAffixes(item);

        string pText = topPrefix != null ? Loc.Key(topPrefix.DisplayName) : string.Empty;
        string sText = topSuffix != null ? Loc.Key(topSuffix.DisplayName) : string.Empty;

        return string.Join(' ', new[] { pText, baseName, sText }.Where(x => !string.IsNullOrWhiteSpace(x)));
    }

    public static ItemRarity RollRarity(SeededRng rng, int wCommon = 600, int wMagic = 300, int wRare = 95, int wUnique = 5)
    {
        int total = wCommon + wMagic + wRare + wUnique;
        int roll = rng.NextInt(0, total);
        if (roll < wCommon) return ItemRarity.Common;
        roll -= wCommon;
        if (roll < wMagic) return ItemRarity.Magic;
        roll -= wMagic;
        if (roll < wRare) return ItemRarity.Rare;
        return ItemRarity.Unique;
    }

    public static BossDropBundle GenerateBossDrops(
        string bossId,
        int areaLevel,
        IReadOnlyList<BaseItemData> baseItems,
        IReadOnlyList<AffixData> affixes,
        IReadOnlyList<UniqueItemData> uniques,
        IReadOnlyList<string> gemPoolIds,
        SeededRng rng)
    {
        var items = new List<ItemInstance>();

        // 1 guaranteed Unique (`14` §6.3, `D-N05`, zero currency)
        var uniqueDef = uniques.FirstOrDefault(u => u.DropRestrictionRefId == bossId) ?? uniques.FirstOrDefault();
        if (uniqueDef != null)
        {
            var uBase = baseItems.First(b => b.Id == uniqueDef.BaseItemId);
            items.Add(GenerateItem(uBase, ItemRarity.Unique, Math.Max(areaLevel, uniqueDef.RequiredItemLevel), affixes, rng, uniqueDef));
        }

        // 3 guaranteed Rare items
        for (int i = 0; i < 3; i++)
        {
            var baseDef = baseItems[rng.NextInt(0, baseItems.Count)];
            items.Add(GenerateItem(baseDef, ItemRarity.Rare, Math.Max(1, areaLevel + 2), affixes, rng));
        }

        // 1 guaranteed Skill or Support Gem
        string droppedGemId = gemPoolIds.Count > 0 ? gemPoolIds[rng.NextInt(0, gemPoolIds.Count)] : "SKL001";
        return new BossDropBundle(items, [droppedGemId]);
    }

    public static BaseItemData SelectLevelAppropriateBase(
        IReadOnlyList<BaseItemData> bases,
        int areaLevel,
        SeededRng rng)
    {
        int maxReq = Math.Max(1, areaLevel) + 3;
        var eligible = bases.Where(b => b.RequiredLevel <= maxReq).ToList();
        if (eligible.Count == 0)
        {
            int minReq = bases.Min(b => b.RequiredLevel);
            eligible = bases.Where(b => b.RequiredLevel == minReq).ToList();
        }
        return eligible[rng.NextInt(0, eligible.Count)];
    }

    public static CurrencyOrbType RollCurrencyOrb(SeededRng rng, int endgameTier = 0)
    {
        int tier = Math.Max(0, endgameTier);
        int wTrans = 36;
        int wAlt = 28;
        int wAlch = 16;
        int wRegal = 10;
        int wChaos = 8 + tier * 2;
        int wExalt = 2 + tier;
        int total = wTrans + wAlt + wAlch + wRegal + wChaos + wExalt;
        int roll = rng.NextInt(0, total);
        if (roll < wTrans) return CurrencyOrbType.Transmutation;
        roll -= wTrans;
        if (roll < wAlt) return CurrencyOrbType.Alteration;
        roll -= wAlt;
        if (roll < wAlch) return CurrencyOrbType.Alchemy;
        roll -= wAlch;
        if (roll < wRegal) return CurrencyOrbType.Regal;
        roll -= wRegal;
        if (roll < wChaos) return CurrencyOrbType.Chaos;
        return CurrencyOrbType.Exalted;
    }

    public const int DefaultComponentDropWeight = 20;
    public const int MythicComponentTier = 4;

    /// <summary>Legacy id-only roll (no catalog): uses built-in fallback weights for the starter component ids.</summary>
    public static string? RollComponentId(
        SeededRng rng,
        IReadOnlyList<string> componentIds,
        int areaLevel,
        bool allowMythic)
        => RollComponentId(rng, componentIds, areaLevel, allowMythic, catalog: null);

    /// <summary>
    /// Id-list roll that resolves weights from <paramref name="catalog"/> (<see cref="ItemComponentData.DropWeight"/> /
    /// <see cref="ItemComponentData.MinAreaLevel"/>) when the id is present, otherwise from legacy fallback weights.
    /// </summary>
    public static string? RollComponentId(
        SeededRng rng,
        IReadOnlyList<string> componentIds,
        int areaLevel,
        bool allowMythic,
        IReadOnlyDictionary<string, ItemComponentData>? catalog)
    {
        if (componentIds.Count == 0) return null;

        var weighted = new List<(string Id, int Weight)>(componentIds.Count);
        foreach (var id in componentIds)
        {
            int weight = catalog != null && catalog.TryGetValue(id, out var data)
                ? GetComponentDropWeight(data, areaLevel, allowMythic)
                : GetLegacyComponentDropWeight(id, areaLevel, allowMythic);
            if (weight > 0) weighted.Add((id, weight));
        }

        if (weighted.Count == 0)
            return componentIds[rng.NextInt(0, componentIds.Count)];

        return PickWeighted(rng, weighted);
    }

    /// <summary>
    /// Data-driven component roll over catalog entries. Components whose MinAreaLevel exceeds the area level are excluded,
    /// except mythic-tier components when <paramref name="allowMythic"/> is set. Returns null when nothing is eligible.
    /// </summary>
    public static string? RollComponentId(
        SeededRng rng,
        IReadOnlyList<ItemComponentData> components,
        int areaLevel,
        bool allowMythic)
    {
        if (components.Count == 0) return null;

        var weighted = new List<(string Id, int Weight)>(components.Count);
        foreach (var c in components)
        {
            int weight = GetComponentDropWeight(c, areaLevel, allowMythic);
            if (weight > 0) weighted.Add((c.Id, weight));
        }

        return weighted.Count == 0 ? null : PickWeighted(rng, weighted);
    }

    /// <summary>Effective drop weight (0 = ineligible). Non-positive DropWeight falls back to <see cref="DefaultComponentDropWeight"/>.</summary>
    public static int GetComponentDropWeight(ItemComponentData component, int areaLevel, bool allowMythic)
    {
        bool levelOk = areaLevel >= component.MinAreaLevel || (allowMythic && component.Tier >= MythicComponentTier);
        if (!levelOk) return 0;
        return component.DropWeight > 0 ? component.DropWeight : DefaultComponentDropWeight;
    }

    private static int GetLegacyComponentDropWeight(string id, int areaLevel, bool allowMythic) => id.ToUpperInvariant() switch
    {
        "CMP001" or "CMP002" or "CMP003" or "CMP004" => 75,
        "CMP005" or "CMP006" => 20,
        "CMP007" or "CMP008" => (allowMythic || areaLevel >= 12) ? 5 : 0,
        _ => DefaultComponentDropWeight
    };

    private static string PickWeighted(SeededRng rng, List<(string Id, int Weight)> weighted)
    {
        int total = weighted.Sum(w => w.Weight);
        int roll = rng.NextInt(0, total);
        foreach (var entry in weighted)
        {
            if (roll < entry.Weight) return entry.Id;
            roll -= entry.Weight;
        }
        return weighted[^1].Id;
    }

    private static void RollAffixSlot(
        BaseItemData baseItem,
        int itemLevel,
        IReadOnlyList<AffixData> pool,
        AffixSlotKind slot,
        int count,
        int minTierNum,
        int maxTierNum,
        HashSet<string> usedStatGroups,
        SeededRng rng,
        List<RolledAffixInstance> targetList)
    {
        for (int i = 0; i < count; i++)
        {
            var candidates = pool.Where(a =>
                a.Slot == slot &&
                !usedStatGroups.Contains(a.StatGroup) &&
                (a.Tags.Count == 0 || a.Tags.Any(t => baseItem.AffixTags.Contains(t, StringComparer.OrdinalIgnoreCase))))
                .OrderBy(a => a.Id, StringComparer.Ordinal)
                .ToList();

            if (candidates.Count == 0)
            {
                candidates = pool.Where(a => a.Slot == slot && !usedStatGroups.Contains(a.StatGroup))
                    .OrderBy(a => a.Id, StringComparer.Ordinal)
                    .ToList();
            }
            if (candidates.Count == 0) break;

            int totalWeight = candidates.Sum(c => Math.Max(1, c.Weight));
            int roll = rng.NextInt(0, totalWeight);
            AffixData chosen = candidates[0];
            foreach (var c in candidates)
            {
                int w = Math.Max(1, c.Weight);
                if (roll < w) { chosen = c; break; }
                roll -= w;
            }

            // Pick best eligible tier within rarity window (`14` §3.2 fallback if ilvl < tier req)
            var eligibleTier = chosen.Tiers
                .Where(t => t.ItemLevel <= itemLevel && t.TierNumber >= minTierNum && t.TierNumber <= maxTierNum)
                .OrderBy(t => t.TierNumber)
                .FirstOrDefault()
                ?? chosen.Tiers.Where(t => t.TierNumber >= minTierNum && t.TierNumber <= maxTierNum).OrderByDescending(t => t.TierNumber).FirstOrDefault()
                ?? chosen.Tiers.OrderByDescending(t => t.TierNumber).First();

            float rolledVal = MathF.Round(rng.NextRange(eligibleTier.Min, eligibleTier.Max), 3);
            if (eligibleTier.Max >= 2f) rolledVal = MathF.Round(rolledVal);

            usedStatGroups.Add(chosen.StatGroup);
            targetList.Add(new RolledAffixInstance(
                chosen.Id,
                chosen.DisplayName,
                chosen.Slot,
                chosen.Scope,
                eligibleTier.TierNumber,
                chosen.ModifierTemplate with
                {
                    Id = $"MOD_{chosen.Id}_{targetList.Count}",
                    Value = rolledVal
                }));
        }
    }
}

public sealed record BossDropBundle(IReadOnlyList<ItemInstance> Items, IReadOnlyList<string> DroppedGemIds);

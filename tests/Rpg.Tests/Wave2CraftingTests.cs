using Rpg.Core.Common;
using Rpg.Core.Items;
using Rpg.Core.Modifiers;
using Xunit;

namespace Rpg.Tests;

public sealed class Wave2CraftingTests
{
    private static readonly BaseItemData Base = new()
    {
        Id = "BASE_TEST_HELM",
        Name = "Test Helm",
        Slot = ItemSlot.Helm,
        ItemClass = ItemClass.Helm,
        AffixTags = ["armour"]
    };

    private static AffixData Affix(string id, AffixSlotKind slot, IReadOnlyList<string>? tags = null) => new()
    {
        Id = id,
        Slot = slot,
        DisplayName = id,
        StatGroup = $"GRP_{id}",
        ModifierTemplate = new Modifier { Id = id },
        Tags = tags ?? Array.Empty<string>(),
        Tiers =
        [
            new AffixTierData(60, 40f, 50f, 1),
            new AffixTierData(40, 30f, 39f, 2),
            new AffixTierData(20, 20f, 29f, 3),
            new AffixTierData(1, 10f, 19f, 4)
        ]
    };

    private static List<AffixData> Pool() =>
    [
        Affix("P_A", AffixSlotKind.Prefix), Affix("P_B", AffixSlotKind.Prefix),
        Affix("P_C", AffixSlotKind.Prefix), Affix("P_D", AffixSlotKind.Prefix),
        Affix("S_A", AffixSlotKind.Suffix), Affix("S_B", AffixSlotKind.Suffix),
        Affix("S_C", AffixSlotKind.Suffix), Affix("S_D", AffixSlotKind.Suffix)
    ];

    private static ItemInstance RareItem(int ilvl, ulong seed)
    {
        var item = new ItemInstance { BaseItem = Base, Rarity = ItemRarity.Common, ItemLevel = ilvl };
        var res = HybridCraftingAndComponentSystem.ApplyCurrencyOrb(item, CurrencyOrbType.Alchemy, Pool(), new SeededRng(seed));
        Assert.True(res.Success, res.Message);
        return item;
    }

    // ---- 1. Weighted tier rolling ----

    [Fact]
    public void WeightedTierRolling_ProducesMultipleTiersAtHighItemLevel_AndIsDeterministic()
    {
        var tiers = new HashSet<int>();
        for (ulong seed = 1; seed <= 200; seed++)
        {
            var item = RareItem(70, seed);
            foreach (var a in item.Prefixes.Concat(item.Suffixes))
            {
                Assert.InRange(a.TierNumber, 1, 3);
                tiers.Add(a.TierNumber);
            }
        }
        Assert.Contains(1, tiers);
        Assert.Contains(2, tiers);
        Assert.Contains(3, tiers);

        var a1 = RareItem(70, 42);
        var a2 = RareItem(70, 42);
        Assert.Equal(
            a1.Prefixes.Concat(a1.Suffixes).Select(x => (x.AffixId, x.TierNumber, x.Modifier.Value)),
            a2.Prefixes.Concat(a2.Suffixes).Select(x => (x.AffixId, x.TierNumber, x.Modifier.Value)));
    }

    [Fact]
    public void WeightedTierRolling_FavorsTopTierAtHigherItemLevel()
    {
        var affix = Affix("P_A", AffixSlotKind.Prefix);
        int t1Low = 0, t1High = 0;
        var rngLow = new SeededRng(7);
        var rngHigh = new SeededRng(7);
        for (int i = 0; i < 2000; i++)
        {
            if (HybridCraftingAndComponentSystem.SelectWeightedTier(affix, 60, 1, 3, rngLow)!.TierNumber == 1) t1Low++;
            if (HybridCraftingAndComponentSystem.SelectWeightedTier(affix, 100, 1, 3, rngHigh)!.TierNumber == 1) t1High++;
        }
        Assert.True(t1Low > 0, "T1 must be reachable at ilvl 60.");
        Assert.True(t1Low < 2000, "T1 must not be guaranteed at ilvl 60.");
        Assert.True(t1High > t1Low, $"Expected more T1 at ilvl 100 ({t1High}) than at ilvl 60 ({t1Low}).");

        Assert.Equal(10, HybridCraftingAndComponentSystem.GetTierRollWeight(new AffixTierData(60, 0, 1, 1), 60));
        Assert.Equal(50, HybridCraftingAndComponentSystem.GetTierRollWeight(new AffixTierData(60, 0, 1, 1), 100));
    }

    [Fact]
    public void WeightedTierRolling_BelowRequirement_FallsBackToWorstTierInWindow()
    {
        var affix = Affix("P_A", AffixSlotKind.Prefix);
        var tier = HybridCraftingAndComponentSystem.SelectWeightedTier(affix, 10, 1, 2, new SeededRng(1));
        Assert.Equal(2, tier!.TierNumber);
    }

    // ---- 2. Annul ----

    [Fact]
    public void AnnulRandomAffix_RemovesExactlyOneAffix_PreservingRelicAndComponent()
    {
        var item = RareItem(70, 3);
        item.IsMonsterInfrequent = true;
        item.MonsterInfrequentId = "MI_TEST";
        item.MonsterInfrequentModifiers.Add(new Modifier { Id = "MI_0" });
        item.AttachedComponentId = "CMP_TEST";
        item.ComponentModifiers.Add(new Modifier { Id = "CMP_0" });

        int before = item.Prefixes.Count + item.Suffixes.Count;
        var res = HybridCraftingAndComponentSystem.AnnulRandomAffix(item, new SeededRng(11));

        Assert.True(res.Success, res.Message);
        Assert.NotNull(res.RemovedAffix);
        Assert.Equal(before - 1, item.Prefixes.Count + item.Suffixes.Count);
        Assert.DoesNotContain(res.RemovedAffix, item.Prefixes.Concat(item.Suffixes));
        Assert.Single(item.MonsterInfrequentModifiers);
        Assert.Equal("CMP_TEST", item.AttachedComponentId);
        Assert.Single(item.ComponentModifiers);
    }

    [Fact]
    public void AnnulRandomAffix_RespectsPrefixAndSuffixLocks()
    {
        for (ulong seed = 1; seed <= 30; seed++)
        {
            var item = RareItem(70, seed);
            var prefixes = item.Prefixes.ToList();
            int suffixCount = item.Suffixes.Count;
            var res = HybridCraftingAndComponentSystem.AnnulRandomAffix(item, new SeededRng(seed), lockPrefixes: true);
            Assert.True(res.Success);
            Assert.Equal(AffixSlotKind.Suffix, res.RemovedAffix!.Slot);
            Assert.Equal(prefixes, item.Prefixes);
            Assert.Equal(suffixCount - 1, item.Suffixes.Count);

            var item2 = RareItem(70, seed);
            var suffixes = item2.Suffixes.ToList();
            var res2 = HybridCraftingAndComponentSystem.AnnulRandomAffix(item2, new SeededRng(seed), lockSuffixes: true);
            Assert.True(res2.Success);
            Assert.Equal(AffixSlotKind.Prefix, res2.RemovedAffix!.Slot);
            Assert.Equal(suffixes, item2.Suffixes);
        }

        var locked = RareItem(70, 5);
        int count = locked.Prefixes.Count + locked.Suffixes.Count;
        var fail = HybridCraftingAndComponentSystem.AnnulRandomAffix(locked, new SeededRng(1), lockPrefixes: true, lockSuffixes: true);
        Assert.False(fail.Success);
        Assert.Equal(count, locked.Prefixes.Count + locked.Suffixes.Count);
    }

    [Fact]
    public void ReforgeRespectingLocks_KeepsLockedSide()
    {
        var item = RareItem(70, 9);
        var prefixes = item.Prefixes.ToList();
        var res = HybridCraftingAndComponentSystem.ReforgeRespectingLocks(item, Pool(), new SeededRng(99), lockPrefixes: true);
        Assert.True(res.Success, res.Message);
        Assert.Equal(prefixes, item.Prefixes);
        Assert.Equal(2, item.Suffixes.Count);

        var both = HybridCraftingAndComponentSystem.ReforgeRespectingLocks(item, Pool(), new SeededRng(1), true, true);
        Assert.False(both.Success);
    }

    // ---- 3. Targeted bench + economy ----

    [Fact]
    public void CraftTargetedAffix_AddsExactAffixAndDebitsExactDust()
    {
        var pool = Pool();
        var item = new ItemInstance { BaseItem = Base, Rarity = ItemRarity.Common, ItemLevel = 70 };
        Assert.True(HybridCraftingAndComponentSystem.ApplyCurrencyOrb(item, CurrencyOrbType.Transmutation, pool, new SeededRng(4)).Success);
        var existing = item.Prefixes.Concat(item.Suffixes).ToList();

        var target = Affix("P_TARGET", AffixSlotKind.Prefix, ["armour"]);
        long cost = FlameCrystalEconomy.ComputeTargetedCraftFee(2, item.ItemLevel);
        Assert.Equal(50L * 3 + 69, cost);
        long balance = 1_000;

        var res = HybridCraftingAndComponentSystem.CraftTargetedAffix(item, target, 2, cost, ref balance, new SeededRng(1));

        Assert.True(res.Success, res.Message);
        Assert.Equal(1_000 - cost, balance);
        Assert.Equal(cost, res.DustCharged);
        Assert.Equal("P_TARGET", res.AddedAffix!.AffixId);
        Assert.Equal(2, res.AddedAffix.TierNumber);
        Assert.InRange(res.AddedAffix.Modifier.Value, 30f, 39f);
        Assert.Contains(res.AddedAffix, item.Prefixes);
        Assert.All(existing, a => Assert.Contains(a, item.Prefixes.Concat(item.Suffixes)));
    }

    [Fact]
    public void CraftTargetedAffix_RejectsInsufficientDustAndInvalidTier_WithoutMutation()
    {
        var item = RareItem(70, 12);
        var snapshot = item.Prefixes.Concat(item.Suffixes).ToList();
        var target = Affix("S_TARGET", AffixSlotKind.Suffix);

        long balance = 99;
        var poor = HybridCraftingAndComponentSystem.CraftTargetedAffix(item, target, 3, 100, ref balance, new SeededRng(1));
        Assert.False(poor.Success);
        Assert.Equal(99, balance);
        Assert.Equal(0, poor.DustCharged);
        Assert.Equal(snapshot, item.Prefixes.Concat(item.Suffixes).ToList());

        long rich = 10_000;
        var t1 = HybridCraftingAndComponentSystem.CraftTargetedAffix(item, target, 1, 100, ref rich, new SeededRng(1));
        Assert.False(t1.Success);
        Assert.Equal(10_000, rich);

        var wrongTag = Affix("S_WAND_ONLY", AffixSlotKind.Suffix, ["wand"]);
        var tagFail = HybridCraftingAndComponentSystem.CraftTargetedAffix(item, wrongTag, 2, 100, ref rich, new SeededRng(1));
        Assert.False(tagFail.Success);
        Assert.Equal(10_000, rich);
        Assert.Equal(snapshot, item.Prefixes.Concat(item.Suffixes).ToList());
    }

    [Fact]
    public void FlameCrystalEconomy_LockFeesAreExactIntegers()
    {
        Assert.Equal(0L, FlameCrystalEconomy.ComputeLockCraftFee(false, false));
        Assert.Equal(FlameCrystalEconomy.LockSideFeeDust, FlameCrystalEconomy.ComputeLockCraftFee(true, false));
        Assert.Equal(2 * FlameCrystalEconomy.LockSideFeeDust, FlameCrystalEconomy.ComputeLockCraftFee(new CraftingLockFlags(true, true)));

        long bal = 150;
        Assert.False(FlameCrystalEconomy.TryDebitDust(ref bal, 151));
        Assert.Equal(150, bal);
        Assert.True(FlameCrystalEconomy.TryDebitDust(ref bal, 150));
        Assert.Equal(0, bal);
    }

    // ---- 4. Workbench forge cost ----

    private static ItemComponentData Component(string id, int weight = 20, int minArea = 1, int tier = 1, long forgeCost = 25)
        => new(id, id, [], [], "test", Tier: tier, DropWeight: weight, MinAreaLevel: minArea, ForgeCostDust: forgeCost);

    [Fact]
    public void Workbench_ChargesForgeCostDust_AndRejectsInsufficientDust()
    {
        var comp = Component("CMP_FORGE", forgeCost: 25);
        var ok = ComponentCraftingWorkbench.ForgeComponent(comp, 100);
        Assert.True(ok.Success);
        Assert.Equal(25, ok.DustCharged);
        Assert.Equal(75, ok.RemainingDust);

        var poor = ComponentCraftingWorkbench.ForgeComponent(comp, 24);
        Assert.False(poor.Success);
        Assert.Equal(0, poor.DustCharged);
        Assert.Equal(24, poor.RemainingDust);

        var recipes = new[] { new CraftingRecipeDef("BP_TEST", "CMP_FORGE", ["MAT_A", "MAT_B"]) };
        var comps = new Dictionary<string, ItemComponentData> { ["CMP_FORGE"] = comp };

        var unlocked = new HashSet<string>();
        var paid = ComponentCraftingWorkbench.ExperimentInCrucible(["MAT_A", "MAT_B"], recipes, unlocked, new SeededRng(1), comps, 30, out long charged);
        Assert.Equal(CrucibleOutcomeKind.BlueprintDiscovered, paid.Outcome);
        Assert.Equal(25, charged);
        Assert.Contains("BP_TEST", unlocked);

        var unlocked2 = new HashSet<string>();
        var broke = ComponentCraftingWorkbench.ExperimentInCrucible(["MAT_A", "MAT_B"], recipes, unlocked2, new SeededRng(1), comps, 10, out long charged2);
        Assert.NotEqual(CrucibleOutcomeKind.BlueprintDiscovered, broke.Outcome);
        Assert.Equal(0, charged2);
        Assert.Empty(unlocked2);

        var unlocked3 = new HashSet<string>();
        var free = ComponentCraftingWorkbench.ExperimentInCrucible(["MAT_A", "MAT_B"], recipes, unlocked3, new SeededRng(1), comps, null, out long charged3);
        Assert.Equal(CrucibleOutcomeKind.BlueprintDiscovered, free.Outcome);
        Assert.Equal(0, charged3);
    }

    // ---- 5. Data-driven component roll ----

    [Fact]
    public void RollComponentId_HonorsDropWeightAndMinAreaLevel_Deterministically()
    {
        var comps = new List<ItemComponentData>
        {
            Component("CMP_COMMON", weight: 90),
            Component("CMP_RARE", weight: 10),
            Component("CMP_DEEP", weight: 1000, minArea: 30),
            Component("CMP_MYTHIC", weight: 1000, minArea: 50, tier: 4)
        };

        var counts = new Dictionary<string, int>();
        var rng = new SeededRng(2026);
        for (int i = 0; i < 2000; i++)
        {
            string id = AffixAndLootGenerator.RollComponentId(rng, comps, areaLevel: 10, allowMythic: false)!;
            counts[id] = counts.GetValueOrDefault(id) + 1;
        }
        Assert.False(counts.ContainsKey("CMP_DEEP"));
        Assert.False(counts.ContainsKey("CMP_MYTHIC"));
        Assert.True(counts["CMP_COMMON"] > counts["CMP_RARE"] * 4, $"{counts["CMP_COMMON"]} vs {counts["CMP_RARE"]}");

        var deepRng = new SeededRng(5);
        int deepHits = 0;
        for (int i = 0; i < 500; i++)
            if (AffixAndLootGenerator.RollComponentId(deepRng, comps, areaLevel: 30, allowMythic: false) == "CMP_DEEP") deepHits++;
        Assert.True(deepHits > 400, $"Expected heavy CMP_DEEP weight at area 30, got {deepHits}");

        var mythicRng = new SeededRng(5);
        bool mythicSeen = false;
        for (int i = 0; i < 200; i++)
            mythicSeen |= AffixAndLootGenerator.RollComponentId(mythicRng, comps, areaLevel: 10, allowMythic: true) == "CMP_MYTHIC";
        Assert.True(mythicSeen);

        Assert.Null(AffixAndLootGenerator.RollComponentId(new SeededRng(1), new List<ItemComponentData> { Component("CMP_LOCKED", minArea: 99) }, 1, false));

        var r1 = new SeededRng(77);
        var r2 = new SeededRng(77);
        for (int i = 0; i < 50; i++)
            Assert.Equal(
                AffixAndLootGenerator.RollComponentId(r1, comps, 40, false),
                AffixAndLootGenerator.RollComponentId(r2, comps, 40, false));

        var zeroWeight = Component("CMP_ZERO", weight: 0);
        Assert.Equal(AffixAndLootGenerator.DefaultComponentDropWeight, AffixAndLootGenerator.GetComponentDropWeight(zeroWeight, 1, false));

        var catalog = comps.ToDictionary(c => c.Id);
        var idRng = new SeededRng(3);
        for (int i = 0; i < 300; i++)
        {
            string? id = AffixAndLootGenerator.RollComponentId(idRng, catalog.Keys.ToList(), 10, false, catalog);
            Assert.DoesNotContain(id, new[] { "CMP_DEEP", "CMP_MYTHIC" });
        }
    }
}

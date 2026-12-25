using Rpg.Core.Common;

namespace Rpg.Core.Items;

public enum MaterialFamily { IronShard, AshHide, FallglassDust, VoidEssence }

public sealed record SalvageResult(IReadOnlyDictionary<string, int> YieldedMaterials, int MasteryXpGained, string Summary);

public sealed record CraftingRecipeDef(string BlueprintId, string ResultComponentId, IReadOnlyList<string> RequiredMaterials, int RequiredMasteryRank = 0);

public sealed record ComponentForgeResult(bool Success, string ComponentId, long DustCharged, long RemainingDust, string Message);

public enum CrucibleOutcomeKind { BlueprintDiscovered, PartialClue, ByproductSalvaged }

public sealed record CrucibleResult(CrucibleOutcomeKind Outcome, string? BlueprintId, string? ProducedMaterialOrComponentId, int MatchedMaterials, string Hint);

public sealed class MaterialMasteryTracker
{
    public const int MaxRank = 5;
    public const int XpPerRank = 100;
    private readonly Dictionary<MaterialFamily, int> _xp = [];

    public int GetXp(MaterialFamily family) => _xp.GetValueOrDefault(family);
    public int GetRank(MaterialFamily family) => Math.Clamp(GetXp(family) / XpPerRank, 0, MaxRank);
    public float GetYieldMultiplier(MaterialFamily family) => 1.0f + 0.05f * GetRank(family);

    public int AddXp(MaterialFamily family, int amount)
    {
        if (amount > 0) _xp[family] = GetXp(family) + amount;
        return GetXp(family);
    }

    public Dictionary<string, int> ExportXp() => _xp.ToDictionary(x => x.Key.ToString(), x => x.Value);

    public void RestoreXp(IReadOnlyDictionary<string, int>? xp)
    {
        _xp.Clear();
        if (xp is null) return;
        foreach (var (key, value) in xp)
            if (Enum.TryParse<MaterialFamily>(key, true, out var family)) _xp[family] = Math.Max(0, value);
    }
}

public static class ComponentCraftingWorkbench
{
    public const string ByproductMaterialId = "MAT_ASH_SLAG";

    public static MaterialFamily GetFamilyForSlot(ItemSlot slot) => slot switch
    {
        ItemSlot.MainHand or ItemSlot.OffHand or ItemSlot.Helm => MaterialFamily.IronShard,
        ItemSlot.Chest or ItemSlot.Gloves or ItemSlot.Boots => MaterialFamily.AshHide,
        ItemSlot.Amulet or ItemSlot.RingLeft or ItemSlot.RingRight => MaterialFamily.FallglassDust,
        ItemSlot.Quiver => MaterialFamily.VoidEssence,
        _ => MaterialFamily.IronShard
    };

    public static SalvageResult SalvageItem(ItemInstance item, MaterialMasteryTracker? mastery, SeededRng rng)
    {
        var family = GetFamilyForSlot(item.BaseItem.Slot);
        var (min, max, xp) = item.Rarity switch
        {
            ItemRarity.Common => (1, 2, 10), ItemRarity.Magic => (2, 3, 20),
            ItemRarity.Rare => (3, 5, 40), _ => (5, 8, 80)
        };
        var baseYield = rng.NextInt(min, max + 1);
        var quantity = Math.Max(baseYield, (int)MathF.Round(baseYield * (mastery?.GetYieldMultiplier(family) ?? 1f), MidpointRounding.AwayFromZero));
        var materials = new Dictionary<string, int> { [$"MAT_{family.ToString().ToUpperInvariant()}"] = quantity };
        if ((item.Rarity is ItemRarity.Rare or ItemRarity.Unique) && rng.NextInt(0, 4) == 0)
            materials["MAT_VOIDESSENCE"] = materials.GetValueOrDefault("MAT_VOIDESSENCE") + 1;
        mastery?.AddXp(family, xp);
        return new SalvageResult(materials, xp, $"Salvaged {item.Rarity} item into {quantity} {family} material.");
    }

    public static CrucibleResult ExperimentInCrucible(IReadOnlyList<string> inputMaterials, IReadOnlyList<CraftingRecipeDef> recipes, HashSet<string> unlockedBlueprints, SeededRng rng)
    {
        _ = rng;
        var input = Count(inputMaterials);
        foreach (var recipe in recipes)
        {
            var required = Count(recipe.RequiredMaterials);
            if (input.Count == required.Count && input.All(pair => required.GetValueOrDefault(pair.Key) == pair.Value))
            {
                unlockedBlueprints.Add(recipe.BlueprintId);
                return new CrucibleResult(CrucibleOutcomeKind.BlueprintDiscovered, recipe.BlueprintId, recipe.ResultComponentId, inputMaterials.Count, $"Discovered blueprint {recipe.BlueprintId}.");
            }
        }

        var overlap = recipes.Select(recipe =>
        {
            var required = Count(recipe.RequiredMaterials);
            return input.Sum(pair => Math.Min(pair.Value, required.GetValueOrDefault(pair.Key)));
        }).DefaultIfEmpty(0).Max();
        if (overlap > 0)
            return new CrucibleResult(CrucibleOutcomeKind.PartialClue, null, null, overlap, $"The materials resonate; {overlap} match a known pattern.");
        return new CrucibleResult(CrucibleOutcomeKind.ByproductSalvaged, null, ByproductMaterialId, 0, "The mixture settles into ash slag.");
    }

    /// <summary>
    /// Forges a component, charging its <see cref="ItemComponentData.ForgeCostDust"/>. Fails without charging when
    /// <paramref name="availableDust"/> is below the cost.
    /// </summary>
    public static ComponentForgeResult ForgeComponent(ItemComponentData component, long availableDust)
    {
        long cost = Math.Max(0L, component.ForgeCostDust);
        if (availableDust < cost)
            return new ComponentForgeResult(false, component.Id, 0L, availableDust, $"Insufficient Flame Dust to forge {component.Name} ({availableDust}/{cost}).");
        return new ComponentForgeResult(true, component.Id, cost, availableDust - cost, $"Forged {component.Name} for {cost} Flame Dust.");
    }

    /// <summary>
    /// Crucible experiment that also charges the discovered component's forge cost when a dust balance is supplied.
    /// With <paramref name="availableDust"/> null (or the component unknown) it behaves exactly like the original overload
    /// and charges nothing. When the balance is insufficient the blueprint is NOT unlocked and a
    /// <see cref="CrucibleOutcomeKind.PartialClue"/> result is returned.
    /// </summary>
    public static CrucibleResult ExperimentInCrucible(
        IReadOnlyList<string> inputMaterials,
        IReadOnlyList<CraftingRecipeDef> recipes,
        HashSet<string> unlockedBlueprints,
        SeededRng rng,
        IReadOnlyDictionary<string, ItemComponentData>? components,
        long? availableDust,
        out long dustCharged)
    {
        dustCharged = 0L;
        var snapshot = new HashSet<string>(unlockedBlueprints, unlockedBlueprints.Comparer);
        var result = ExperimentInCrucible(inputMaterials, recipes, unlockedBlueprints, rng);

        if (result.Outcome != CrucibleOutcomeKind.BlueprintDiscovered || availableDust is null || components is null ||
            result.ProducedMaterialOrComponentId is null ||
            !components.TryGetValue(result.ProducedMaterialOrComponentId, out var component))
            return result;

        var forge = ForgeComponent(component, availableDust.Value);
        if (!forge.Success)
        {
            if (result.BlueprintId != null && !snapshot.Contains(result.BlueprintId))
                unlockedBlueprints.Remove(result.BlueprintId);
            return new CrucibleResult(CrucibleOutcomeKind.PartialClue, null, null, result.MatchedMaterials, forge.Message);
        }

        dustCharged = forge.DustCharged;
        return result with { Hint = $"{result.Hint} {forge.Message}" };
    }

    private static Dictionary<string, int> Count(IEnumerable<string> materials)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var material in materials) counts[material] = counts.GetValueOrDefault(material) + 1;
        return counts;
    }
}

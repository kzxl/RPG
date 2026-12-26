using Rpg.Core.Common;
using Rpg.Core.Modifiers;
using Rpg.Core.Stats;

namespace Rpg.Core.Items;

public enum GatheringProfession
{
    Mining = 0,
    Herbalism = 1,
    RelicSalvaging = 2
}

public static class WorldMaterialIds
{
    public const string AshOre = "MAT_ASH_ORE";
    public const string EmberHerb = "MAT_EMBER_HERB";
    public const string FrostCrystal = "MAT_FROST_CRYSTAL";
    public const string RareHeartstone = "MAT_RARE_HEARTSTONE";
    public const string AshIngot = "MAT_ASH_INGOT";
    public const string FrostVial = "MAT_FROST_VIAL";
    public const string AffinitySeal = "CAT_AFFINITY_SEAL";

    public const string ElixirIronskin = "ELX_IRONSKIN";
    public const string ElixirEmberFury = "ELX_EMBER_FURY";
    public const string ElixirWardBreaker = "ELX_WARD_BREAKER";
    public const string ElixirHunterDraught = "ELX_HUNTER_DRAUGHT";

    public const string IronShard = "MAT_IRONSHARD";
    public const string AshHide = "MAT_ASHHIDE";
    public const string FallglassDust = "MAT_FALLGLASSDUST";
    public const string VoidEssence = "MAT_VOIDESSENCE";

    private static readonly Dictionary<string, (string DisplayName, long BaseDustValue)> Catalog =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [AshOre] = ("Ash Iron Ore", 12),
            [EmberHerb] = ("Ember Herb", 12),
            [FrostCrystal] = ("Frost Crystal", 16),
            [RareHeartstone] = ("Heartstone Core", 85),
            [AshIngot] = ("Ash Iron Ingot", 42),
            [FrostVial] = ("Frost Glass Vial", 50),
            [AffinitySeal] = ("Affinity Seal Catalyst", 180),
            [ElixirIronskin] = ("Ironskin Elixir", 95),
            [ElixirEmberFury] = ("Ember Fury Elixir", 70),
            [ElixirWardBreaker] = ("Wardbreaker Elixir", 180),
            [ElixirHunterDraught] = ("Hunter's Draught", 65),
            [IronShard] = ("Iron Shard", 10),
            [AshHide] = ("Ash Hide", 10),
            [FallglassDust] = ("Fallglass Dust", 14),
            [VoidEssence] = ("Void Essence", 45)
        };

    public static bool IsTradeableMaterial(string? id) =>
        !string.IsNullOrWhiteSpace(id) && Catalog.ContainsKey(id);

    public static string GetDisplayName(string id) =>
        Catalog.TryGetValue(id, out var info) ? info.DisplayName : id;

    public static long GetBaseDustValue(string id) =>
        Catalog.TryGetValue(id, out var info) ? info.BaseDustValue : 15;

    public static string ResolvePrimaryMaterial(GatheringProfession profession) => profession switch
    {
        GatheringProfession.Herbalism => EmberHerb,
        GatheringProfession.RelicSalvaging => FrostCrystal,
        _ => AshOre
    };

    public static GatheringProfession ParseProfession(string? category) =>
        Enum.TryParse<GatheringProfession>(category, ignoreCase: true, out var prof)
            ? prof
            : string.Equals(category, "Relic", StringComparison.OrdinalIgnoreCase)
                ? GatheringProfession.RelicSalvaging
                : GatheringProfession.Mining;
}

public static class VigorConstants
{
    public const int MaxVigor = 200;
    public const int NormalGatherCost = 10;
    public const int RareVeinGatherCost = 25;
    public const int KillMonsterRecharge = 2;
    public const int KillEliteRecharge = 6;
    public const int KillBossRecharge = 20;
    public const int QuestCompleteRecharge = 30;
    public const float PassiveRegenIntervalSeconds = 12f;
}

public sealed class GatheringMasteryTracker
{
    public const int MaxRank = 5;
    public const int XpPerRank = 100;
    private readonly Dictionary<GatheringProfession, int> _xp = [];

    public int GetXp(GatheringProfession profession) => _xp.GetValueOrDefault(profession);
    public int GetRank(GatheringProfession profession) => Math.Clamp(GetXp(profession) / XpPerRank, 0, MaxRank);
    public float GetYieldMultiplier(GatheringProfession profession) => 1.0f + 0.10f * GetRank(profession);

    public int AddXp(GatheringProfession profession, int amount)
    {
        if (amount > 0) _xp[profession] = GetXp(profession) + amount;
        return GetXp(profession);
    }

    public Dictionary<string, int> ExportXp() =>
        _xp.ToDictionary(x => x.Key.ToString(), x => x.Value, StringComparer.Ordinal);

    public void RestoreXp(IReadOnlyDictionary<string, int>? xp)
    {
        _xp.Clear();
        if (xp is null) return;
        foreach (var (key, value) in xp)
        {
            if (Enum.TryParse<GatheringProfession>(key, ignoreCase: true, out var prof))
                _xp[prof] = Math.Max(0, value);
        }
    }
}

public sealed record WorldRecipeDef(
    string RecipeId,
    string Name,
    string Category,
    string OutputMaterialId,
    int OutputQuantity,
    long DustCost,
    IReadOnlyDictionary<string, int> Inputs,
    int RequiredGatheringRank = 0);

public static class WorldRecipeCatalog
{
    public static readonly IReadOnlyList<WorldRecipeDef> All =
    [
        new("RCP_SMELT_ASH_INGOT", "Smelt Ash Iron Ingot", "Smelting", WorldMaterialIds.AshIngot, 1, 15,
            new Dictionary<string, int>(StringComparer.Ordinal) { [WorldMaterialIds.AshOre] = 2 }),
        new("RCP_SMELT_FROST_VIAL", "Blow Frost Glass Vial", "Smelting", WorldMaterialIds.FrostVial, 1, 15,
            new Dictionary<string, int>(StringComparer.Ordinal) { [WorldMaterialIds.FrostCrystal] = 2 }),
        new("RCP_BREW_IRONSKIN", "Brew Ironskin Elixir", "Alchemy", WorldMaterialIds.ElixirIronskin, 1, 20,
            new Dictionary<string, int>(StringComparer.Ordinal) { [WorldMaterialIds.EmberHerb] = 2, [WorldMaterialIds.FrostVial] = 1 }),
        new("RCP_BREW_EMBER_FURY", "Brew Ember Fury Elixir", "Alchemy", WorldMaterialIds.ElixirEmberFury, 1, 25,
            new Dictionary<string, int>(StringComparer.Ordinal) { [WorldMaterialIds.EmberHerb] = 2, [WorldMaterialIds.AshOre] = 1 }),
        new("RCP_BREW_WARD_BREAKER", "Brew Wardbreaker Elixir", "Alchemy", WorldMaterialIds.ElixirWardBreaker, 1, 40,
            new Dictionary<string, int>(StringComparer.Ordinal) { [WorldMaterialIds.RareHeartstone] = 1, [WorldMaterialIds.FrostVial] = 1 }),
        new("RCP_BREW_HUNTER_DRAUGHT", "Brew Hunter's Draught", "Alchemy", WorldMaterialIds.ElixirHunterDraught, 1, 20,
            new Dictionary<string, int>(StringComparer.Ordinal) { [WorldMaterialIds.EmberHerb] = 2, [WorldMaterialIds.FallglassDust] = 1 }),
        new("RCP_FORGE_AFFINITY_SEAL", "Forge Affinity Seal", "Catalyst", WorldMaterialIds.AffinitySeal, 1, 50,
            new Dictionary<string, int>(StringComparer.Ordinal)
            {
                [WorldMaterialIds.AshIngot] = 1,
                [WorldMaterialIds.RareHeartstone] = 1,
                [WorldMaterialIds.VoidEssence] = 1
            })
    ];

    public static WorldRecipeDef? Get(string recipeId) =>
        All.FirstOrDefault(r => string.Equals(r.RecipeId, recipeId, StringComparison.OrdinalIgnoreCase));
}

public sealed record ElixirDefinition(
    string ElixirId,
    string Name,
    float DurationSeconds,
    string Summary,
    float GatheringYieldBonus,
    IReadOnlyList<Modifier> Modifiers);

public static class ElixirCatalog
{
    public const float DefaultDurationSeconds = 300f;

    public static readonly IReadOnlyList<ElixirDefinition> All =
    [
        new(
            WorldMaterialIds.ElixirIronskin,
            "Ironskin Elixir",
            DefaultDurationSeconds,
            "+15% All Elemental Resistance, +15% Evasion",
            0f,
            [
                new Modifier { Id = "elx-ironskin-res", Type = ModifierType.AllElementalResistance, Mode = ModifierMode.Added, AppliesTo = "All", Value = 15f },
                new Modifier { Id = "elx-ironskin-eva", Type = ModifierType.Evasion, Mode = ModifierMode.Increased, AppliesTo = "All", Value = 0.15f }
            ]),
        new(
            WorldMaterialIds.ElixirEmberFury,
            "Ember Fury Elixir",
            DefaultDurationSeconds,
            "+12% Damage, +5% Critical Chance",
            0f,
            [
                new Modifier { Id = "elx-ember-dmg", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Increased, AppliesTo = "All", Value = 0.12f },
                new Modifier { Id = "elx-ember-crit", Type = ModifierType.CriticalChance, Mode = ModifierMode.Added, AppliesTo = "All", Value = 5f }
            ]),
        new(
            WorldMaterialIds.ElixirWardBreaker,
            "Wardbreaker Elixir",
            DefaultDurationSeconds,
            "+15% Damage, +10% Resistance Penetration",
            0f,
            [
                new Modifier { Id = "elx-ward-dmg", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Increased, AppliesTo = "All", Value = 0.15f },
                new Modifier { Id = "elx-ward-pen", Type = ModifierType.ResistancePenetration, Mode = ModifierMode.Added, AppliesTo = "All", Value = 10f }
            ]),
        new(
            WorldMaterialIds.ElixirHunterDraught,
            "Hunter's Draught",
            DefaultDurationSeconds,
            "+20% Loot Rarity, +20% Gathering Yield",
            0.20f,
            [
                new Modifier { Id = "elx-hunter-rarity", Type = ModifierType.LootRarity, Mode = ModifierMode.Increased, AppliesTo = "All", Value = 0.20f }
            ])
    ];

    public static ElixirDefinition? Get(string elixirId) =>
        All.FirstOrDefault(e => string.Equals(e.ElixirId, elixirId, StringComparison.OrdinalIgnoreCase));
}

public sealed record TownTradeQuote(
    string TownAreaId,
    string MaterialId,
    string DisplayName,
    string Tag,
    long BuyPriceDust,
    long SellPriceDust,
    long CycleBucket);

/// <summary>
/// Deterministic inter-town supply/demand engine for AR04, AR15, and AR16.
/// Guarantees same-town buyPrice > sellPrice so profit requires trading across towns.
/// </summary>
public static class TownTradeEngine
{
    public const long CycleSeconds = 900; // 15-minute UTC demand cycle

    private static readonly string[] TradedGoods =
    [
        WorldMaterialIds.AshOre,
        WorldMaterialIds.EmberHerb,
        WorldMaterialIds.FrostCrystal,
        WorldMaterialIds.AshIngot,
        WorldMaterialIds.FrostVial,
        WorldMaterialIds.RareHeartstone,
        WorldMaterialIds.ElixirIronskin,
        WorldMaterialIds.ElixirEmberFury,
        WorldMaterialIds.ElixirWardBreaker
    ];

    private static readonly Dictionary<string, (HashSet<string> Surplus, HashSet<string> HighDemand)> TownProfiles =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["AR04"] = (
                [WorldMaterialIds.EmberHerb],
                [WorldMaterialIds.AshIngot, WorldMaterialIds.FrostCrystal]),
            ["AR15"] = (
                [WorldMaterialIds.AshOre],
                [WorldMaterialIds.EmberHerb, WorldMaterialIds.ElixirIronskin, WorldMaterialIds.ElixirEmberFury]),
            ["AR16"] = (
                [WorldMaterialIds.FrostCrystal],
                [WorldMaterialIds.AshIngot, WorldMaterialIds.ElixirWardBreaker, WorldMaterialIds.RareHeartstone])
        };

    public static bool IsTradeTown(string? townAreaId) =>
        !string.IsNullOrWhiteSpace(townAreaId) && TownProfiles.ContainsKey(townAreaId);

    public static long CurrentCycleBucket(DateTimeOffset utcNow) =>
        Math.Max(1, utcNow.ToUnixTimeSeconds() / CycleSeconds);

    public static IReadOnlyList<TownTradeQuote> GetQuotesForTown(string townAreaId, long cycleBucket)
    {
        string normalized = townAreaId.ToUpperInvariant();
        if (!TownProfiles.TryGetValue(normalized, out var profile)) return [];

        ulong seed = (ulong)cycleBucket * 0x9E3779B97F4A7C15UL;
        foreach (char ch in normalized) seed = (seed * 131UL) + ch;
        var rng = new SeededRng(seed == 0 ? 1UL : seed);

        var list = new List<TownTradeQuote>(TradedGoods.Length);
        foreach (string matId in TradedGoods)
        {
            long baseVal = WorldMaterialIds.GetBaseDustValue(matId);
            float jitter = rng.NextRange(-0.05f, 0.05f);
            bool surplus = profile.Surplus.Contains(matId);
            bool demand = profile.HighDemand.Contains(matId);

            string tag = surplus ? "Surplus" : demand ? "HighDemand" : "Standard";
            float buyMult = surplus ? 0.80f : demand ? 1.50f : 1.15f;
            float sellMult = surplus ? 0.60f : demand ? 1.35f : 0.85f;

            long buyPrice = Math.Max(2L, (long)MathF.Round(baseVal * (buyMult + jitter), MidpointRounding.AwayFromZero));
            long sellPrice = Math.Max(1L, (long)MathF.Round(baseVal * (sellMult + jitter * 0.5f), MidpointRounding.AwayFromZero));
            if (sellPrice >= buyPrice) buyPrice = sellPrice + 1;

            list.Add(new TownTradeQuote(
                normalized,
                matId,
                WorldMaterialIds.GetDisplayName(matId),
                tag,
                buyPrice,
                sellPrice,
                cycleBucket));
        }
        return list;
    }
}

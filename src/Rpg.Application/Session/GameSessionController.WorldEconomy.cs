using System.Numerics;
using Rpg.Core.AI;
using Rpg.Core.Items;
using Rpg.Core.Modifiers;
using Rpg.Core.Stats;
using Rpg.Core.World;

namespace Rpg.Application.Session;

public sealed partial class GameSessionController
{
    public int Vigor { get; private set; } = VigorConstants.MaxVigor;
    private float _vigorRegenAccum;
    public GatheringMasteryTracker GatheringMastery { get; } = new();
    public Dictionary<string, float> ActiveElixirs { get; } = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Guid>> _rareVeinGuardianIds = new(StringComparer.Ordinal);

    public void RestoreVigor(int amount)
    {
        if (amount <= 0) return;
        Vigor = Math.Min(VigorConstants.MaxVigor, Vigor + amount);
    }

    public void SetVigorForRestore(int vigor)
    {
        Vigor = Math.Clamp(vigor, 0, VigorConstants.MaxVigor);
    }

    public bool IsRareVeinGuardianActive(string interactiveId)
    {
        if (!_rareVeinGuardianIds.TryGetValue(interactiveId, out var ids) || ids.Count == 0) return false;
        return ActiveMonsters.Any(m => m.Combatant.IsAlive && ids.Contains(m.Combatant.Id));
    }

    public float GetActiveGatheringYieldMultiplier(GatheringProfession profession)
    {
        float mult = GatheringMastery.GetYieldMultiplier(profession);
        foreach (string id in ActiveElixirs.Keys)
        {
            var def = ElixirCatalog.Get(id);
            if (def != null && def.GatheringYieldBonus > 0f) mult += def.GatheringYieldBonus;
        }
        return mult;
    }

    public void SyncElixirModifiers()
    {
        var mods = new List<Modifier>();
        foreach (string id in ActiveElixirs.Keys)
        {
            var def = ElixirCatalog.Get(id);
            if (def != null) mods.AddRange(def.Modifiers);
        }
        Player.SetTemporaryModifiersByPrefix("elx-", mods);
    }

    private void TickWorldEconomy(float dt)
    {
        if (Vigor < VigorConstants.MaxVigor)
        {
            _vigorRegenAccum += dt;
            while (_vigorRegenAccum >= VigorConstants.PassiveRegenIntervalSeconds && Vigor < VigorConstants.MaxVigor)
            {
                _vigorRegenAccum -= VigorConstants.PassiveRegenIntervalSeconds;
                Vigor++;
            }
        }
        else
        {
            _vigorRegenAccum = 0f;
        }

        if (ActiveElixirs.Count == 0) return;
        bool expiredAny = false;
        foreach (string key in ActiveElixirs.Keys.ToList())
        {
            float rem = ActiveElixirs[key] - dt;
            if (rem <= 0f)
            {
                ActiveElixirs.Remove(key);
                expiredAny = true;
            }
            else
            {
                ActiveElixirs[key] = rem;
            }
        }
        if (expiredAny)
        {
            SyncElixirModifiers();
            BumpBuildVersion();
        }
    }

    private bool TryInteractResourceNode(MapInteractiveObject obj)
    {
        if (Vigor < VigorConstants.NormalGatherCost)
        {
            LastStatusToast = $"Need {VigorConstants.NormalGatherCost} Vigor to gather (have {Vigor}). Defeat Frontline foes to recharge.";
            return false;
        }

        Vigor -= VigorConstants.NormalGatherCost;
        obj.IsActivated = true;

        var prof = WorldMaterialIds.ParseProfession(obj.ResourceCategory);
        string matId = WorldMaterialIds.ResolvePrimaryMaterial(prof);
        int tier = Math.Max(1, obj.ResourceTier);
        int baseQty = Rng.NextInt(tier, tier + 2);
        int qty = Math.Max(1, (int)MathF.Round(baseQty * GetActiveGatheringYieldMultiplier(prof), MidpointRounding.AwayFromZero));

        ComponentStash[matId] = ComponentStash.GetValueOrDefault(matId) + qty;
        GatheringMastery.AddXp(prof, 25);
        FlameDustBalance += 5L * tier;
        BumpBuildVersion();
        RecordAudioVfx("SFX_LOOT_DROP");
        LastStatusToast = $"Gathered {qty}x {WorldMaterialIds.GetDisplayName(matId)} (-{VigorConstants.NormalGatherCost} Vigor).";
        return true;
    }

    private bool TryInteractRareResourceVein(MapInteractiveObject obj)
    {
        if (!obj.GuardingWaveSpawned)
        {
            obj.GuardingWaveSpawned = true;
            var monsters = Catalog.GetCombinedMonsters();
            string tmplId = !string.IsNullOrWhiteSpace(obj.GuardianTemplateId) && monsters.ContainsKey(obj.GuardianTemplateId)
                ? obj.GuardianTemplateId
                : monsters.ContainsKey("MON004") ? "MON004" : "MON001";
            var guardTemplate = monsters[tmplId];
            int lvl = Math.Max(1, WorldMap.EffectiveMonsterLevel + 2);
            var mapMods = WorldMap.BuildSummedMonsterModifiers().ToList();
            mapMods.Add(new Modifier
            {
                Id = $"rare-vein-guard-hp-{obj.Id}",
                Type = ModifierType.Health,
                Mode = ModifierMode.More,
                AppliesTo = "All",
                Value = 1.20f
            });

            var rarePack = RareAffixPackRoller.RollPack(Catalog.MonsterModPool, Rng, 2, guardTemplate.Tags, lvl);
            var spawnPos = obj.Position + new Vector2(2.6f, 0.8f);
            if (WorldMap.CurrentMapInstance is { } inst)
                spawnPos = inst.FindNearestWalkablePosition(spawnPos, 4f);

            var guardian = MonsterEntity.CreateScaled(
                guardTemplate, lvl, spawnPos, 9500 + ActiveMonsters.Count, mapMods, rarePack.SelectedMods, MonsterRarity.Rare, rarePack);
            ActiveMonsters.Add(guardian);
            ActiveRarePacks[guardian.Combatant.Id] = rarePack;
            _rareVeinGuardianIds[obj.Id] = [guardian.Combatant.Id];
            RecordAudioVfx("SFX_BOSS_PHASE");
            string name = string.IsNullOrWhiteSpace(obj.GuardianDisplayName) ? "Rare Resource Guardian" : obj.GuardianDisplayName;
            LastStatusToast = $"{name} awakened! Defeat it to claim {obj.DisplayName}.";
            return true;
        }

        if (IsRareVeinGuardianActive(obj.Id))
        {
            LastStatusToast = "Defeat the Rare Resource Guardian before harvesting this vein!";
            return false;
        }

        if (Vigor < VigorConstants.RareVeinGatherCost)
        {
            LastStatusToast = $"Need {VigorConstants.RareVeinGatherCost} Vigor to harvest rare vein (have {Vigor}).";
            return false;
        }

        Vigor -= VigorConstants.RareVeinGatherCost;
        obj.IsActivated = true;
        _rareVeinGuardianIds.Remove(obj.Id);

        var prof = WorldMaterialIds.ParseProfession(obj.ResourceCategory);
        string rawMat = WorldMaterialIds.ResolvePrimaryMaterial(prof);
        int tier = Math.Max(1, obj.ResourceTier);
        int heartQty = Rng.NextInt(1, 3);
        int rawQty = Math.Max(3, (int)MathF.Round(Rng.NextInt(3, 6) * GetActiveGatheringYieldMultiplier(prof), MidpointRounding.AwayFromZero));
        long dust = Rng.NextInt(60, 111) + (tier - 1) * 20L;

        ComponentStash[WorldMaterialIds.RareHeartstone] = ComponentStash.GetValueOrDefault(WorldMaterialIds.RareHeartstone) + heartQty;
        ComponentStash[rawMat] = ComponentStash.GetValueOrDefault(rawMat) + rawQty;
        FlameDustBalance += dust;
        GatheringMastery.AddXp(prof, 60);
        GrantRandomOrbAndComponent(orbCount: 1, componentCount: 0);
        BumpBuildVersion();
        RecordAudioVfx("SFX_LEVEL_UP");
        LastStatusToast = $"Harvested {heartQty}x {WorldMaterialIds.GetDisplayName(WorldMaterialIds.RareHeartstone)}, {rawQty}x {WorldMaterialIds.GetDisplayName(rawMat)}, +{dust} Dust.";
        return true;
    }

    public (bool Success, string Message) TryCraftWorldRecipe(string recipeId)
    {
        var recipe = WorldRecipeCatalog.Get(recipeId);
        if (recipe == null) return (false, $"Unknown recipe '{recipeId}'.");

        if (FlameDustBalance < recipe.DustCost)
            return (false, $"Need {recipe.DustCost} Flame Dust (have {FlameDustBalance}).");

        foreach (var (matId, need) in recipe.Inputs)
        {
            int have = ComponentStash.GetValueOrDefault(matId);
            if (have < need)
                return (false, $"Need {need}x {WorldMaterialIds.GetDisplayName(matId)} (have {have}).");
        }

        FlameDustBalance -= recipe.DustCost;
        foreach (var (matId, need) in recipe.Inputs)
        {
            int next = ComponentStash.GetValueOrDefault(matId) - need;
            if (next <= 0) ComponentStash.Remove(matId);
            else ComponentStash[matId] = next;
        }

        ComponentStash[recipe.OutputMaterialId] = ComponentStash.GetValueOrDefault(recipe.OutputMaterialId) + recipe.OutputQuantity;
        BumpBuildVersion();
        RecordAudioVfx("SFX_EQUIP");
        string msg = $"Crafted {recipe.OutputQuantity}x {WorldMaterialIds.GetDisplayName(recipe.OutputMaterialId)}.";
        LastStatusToast = msg;
        return (true, msg);
    }

    public (bool Success, string Message) TryUseElixir(string elixirId)
    {
        var def = ElixirCatalog.Get(elixirId);
        if (def == null) return (false, $"Unknown elixir '{elixirId}'.");

        int have = ComponentStash.GetValueOrDefault(def.ElixirId);
        if (have <= 0) return (false, $"No {def.Name} remaining in stash.");

        if (have == 1) ComponentStash.Remove(def.ElixirId);
        else ComponentStash[def.ElixirId] = have - 1;

        ActiveElixirs[def.ElixirId] = def.DurationSeconds;
        SyncElixirModifiers();
        BumpBuildVersion();
        RecordAudioVfx("SFX_SKILL_CAST");
        string msg = $"Activated {def.Name} ({def.Summary}) for {def.DurationSeconds:F0}s.";
        LastStatusToast = msg;
        return (true, msg);
    }

    public (bool Success, string Message, long DustDelta) TryTownTrade(
        string townAreaId, string materialId, int quantity, bool isBuy, long cycleBucket)
    {
        if (quantity <= 0 || quantity > 200)
            return (false, "Quantity must be between 1 and 200.", 0L);

        string currentArea = WorldMap.CurrentArea?.Id ?? string.Empty;
        if (!IsTownArea(currentArea) || !string.Equals(currentArea, townAreaId, StringComparison.OrdinalIgnoreCase))
            return (false, $"You must be inside trade town {townAreaId.ToUpperInvariant()} to trade there.", 0L);

        var quotes = TownTradeEngine.GetQuotesForTown(townAreaId, cycleBucket);
        var quote = quotes.FirstOrDefault(q => string.Equals(q.MaterialId, materialId, StringComparison.OrdinalIgnoreCase));
        if (quote == null)
            return (false, $"Material '{materialId}' is not traded at {townAreaId.ToUpperInvariant()}.", 0L);

        if (isBuy)
        {
            long totalCost = quote.BuyPriceDust * quantity;
            if (FlameDustBalance < totalCost)
                return (false, $"Need {totalCost} Flame Dust (have {FlameDustBalance}).", 0L);

            FlameDustBalance -= totalCost;
            ComponentStash[quote.MaterialId] = ComponentStash.GetValueOrDefault(quote.MaterialId) + quantity;
            BumpBuildVersion();
            RecordAudioVfx("SFX_LOOT_PICKUP");
            string msg = $"Bought {quantity}x {quote.DisplayName} for {totalCost} Flame Dust at {quote.TownAreaId}.";
            LastStatusToast = msg;
            return (true, msg, -totalCost);
        }

        int have = ComponentStash.GetValueOrDefault(quote.MaterialId);
        if (have < quantity)
            return (false, $"Need {quantity}x {quote.DisplayName} (have {have}).", 0L);

        long payout = quote.SellPriceDust * quantity;
        if (have == quantity) ComponentStash.Remove(quote.MaterialId);
        else ComponentStash[quote.MaterialId] = have - quantity;

        FlameDustBalance += payout;
        BumpBuildVersion();
        RecordAudioVfx("SFX_LOOT_PICKUP");
        string sellMsg = $"Sold {quantity}x {quote.DisplayName} for {payout} Flame Dust at {quote.TownAreaId}.";
        LastStatusToast = sellMsg;
        return (true, sellMsg, payout);
    }

    public bool TryDebitFlameDust(long amount)
    {
        if (amount <= 0) return true;
        if (FlameDustBalance < amount) return false;
        FlameDustBalance -= amount;
        BumpBuildVersion();
        return true;
    }

    public void CreditFlameDust(long amount)
    {
        if (amount <= 0) return;
        FlameDustBalance += amount;
        BumpBuildVersion();
    }

    public bool TryDebitComponent(string materialId, int quantity)
    {
        if (quantity <= 0) return true;
        int have = ComponentStash.GetValueOrDefault(materialId);
        if (have < quantity) return false;
        if (have == quantity) ComponentStash.Remove(materialId);
        else ComponentStash[materialId] = have - quantity;
        BumpBuildVersion();
        return true;
    }

    public void CreditComponent(string materialId, int quantity)
    {
        if (quantity <= 0 || string.IsNullOrWhiteSpace(materialId)) return;
        ComponentStash[materialId] = ComponentStash.GetValueOrDefault(materialId) + quantity;
        BumpBuildVersion();
    }
}

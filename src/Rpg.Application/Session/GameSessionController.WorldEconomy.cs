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

    private bool TryInteractResourceNode(
        MapInteractiveObject obj,
        out InteractivePersonalCredit? personalCredit,
        bool applyPersonalCredit = true,
        int? availableVigor = null)
    {
        personalCredit = null;
        int effectiveVigor = availableVigor ?? Vigor;
        if (effectiveVigor < VigorConstants.NormalGatherCost)
        {
            SetStatusToast(
                $"Need {VigorConstants.NormalGatherCost} Vigor to gather (have {effectiveVigor}). Defeat Frontline foes to recharge.",
                new Rpg.Application.Contracts.StatusToastDto("toast.gather.need_vigor", [new(VigorConstants.NormalGatherCost.ToString()), new(effectiveVigor.ToString())]));
            return false;
        }

        obj.IsActivated = true;

        var prof = WorldMaterialIds.ParseProfession(obj.ResourceCategory);
        string matId = WorldMaterialIds.ResolvePrimaryMaterial(prof);
        string matKey = $"loc.mat.{matId.ToLowerInvariant()}.name";
        string matName = WorldMaterialIds.GetDisplayName(matId);
        int tier = Math.Max(1, obj.ResourceTier);
        int baseQty = Rng.NextInt(tier, tier + 2);
        int qty = Math.Max(1, (int)MathF.Round(baseQty * GetActiveGatheringYieldMultiplier(prof), MidpointRounding.AwayFromZero));

        string toastText = $"Gathered {qty}x {matName} (-{VigorConstants.NormalGatherCost} Vigor).";
        var toastDto = new Rpg.Application.Contracts.StatusToastDto(
            "toast.gather.gathered",
            [new(qty.ToString()), new(matName, matKey), new(VigorConstants.NormalGatherCost.ToString())]);
        personalCredit = new InteractivePersonalCredit(
            InteractiveCreditKind.ResourceNode,
            obj.Id,
            FlameDust: 5 * tier,
            MaterialId: matId,
            Toast: toastText,
            ToastStructured: toastDto,
            VigorCost: VigorConstants.NormalGatherCost,
            MaterialQty: qty,
            Profession: prof,
            GatheringXp: 25);

        if (applyPersonalCredit)
            ApplyInteractivePersonalCredit(personalCredit, toastText, toastDto);
        else
        {
            RecordAudioVfx("SFX_LOOT_DROP");
            SetStatusToast(toastText, toastDto);
        }
        return true;
    }

    private bool TryInteractRareResourceVein(
        MapInteractiveObject obj,
        out InteractivePersonalCredit? personalCredit,
        bool applyPersonalCredit = true,
        int? availableVigor = null)
    {
        personalCredit = null;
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
            string guardKey = name switch
            {
                "Rimevein Sentinel" => "loc.world.guardian_rimevein",
                "Cinderhoard Ravager" => "loc.world.guardian_cinderhoard",
                "Veinwarden Colossus" => "loc.world.guardian_veinwarden",
                _ => "loc.world.guardian_rare_resource"
            };
            SetStatusToast(
                $"{name} awakened! Defeat it to claim {obj.DisplayName}.",
                new Rpg.Application.Contracts.StatusToastDto("toast.gather.guardian_awakened", [new(name, guardKey), new(obj.DisplayName)]));
            return true;
        }

        if (IsRareVeinGuardianActive(obj.Id))
        {
            SetStatusToast(
                "Defeat the Rare Resource Guardian before harvesting this vein!",
                new Rpg.Application.Contracts.StatusToastDto("toast.gather.defeat_guardian_first"));
            return false;
        }

        int effectiveVigor = availableVigor ?? Vigor;
        if (effectiveVigor < VigorConstants.RareVeinGatherCost)
        {
            SetStatusToast(
                $"Need {VigorConstants.RareVeinGatherCost} Vigor to harvest rare vein (have {effectiveVigor}).",
                new Rpg.Application.Contracts.StatusToastDto("toast.gather.need_vigor_rare", [new(VigorConstants.RareVeinGatherCost.ToString()), new(effectiveVigor.ToString())]));
            return false;
        }

        obj.IsActivated = true;
        _rareVeinGuardianIds.Remove(obj.Id);

        var prof = WorldMaterialIds.ParseProfession(obj.ResourceCategory);
        string rawMat = WorldMaterialIds.ResolvePrimaryMaterial(prof);
        string rawKey = $"loc.mat.{rawMat.ToLowerInvariant()}.name";
        string rawName = WorldMaterialIds.GetDisplayName(rawMat);
        string heartKey = $"loc.mat.{WorldMaterialIds.RareHeartstone.ToLowerInvariant()}.name";
        string heartName = WorldMaterialIds.GetDisplayName(WorldMaterialIds.RareHeartstone);
        int tier = Math.Max(1, obj.ResourceTier);
        int heartQty = Rng.NextInt(1, 3);
        int rawQty = Math.Max(3, (int)MathF.Round(Rng.NextInt(3, 6) * GetActiveGatheringYieldMultiplier(prof), MidpointRounding.AwayFromZero));
        long dust = Rng.NextInt(60, 111) + (tier - 1) * 20L;

        string harvestToast = $"Harvested {heartQty}x {heartName}, {rawQty}x {rawName}, +{dust} Dust.";
        var harvestDto = new Rpg.Application.Contracts.StatusToastDto(
            "toast.gather.harvested_rare",
            [new(heartQty.ToString()), new(heartName, heartKey), new(rawQty.ToString()), new(rawName, rawKey), new(dust.ToString())]);
        personalCredit = new InteractivePersonalCredit(
            InteractiveCreditKind.RareResourceVein,
            obj.Id,
            FlameDust: (int)Math.Min(int.MaxValue, dust),
            MaterialId: WorldMaterialIds.RareHeartstone,
            OrbCount: 1,
            ComponentCount: 0,
            Toast: harvestToast,
            ToastStructured: harvestDto,
            VigorCost: VigorConstants.RareVeinGatherCost,
            MaterialQty: heartQty,
            SecondaryMaterialId: rawMat,
            SecondaryMaterialQty: rawQty,
            Profession: prof,
            GatheringXp: 60);

        if (applyPersonalCredit)
            ApplyInteractivePersonalCredit(personalCredit, harvestToast, harvestDto);
        else
        {
            RecordAudioVfx("SFX_LEVEL_UP");
            SetStatusToast(harvestToast, harvestDto);
        }
        return true;
    }

    public (bool Success, string Message) TryCraftWorldRecipe(string recipeId)
    {
        var r = TryCraftWorldRecipeDetailed(recipeId);
        return (r.Success, r.Message);
    }

    public (bool Success, string Message, Rpg.Application.Contracts.StatusToastDto Structured) TryCraftWorldRecipeDetailed(string recipeId)
    {
        var recipe = WorldRecipeCatalog.Get(recipeId);
        if (recipe == null)
            return (false, $"Unknown recipe '{recipeId}'.", new("err.world_craft.unknown_recipe", [new(recipeId)]));

        if (FlameDustBalance < recipe.DustCost)
            return (false, $"Need {recipe.DustCost} Flame Dust (have {FlameDustBalance}).",
                new("err.world_craft.insufficient_dust", [new(recipe.DustCost.ToString()), new(FlameDustBalance.ToString())]));

        foreach (var (matId, need) in recipe.Inputs)
        {
            int have = ComponentStash.GetValueOrDefault(matId);
            if (have < need)
            {
                string matDisplay = WorldMaterialIds.GetDisplayName(matId);
                string matKey = $"loc.mat.{matId.ToLowerInvariant()}.name";
                return (false, $"Need {need}x {matDisplay} (have {have}).",
                    new("err.world_craft.insufficient_material", [new(need.ToString()), new(matDisplay, matKey), new(have.ToString())]));
            }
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
        string outDisplay = WorldMaterialIds.GetDisplayName(recipe.OutputMaterialId);
        string outKey = $"loc.mat.{recipe.OutputMaterialId.ToLowerInvariant()}.name";
        string msg = $"Crafted {recipe.OutputQuantity}x {outDisplay}.";
        var dto = new Rpg.Application.Contracts.StatusToastDto("toast.world_craft.crafted", [new(recipe.OutputQuantity.ToString()), new(outDisplay, outKey)]);
        SetStatusToast(msg, dto);
        return (true, msg, dto);
    }

    public (bool Success, string Message) TryUseElixir(string elixirId)
    {
        var r = TryUseElixirDetailed(elixirId);
        return (r.Success, r.Message);
    }

    public (bool Success, string Message, Rpg.Application.Contracts.StatusToastDto Structured) TryUseElixirDetailed(string elixirId)
    {
        var def = ElixirCatalog.Get(elixirId);
        if (def == null)
            return (false, $"Unknown elixir '{elixirId}'.", new("err.elixir.unknown", [new(elixirId)]));

        string elxKey = $"loc.mat.{def.ElixirId.ToLowerInvariant()}.name";
        int have = ComponentStash.GetValueOrDefault(def.ElixirId);
        if (have <= 0)
            return (false, $"No {def.Name} remaining in stash.", new("err.elixir.none_in_stash", [new(def.Name, elxKey)]));

        if (have == 1) ComponentStash.Remove(def.ElixirId);
        else ComponentStash[def.ElixirId] = have - 1;

        ActiveElixirs[def.ElixirId] = def.DurationSeconds;
        SyncElixirModifiers();
        BumpBuildVersion();
        RecordAudioVfx("SFX_SKILL_CAST");
        string msg = $"Activated {def.Name} ({def.Summary}) for {def.DurationSeconds:F0}s.";
        var dto = new Rpg.Application.Contracts.StatusToastDto("toast.elixir.activated", [new(def.Name, elxKey), new($"{def.DurationSeconds:F0}")]);
        SetStatusToast(msg, dto);
        return (true, msg, dto);
    }

    public (bool Success, string Message, long DustDelta) TryTownTrade(
        string townAreaId, string materialId, int quantity, bool isBuy, long cycleBucket)
    {
        var r = TryTownTradeDetailed(townAreaId, materialId, quantity, isBuy, cycleBucket);
        return (r.Success, r.Message, r.DustDelta);
    }

    public (bool Success, string Message, long DustDelta, Rpg.Application.Contracts.StatusToastDto Structured) TryTownTradeDetailed(
        string townAreaId, string materialId, int quantity, bool isBuy, long cycleBucket)
    {
        if (quantity <= 0 || quantity > 200)
            return (false, "Quantity must be between 1 and 200.", 0L, new("err.town_trade.invalid_quantity"));

        string normTown = (townAreaId ?? string.Empty).Trim().ToUpperInvariant();
        string? townKey = Catalog.Maps.TryGetValue(normTown, out var tm) ? tm.Name : null;
        string townDisplay = townKey != null ? Rpg.Core.Common.Loc.Key(townKey) : normTown;

        string currentArea = WorldMap.CurrentArea?.Id ?? string.Empty;
        if (!IsTownArea(currentArea) || !string.Equals(currentArea, townAreaId, StringComparison.OrdinalIgnoreCase))
            return (false, $"You must be inside trade town {normTown} to trade there.", 0L,
                new("err.town_trade.wrong_town", [new(townDisplay, townKey)]));

        var quotes = TownTradeEngine.GetQuotesForTown(normTown, cycleBucket);
        var quote = quotes.FirstOrDefault(q => string.Equals(q.MaterialId, materialId, StringComparison.OrdinalIgnoreCase));
        if (quote == null)
            return (false, $"Material '{materialId}' is not traded at {normTown}.", 0L,
                new("err.town_trade.not_traded", [new(materialId), new(townDisplay, townKey)]));

        string matKey = $"loc.mat.{quote.MaterialId.ToLowerInvariant()}.name";
        if (isBuy)
        {
            long totalCost = quote.BuyPriceDust * quantity;
            if (FlameDustBalance < totalCost)
                return (false, $"Need {totalCost} Flame Dust (have {FlameDustBalance}).", 0L,
                    new("err.world_craft.insufficient_dust", [new(totalCost.ToString()), new(FlameDustBalance.ToString())]));

            FlameDustBalance -= totalCost;
            ComponentStash[quote.MaterialId] = ComponentStash.GetValueOrDefault(quote.MaterialId) + quantity;
            BumpBuildVersion();
            RecordAudioVfx("SFX_LOOT_PICKUP");
            string msg = $"Bought {quantity}x {quote.DisplayName} for {totalCost} Flame Dust at {quote.TownAreaId}.";
            var dto = new Rpg.Application.Contracts.StatusToastDto(
                "toast.town_trade.bought",
                [new(quantity.ToString()), new(quote.DisplayName, matKey), new(totalCost.ToString()), new(townDisplay, townKey)]);
            SetStatusToast(msg, dto);
            return (true, msg, -totalCost, dto);
        }

        int have = ComponentStash.GetValueOrDefault(quote.MaterialId);
        if (have < quantity)
            return (false, $"Need {quantity}x {quote.DisplayName} (have {have}).", 0L,
                new("err.world_craft.insufficient_material", [new(quantity.ToString()), new(quote.DisplayName, matKey), new(have.ToString())]));

        long payout = quote.SellPriceDust * quantity;
        if (have == quantity) ComponentStash.Remove(quote.MaterialId);
        else ComponentStash[quote.MaterialId] = have - quantity;

        FlameDustBalance += payout;
        BumpBuildVersion();
        RecordAudioVfx("SFX_LOOT_PICKUP");
        string sellMsg = $"Sold {quantity}x {quote.DisplayName} for {payout} Flame Dust at {quote.TownAreaId}.";
        var sellDto = new Rpg.Application.Contracts.StatusToastDto(
            "toast.town_trade.sold",
            [new(quantity.ToString()), new(quote.DisplayName, matKey), new(payout.ToString()), new(townDisplay, townKey)]);
        SetStatusToast(sellMsg, sellDto);
        return (true, sellMsg, payout, sellDto);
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

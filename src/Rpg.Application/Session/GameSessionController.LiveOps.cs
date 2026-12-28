using Rpg.Content;
using Rpg.Core.AI;
using Rpg.Core.Events;
using Rpg.Core.Items;
using Rpg.Core.Modifiers;
using Rpg.Core.Progression;
using Rpg.Core.Stats;
using Rpg.Core.World;

namespace Rpg.Application.Session;

/// <summary>
/// Wave 2 LiveOps modifiers and G1-G5 gameplay system wiring kept decoupled from core determinism.
/// When no server LiveEvent provider is attached, all multipliers resolve to 1.0f.
/// </summary>
public sealed partial class GameSessionController
{
    private static readonly string[] SpireAreaPool = ["AR09", "AR10", "AR11", "AR12", "AR13", "AR14"];

    public Func<float>? XpEventMultiplierResolver { get; set; }
    public Func<float>? ComponentDropMultiplierResolver { get; set; }

    public BestiaryMasteryTracker BestiaryMastery { get; } = new();
    public MaterialMasteryTracker MaterialMastery { get; } = new();
    public HashSet<string> UnlockedCraftingBlueprints { get; } = new(StringComparer.Ordinal);
    public EndlessSpireRunState SpireRun { get; } = new();
    public SpireFloorConfig? ActiveSpireFloor { get; private set; }
    public bool IsCurrentSpireFloorCleared { get; private set; }
    public BossEncounterChoreographer? ActiveBossChoreographer { get; private set; }
    public Dictionary<Guid, RareAffixRollResult> ActiveRarePacks { get; } = [];

    private IDisposable? _bestiarySubscription;
    private readonly HashSet<Guid> _announcedBossAggroIds = [];
    private readonly HashSet<Guid> _transitionAddIds = [];
    private readonly HashSet<Guid> _enragedBossIds = [];

    private void AttachWave2Systems()
    {
        _bestiarySubscription?.Dispose();
        _bestiarySubscription = BestiaryMastery.AttachToEventBus(Events);
    }

    public float GetEffectiveXpMultiplier()
    {
        float raw = XpEventMultiplierResolver?.Invoke() ?? 1f;
        return float.IsFinite(raw) ? Math.Clamp(raw, 1f, 5f) : 1f;
    }

    public float GetEffectiveComponentDropMultiplier()
    {
        float raw = ComponentDropMultiplierResolver?.Invoke() ?? 1f;
        return float.IsFinite(raw) ? Math.Clamp(raw, 1f, 5f) : 1f;
    }

    public long GrantXpWithEventBonus(long baseXp)
    {
        if (baseXp <= 0) return 0;
        long scaled = Math.Max(1L, (long)Math.Round(baseXp * GetEffectiveXpMultiplier(), MidpointRounding.AwayFromZero));
        Progression.GrantExperience(scaled, Player, Events);
        return scaled;
    }

    public int ScaleComponentDropCount(int baseCount)
    {
        if (baseCount <= 0) return 0;
        float mult = GetEffectiveComponentDropMultiplier();
        int guaranteed = (int)MathF.Floor(baseCount * mult);
        float remainder = (baseCount * mult) - guaranteed;
        if (remainder > 0.001f && Rng.NextFloat() < remainder)
        {
            guaranteed++;
        }
        return Math.Max(baseCount, guaranteed);
    }

    /// <summary>G1: Rolls and attaches a telegraphed rare affix pack aura onto an elite/rare monster.</summary>
    public RareAffixRollResult? RollRareAffixPack(MonsterEntity monster, int maxMods = 2)
    {
        if (monster.Rarity != MonsterRarity.Rare && monster.Template.Kind is not (Rpg.Core.Stats.CombatantKind.EliteMonster or Rpg.Core.Stats.CombatantKind.Boss))
            return null;

        var result = RareAffixPackRoller.RollPack(Catalog.MonsterModPool, Rng, maxMods);
        monster.RarePack = result;
        ActiveRarePacks[monster.Combatant.Id] = result;

        foreach (var aura in result.Pack.PackAuraModifiers)
        {
            monster.Combatant.AddTemporaryModifier(aura);
        }
        foreach (var mod in result.SelectedMods)
        {
            foreach (var m in mod.Modifiers)
            {
                monster.Combatant.AddTemporaryModifier(m);
            }
        }
        monster.Combatant.RecomputeStats(preserveRatios: true);
        string packName = Rpg.Core.Common.Loc.Key(result.Pack.NameKey);
        SetStatusToast(
            $"Rare Pack: {packName}",
            new Rpg.Application.Contracts.StatusToastDto("toast.combat.rare_pack", [new(packName, result.Pack.NameKey)]));
        return result;
    }

    /// <summary>G2: Lazily initializes and advances the deterministic boss encounter choreographer using catalog data.</summary>
    public IReadOnlyList<BossTransitionAction> TickBossChoreography(MonsterEntity boss, float dt, int aliveTransitionAdds)
    {
        if (ActiveBossChoreographer == null)
        {
            var enc = Catalog.BossEncounters.Values.FirstOrDefault(e =>
                e.BossMonsterId.Equals(boss.Template.Id, StringComparison.OrdinalIgnoreCase));
            ActiveBossChoreographer = enc != null
                ? new BossEncounterChoreographer(enc.PhaseScripts, enc.EnrageSeconds)
                : new BossEncounterChoreographer();
        }
        float ratio = boss.Combatant.MaxHealth <= 0f ? 0f : boss.Combatant.Health / boss.Combatant.MaxHealth;
        var actions = ActiveBossChoreographer.Tick(ratio, dt, aliveTransitionAdds);
        foreach (var action in actions)
        {
            if (action.Kind == BossTransitionActionKind.EmitTelegraph)
            {
                string? refKey = null;
                string refLabel = action.RefId;
                if (Catalog.Hazards.TryGetValue(action.RefId, out var hzDef))
                {
                    refKey = hzDef.Name;
                    refLabel = Rpg.Core.Common.Loc.Key(hzDef.Name);
                }
                else if (Catalog.Skills.TryGetValue(action.RefId, out var skDef))
                {
                    refKey = skDef.Name;
                    refLabel = Rpg.Core.Common.Loc.Key(skDef.Name);
                }
                SetStatusToast(
                    $"Boss Phase {action.Phase} telegraph: {refLabel}",
                    new Rpg.Application.Contracts.StatusToastDto("toast.boss.telegraph", [new(action.Phase.ToString()), new(refLabel, refKey)]));
            }
            else if (action.Kind == BossTransitionActionKind.OpenVulnerableWindow)
            {
                SetStatusToast(
                    $"Boss vulnerable ({action.DurationSeconds:F0}s)",
                    new Rpg.Application.Contracts.StatusToastDto("toast.boss.vulnerable", [new($"{action.DurationSeconds:F0}")]));
            }
            else if (action.Kind == BossTransitionActionKind.TriggerEnrage)
            {
                SetStatusToast(
                    "Boss enraged!",
                    new Rpg.Application.Contracts.StatusToastDto("toast.boss.enraged"));
            }
        }
        return actions;
    }

    /// <summary>G4: Salvages an inventory item into crafting materials and advances Material Mastery.</summary>
    public SalvageResult? SalvageInventoryItem(Guid itemInstanceId)
    {
        var item = Inventory.Items.FirstOrDefault(p => p.Item.InstanceId == itemInstanceId)?.Item
            ?? Inventory.OverflowItems.FirstOrDefault(o => o.InstanceId == itemInstanceId);
        if (item == null)
        {
            SetStatusToast(
                "Item not found in satchel.",
                new Rpg.Application.Contracts.StatusToastDto("toast.item.not_in_satchel"));
            return null;
        }

        Inventory.RemoveItem(itemInstanceId);
        var result = ComponentCraftingWorkbench.SalvageItem(item, MaterialMastery, Rng);
        foreach (var (materialId, qty) in result.YieldedMaterials)
        {
            ComponentStash[materialId] = ComponentStash.GetValueOrDefault(materialId, 0) + qty;
        }
        BumpBuildVersion();
        RecordAudioVfx("SFX_EQUIP");
        var family = ComponentCraftingWorkbench.GetFamilyForSlot(item.BaseItem.Slot);
        string famKey = ResolveMaterialFamilyKey(family);
        string famName = Rpg.Core.Common.Loc.Key(famKey);
        int mainQty = result.YieldedMaterials.GetValueOrDefault($"MAT_{family.ToString().ToUpperInvariant()}", 1);
        string rarityStr = item.Rarity.ToString();
        SetStatusToast(
            result.Summary,
            new Rpg.Application.Contracts.StatusToastDto(
                "toast.crucible.salvaged",
                [new(rarityStr, $"toast.rarity.{rarityStr.ToLowerInvariant()}"), new(mainQty.ToString()), new(famName, famKey)]));
        return result;
    }

    /// <summary>G4: Experiments with stashed materials in the crafting crucible.</summary>
    public CrucibleResult ExperimentInCrucible(IReadOnlyList<string> inputMaterials, IReadOnlyList<CraftingRecipeDef> recipes)
    {
        var requiredCounts = inputMaterials
            .GroupBy(m => m, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        foreach (var (matId, needed) in requiredCounts)
        {
            if (ComponentStash.GetValueOrDefault(matId, 0) < needed)
            {
                var (matName, matKey) = ResolveStashRewardLabelAndKey(matId);
                SetStatusToast(
                    $"Insufficient material: {matName}",
                    new Rpg.Application.Contracts.StatusToastDto("toast.crucible.insufficient_material", [new(matName, string.IsNullOrEmpty(matKey) ? null : matKey)]));
                return new CrucibleResult(CrucibleOutcomeKind.ByproductSalvaged, null, null, 0, LastStatusToast);
            }
        }

        foreach (var (matId, needed) in requiredCounts)
        {
            ComponentStash[matId] = Math.Max(0, ComponentStash.GetValueOrDefault(matId, 0) - needed);
        }

        var result = ComponentCraftingWorkbench.ExperimentInCrucible(inputMaterials, recipes, UnlockedCraftingBlueprints, Rng);
        if (!string.IsNullOrEmpty(result.ProducedMaterialOrComponentId) && result.Outcome != CrucibleOutcomeKind.BlueprintDiscovered)
        {
            ComponentStash[result.ProducedMaterialOrComponentId] = ComponentStash.GetValueOrDefault(result.ProducedMaterialOrComponentId, 0) + 1;
        }
        BumpBuildVersion();
        Rpg.Application.Contracts.StatusToastDto expToast = result.Outcome switch
        {
            CrucibleOutcomeKind.BlueprintDiscovered when !string.IsNullOrEmpty(result.ProducedMaterialOrComponentId) =>
                BuildBlueprintDiscoveredToast(result.ProducedMaterialOrComponentId),
            CrucibleOutcomeKind.PartialClue =>
                new("toast.crucible.partial_clue", [new(result.MatchedMaterials.ToString())]),
            _ => new("toast.crucible.byproduct")
        };
        SetStatusToast(result.Hint, expToast);
        return result;
    }

    private Rpg.Application.Contracts.StatusToastDto BuildBlueprintDiscoveredToast(string producedId)
    {
        var (compName, compKey) = ResolveStashRewardLabelAndKey(producedId);
        return new("toast.crucible.discovered", [new(compName, string.IsNullOrEmpty(compKey) ? null : compKey)]);
    }

    /// <summary>G4: Experiments with stashed materials against canonical CrucibleRecipeCatalog.</summary>
    public CrucibleResult ExperimentInCrucible(IReadOnlyList<string> inputMaterials)
    {
        var result = ExperimentInCrucible(inputMaterials, CrucibleRecipeCatalog.AllRecipes);
        if (result.Outcome == CrucibleOutcomeKind.BlueprintDiscovered &&
            !string.IsNullOrEmpty(result.BlueprintId) &&
            !string.IsNullOrEmpty(result.ProducedMaterialOrComponentId))
        {
            ComponentStash[result.ProducedMaterialOrComponentId] = ComponentStash.GetValueOrDefault(result.ProducedMaterialOrComponentId, 0) + 1;
            var recipe = CrucibleRecipeCatalog.FindByBlueprintId(result.BlueprintId);
            var family = recipe != null ? CrucibleRecipeCatalog.GetPrimaryFamily(recipe) : MaterialFamily.IronShard;
            MaterialMastery.AddXp(family, 15);
            Events.Publish(new CombatEvent(CombatEventKind.ItemCrafted, Player.Id, Guid.Empty, RefId: result.BlueprintId));
            foreach (var grant in Quests.RecordProgress(QuestObjectiveKind.CraftItem, result.BlueprintId, 1, playerLevel: Progression.Level))
                ApplyQuestRewards(grant);
            BumpBuildVersion();
            RecordAudioVfx("SFX_LEVEL_UP");
            var (compName, compKey) = ResolveStashRewardLabelAndKey(result.ProducedMaterialOrComponentId);
            SetStatusToast(
                $"Discovered blueprint for {compName}! +1 {compName}",
                new Rpg.Application.Contracts.StatusToastDto("toast.crucible.discovered_plus", [new(compName, string.IsNullOrEmpty(compKey) ? null : compKey)]));
        }
        else if (result.Outcome == CrucibleOutcomeKind.PartialClue)
        {
            RecordAudioVfx("SFX_EQUIP");
        }
        return result;
    }

    /// <summary>G4: Crafts a component from an unlocked Ash Crucible blueprint if Material Mastery rank meets requirement.</summary>
    public CraftingActionResult CraftKnownBlueprint(string blueprintId)
    {
        var recipe = CrucibleRecipeCatalog.FindByBlueprintId(blueprintId);
        if (recipe == null)
        {
            SetStatusToast(
                "Unknown blueprint.",
                new Rpg.Application.Contracts.StatusToastDto("toast.crucible.unknown_blueprint"));
            return new CraftingActionResult(false, LastStatusToast);
        }
        var (targetCompName, targetCompKey) = ResolveStashRewardLabelAndKey(recipe.ResultComponentId);
        if (!UnlockedCraftingBlueprints.Contains(recipe.BlueprintId))
        {
            SetStatusToast(
                $"Blueprint for {targetCompName} is not unlocked yet.",
                new Rpg.Application.Contracts.StatusToastDto("toast.crucible.blueprint_locked", [new(targetCompName, string.IsNullOrEmpty(targetCompKey) ? null : targetCompKey)]));
            return new CraftingActionResult(false, LastStatusToast);
        }

        var family = CrucibleRecipeCatalog.GetPrimaryFamily(recipe);
        if (MaterialMastery.GetRank(family) < recipe.RequiredMasteryRank)
        {
            string famKey = ResolveMaterialFamilyKey(family);
            string famName = Rpg.Core.Common.Loc.Key(famKey);
            SetStatusToast(
                $"Requires {famName} Mastery Rank {recipe.RequiredMasteryRank}.",
                new Rpg.Application.Contracts.StatusToastDto("toast.crucible.mastery_required", [new(famName, famKey), new(recipe.RequiredMasteryRank.ToString())]));
            return new CraftingActionResult(false, LastStatusToast);
        }

        var requiredCounts = recipe.RequiredMaterials
            .GroupBy(m => m, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        foreach (var (matId, needed) in requiredCounts)
        {
            if (ComponentStash.GetValueOrDefault(matId, 0) < needed)
            {
                var (matName, matKey) = ResolveStashRewardLabelAndKey(matId);
                SetStatusToast(
                    $"Insufficient material: {matName} ({needed} needed).",
                    new Rpg.Application.Contracts.StatusToastDto("toast.crucible.insufficient_material_count", [new(matName, string.IsNullOrEmpty(matKey) ? null : matKey), new(needed.ToString())]));
                return new CraftingActionResult(false, LastStatusToast);
            }
        }

        foreach (var (matId, needed) in requiredCounts)
        {
            ComponentStash[matId] = Math.Max(0, ComponentStash.GetValueOrDefault(matId, 0) - needed);
        }

        ComponentStash[recipe.ResultComponentId] = ComponentStash.GetValueOrDefault(recipe.ResultComponentId, 0) + 1;
        MaterialMastery.AddXp(family, 25);
        Events.Publish(new CombatEvent(CombatEventKind.ItemCrafted, Player.Id, Guid.Empty, RefId: recipe.ResultComponentId));
        foreach (var grant in Quests.RecordProgress(QuestObjectiveKind.CraftItem, recipe.ResultComponentId, 1, playerLevel: Progression.Level))
            ApplyQuestRewards(grant);
        BumpBuildVersion();
        RecordAudioVfx("SFX_EQUIP");
        SetStatusToast(
            $"Forged +1 {targetCompName}.",
            new Rpg.Application.Contracts.StatusToastDto("toast.crucible.forged", [new(targetCompName, string.IsNullOrEmpty(targetCompKey) ? null : targetCompKey)]));
        return new CraftingActionResult(true, LastStatusToast);
    }

    private void SetSpireFloorToast(SpireFloorConfig floor)
    {
        if (floor.IsBossMilestone && !string.IsNullOrEmpty(floor.MilestoneBossId))
        {
            string bossKey = Catalog.Monsters.TryGetValue(floor.MilestoneBossId, out var bDef)
                ? bDef.Name
                : $"loc.mon.{floor.MilestoneBossId.ToLowerInvariant()}.name";
            string bossName = Rpg.Core.Common.Loc.Key(bossKey);
            SetStatusToast(
                $"Spire Floor {floor.FloorNumber} — Milestone Boss {bossName}",
                new Rpg.Application.Contracts.StatusToastDto("toast.spire.floor_boss", [new(floor.FloorNumber.ToString()), new(bossName, bossKey)]));
        }
        else
        {
            SetStatusToast(
                $"Spire Floor {floor.FloorNumber} (Lv.{floor.EffectiveMonsterLevel})",
                new Rpg.Application.Contracts.StatusToastDto("toast.spire.floor", [new(floor.FloorNumber.ToString()), new(floor.EffectiveMonsterLevel.ToString())]));
        }
    }

    /// <summary>G5: Starts or advances the Endless Spire run deterministically using the run seed.</summary>
    public SpireFloorConfig StartOrAdvanceSpireFloor(ulong? runSeed = null)
    {
        if (!SpireRun.IsActive)
        {
            SpireRun.StartRun(runSeed ?? (Rng.NextUInt64() ^ 0x517CC1B727220A95UL), startFloor: 1);
        }
        var floor = EndlessSpireEngine.GenerateFloor(SpireRun.RunSeed, SpireRun.CurrentFloor);
        SetSpireFloorToast(floor);
        return floor;
    }

    /// <summary>G5: Enters a live zero-fee Endless Spire floor mapped onto AR09-AR14 deterministically.</summary>
    public SpireFloorConfig EnterEndlessSpireFloor(bool advanceNext = false, ulong? runSeed = null)
    {
        if (!SpireRun.IsActive)
        {
            SpireRun.StartRun(runSeed ?? (Rng.NextUInt64() ^ 0x517CC1B727220A95UL), startFloor: 1);
        }
        else if (advanceNext && IsCurrentSpireFloorCleared)
        {
            SpireRun.CompleteCurrentFloor();
        }

        var floor = EndlessSpireEngine.GenerateFloor(SpireRun.RunSeed, SpireRun.CurrentFloor);
        string areaId = SpireAreaPool[(int)(floor.FloorSeed % (ulong)SpireAreaPool.Length)];
        int visualTier = Math.Clamp(1 + (floor.FloorNumber - 1) / 5, 1, 4);
        EnterArea(areaId, visualTier, forcePrivateInstance: true, preserveSpireRun: true);
        ActiveSpireFloor = floor;
        IsCurrentSpireFloorCleared = false;

        if (!floor.IsBossMilestone)
        {
            ActiveMonsters.RemoveAll(m => m.Template.Kind == CombatantKind.Boss);
        }
        else if (!string.IsNullOrEmpty(floor.MilestoneBossId))
        {
            ActiveMonsters.RemoveAll(m => m.Template.Kind == CombatantKind.Boss &&
                !m.Template.Id.Equals(floor.MilestoneBossId, StringComparison.OrdinalIgnoreCase));
        }

        foreach (var m in ActiveMonsters)
        {
            ApplySpireScaling(m, floor);
        }

        if (floor.IsBossMilestone && !string.IsNullOrEmpty(floor.MilestoneBossId) &&
            !ActiveMonsters.Any(m => m.Template.Id.Equals(floor.MilestoneBossId, StringComparison.OrdinalIgnoreCase)))
        {
            var monsters = Catalog.GetCombinedMonsters();
            if (monsters.TryGetValue(floor.MilestoneBossId, out var bossTemplate))
            {
                var spawnPos = Player.Position + new System.Numerics.Vector2(10f, 0f);
                spawnPos = ResolveMapMovement(Player.Position, spawnPos);
                var boss = MonsterEntity.CreateScaled(bossTemplate, floor.EffectiveMonsterLevel, spawnPos, 9500 + floor.FloorNumber, WorldMap.BuildSummedMonsterModifiers());
                ApplySpireScaling(boss, floor);
                ActiveMonsters.Add(boss);
            }
        }

        SetSpireFloorToast(floor);
        return floor;
    }

    private static void ApplySpireScaling(MonsterEntity monster, SpireFloorConfig floor)
    {
        monster.Combatant.Level = floor.EffectiveMonsterLevel;
        if (floor.HpMultiplier > 1.001f)
        {
            monster.Combatant.AddTemporaryModifier(new Modifier
            {
                Id = "SPIRE_HP",
                Type = ModifierType.Health,
                Mode = ModifierMode.More,
                Value = floor.HpMultiplier - 1f
            });
        }
        if (floor.DamageMultiplier > 1.001f)
        {
            monster.Combatant.AddTemporaryModifier(new Modifier
            {
                Id = "SPIRE_DMG",
                Type = ModifierType.DamageMultiplier,
                Mode = ModifierMode.More,
                Value = floor.DamageMultiplier - 1f
            });
        }
        monster.Combatant.RecomputeStats(preserveRatios: false);
        monster.Combatant.RestoreFullResources();
    }

    private void CheckAndCompleteSpireFloorIfCleared()
    {
        if (ActiveSpireFloor is not { } floor || IsCurrentSpireFloorCleared) return;
        if (ActiveMonsters.Any(m => m.Combatant.IsAlive)) return;

        IsCurrentSpireFloorCleared = true;
        SpireRun.RestoreHighestFloor(floor.FloorNumber);
        int compRewards = ScaleComponentDropCount(floor.RewardComponentCount);
        var compKeys = Catalog.Components.Keys.ToList();
        for (int i = 0; i < compRewards && compKeys.Count > 0; i++)
        {
            string cid = compKeys[Rng.NextInt(0, compKeys.Count)];
            ComponentStash[cid] = ComponentStash.GetValueOrDefault(cid, 0) + 1;
        }
        ComponentStash["MAT_IRONSHARD"] = ComponentStash.GetValueOrDefault("MAT_IRONSHARD", 0) + 1;
        ComponentStash["MAT_FALLGLASSDUST"] = ComponentStash.GetValueOrDefault("MAT_FALLGLASSDUST", 0) + 1;
        if (floor.IsBossMilestone)
        {
            ComponentStash["MAT_VOIDESSENCE"] = ComponentStash.GetValueOrDefault("MAT_VOIDESSENCE", 0) + 2;
        }
        if (floor.FloorNumber >= 5)
        {
            foreach (var grant in Quests.RecordProgress(QuestObjectiveKind.InteractProp, "SPIRE_FLOOR_5", 1, playerLevel: Progression.Level))
                ApplyQuestRewards(grant);
        }

        BumpBuildVersion();
        RecordAudioVfx("SFX_LEVEL_UP");
        SetStatusToast(
            $"Cleared Spire Floor {floor.FloorNumber}! Rewards granted ({compRewards} components).",
            new Rpg.Application.Contracts.StatusToastDto("toast.spire.cleared_rewards", [new(floor.FloorNumber.ToString()), new(compRewards.ToString())]));
    }

    public int CompleteCurrentSpireFloor()
    {
        if (!SpireRun.IsActive) return SpireRun.HighestFloorCleared;
        int cleared = SpireRun.CurrentFloor;
        SpireRun.CompleteCurrentFloor();
        SetStatusToast(
            $"Cleared Spire Floor {cleared} (Best: {SpireRun.HighestFloorCleared})",
            new Rpg.Application.Contracts.StatusToastDto("toast.spire.cleared_best", [new(cleared.ToString()), new(SpireRun.HighestFloorCleared.ToString())]));
        return SpireRun.HighestFloorCleared;
    }

    public void AbandonSpireRun()
    {
        SpireRun.AbandonRun();
        ActiveSpireFloor = null;
        IsCurrentSpireFloorCleared = false;
        SetStatusToast(
            $"Exited Endless Spire (Best: {SpireRun.HighestFloorCleared})",
            new Rpg.Application.Contracts.StatusToastDto("toast.spire.exited", [new(SpireRun.HighestFloorCleared.ToString())]));
    }

    public void AbandonSpireAndReturnToHub()
    {
        AbandonSpireRun();
        string town = ResolveTownForArea(WorldMap.CurrentArea?.Id);
        if (!UnlockedWaypointIds.Contains(town)) town = "AR04";
        EnterArea(town, Math.Max(1, WorldMap.CurrentEndgameTier));
    }

    private void AnnounceBossAggro(MonsterEntity boss)
    {
        if (!_announcedBossAggroIds.Add(boss.Combatant.Id)) return;
        foreach (var lore in Catalog.LoreEntries.Values)
        {
            if (lore.UnlockEvent == "BossAggro" && lore.UnlockRefId.Equals(boss.Template.Id, StringComparison.OrdinalIgnoreCase))
            {
                UnlockedLoreIds.Add(lore.Id);
                if (!string.IsNullOrEmpty(lore.IntroKey))
                {
                    SetStatusToast(
                        Rpg.Core.Common.Loc.Key(lore.IntroKey),
                        new Rpg.Application.Contracts.StatusToastDto(lore.IntroKey));
                }
            }
        }
    }
}

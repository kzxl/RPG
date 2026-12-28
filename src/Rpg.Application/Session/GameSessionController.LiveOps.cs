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
    public Func<float>? SpireSurgeBonusResolver { get; set; }
    public Func<float>? BossInvasionModifierResolver { get; set; }

    public const float MaxSpireSurgeBonus = 2f;
    public const float MaxBossInvasionModifier = 3f;
    public const float InvasionBossLifetimeSeconds = 120f;
    public const float InvasionBossRespawnCooldownSeconds = 180f;
    public const long InvasionBossBaseFlameDust = 150;
    private const float InvasionRoamRadiusMeters = 10f;
    private const float InvasionRoamSpeedMeters = 1.5f;
    private const float InvasionSpawnDistanceMeters = 14f;

    /// <summary>Outcome of the last cleared Endless Spire floor, including any SpireSurge scaling.</summary>
    public sealed record SpireFloorRewardSummary(int FloorNumber, float SurgeBonus, int ComponentCount, int IronShard, int FallglassDust, int VoidEssence);

    /// <summary>SpireSurge bonus captured when the current spire floor was entered (stable for the whole floor).</summary>
    public float ActiveSpireSurgeBonus { get; private set; }
    /// <summary>Map-modifier count requested for the current spire floor (floor count + 1 while a surge is active).</summary>
    public int ActiveSpireMapModifierCount { get; private set; }
    public MapLayoutKey? ActiveSpireLayoutOverride { get; private set; }
    public string? ActiveSpireBiomeOverride { get; private set; }
    public SpireFloorRewardSummary? LastSpireRewardSummary { get; private set; }

    public MonsterEntity? ActiveInvasionBoss { get; private set; }
    public float InvasionBossRemainingSeconds { get; private set; }
    public long ActiveInvasionBossFlameDustReward { get; private set; }
    public float InvasionCooldownRemainingSeconds { get; private set; }
    private System.Numerics.Vector2 _invasionRoamAnchor;
    private int _invasionRoamWaypoint;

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

    /// <summary>Wires every LiveEvent resolver from a server provider in one call (null detaches them).</summary>
    public void AttachLiveEventProvider(Rpg.Application.Modules.ILiveEventModifierProvider? provider)
    {
        XpEventMultiplierResolver = provider is null ? null : provider.GetXpMultiplier;
        ComponentDropMultiplierResolver = provider is null ? null : provider.GetComponentDropMultiplier;
        SpireSurgeBonusResolver = provider is null ? null : provider.GetSpireSurgeBonus;
        BossInvasionModifierResolver = provider is null ? null : provider.GetBossInvasionModifier;
    }

    public float GetEffectiveSpireSurgeBonus()
    {
        float raw = SpireSurgeBonusResolver?.Invoke() ?? 0f;
        return float.IsFinite(raw) ? Math.Clamp(raw, 0f, MaxSpireSurgeBonus) : 0f;
    }

    public float GetEffectiveBossInvasionModifier()
    {
        float raw = BossInvasionModifierResolver?.Invoke() ?? 0f;
        return float.IsFinite(raw) ? Math.Clamp(raw, 0f, MaxBossInvasionModifier) : 0f;
    }

    /// <summary>Scales a spire reward count by <c>1 + surge</c> (rounded half away from zero, never below the base count).</summary>
    public static int ScaleSpireSurgeReward(int baseCount, float surge)
    {
        if (baseCount <= 0) return 0;
        if (!float.IsFinite(surge) || surge <= 0f) return baseCount;
        float clamped = Math.Clamp(surge, 0f, MaxSpireSurgeBonus);
        int scaled = (int)MathF.Round(baseCount * (1f + clamped), MidpointRounding.AwayFromZero);
        return Math.Max(baseCount, scaled);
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
        // Session EnterArea(areaId, tier, forcePrivateInstance, preserveSpireRun) has no modifier-count parameter, so the
        // floor count is handed to WorldMapManager.EnterArea(explicitModifierCount) through its one-shot pending slot.
        // LiveEvent SpireSurge: +1 bonus map modifier for the floor while active (rewards scale at settlement).
        float surge = GetEffectiveSpireSurgeBonus();
        int modifierCount = floor.MapModifierCount + (surge > 0f ? 1 : 0);
        WorldMap.PendingExplicitModifierCount = modifierCount;
        EnterArea(areaId, visualTier, forcePrivateInstance: true, preserveSpireRun: true);
        WorldMap.PendingExplicitModifierCount = null;
        ActiveSpireFloor = floor;
        ActiveSpireSurgeBonus = surge;
        ActiveSpireMapModifierCount = modifierCount;
        ActiveSpireLayoutOverride = floor.LayoutOverride;
        ActiveSpireBiomeOverride = floor.BiomeOverride;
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
        float surge = ActiveSpireSurgeBonus;
        int compRewards = ScaleSpireSurgeReward(ScaleComponentDropCount(floor.RewardComponentCount), surge);
        var compKeys = Catalog.Components.Keys.ToList();
        for (int i = 0; i < compRewards && compKeys.Count > 0; i++)
        {
            string cid = compKeys[Rng.NextInt(0, compKeys.Count)];
            ComponentStash[cid] = ComponentStash.GetValueOrDefault(cid, 0) + 1;
        }
        int ironShard = ScaleSpireSurgeReward(1, surge);
        int fallglassDust = ScaleSpireSurgeReward(1, surge);
        int voidEssence = floor.IsBossMilestone ? ScaleSpireSurgeReward(2, surge) : 0;
        ComponentStash["MAT_IRONSHARD"] = ComponentStash.GetValueOrDefault("MAT_IRONSHARD", 0) + ironShard;
        ComponentStash["MAT_FALLGLASSDUST"] = ComponentStash.GetValueOrDefault("MAT_FALLGLASSDUST", 0) + fallglassDust;
        if (voidEssence > 0)
        {
            ComponentStash["MAT_VOIDESSENCE"] = ComponentStash.GetValueOrDefault("MAT_VOIDESSENCE", 0) + voidEssence;
        }
        LastSpireRewardSummary = new SpireFloorRewardSummary(floor.FloorNumber, surge, compRewards, ironShard, fallglassDust, voidEssence);
        // Spire materials feed CollectItem bounty objectives.
        foreach (var grant in Quests.RecordProgress(QuestObjectiveKind.CollectItem, "MAT_IRONSHARD", ironShard, playerLevel: Progression.Level))
            ApplyQuestRewards(grant);
        foreach (var grant in Quests.RecordProgress(QuestObjectiveKind.CollectItem, "MAT_FALLGLASSDUST", fallglassDust, playerLevel: Progression.Level))
            ApplyQuestRewards(grant);
        if (floor.FloorNumber >= 5)
        {
            foreach (var grant in Quests.RecordProgress(QuestObjectiveKind.InteractProp, "SPIRE_FLOOR_5", 1, playerLevel: Progression.Level))
                ApplyQuestRewards(grant);
        }

        BumpBuildVersion();
        RecordAudioVfx("SFX_LEVEL_UP");
        if (surge > 0f)
        {
            string surgePct = $"{surge * 100f:F0}";
            SetStatusToast(
                $"Cleared Spire Floor {floor.FloorNumber}! Spire Surge +{surgePct}% ({compRewards} components).",
                new Rpg.Application.Contracts.StatusToastDto("toast.spire.cleared_surge", [new(floor.FloorNumber.ToString()), new(surgePct), new(compRewards.ToString())]));
        }
        else
        {
            SetStatusToast(
                $"Cleared Spire Floor {floor.FloorNumber}! Rewards granted ({compRewards} components).",
                new Rpg.Application.Contracts.StatusToastDto("toast.spire.cleared_rewards", [new(floor.FloorNumber.ToString()), new(compRewards.ToString())]));
        }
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
        ActiveSpireSurgeBonus = 0f;
        ActiveSpireMapModifierCount = 0;
        ActiveSpireLayoutOverride = null;
        ActiveSpireBiomeOverride = null;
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

    /// <summary>
    /// LiveEvent BossInvasion: spawns one timed roaming invasion boss in the current non-town field zone when the
    /// invasion modifier is positive. Uses an elite template (never a story boss) so story/boss-door state is untouched.
    /// Template, spawn angle and roam path derive from the session's SeededRng stream, keeping spawns deterministic.
    /// </summary>
    public MonsterEntity? TrySpawnInvasionBoss()
    {
        float invasion = GetEffectiveBossInvasionModifier();
        if (invasion <= 0f) return null;
        var area = WorldMap.CurrentArea;
        if (area == null || IsTownArea(area.Id) || ActiveSpireFloor != null) return null;
        if (ActiveInvasionBoss != null) return null;

        var combined = Catalog.GetCombinedMonsters();
        var pool = combined.Values
            .Where(m => m.Kind == CombatantKind.EliteMonster)
            .OrderBy(m => m.Id, StringComparer.Ordinal)
            .ToList();
        if (pool.Count == 0)
        {
            pool = combined.Values
                .Where(m => m.Kind == CombatantKind.NormalMonster)
                .OrderBy(m => m.Id, StringComparer.Ordinal)
                .ToList();
        }
        if (pool.Count == 0) return null;

        var template = pool[Rng.NextInt(0, pool.Count)];
        int angleStep = Rng.NextInt(0, 8);
        float angle = angleStep * (MathF.PI / 4f);
        var offset = new System.Numerics.Vector2(MathF.Cos(angle), MathF.Sin(angle)) * InvasionSpawnDistanceMeters;
        var spawnPos = ResolveMapMovement(Player.Position, Player.Position + offset);
        int level = Math.Max(1, WorldMap.EffectiveMonsterLevel) + 2;

        var boss = MonsterEntity.CreateScaled(template, level, spawnPos, 9800 + angleStep, WorldMap.BuildSummedMonsterModifiers(), rarityOverride: MonsterRarity.Rare);
        boss.Combatant.AddTemporaryModifier(new Modifier
        {
            Id = "LIVE_INVASION_HP",
            Type = ModifierType.Health,
            Mode = ModifierMode.More,
            Value = 2f + invasion
        });
        boss.Combatant.RecomputeStats(preserveRatios: false);
        boss.Combatant.RestoreFullResources();
        boss.RewardExperienceMultiplier *= 1f + invasion;
        ActiveMonsters.Add(boss);

        ActiveInvasionBoss = boss;
        InvasionBossRemainingSeconds = InvasionBossLifetimeSeconds;
        ActiveInvasionBossFlameDustReward = (long)Math.Round(InvasionBossBaseFlameDust * (1f + invasion), MidpointRounding.AwayFromZero);
        _invasionRoamAnchor = spawnPos;
        _invasionRoamWaypoint = Rng.NextInt(0, 4);
        RecordAudioVfx("SFX_LEVEL_UP");
        string bossName = Rpg.Core.Common.Loc.Key(template.Name);
        string areaName = Rpg.Core.Common.Loc.Key(area.Name);
        SetStatusToast(
            $"Boss Invasion! {bossName} roams {area.Id} for {InvasionBossLifetimeSeconds:F0}s (+{ActiveInvasionBossFlameDustReward} Flame Dust bounty).",
            new Rpg.Application.Contracts.StatusToastDto(
                "toast.invasion.spawned",
                [new(bossName, template.Name), new(areaName, area.Name), new($"{InvasionBossLifetimeSeconds:F0}"), new(ActiveInvasionBossFlameDustReward.ToString())]));
        return boss;
    }

    /// <summary>
    /// Advances the invasion timer, roams the boss's leash anchor, settles the Flame Dust bounty on kill, and (when
    /// <paramref name="autoSpawn"/> is set) spawns the next invasion once the cooldown elapses.
    /// </summary>
    /// <returns>Flame Dust granted by this tick (0 when no kill was settled).</returns>
    public long TickInvasionBoss(float dt, bool autoSpawn = true)
    {
        if (!float.IsFinite(dt) || dt < 0f) dt = 0f;
        var boss = ActiveInvasionBoss;
        if (boss != null)
        {
            if (!boss.Combatant.IsAlive) return SettleInvasionBossKill(boss);
            if (!ActiveMonsters.Contains(boss))
            {
                // Zone changed or monsters were reset: the invasion silently ends.
                ClearInvasionBoss();
                return 0;
            }

            InvasionBossRemainingSeconds = MathF.Max(0f, InvasionBossRemainingSeconds - dt);
            if (InvasionBossRemainingSeconds <= 0f)
            {
                ActiveMonsters.Remove(boss);
                ClearInvasionBoss();
                string escapedName = Rpg.Core.Common.Loc.Key(boss.Template.Name);
                SetStatusToast(
                    $"The invasion boss {escapedName} escaped.",
                    new Rpg.Application.Contracts.StatusToastDto("toast.invasion.escaped", [new(escapedName, boss.Template.Name)]));
                return 0;
            }

            RoamInvasionBoss(boss, dt);
            return 0;
        }

        if (InvasionCooldownRemainingSeconds > 0f)
        {
            InvasionCooldownRemainingSeconds = MathF.Max(0f, InvasionCooldownRemainingSeconds - dt);
            return 0;
        }
        if (autoSpawn) TrySpawnInvasionBoss();
        return 0;
    }

    private long SettleInvasionBossKill(MonsterEntity boss)
    {
        long dust = ActiveInvasionBossFlameDustReward;
        ClearInvasionBoss();
        if (dust <= 0) return 0;

        var sink = ExternalKillRewardSink;
        if (sink != null)
        {
            // Shared zones: distribute the bonus to occupants. Empty template id => no duplicate kill/quest credit.
            sink(new ExternalKillRewardEvent(
                string.Empty, IsBoss: false, IsMiniBoss: false, [],
                0, boss.Combatant.Level, boss.Combatant.Position,
                new Dictionary<CurrencyOrbType, int>(), new Dictionary<string, int>(StringComparer.Ordinal), [], [],
                FlameDust: (int)Math.Min(int.MaxValue, dust)));
        }
        else
        {
            FlameDustBalance += dust;
            AddFloatingNumber(
                $"+{dust} Dust",
                boss.Combatant.Position,
                isCritical: true,
                isDot: false,
                isImmune: false,
                structured: new Rpg.Application.Contracts.StatusToastDto("float.flame_dust", [new(dust.ToString())]));
            BumpBuildVersion();
        }
        RecordAudioVfx("SFX_LEVEL_UP");
        string defeatedName = Rpg.Core.Common.Loc.Key(boss.Template.Name);
        SetStatusToast(
            $"Invasion boss {defeatedName} defeated! +{dust} Flame Dust.",
            new Rpg.Application.Contracts.StatusToastDto("toast.invasion.defeated", [new(defeatedName, boss.Template.Name), new(dust.ToString())]));
        return dust;
    }

    private void ClearInvasionBoss()
    {
        ActiveInvasionBoss = null;
        InvasionBossRemainingSeconds = 0f;
        ActiveInvasionBossFlameDustReward = 0;
        InvasionCooldownRemainingSeconds = InvasionBossRespawnCooldownSeconds;
    }

    private void RoamInvasionBoss(MonsterEntity boss, float dt)
    {
        if (dt <= 0f) return;
        float angle = _invasionRoamWaypoint * (MathF.PI / 2f);
        var waypoint = _invasionRoamAnchor + new System.Numerics.Vector2(MathF.Cos(angle), MathF.Sin(angle)) * InvasionRoamRadiusMeters;
        var current = boss.SpawnPosition;
        var toWaypoint = waypoint - current;
        float step = InvasionRoamSpeedMeters * dt;
        if (toWaypoint.Length() <= step)
        {
            boss.SpawnPosition = ResolveMapMovement(current, waypoint);
            _invasionRoamWaypoint = (_invasionRoamWaypoint + 1) % 4;
            return;
        }
        var next = ResolveMapMovement(current, current + System.Numerics.Vector2.Normalize(toWaypoint) * step);
        if (System.Numerics.Vector2.DistanceSquared(next, current) < 0.00001f)
        {
            // Blocked by terrain: skip to the next waypoint deterministically.
            _invasionRoamWaypoint = (_invasionRoamWaypoint + 1) % 4;
            return;
        }
        boss.SpawnPosition = next;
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

using Rpg.Core.Combat;
using Rpg.Core.Common;
using Rpg.Core.Items;
using Rpg.Core.Progression;
using Rpg.Core.Skills;
using Rpg.Core.Stats;
using Rpg.Core.World;

namespace Rpg.Core.Save;

public sealed partial class SaveManager
{
    /// <summary>
    /// Security & content tolerance pass (`13` §4.3 / §8, Tests S7–S9):
    /// clamps legal attribute/level bounds and recomputes derived state into live entities without hard crashes.
    /// </summary>
    public static List<string> ClampUnvalidatedFields(SaveModel model)
    {
        var warnings = new List<string>();
        int clampedLevel = Math.Clamp(model.Level, 1, RuntimeConfig.MaxLevel);
        if (clampedLevel != model.Level)
        {
            warnings.Add($"Level {model.Level} clamped to {clampedLevel}.");
            model.Level = clampedLevel;
        }

        int maxAttrBudget = 30 + (model.Level - 1) * RuntimeConfig.AttributesPerLevel;
        int totalAllocated = Math.Max(0, model.Strength) + Math.Max(0, model.Dexterity) + Math.Max(0, model.Intelligence) + Math.Max(0, model.UnspentAttributePoints);
        if (totalAllocated > maxAttrBudget)
        {
            warnings.Add($"Attribute points ({totalAllocated}) exceed legal cap ({maxAttrBudget}); clamped.");
            model.Strength = Math.Clamp(model.Strength, 10, maxAttrBudget);
            model.Dexterity = Math.Clamp(model.Dexterity, 10, Math.Max(10, maxAttrBudget - model.Strength));
            model.Intelligence = Math.Clamp(model.Intelligence, 10, Math.Max(10, maxAttrBudget - model.Strength - model.Dexterity));
            model.UnspentAttributePoints = Math.Max(0, maxAttrBudget - (model.Strength + model.Dexterity + model.Intelligence));
        }

        model.BonusPassivePoints = Math.Clamp(model.BonusPassivePoints, 0, 20);
        int maxPassives = CharacterProgression.GetPassivePointsForLevel(model.Level) + model.BonusPassivePoints;
        if (model.PassiveNodeIds.Count > maxPassives)
        {
            warnings.Add($"Passive allocation count truncated from {model.PassiveNodeIds.Count} to {maxPassives}.");
            model.PassiveNodeIds = model.PassiveNodeIds.Take(maxPassives).ToList();
        }

        model.UiScalePercent = Math.Clamp(model.UiScalePercent, 80f, 120f);
        model.MasterVolume = Math.Clamp(model.MasterVolume, 0f, 1f);
        return warnings;
    }

    public static SaveModel CaptureState(
        Combatant player,
        CharacterProgression progression,
        PassiveTree tree,
        EquipmentManager equipment,
        InventoryGrid inventory,
        IReadOnlyList<SavedSkillSlotDto> skillBar,
        WorldMapManager world,
        AchievementTracker achievements,
        IReadOnlyCollection<string> unlockedLoreIds,
        SeededRng rng,
        GameClock clock,
        float uiScalePercent = 100f,
        IReadOnlyDictionary<CurrencyOrbType, int>? currencyStash = null,
        IReadOnlyDictionary<string, int>? componentStash = null,
        FishboneSkillTree? fishboneTree = null,
        IReadOnlyCollection<string>? storyFlags = null,
        IReadOnlyList<SavedQuestStateDto>? questStates = null,
        string? contentVersion = null,
        string? contentHash = null,
        IReadOnlyDictionary<string, List<string>>? previousZoneFog = null)
    {
        var state = rng.GetState();
        var model = new SaveModel
        {
            CharacterName = player.Name,
            Level = progression.Level,
            ExperienceTotal = progression.ExperienceTotal,
            UnspentAttributePoints = progression.UnspentAttributePoints,
            Strength = progression.AllocatedStrength,
            Dexterity = progression.AllocatedDexterity,
            Intelligence = progression.AllocatedIntelligence,
            PassiveNodeIds = tree.AllocatedNodeIds.ToList(),
            FishboneNodeRanks = fishboneTree != null
                ? new Dictionary<string, int>(fishboneTree.AllocatedRanks)
                : new Dictionary<string, int>(),
            BonusPassivePoints = progression.BonusPassivePoints,
            UnlockedSkillIds = progression.UnlockedSkillIds.ToList(),
            UnlockedSupportIds = progression.UnlockedSupportIds.ToList(),
            SkillBar = skillBar.ToList(),
            CurrentAreaId = world.CurrentArea?.Id ?? "AR01",
            HighestEndgameTierUnlocked = world.HighestTierUnlocked,
            ClearedAreaIds = world.ClearedAreaIds.ToList(),
            CompletedActIds = world.CompletedActIds.ToList(),
            KilledBossIds = world.KilledBossIds.ToList(),
            UnlockedAchievementIds = achievements.UnlockedIds.ToList(),
            AchievementCounters = new Dictionary<string, int>(achievements.ProgressCounters),
            UnlockedLoreIds = unlockedLoreIds.ToList(),
            UiScalePercent = uiScalePercent,
            CurrencyCounts = currencyStash != null
                ? currencyStash.ToDictionary(kv => kv.Key.ToString(), kv => Math.Max(0, kv.Value))
                : new Dictionary<string, int>(),
            ComponentCounts = componentStash != null
                ? componentStash.ToDictionary(kv => kv.Key, kv => Math.Max(0, kv.Value))
                : new Dictionary<string, int>(),
            RngState = new SaveRngStateDto(rng.Seed, state.S0, state.S1, state.S2, state.S3),
            GameClockSeconds = clock.ElapsedSeconds,
            TickCount = clock.TickCount,
            PlaytimeSeconds = clock.ElapsedSeconds,
            StoryFlags = storyFlags != null ? storyFlags.OrderBy(x => x, StringComparer.Ordinal).ToList() : [],
            QuestStates = questStates != null ? questStates.ToList() : []
        };

        foreach (var kv in equipment.EquippedItems)
        {
            model.Equipment[kv.Key] = ToSavedItem(kv.Value, contentVersion);
        }

        foreach (var placed in inventory.Items)
        {
            model.Inventory.Add(ToSavedItem(placed.Item, contentVersion));
        }

        foreach (var overflow in inventory.OverflowItems)
        {
            model.OverflowInventory.Add(ToSavedItem(overflow, contentVersion));
        }

        model.ContentHash = !string.IsNullOrWhiteSpace(contentHash) ? contentHash : model.ContentHash;
        model.ExploredZoneFog = CaptureExploredZoneFog(world.CurrentMapInstance, previousZoneFog);
        return model;
    }

    /// <summary>Fog entry prefix recording the grid size (<c>"dim:WxH"</c>); it holds no comma so cell parsers skip it.</summary>
    public const string FogDimensionKeyPrefix = "dim:";

    public static string FormatFogDimensionKey(int width, int height) => $"{FogDimensionKeyPrefix}{width}x{height}";

    /// <summary>
    /// Builds the persisted fog map: every previously saved zone is carried over unchanged and the current map's explored
    /// cells (grid coordinates, via <see cref="ZoneFogPersistence"/>) replace that zone's entry. The first list element is
    /// the grid-dimension marker so a reload only restores fog onto a grid of identical size.
    /// </summary>
    public static Dictionary<string, List<string>> CaptureExploredZoneFog(
        GeneratedMapInstance? currentMap,
        IReadOnlyDictionary<string, List<string>>? previousZoneFog = null)
    {
        var fog = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        if (previousZoneFog != null)
        {
            foreach (var kv in previousZoneFog)
            {
                if (string.IsNullOrWhiteSpace(kv.Key) || kv.Value == null) continue;
                fog[kv.Key] = kv.Value.ToList();
            }
        }

        if (currentMap != null && !string.IsNullOrWhiteSpace(currentMap.AreaId))
        {
            var snapshot = ZoneFogPersistence.CaptureFog(
                currentMap.AreaId, currentMap.Layout == MapLayoutKey.Hub, currentMap.GetExploredCells());
            var entry = new List<string>(snapshot.ExploredCellKeys.Count + 1) { FormatFogDimensionKey(currentMap.Width, currentMap.Height) };
            entry.AddRange(snapshot.ExploredCellKeys);
            fog[currentMap.AreaId] = entry;
        }

        return new Dictionary<string, List<string>>(fog, StringComparer.Ordinal);
    }

    /// <summary>
    /// Restores explored fog onto <paramref name="map"/> when the saved fog has an entry for its area id and the recorded
    /// grid dimensions match (entries without a dimension marker must fit inside the grid). Returns the revealed cell count.
    /// </summary>
    public static int RestoreExploredZoneFog(IReadOnlyDictionary<string, List<string>>? savedFog, GeneratedMapInstance? map)
    {
        if (savedFog == null || map == null || string.IsNullOrWhiteSpace(map.AreaId)) return 0;
        if (!savedFog.TryGetValue(map.AreaId, out var keys) || keys == null || keys.Count == 0) return 0;

        string? dimensionKey = keys.FirstOrDefault(k => k != null && k.StartsWith(FogDimensionKeyPrefix, StringComparison.Ordinal));
        if (dimensionKey != null && !string.Equals(dimensionKey, FormatFogDimensionKey(map.Width, map.Height), StringComparison.Ordinal))
            return 0;

        var cells = ZoneFogPersistence.RestoreFogCells(keys);
        if (dimensionKey == null && cells.Any(c => !map.InBounds(c.X, c.Y))) return 0;
        return map.RestoreExploredCells(cells.OrderBy(c => c.X).ThenBy(c => c.Y));
    }

    public static List<string> ApplyToRuntime(
        SaveModel model,
        Combatant player,
        CharacterProgression progression,
        PassiveTree tree,
        EquipmentManager equipment,
        InventoryGrid inventory,
        WorldMapManager world,
        AchievementTracker achievements,
        GameClock clock,
        IReadOnlyDictionary<string, BaseItemData> bases,
        IReadOnlyDictionary<string, AffixData> affixes,
        IReadOnlyDictionary<string, UniqueItemData> uniques,
        IReadOnlyDictionary<string, Rpg.Core.Skills.SkillData> skills,
        out List<SavedSkillSlotDto> restoredSkillBar,
        out SeededRng restoredRng,
        IReadOnlyDictionary<string, ItemComponentData>? components = null,
        IReadOnlyDictionary<string, MonsterInfrequentData>? monsterInfrequents = null,
        Dictionary<CurrencyOrbType, int>? currencyStashOut = null,
        Dictionary<string, int>? componentStashOut = null,
        FishboneSkillTree? fishboneTree = null,
        IReadOnlyDictionary<string, Rpg.Core.Skills.SupportData>? supports = null,
        Dictionary<string, int>? canonicalCurrencyStashOut = null)
    {
        var warnings = ClampUnvalidatedFields(model);
        progression.RestoreState(model.Level, model.ExperienceTotal, model.UnspentAttributePoints, model.Strength, model.Dexterity, model.Intelligence, player, model.BonusPassivePoints);

        progression.UnlockedSkillIds.Clear();
        foreach (var s in model.UnlockedSkillIds.Distinct(StringComparer.Ordinal))
        {
            if (skills.ContainsKey(s)) progression.UnlockedSkillIds.Add(s);
            else warnings.Add($"Deleted skill ID {s} skipped on load.");
        }

        progression.UnlockedSupportIds.Clear();
        foreach (var supId in model.UnlockedSupportIds.Distinct(StringComparer.Ordinal))
        {
            if (supports == null || supports.ContainsKey(supId)) progression.UnlockedSupportIds.Add(supId);
            else warnings.Add($"Deleted support ID {supId} skipped on load.");
        }

        restoredSkillBar = [];
        foreach (var slot in model.SkillBar)
        {
            if (!skills.ContainsKey(slot.SkillId))
            {
                warnings.Add($"Skill bar slot {slot.SlotIndex} cleared (missing skill {slot.SkillId}).");
                continue;
            }
            List<string> validSupports = supports == null
                ? slot.SupportIds.ToList()
                : slot.SupportIds.Where(sid =>
                {
                    if (supports.ContainsKey(sid)) return true;
                    warnings.Add($"Missing support {sid} stripped from skill slot {slot.SlotIndex}.");
                    return false;
                }).ToList();
            restoredSkillBar.Add(slot with { SupportIds = validSupports });
        }

        var validPassives = new List<string>();
        foreach (var pid in model.PassiveNodeIds)
        {
            if (tree.Catalog.ContainsKey(pid)) validPassives.Add(pid);
            else warnings.Add($"Unknown passive node {pid} refunded on load.");
        }

        player.Name = model.CharacterName;
        player.Level = progression.Level;
        player.Attributes = new AttributeSet(progression.AllocatedStrength, progression.AllocatedDexterity, progression.AllocatedIntelligence);

        // Restore passives and fishbone BEFORE equipping gear so stat prerequisites are active.
        tree.RestoreAllocated(validPassives, player);
        fishboneTree?.RestoreRanks(model.FishboneNodeRanks);

        // Rebuild equipment deterministically: MainHand before OffHand/Quiver (`14` §5.2).
        foreach (var kv in model.Equipment.OrderBy(e => e.Key == ItemSlot.MainHand ? 0 : e.Key is ItemSlot.OffHand or ItemSlot.Quiver ? 2 : 1))
        {
            var inst = FromSavedItem(kv.Value, bases, affixes, uniques, components, monsterInfrequents, warnings);
            if (inst == null) continue;
            var equipRes = equipment.TryEquip(inst, player, explicitRingSlot: kv.Key);
            if (!equipRes.Success)
            {
                warnings.Add($"Equipped item {inst.DisplayName} moved to inventory on load ({equipRes.Reason}).");
                inventory.TryAddItem(inst);
            }
        }

        foreach (var dto in model.Inventory)
        {
            var inst = FromSavedItem(dto, bases, affixes, uniques, components, monsterInfrequents, warnings);
            if (inst != null) inventory.TryAddItem(inst);
        }

        foreach (var dto in model.OverflowInventory)
        {
            var inst = FromSavedItem(dto, bases, affixes, uniques, components, monsterInfrequents, warnings);
            if (inst != null) inventory.AddOverflowItem(inst);
        }

        if (canonicalCurrencyStashOut != null)
            canonicalCurrencyStashOut.Clear();

        if (currencyStashOut != null)
        {
            currencyStashOut.Clear();
            foreach (var kv in model.CurrencyCounts)
            {
                int val = Math.Max(0, kv.Value);
                if (CurrencyAliasResolver.TryResolveLegacyOrb(kv.Key, out var orbType))
                    currencyStashOut[orbType] = currencyStashOut.GetValueOrDefault(orbType, 0) + val;
                else if (CurrencyAliasResolver.TryResolveCanonicalId(kv.Key, out string canonicalId))
                    AddOrAccumulate(canonicalCurrencyStashOut, canonicalId, val);
                else
                    warnings.Add($"Unknown currency {kv.Key} skipped on load.");
            }
        }
        else if (canonicalCurrencyStashOut != null)
        {
            foreach (var kv in model.CurrencyCounts)
            {
                if (CurrencyAliasResolver.TryResolveCanonicalId(kv.Key, out string canonicalId))
                    AddOrAccumulate(canonicalCurrencyStashOut, canonicalId, Math.Max(0, kv.Value));
                else
                    warnings.Add($"Unknown currency {kv.Key} skipped on load.");
            }
        }

        if (componentStashOut != null)
        {
            componentStashOut.Clear();
            foreach (var kv in model.ComponentCounts)
            {
                if (components == null || components.ContainsKey(kv.Key) || kv.Key.StartsWith("MAT_", StringComparison.OrdinalIgnoreCase))
                    componentStashOut[kv.Key] = Math.Max(0, kv.Value);
                else
                    warnings.Add($"Unknown component {kv.Key} skipped on load.");
            }
        }

        equipment.SyncModifiersToCharacter(player);
        player.RestoreFullResources();

        world.ResetCampaignProgress(model.HighestEndgameTierUnlocked);
        foreach (var a in model.ClearedAreaIds) world.ClearedAreaIds.Add(a);
        foreach (var a in model.CompletedActIds) world.CompletedActIds.Add(a);
        foreach (var b in model.KilledBossIds) world.KilledBossIds.Add(b);
        if (world.CurrentMapInstance != null &&
            string.Equals(world.CurrentMapInstance.AreaId, model.CurrentAreaId, StringComparison.Ordinal))
        {
            RestoreExploredZoneFog(model.ExploredZoneFog, world.CurrentMapInstance);
        }

        achievements.RestoreState(model.UnlockedAchievementIds, model.AchievementCounters);
        clock.Restore(model.GameClockSeconds, model.TickCount);
        restoredRng = new SeededRng(model.RngState.Seed, model.RngState.S0, model.RngState.S1, model.RngState.S2, model.RngState.S3);

        return warnings;
    }

    public static SavedItemDto ToSavedItem(ItemInstance item, string? contentVersion = null)
        => new()
        {
            InstanceId = item.InstanceId,
            ContentVersion = contentVersion,
            BaseItemId = item.BaseItem.Id,
            Rarity = item.Rarity,
            ItemLevel = item.ItemLevel,
            DisplayName = item.DisplayName,
            UniqueId = item.UniqueId,
            AttachedComponentId = item.AttachedComponentId,
            MonsterInfrequentId = item.MonsterInfrequentId,
            Prefixes = item.Prefixes.Select(p => new SavedAffixDto(p.AffixId, p.TierNumber, p.Modifier.Value)).ToList(),
            Suffixes = item.Suffixes.Select(s => new SavedAffixDto(s.AffixId, s.TierNumber, s.Modifier.Value)).ToList()
        };

    public static ItemInstance? FromSavedItem(
        SavedItemDto dto,
        IReadOnlyDictionary<string, BaseItemData> bases,
        IReadOnlyDictionary<string, AffixData> affixes,
        IReadOnlyDictionary<string, UniqueItemData> uniques,
        IReadOnlyDictionary<string, ItemComponentData>? components,
        IReadOnlyDictionary<string, MonsterInfrequentData>? monsterInfrequents,
        List<string> warnings)
    {
        if (!bases.TryGetValue(dto.BaseItemId, out var baseItem))
        {
            warnings.Add($"Missing base item {dto.BaseItemId} removed on load.");
            return null;
        }

        MonsterInfrequentData? miDef = null;
        if (!string.IsNullOrEmpty(dto.MonsterInfrequentId))
        {
            if (monsterInfrequents == null || !monsterInfrequents.TryGetValue(dto.MonsterInfrequentId, out miDef))
                warnings.Add($"Missing Monster Infrequent {dto.MonsterInfrequentId} stripped.");
        }

        UniqueItemData? uniDef = null;
        if (!string.IsNullOrEmpty(dto.UniqueId))
        {
            if (!uniques.TryGetValue(dto.UniqueId, out uniDef))
                warnings.Add($"Missing unique {dto.UniqueId} stripped.");
        }

        var inst = new ItemInstance
        {
            InstanceId = dto.InstanceId ?? Guid.NewGuid(),
            BaseItem = baseItem,
            Rarity = dto.Rarity,
            ItemLevel = dto.ItemLevel,
            DisplayName = string.IsNullOrEmpty(dto.DisplayName) ? baseItem.Name : dto.DisplayName,
            UniqueId = dto.UniqueId,
            IsMonsterInfrequent = !string.IsNullOrEmpty(dto.MonsterInfrequentId),
            MonsterInfrequentId = dto.MonsterInfrequentId,
            FlavorText = !string.IsNullOrEmpty(miDef?.FlavorText)
                ? miDef.FlavorText
                : (uniDef != null ? Loc.Key(uniDef.FlavorText) : string.Empty)
        };

        if (miDef != null)
        {
            for (int i = 0; i < miDef.ImplicitModifiers.Count; i++)
            {
                inst.MonsterInfrequentModifiers.Add(miDef.ImplicitModifiers[i] with { Id = $"MI_{miDef.Id}_{i}" });
            }
        }

        if (!string.IsNullOrEmpty(dto.UniqueId))
        {
            if (uniDef != null)
            {
                inst.UniqueModifiers.AddRange(uniDef.UniqueEffects);
            }
        }
        else
        {
            foreach (var p in dto.Prefixes)
            {
                if (affixes.TryGetValue(p.AffixId, out var afx))
                {
                    inst.Prefixes.Add(new RolledAffixInstance(afx.Id, afx.DisplayName, AffixSlotKind.Prefix, afx.Scope, p.TierNumber, afx.ModifierTemplate with { Value = p.Value }));
                }
                else warnings.Add($"Missing affix {p.AffixId} stripped.");
            }

            foreach (var s in dto.Suffixes)
            {
                if (affixes.TryGetValue(s.AffixId, out var afx))
                {
                    inst.Suffixes.Add(new RolledAffixInstance(afx.Id, afx.DisplayName, AffixSlotKind.Suffix, afx.Scope, s.TierNumber, afx.ModifierTemplate with { Value = s.Value }));
                }
                else warnings.Add($"Missing affix {s.AffixId} stripped.");
            }
        }

        if (!string.IsNullOrEmpty(dto.AttachedComponentId))
        {
            if (components != null && components.TryGetValue(dto.AttachedComponentId, out var cmp))
            {
                HybridCraftingAndComponentSystem.AttachComponent(inst, cmp);
            }
            else
            {
                warnings.Add($"Missing component {dto.AttachedComponentId} stripped.");
            }
        }

        return inst;
    }

    private static uint[] BuildCrc32Table()
    {
        const uint poly = 0xEDB88320u;
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? (poly ^ (c >> 1)) : (c >> 1);
            }
            table[i] = c;
        }
        return table;
    }

    private static void AddOrAccumulate(Dictionary<string, int>? dict, string key, int delta)
    {
        if (dict == null) return;
        dict[key] = dict.GetValueOrDefault(key, 0) + delta;
    }

    public static uint ComputeCrc32(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (byte b in data)
        {
            crc = Crc32Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }
        return crc ^ 0xFFFFFFFFu;
    }
}

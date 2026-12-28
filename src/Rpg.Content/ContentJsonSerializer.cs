using System.Text.Json;
using System.Text.Json.Serialization;
using Rpg.Core.AI;
using Rpg.Core.Common;
using Rpg.Core.Items;
using Rpg.Core.Progression;
using Rpg.Core.Skills;
using Rpg.Core.Status;
using Rpg.Core.World;

namespace Rpg.Content;

/// <summary>
/// Serializes and loads the JSON content tree (`data/`) and writes draft-07 JSON schemas (`schemas/`)
/// matching `05` and `18` §3.
/// </summary>
public static class ContentJsonSerializer
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        IncludeFields = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static void ExportSchemasToDirectory(string schemasDir)
    {
        Directory.CreateDirectory(schemasDir);

        WriteSchema(schemasDir, "Modifier.json", "ModifierDefinition", ["id", "type", "mode", "value"], new
        {
            id = new { type = "string" },
            type = new { type = "string" },
            mode = new { @enum = new[] { "Added", "Increased", "Reduced", "More", "Less" } },
            appliesTo = new { type = "string" },
            value = new { type = "number" }
        });

        WriteSchema(schemasDir, "Effect.json", "Effect", ["kind"], new
        {
            kind = new { @enum = new[] { "Damage", "ApplyStatus", "RemoveStatus", "Heal", "GrantResource", "Summon", "Move", "ModifyStat", "PlayFeedback" } },
            target = new { @enum = new[] { "Self", "EventTarget", "Area" } },
            statusId = new { type = "string", pattern = "^(MOD_[A-Z0-9]+_)?STE[0-9]{3}$" },
            damageType = new { @enum = new[] { "Physical", "Fire", "Cold", "Lightning", "Acid", "Chaos" } },
            amount = new { type = "number" },
            durationSeconds = new { type = "number", minimum = 0 },
            monsterId = new { type = "string" },
            count = new { type = "integer", minimum = 1, maximum = 10 }
        });

        WriteSchema(schemasDir, "SkillData.json", "SkillData", ["id", "name", "baseDamage", "tags", "cooldown", "resourceCost", "targeting"], new
        {
            id = new { type = "string", pattern = "^(MOD_[A-Z0-9]+_)?SKL[0-9]{3}$" },
            name = new { type = "string" },
            description = new { type = "string" },
            tags = new { type = "array", items = new { type = "string" } },
            baseDamage = new { type = "number", minimum = 0 },
            weaponDamageMultiplier = new { type = "number", minimum = 0 },
            damageType = new { @enum = new[] { "Physical", "Fire", "Cold", "Lightning", "Acid", "Chaos" } },
            resourceCost = new { type = "number", minimum = 0 },
            cooldown = new { type = "number", minimum = 0 },
            castTime = new { type = "number", minimum = 0 },
            targeting = new { @enum = new[] { "SingleTarget", "Area", "Projectile", "AoECircle", "Line", "Cone" } }
        });

        WriteSchema(schemasDir, "SupportData.json", "SupportData", ["id", "name", "requiredTags", "modifiers"], new
        {
            id = new { type = "string", pattern = "^(MOD_[A-Z0-9]+_)?SUP[0-9]{3}$" },
            name = new { type = "string" },
            requiredTags = new { type = "array", items = new { type = "string" } },
            excludedTags = new { type = "array", items = new { type = "string" } },
            modifiers = new { type = "array", items = new Dictionary<string, object> { ["$ref"] = "Modifier.json" } }
        });

        WriteSchema(schemasDir, "StatusEffectData.json", "StatusEffectData", ["id", "name", "category", "durationSeconds", "stacking"], new
        {
            id = new { type = "string", pattern = "^(MOD_[A-Z0-9]+_)?STE[0-9]{3}$" },
            category = new { @enum = new[] { "DamageOverTime", "Buff", "Debuff", "CrowdControl" } },
            stacking = new { @enum = new[] { "Independent", "HighestOnly", "SingleRefresh" } },
            durationSeconds = new { type = "number", minimum = 0 },
            maxStacks = new { type = "integer", minimum = 1, maximum = 20 }
        });

        WriteSchema(schemasDir, "TriggerData.json", "TriggerData", ["id", "event", "effects"], new
        {
            id = new { type = "string", pattern = "^(MOD_[A-Z0-9]+_)?TRG[0-9]{3}$" },
            @event = new { @enum = new[] { "OnHit", "OnCritical", "OnKill", "OnDamageTaken", "OnStart", "OnEnd" } },
            minIntervalSeconds = new { type = "number", minimum = 0.1 }
        });

        WriteSchema(schemasDir, "PassiveNodeData.json", "PassiveNodeData", ["id", "name", "prerequisite", "modifiers"], new
        {
            id = new { type = "string", pattern = "^(MOD_[A-Z0-9]+_)?PNS[0-9]{3}$" },
            prerequisite = new { @enum = new[] { "None", "Linked", "Alternative" } },
            isKeystone = new { type = "boolean" }
        });

        WriteSchema(schemasDir, "BaseItemData.json", "BaseItemData", ["id", "name", "slot", "itemClass"], new
        {
            id = new { type = "string", pattern = "^(MOD_[A-Z0-9]+_)?BASE[0-9]{3}$" },
            slot = new { @enum = new[] { "MainHand", "OffHand", "Helm", "Chest", "Gloves", "Boots", "Amulet", "RingLeft", "RingRight", "Quiver" } }
        });

        WriteSchema(schemasDir, "AffixData.json", "AffixData", ["id", "slot", "scope", "modifierTemplate", "tiers", "weight"], new
        {
            id = new { type = "string", pattern = "^(MOD_[A-Z0-9]+_)?AFX_[A-Z0-9_]+$" },
            slot = new { @enum = new[] { "Prefix", "Suffix" } },
            scope = new { @enum = new[] { "Global", "Local" } }
        });

        WriteSchema(schemasDir, "UniqueItemData.json", "UniqueItemData", ["id", "name", "baseItemId", "requiredItemLevel", "uniqueEffects", "flavorText"], new
        {
            id = new { type = "string", pattern = "^(MOD_[A-Z0-9]+_)?UNI[0-9]{3}$" },
            requiredItemLevel = new { type = "integer", minimum = 1, maximum = 80 }
        });

        WriteSchema(schemasDir, "MonsterData.json", "MonsterData", ["id", "name", "kind", "maxHealth", "baseDamage"], new
        {
            id = new { type = "string", pattern = "^(MOD_[A-Z0-9]+_)?(MON[0-9]{3}|(B|SB)[0-9]{2})$" },
            kind = new { @enum = new[] { "NormalMonster", "EliteMonster", "Boss" } }
        });

        WriteSchema(schemasDir, "MonsterModData.json", "MonsterModData", ["id", "name", "scope", "weight"], new
        {
            id = new { type = "string", pattern = "^(MOD_[A-Z0-9]+_)?MM[0-9]{2}$" },
            scope = new { @enum = new[] { "Defensive", "Offensive", "OnDeath", "Aura", "OnHit", "ControlImmune", "Damage" } }
        });

        WriteSchema(schemasDir, "LootTableData.json", "LootTableData", ["id", "kind", "entries"], new
        {
            id = new { type = "string", pattern = "^(MOD_[A-Z0-9]+_)?(LOT|LTT)_[A-Z0-9_]+$" },
            kind = new { @enum = new[] { "Loot", "Spawn" } }
        });

        WriteSchema(schemasDir, "MapData.json", "MapData", ["id", "name", "kind", "recommendedLevel", "spawnBudget", "spawnTableId", "lootTableId"], new
        {
            id = new { type = "string", pattern = "^(MOD_[A-Z0-9]+_)?AR[0-9]{2}$" },
            layout = new { @enum = new[] { "Linear", "Rooms", "ArenaSingle", "Hub", "Crossroads", "CourtyardGrid", "CanyonSplit", "SpiralDescent" } },
            sizePreset = new { @enum = new[] { "Small", "Medium", "Large" } }
        });

        WriteSchema(schemasDir, "ActData.json", "ActData", ["id", "titleKey", "order", "areaIds", "completionType", "completionRefId"], new
        {
            id = new { type = "string", pattern = "^(MOD_[A-Z0-9]+_)?ACT[0-9]{2}$" },
            completionType = new { @enum = new[] { "ExitReached", "BossKilled", "AreaCleared" } }
        });

        WriteSchema(schemasDir, "MapModifierData.json", "MapModifierData", ["id", "nameKey", "scope", "modifier", "weight"], new
        {
            id = new { type = "string", pattern = "^(MOD_[A-Z0-9]+_)?MPD[0-9]{2}$" },
            scope = new { @enum = new[] { "Monster", "Player", "Loot" } }
        });

        WriteSchema(schemasDir, "HazardData.json", "HazardData", ["id", "name", "areaIds", "windupSeconds"], new
        {
            id = new { type = "string", pattern = "^(MOD_[A-Z0-9]+_)?HZ_[0-9]{2}$" }
        });

        WriteSchema(schemasDir, "AchievementData.json", "AchievementData", ["id", "nameKey", "descriptionKey", "category", "requirements"], new
        {
            id = new { type = "string", pattern = "^(MOD_[A-Z0-9]+_)?ACH[0-9]{3}$" },
            category = new { @enum = new[] { "Combat", "Progression", "Loot", "Endgame", "Secrets" } }
        });

        WriteSchema(schemasDir, "LoreEntry.json", "LoreEntry", ["id", "kind", "name", "bodyKey"], new
        {
            id = new { type = "string", pattern = "^(MOD_[A-Z0-9]+_)?LRE[0-9]{3}$" },
            kind = new { @enum = new[] { "Area", "Monster", "Boss", "Item", "Faction", "LoreFragment", "Tip" } }
        });

        WriteSchema(schemasDir, "DropTableV2.json", "DropTableV2", ["id", "pools"], new
        {
            id = new { type = "string", pattern = "^(MOD_[A-Z0-9]+_)?DRP_[A-Z0-9_]+$" },
            commonWeight = new { type = "integer", minimum = 0 },
            magicWeight = new { type = "integer", minimum = 0 },
            rareWeight = new { type = "integer", minimum = 0 },
            uniqueWeight = new { type = "integer", minimum = 0 }
        });

        WriteSchema(schemasDir, "CanonicalCurrencyDef.json", "CanonicalCurrencyDef", ["id", "displayName", "subunitValue"], new
        {
            id = new { type = "string", pattern = "^CUR_[A-Z0-9_]+$" },
            subunitValue = new { type = "integer", minimum = 1 },
            isPrimaryTradeUnit = new { type = "boolean" }
        });

        WriteSchema(schemasDir, "BossEncounterData.json", "BossEncounterData", ["id", "bossMonsterId", "areaId", "phaseScripts", "onKillEffects"], new
        {
            id = new { type = "string", pattern = "^ENC_[A-Z0-9_]+$" },
            enrageSeconds = new { type = "number", minimum = 1 }
        });

        WriteSchema(schemasDir, "QuestDefinition.json", "QuestDefinition", ["id", "actId", "category", "titleKey", "steps", "rewards"], new
        {
            id = new { type = "string", pattern = "^QST_[A-Z0-9_]+$" },
            category = new { @enum = new[] { "Main", "Side", "Bounty", "Event" } }
        });

        WriteSchema(schemasDir, "NpcDefinition.json", "NpcDefinition", ["id", "name", "areaId", "lines"], new
        {
            id = new { type = "string", pattern = "^(MOD_[A-Z0-9]+_)?NPC_[A-Z0-9_]+$" }
        });

        WriteSchema(schemasDir, "ItemComponentData.json", "ItemComponentData", ["id", "name", "allowedSlots", "modifiers"], new
        {
            id = new { type = "string", pattern = "^(MOD_[A-Z0-9]+_)?CMP[0-9]{3,4}$" },
            name = new { type = "string" }
        });

        WriteSchema(schemasDir, "CurrencyOrbData.json", "CurrencyOrbData", ["id", "name", "orbType"], new
        {
            id = new { type = "string", pattern = "^(MOD_[A-Z0-9]+_)?ORB_[A-Z0-9_]+$" },
            name = new { type = "string" }
        });

        WriteSchema(schemasDir, "MonsterInfrequentData.json", "MonsterInfrequentData", ["id", "name", "baseItemId", "dropSourceMonsterIds"], new
        {
            id = new { type = "string", pattern = "^(MOD_[A-Z0-9]+_)?(MI|AMR)[0-9]{3,4}$" },
            baseItemId = new { type = "string" }
        });

        WriteSchema(schemasDir, "FishboneNodeData.json", "FishboneNodeData", ["id", "coreSkillId", "name", "maxRank"], new
        {
            id = new { type = "string", pattern = "^(MOD_[A-Z0-9]+_)?FB_[A-Z0-9_]+$" },
            coreSkillId = new { type = "string" },
            maxRank = new { type = "integer", minimum = 1 }
        });

        WriteSchema(schemasDir, "ItemRulesPack.json", "ItemRulesPack", ["rarityRules", "craftingRules"], new
        {
            schemaVersion = new { type = "string" },
            rarityRules = new { type = "array" },
            craftingRules = new { type = "array" }
        });

        WriteSchema(schemasDir, "EconomyRulesPack.json", "EconomyRulesPack", ["primaryCurrencyId", "subunitLadder", "marketBurnFeePercent"], new
        {
            schemaVersion = new { type = "string" },
            primaryCurrencyId = new { type = "string" },
            subunitLadder = new { type = "object" },
            marketBurnFeePercent = new { type = "integer", minimum = 0, maximum = 50 },
            salvageYieldRatioCap = new { type = "number", minimum = 0, maximum = 1 },
            mythicComponentMinAreaLevel = new { type = "integer", minimum = 1 }
        });

        WriteSchema(schemasDir, "ContentPackManifest.json", "ContentPackManifest", ["packId", "contentVersion", "kind"], new
        {
            packId = new { type = "string" },
            contentVersion = new { type = "string" },
            kind = new { type = "string" },
            dependencies = new { type = "array", items = new { type = "string" } },
            idPrefixes = new { type = "array", items = new { type = "string" } },
            localeDomains = new { type = "array", items = new { type = "string" } }
        });
    }

    public static void ExportCatalogToDirectory(ContentRegistry reg, string dataDir)
    {
        WriteCollection(dataDir, "StatusEffects", reg.StatusEffects, x => x.Id);
        WriteCollection(dataDir, "Triggers", reg.Triggers, x => x.Id);
        WriteCollection(dataDir, "Skills", reg.Skills, x => x.Id);
        WriteCollection(dataDir, "Supports", reg.Supports, x => x.Id);
        WriteCollection(dataDir, "Passives", reg.PassiveNodes, x => x.Id);
        WriteCollection(dataDir, "BaseItems", reg.BaseItems, x => x.Id);
        WriteCollection(dataDir, "Affixes", reg.Affixes, x => x.Id);
        WriteCollection(dataDir, "Uniques", reg.UniqueItems, x => x.Id);
        WriteCollection(dataDir, "Monsters", reg.Monsters, x => x.Id);
        WriteCollection(dataDir, "MonsterMods", reg.MonsterMods, x => x.Id);
        WriteCollection(dataDir, "LootTables", reg.LootTables, x => x.Id);
        WriteCollection(dataDir, "Maps", reg.Maps, x => x.Id);
        WriteCollection(dataDir, "Acts", reg.Acts, x => x.Id);
        WriteCollection(dataDir, "MapModifiers", reg.MapModifiers, x => x.Id);
        WriteCollection(dataDir, "Hazards", reg.Hazards, x => x.Id);
        WriteCollection(dataDir, "Achievements", reg.Achievements, x => x.Id);
        WriteCollection(dataDir, "Lore", reg.LoreEntries, x => x.Id);
        WriteCollection(dataDir, "DropTables", reg.DropTables, x => x.Id);
        WriteCollection(dataDir, "Currencies", reg.Currencies, x => x.Id);
        WriteCollection(dataDir, "Components", reg.Components, x => x.Id);
        WriteCollection(dataDir, "CraftingOrbs", reg.CraftingOrbs, x => x.Id);
        WriteCollection(dataDir, "AshmarkedRelics", reg.MonsterInfrequents, x => x.Id);
        WriteCollection(dataDir, "BossEncounters", reg.BossEncounters, x => x.Id);
        WriteCollection(dataDir, "Quests", reg.Quests, x => x.Id);
        WriteCollection(dataDir, "Npcs", reg.Npcs, x => x.Id);
        WriteCollection(dataDir, "FishboneNodes", reg.FishboneNodes, x => x.Id);

        string rulesDir = Path.Combine(dataDir, "Rules");
        Directory.CreateDirectory(rulesDir);
        File.WriteAllText(Path.Combine(rulesDir, "item_rules.json"), JsonSerializer.Serialize(reg.ItemRules, JsonOptions));
        File.WriteAllText(Path.Combine(rulesDir, "economy.json"), JsonSerializer.Serialize(reg.EconomyRules, JsonOptions));

        string localesDir = Path.Combine(dataDir, "locales");
        Directory.CreateDirectory(localesDir);
        var enJson = JsonSerializer.Serialize(Loc.SnapshotLocale("en"), JsonOptions);
        var viJson = JsonSerializer.Serialize(Loc.SnapshotLocale("vi"), JsonOptions);
        File.WriteAllText(Path.Combine(localesDir, "en.json"), enJson);
        File.WriteAllText(Path.Combine(localesDir, "vi.json"), viJson);
        File.WriteAllText(Path.Combine(dataDir, "locale_en.json"), enJson);
        File.WriteAllText(Path.Combine(dataDir, "locale_vi.json"), viJson);
    }

    public static ContentRegistry LoadFromDirectory(string dataDir)
    {
        var reg = new ContentRegistry();
        string locEnNew = Path.Combine(dataDir, "locales", "en.json");
        string locViNew = Path.Combine(dataDir, "locales", "vi.json");
        string locEnFile = File.Exists(locEnNew) ? locEnNew : Path.Combine(dataDir, "locale_en.json");
        string locViFile = File.Exists(locViNew) ? locViNew : Path.Combine(dataDir, "locale_vi.json");
        if (File.Exists(locEnFile))
        {
            var strings = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(locEnFile), JsonOptions);
            if (strings != null) Loc.RegisterLocaleRange("en", strings);
        }
        if (File.Exists(locViFile))
        {
            var stringsVi = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(locViFile), JsonOptions);
            if (stringsVi != null) Loc.RegisterLocaleRange("vi", stringsVi);
        }

        ReadCollection<StatusEffectDefinition>(dataDir, "StatusEffects", x => reg.StatusEffects[x.Id] = x);
        ReadCollection<TriggerData>(dataDir, "Triggers", x => reg.Triggers[x.Id] = x);
        ReadCollection<SkillData>(dataDir, "Skills", x => reg.Skills[x.Id] = x);
        ReadCollection<SupportData>(dataDir, "Supports", x => reg.Supports[x.Id] = x);
        ReadCollection<PassiveNodeData>(dataDir, "Passives", x => reg.PassiveNodes[x.Id] = x);
        ReadCollection<BaseItemData>(dataDir, "BaseItems", x => reg.BaseItems[x.Id] = x);
        ReadCollection<AffixData>(dataDir, "Affixes", x => reg.Affixes[x.Id] = x);
        ReadCollection<UniqueItemData>(dataDir, "Uniques", x => reg.UniqueItems[x.Id] = x);
        ReadCollection<MonsterData>(dataDir, "Monsters", x => reg.Monsters[x.Id] = x);
        ReadCollection<MonsterData>(dataDir, "CoreBosses", x => reg.Monsters.TryAdd(x.Id, x));
        ReadCollection<MonsterModData>(dataDir, "MonsterMods", x => reg.MonsterMods[x.Id] = x);
        ReadCollection<LootTableData>(dataDir, "LootTables", x => reg.LootTables[x.Id] = x);
        ReadCollection<MapData>(dataDir, "Maps", x => reg.Maps[x.Id] = x);
        ReadCollection<MapData>(dataDir, "CoreMaps", x => reg.Maps.TryAdd(x.Id, x));
        ReadCollection<ActData>(dataDir, "Acts", x => reg.Acts[x.Id] = x);
        ReadCollection<MapModifierData>(dataDir, "MapModifiers", x => reg.MapModifiers[x.Id] = x);
        ReadCollection<HazardData>(dataDir, "Hazards", x => reg.Hazards[x.Id] = x);
        ReadCollection<AchievementData>(dataDir, "Achievements", x => reg.Achievements[x.Id] = x);
        ReadCollection<LoreEntryData>(dataDir, "Lore", x => reg.LoreEntries[x.Id] = x);
        ReadCollection<DropTableV2>(dataDir, "DropTables", x => reg.DropTables[x.Id] = x);
        ReadCollection<CanonicalCurrencyDef>(dataDir, "Currencies", x => reg.Currencies[x.Id] = x);
        ReadCollection<ItemComponentData>(dataDir, "Components", x => reg.Components[x.Id] = x);
        ReadCollection<CurrencyOrbData>(dataDir, "CraftingOrbs", x => reg.CraftingOrbs[x.Id] = x);
        ReadCollection<MonsterInfrequentData>(dataDir, "AshmarkedRelics", x => reg.MonsterInfrequents[x.Id] = x);
        ReadCollection<BossEncounterData>(dataDir, "BossEncounters", x => reg.BossEncounters[x.Id] = x);
        ReadCollection<QuestDefinition>(dataDir, "Quests", x => reg.Quests[x.Id] = x);
        ReadCollection<NpcDefinition>(dataDir, "Npcs", x => reg.Npcs[x.Id] = x);
        ReadCollection<FishboneNodeData>(dataDir, "FishboneNodes", x => reg.FishboneNodes[x.Id] = x);

        string itemRulesFile = Path.Combine(dataDir, "Rules", "item_rules.json");
        if (File.Exists(itemRulesFile))
        {
            var parsedRules = JsonSerializer.Deserialize<ItemRulesPack>(File.ReadAllText(itemRulesFile), JsonOptions);
            if (parsedRules != null) reg.ItemRules = parsedRules;
        }
        string economyRulesFile = Path.Combine(dataDir, "Rules", "economy.json");
        if (File.Exists(economyRulesFile))
        {
            var parsedEcon = JsonSerializer.Deserialize<EconomyRulesPack>(File.ReadAllText(economyRulesFile), JsonOptions);
            if (parsedEcon != null) reg.EconomyRules = parsedEcon;
        }

        CatalogExtensionFactory.PopulateCatalogExtensions(reg);
        DropTableCatalogFactory.PopulateDropTablesAndCurrencies(reg);
        BossEncounterCatalogFactory.PopulateBossEncounters(reg);
        QuestCatalogFactory.PopulateNpcsAndQuests(reg);
        if (reg.FishboneNodes.Count == 0)
        {
            foreach (var fb in FishboneSkillTree.CreateCanonicalCatalog())
            {
                reg.FishboneNodes[fb.Id] = fb;
            }
        }
        return reg;
    }

    private static void WriteSchema(string schemasDir, string filename, string title, string[] required, object properties)
    {
        var payload = new Dictionary<string, object>
        {
            ["$schema"] = "http://json-schema.org/draft-07/schema#",
            ["$id"] = $"https://rpg-framework.local/schemas/{filename}",
            ["title"] = title,
            ["type"] = "object",
            ["required"] = required,
            ["properties"] = properties
        };
        File.WriteAllText(Path.Combine(schemasDir, filename), JsonSerializer.Serialize(payload, JsonOptions));
    }

    private static void WriteCollection<T>(string root, string folder, Dictionary<string, T> dict, Func<T, string> getId)
    {
        string dir = Path.Combine(root, folder);
        Directory.CreateDirectory(dir);
        foreach (var item in dict.Values)
        {
            string file = Path.Combine(dir, $"{getId(item)}.json");
            File.WriteAllText(file, JsonSerializer.Serialize(item, JsonOptions));
        }
    }

    private static void ReadCollection<T>(string root, string folder, Action<T> add)
    {
        string dir = Path.Combine(root, folder);
        if (!Directory.Exists(dir)) return;
        foreach (string file in Directory.GetFiles(dir, "*.json").OrderBy(f => f, StringComparer.Ordinal))
        {
            var item = JsonSerializer.Deserialize<T>(File.ReadAllText(file), JsonOptions);
            if (item != null) add(item);
        }
    }
}

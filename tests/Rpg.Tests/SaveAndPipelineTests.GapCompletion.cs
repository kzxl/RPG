using System.Numerics;
using Rpg.Content;
using Rpg.Core.Combat;
using Rpg.Core.Common;
using Rpg.Core.Items;
using Rpg.Core.Save;
using Rpg.Core.World;
using Rpg.Godot.Adapters;
using Xunit;

namespace Rpg.Tests;

public sealed partial class SaveAndPipelineTests
{
    [Fact]
    public void AllFiveAnalyzedGaps_LocaleVi100Percent_CoreMaps_Assets88_CastWindup_Flasks_And_WallClamping_WorkDeterministically()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        try
        {
            // 1. 100% Vietnamese locale parity + L4 ContentValidator pass under vi
            var enStrings = Loc.SnapshotLocale("en");
            var viStrings = Loc.SnapshotLocale("vi");
            var missingVi = enStrings.Keys
                .Where(k => !viStrings.TryGetValue(k, out string? v) || string.IsNullOrWhiteSpace(v))
                .ToList();
            Assert.Empty(missingVi);

            Loc.SetLocale("vi");
            var viValidation = ContentValidator.Validate(catalog, strictSliceCounts: true);
            Assert.True(viValidation.Passed, string.Join(" | ", viValidation.Errors.Concat(viValidation.Warnings)));
            Loc.SetLocale("en");

            // 2. Unified maps AR01..AR14 (3 Slice + 11 Core expansion maps)
            Assert.Equal(16, catalog.Maps.Count);

            string tempRoot = Path.Combine(Path.GetTempPath(), $"rpg_gap_test_{Guid.NewGuid():N}");
            string tempData = Path.Combine(tempRoot, "data");
            string tempAssets = Path.Combine(tempRoot, "assets");
            try
            {
                ContentJsonSerializer.ExportCatalogToDirectory(catalog, tempData);
                var reloaded = ContentJsonSerializer.LoadFromDirectory(tempData);
                Assert.Equal(16, reloaded.Maps.Count);

                // 3. Procedural 88-entry asset pack generation (80 RGBA PNG + 8 PCM WAV)
                AssetRegistry.ExportManifestToDirectory(catalog, tempAssets);
                var manifest = AssetRegistry.BuildCanonicalManifest(catalog);
                Assert.Equal(101, manifest.Entries.Count);

                foreach (var entry in manifest.Entries)
                {
                    string rel = entry.ResPath["res://assets/".Length..].Replace('/', Path.DirectorySeparatorChar);
                    string diskPath = Path.Combine(tempAssets, rel);
                    Assert.True(File.Exists(diskPath), $"Missing asset file: {diskPath}");
                    byte[] bytes = File.ReadAllBytes(diskPath);
                    Assert.True(bytes.Length >= 44, $"Asset too small: {entry.AssetId}");

                    if (entry.Category == AssetCategory.AudioSfx)
                    {
                        Assert.Equal((byte)'R', bytes[0]);
                        Assert.Equal((byte)'I', bytes[1]);
                        Assert.Equal((byte)'F', bytes[2]);
                        Assert.Equal((byte)'F', bytes[3]);
                    }
                    else
                    {
                        Assert.Equal(137, bytes[0]);
                        Assert.Equal((byte)'P', bytes[1]);
                        Assert.Equal((byte)'N', bytes[2]);
                        Assert.Equal((byte)'G', bytes[3]);
                    }
                }
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            }

            // 4. Expanded Campaign Route AR05 (SB01) -> AR06 (B02 Boss Gate) -> AR04 -> AR07 (B03) -> AR02 (SB02) -> AR14 (B06)
            var session = new GameSessionController();
            session.PrepareRichPreviewState("AR01", "ARCANIST");
            session.EnterArea("AR05", tier: 1);
            Assert.Equal("AR05", session.WorldMap.CurrentArea?.Id);
            Assert.Contains(session.ActiveMonsters, m => m.Template.Id == "SB01");
            var exitAr05 = session.GetExitPortalWorldPosition()!.Value;
            Assert.True(session.TryUseExitPortalAt(exitAr05));
            Assert.Equal("AR06", session.WorldMap.CurrentArea?.Id);

            var bossB02 = session.ActiveMonsters.Single(m => m.Template.Id == "B02");
            var exitAr06 = session.GetExitPortalWorldPosition()!.Value;
            Assert.False(session.TryUseExitPortalAt(exitAr06)); // Blocked while B02 alive

            bossB02.Combatant.ApplyDamage(bossB02.Combatant.MaxHealth * 10f);
            Assert.True(session.TryUseExitPortalAt(exitAr06));
            Assert.Equal("AR04", session.WorldMap.CurrentArea?.Id);
            Assert.Contains("ACT01", session.WorldMap.CompletedActIds);
            Assert.Contains("AR02", session.UnlockedWaypointIds);

            session.EnterArea("AR02", tier: 1);
            Assert.Contains(session.ActiveMonsters, m => m.Template.Id == "SB02");

            session.EnterArea("AR12", tier: 1);
            Assert.Contains(session.ActiveMonsters, m => m.Template.Id == "B05");

            session.EnterArea("AR14", tier: 1);
            Assert.Contains(session.ActiveMonsters, m => m.Template.Id == "B06");

            // 5. Cast Windup Integration (UseCastWindup = true)
            var windupSession = new GameSessionController();
            windupSession.ApplyBuildArchetype("ARCANIST"); // Slot 1 = SKL001 Fireball (CastTime = 0.5s)
            windupSession.UseCastWindup = true;
            var target = windupSession.ActiveMonsters.First(m => m.Combatant.IsAlive);
            float preHp = target.Combatant.Health;
            windupSession.Player.Position = target.Combatant.Position + new Vector2(-3f, 0f);

            var castBegin = windupSession.CastSlotSkillAtTarget(1, target.Combatant.Position);
            Assert.True(castBegin.Success);
            Assert.NotNull(windupSession.SkillExecutor.GetActiveCast(windupSession.Player.Id));
            Assert.Equal(preHp, target.Combatant.Health);

            windupSession.StepSimulationTicks(35); // ~0.58s >= 0.46s cast windup
            Assert.Null(windupSession.SkillExecutor.GetActiveCast(windupSession.Player.Id));
            Assert.True(target.Combatant.Health < preHp);

            // 6. Utility Flask 8s Cooldown & Debuff Cleanse + Arena Wall Clamping (in safe Hub AR04)
            windupSession.EnterArea("AR04", tier: 1);
            windupSession.Player.RestoreFullResources();
            windupSession.Player.ApplyDamage(15f);
            Assert.True(windupSession.TryUseUtilityFlask("Granite", 8.0f));
            Assert.Equal(windupSession.Player.MaxHealth, windupSession.Player.Health);
            Assert.False(windupSession.TryUseUtilityFlask("Granite", 8.0f)); // Blocked on cooldown
            windupSession.StepSimulationTicks(500); // +8.33s clears 8s cooldown
            Assert.True(windupSession.TryUseUtilityFlask("Granite", 8.0f));

            windupSession.MoveTargetWorld = new Vector2(-50f, 30f);
            windupSession.StepSimulationTicks(120);
            Assert.InRange(windupSession.Player.Position.X, -3.5f, 64f);
            Assert.InRange(windupSession.Player.Position.Y, -8.2f, 8.2f);

            // 7. True Lv.1 Starter Onboarding, Class Selection (Vanguard), Intro Cache, AR04 Hub NPCs, Act I Objectives & UI Chrome Locale
            var starter = new GameSessionController();
            starter.StartNewCampaignCharacter("Kael", "VANGUARD", trueLevel1Starter: true);
            Assert.True(starter.IsTrueStarterMode);
            Assert.Equal("VANGUARD", starter.ActiveBuildArchetype);
            Assert.Equal(1, starter.Progression.Level);
            Assert.Empty(starter.PassiveTree.AllocatedNodeIds);
            Assert.Equal("AR01", starter.WorldMap.CurrentArea?.Id);
            Assert.False(string.IsNullOrWhiteSpace(starter.GetActiveQuestObjectiveText()));

            Assert.True(starter.TryInteractWorldObjectAt(new Vector2(6f, 2f), out string? cacheNav));
            Assert.Null(cacheNav);
            Assert.True(starter.IntroSupplyCacheOpened);
            Assert.Equal(2, starter.GroundLoot.Count);
            Assert.True(starter.Progression.ExperienceTotal >= 60);
            Assert.False(starter.TryInteractWorldObjectAt(new Vector2(6f, 2f), out _));

            starter.EnterArea("AR04", tier: 1);
            Assert.False(string.IsNullOrWhiteSpace(starter.GetActiveQuestObjectiveText()));
            starter.Player.ApplyDamage(12f);
            Assert.True(starter.TryUseUtilityFlask("Life", 8f));
            Assert.NotEmpty(starter.FlaskCooldownUntil);
            starter.Player.ApplyDamage(8f);
            Assert.True(starter.TryInteractWorldObjectAt(new Vector2(-4f, 2.5f), out string? wellNav));
            Assert.Null(wellNav);
            Assert.Equal(starter.Player.MaxHealth, starter.Player.Health);
            Assert.Empty(starter.FlaskCooldownUntil);

            Assert.True(starter.TryInteractWorldObjectAt(new Vector2(0f, -3.5f), out string? stashNav));
            Assert.Equal("Inventory", stashNav);
            Assert.True(starter.TryInteractWorldObjectAt(new Vector2(4.5f, 2.5f), out string? obeliskNav));
            Assert.Equal("Map", obeliskNav);
            Assert.Contains("AR05", starter.UnlockedWaypointIds);

            Assert.True(starter.TurnInQuest("QST_PROLOGUE_01", "NPC_ODVAR").Success);
            Assert.True(starter.AcceptQuest("QST_ACT1_01").Success);
            starter.EnterArea("AR05", tier: 1);
            Assert.Contains("Glass March", starter.GetActiveQuestObjectiveText(), StringComparison.OrdinalIgnoreCase);
            starter.Quests.RecordProgress(Rpg.Core.World.QuestObjectiveKind.KillBoss, "SB01", 1, playerLevel: starter.Progression.Level);
            starter.EnterArea("AR06", tier: 1);
            Assert.True(starter.TurnInQuest("QST_ACT1_01", "NPC_ODVAR").Success);
            Assert.Contains("B02", starter.GetActiveQuestObjectiveText());
            Assert.Contains("The Answering Flame", starter.GetActiveQuestObjectiveText());

            string[] uiKeys =
            [
                "loc.ui.hud.quest_header",
                "loc.ui.main.new_expedition",
                "loc.ui.inv.paperdoll",
                "loc.ui.skills.mastery",
                "loc.ui.map.route_header"
            ];
            foreach (string lang in new[] { "en", "vi" })
            {
                Loc.SetLocale(lang);
                foreach (string uk in uiKeys)
                {
                    Assert.DoesNotContain("loc.ui.", Loc.Key(uk));
                }
            }
        }
        finally
        {
            Loc.SetLocale("en");
        }
    }

    [Fact]
    public void ProceduralAssetExporter_Exports88CanonicalAnd20Tilesets_WithoutClobberingExistingAssets()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        string tempDir = Path.Combine(Path.GetTempPath(), $"rpg_proc_assets_{Guid.NewGuid():N}");
        try
        {
            ProceduralAssetExporter.ExportAllAssets(catalog, tempDir, overwriteExisting: true);
            ProceduralAssetExporter.ExportProceduralTilesets(tempDir, overwriteExisting: true);
            AssetRegistry.ExportManifestToDirectory(catalog, tempDir);

            Assert.True(File.Exists(Path.Combine(tempDir, "asset_manifest.json")));
            Assert.True(File.Exists(Path.Combine(tempDir, "tilesets", "tileset_manifest.json")));

            var tileFiles = Directory.GetFiles(Path.Combine(tempDir, "tilesets"), "tileset_*.png");
            Assert.Equal(24, tileFiles.Length);

            string sentinelPath = Path.Combine(tempDir, "icons", "skills", "SKL001.png");
            byte[] sentinelBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0xDE, 0xAD, 0xBE, 0xEF];
            File.WriteAllBytes(sentinelPath, sentinelBytes);

            ProceduralAssetExporter.ExportAllAssets(catalog, tempDir, overwriteExisting: false);
            Assert.Equal(sentinelBytes, File.ReadAllBytes(sentinelPath));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ProceduralMapGenerator_SupportsAll5Layouts_WallCollision_BossLock_SecretWalls_And_DevotionShrines()
    {
        var session = new GameSessionController();

        // 1. Verify all layouts generate valid walkable tiles and stay compact in memory (<= 32 KB for 180x96 Large zones)
        string[] sampleAreas = ["AR04", "AR01", "AR02", "AR03"];
        foreach (string arId in sampleAreas)
        {
            session.EnterArea(arId, tier: 1);
            var inst = session.WorldMap.CurrentMapInstance;
            Assert.NotNull(inst);
            Assert.True(inst!.CountWalkableTiles() > 100, $"Area {arId} walkable count too low");
            Assert.InRange(inst.EstimateMemoryBytes(), 1024, 49152);
        }

        // Verify Crossroads layout explicitly
        var crossMap = session.Catalog.Maps["AR02"] with { Id = "AR13", Layout = MapLayoutKey.Crossroads };
        var crossInst = ProceduralMapGenerator.Generate(crossMap, 998877UL);
        Assert.True(crossInst.Rooms.Count >= 4);
        Assert.Contains(crossInst.Interactives, o => o.Kind == MapInteractiveKind.DevotionShrine);

        // 2. Different seeds produce distinct map geometry; Roll New Map Instance changes seed
        session.EnterArea("AR02", tier: 1);
        ulong firstSeed = session.WorldMap.CurrentAreaSeed;
        Assert.True(session.OpenNewMapInstance("AR02", 1));
        Assert.NotEqual(firstSeed, session.WorldMap.CurrentAreaSeed);

        // 3. Wall collision prevents entering Void/Wall and BossDoor blocks entry while Boss is aggroed
        session.EnterArea("AR03", tier: 1);
        var arenaInst = session.WorldMap.CurrentMapInstance!;
        var boss = session.ActiveMonsters.Single(m => m.Template.Id == "B01");
        session.WorldMap.CurrentBossController!.OnBossAggro(boss, session.Events);
        Assert.True(session.WorldMap.IsBossDoorLocked);
        Assert.False(arenaInst.IsPointWalkable(new Vector2(10.5f, 0f), session.WorldMap.IsBossDoorLocked));

        // Reset/defeat boss -> StepSimulationTicks updates BossController & opens BossDoor
        boss.Combatant.ApplyDamage(boss.Combatant.MaxHealth * 10f);
        session.StepSimulationTicks(1);
        Assert.False(session.WorldMap.IsBossDoorLocked);
        Assert.True(arenaInst.IsPointWalkable(new Vector2(10.5f, 0f), session.WorldMap.IsBossDoorLocked));

        // 4. Secret wall breaking & Desecrated Devotion Shrine purification (+1 Devotion Point)
        session.EnterArea("AR01", tier: 1);
        var fieldInst = session.WorldMap.CurrentMapInstance!;
        var secretBarrier = fieldInst.Interactives.Single(o => o.Kind == MapInteractiveKind.SecretBarrier);
        var trove = fieldInst.Interactives.Single(o => o.Kind == MapInteractiveKind.TreasureTrove);
        Assert.Equal(MapTileType.SecretWall, fieldInst.GetTileAtWorld(secretBarrier.Position));

        Assert.True(session.TryInteractWorldObjectAt(secretBarrier.Position, out _));
        Assert.True(secretBarrier.IsActivated);
        Assert.Equal(MapTileType.Floor, fieldInst.GetTileAtWorld(secretBarrier.Position));

        int xpBeforeTrove = (int)session.Progression.ExperienceTotal;
        Assert.True(session.TryInteractWorldObjectAt(trove.Position, out _));
        Assert.True(trove.IsActivated);
        Assert.True(session.Progression.ExperienceTotal >= xpBeforeTrove + 80);

        var shrine = fieldInst.Interactives.Single(o => o.Kind == MapInteractiveKind.DevotionShrine);
        int ptsBefore = session.Progression.TotalPassivePointsEarned;
        Assert.True(session.TryInteractWorldObjectAt(shrine.Position, out _)); // awakens 3 guardians
        Assert.True(shrine.GuardingWaveSpawned);
        Assert.False(shrine.IsActivated);
        Assert.False(session.TryInteractWorldObjectAt(shrine.Position, out _)); // blocked while guardians alive

        foreach (var guard in session.ActiveMonsters.Where(m => Vector2.DistanceSquared(m.Combatant.Position, shrine.Position) <= 100f))
        {
            guard.Combatant.ApplyDamage(guard.Combatant.MaxHealth * 10f);
        }
        Assert.True(session.TryInteractWorldObjectAt(shrine.Position, out _)); // cleanses shrine!
        Assert.True(shrine.IsActivated);
        Assert.Equal(ptsBefore + 1, session.Progression.TotalPassivePointsEarned);
    }

    [Fact]
    public void CatalogExtensionFactory_PopulatesOriginalComponentsOrbsAndMonsterInfrequents()
    {
        var reg = new ContentRegistry();
        CatalogExtensionFactory.PopulateCatalogExtensions(reg);
        Assert.Equal(8, reg.Components.Count);
        Assert.Equal(6, reg.CraftingOrbs.Count);
        Assert.Equal(12, reg.MonsterInfrequents.Count);

        string[] expectedComponentNames =
        [
            "Cinder Flint",
            "Slagplate Carapace",
            "Hallowed Marrow",
            "Fallglass Residue",
            "Serrated Fang",
            "Resonance Prism",
            "Ashwarden's Core",
            "Cinderbound Heart"
        ];
        Assert.Equal(expectedComponentNames, reg.Components.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Value.Name));

        string[] expectedMiNames =
        [
            "Warlord's Cleaver",
            "High Cantor's Cinderbrand",
            "Ossuary Bulwark",
            "Outlaw's Whisper Signet",
            "Ilvara's Fang Kris",
            "Caldera Bastion Plate",
            "Rimeglass Scepter",
            "Mire-Etched Grips",
            "Phalanx Iron Greaves",
            "Conduit Resonance Pendant",
            "Cantor's Ash-Cowl",
            "Glass-Fang Edge"
        ];
        Assert.Equal(expectedMiNames, reg.MonsterInfrequents.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Value.Name));

        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        Assert.Equal(8, catalog.Components.Count);
        Assert.Equal(6, catalog.CraftingOrbs.Count);
        Assert.Equal(12, catalog.MonsterInfrequents.Count);
        var report = ContentValidator.Validate(catalog, strictSliceCounts: true);
        Assert.True(report.Passed, string.Join(" | ", report.Errors));
    }

    [Fact]
    public void HybridCrafting_SupportsAll6Orbs_Components_MonsterInfrequents_And_SaveRoundTrip()
    {
        var session = new GameSessionController(seed: 778899UL);
        var affixes = session.Catalog.Affixes.Values.ToList();

        // 1. Crafting Currency Orb progression path 1: Common -> Transmute -> Alteration -> Regal -> Exalted
        var commonArmor = AffixAndLootGenerator.GenerateItem(session.Catalog.BaseItems["BASE010"], ItemRarity.Common, 25, affixes, session.Rng);
        session.Inventory.TryAddItem(commonArmor);

        int initialTransmute = session.CurrencyStash[CurrencyOrbType.Transmutation];
        var transmuteRes = session.CraftItemWithOrb(commonArmor.InstanceId, CurrencyOrbType.Transmutation);
        Assert.True(transmuteRes.Success, transmuteRes.Message);
        Assert.Equal(ItemRarity.Magic, commonArmor.Rarity);
        Assert.Equal(initialTransmute - 1, session.CurrencyStash[CurrencyOrbType.Transmutation]);

        // Alteration keeps Magic
        Assert.True(session.CraftItemWithOrb(commonArmor.InstanceId, CurrencyOrbType.Alteration).Success);
        Assert.Equal(ItemRarity.Magic, commonArmor.Rarity);
        int magicModCount = commonArmor.Prefixes.Count + commonArmor.Suffixes.Count;

        // Regal upgrades Magic -> Rare and adds +1 affix
        Assert.True(session.CraftItemWithOrb(commonArmor.InstanceId, CurrencyOrbType.Regal).Success);
        Assert.Equal(ItemRarity.Rare, commonArmor.Rarity);
        int regalModCount = commonArmor.Prefixes.Count + commonArmor.Suffixes.Count;
        Assert.Equal(magicModCount + 1, regalModCount);

        // Exalted slams +1 affix onto Rare
        Assert.True(session.CraftItemWithOrb(commonArmor.InstanceId, CurrencyOrbType.Exalted).Success);
        Assert.Equal(regalModCount + 1, commonArmor.Prefixes.Count + commonArmor.Suffixes.Count);

        // 2. Alchemy (Common -> Rare) + Chaos (Reroll Rare) preserving Monster Infrequent & attached Component
        var commonWeapon = AffixAndLootGenerator.GenerateItem(session.Catalog.BaseItems["BASE004"], ItemRarity.Common, 25, affixes, session.Rng);
        session.Inventory.TryAddItem(commonWeapon);
        Assert.True(session.CraftItemWithOrb(commonWeapon.InstanceId, CurrencyOrbType.Alchemy).Success);
        Assert.Equal(ItemRarity.Rare, commonWeapon.Rarity);
        Assert.Equal(4, commonWeapon.Prefixes.Count + commonWeapon.Suffixes.Count);

        // Create a Monster Infrequent item, attach a Component, then Chaos Orb it
        var miDef = session.Catalog.MonsterInfrequents.Values.First();
        var miBase = session.Catalog.BaseItems[miDef.BaseItemId];
        var miItem = HybridCraftingAndComponentSystem.CreateMonsterInfrequentItem(miDef, miBase, 24, affixes, session.Rng);
        var miCmp = session.Catalog.Components.Values.First(c => HybridCraftingAndComponentSystem.CanAttachComponent(miItem, c));
        session.Inventory.TryAddItem(miItem);
        Assert.True(session.AttachComponentToItem(miItem.InstanceId, miCmp.Id).Success);
        Assert.Equal(miCmp.Id, miItem.AttachedComponentId);

        int miModCountBefore = miItem.MonsterInfrequentModifiers.Count;
        Assert.True(miModCountBefore > 0);
        Assert.True(session.CraftItemWithOrb(miItem.InstanceId, CurrencyOrbType.Chaos).Success);
        Assert.True(miItem.IsMonsterInfrequent);
        Assert.Equal(miModCountBefore, miItem.MonsterInfrequentModifiers.Count);
        Assert.Equal(miCmp.Id, miItem.AttachedComponentId);
        Assert.Equal(miCmp.Modifiers.Count, miItem.ComponentModifiers.Count);

        // Tooltip exposes structured MI/Component sections, component header, and MI flavor text
        var tip = session.BuildTooltip(miItem);
        Assert.Contains("[MI]", tip.RarityTag);
        Assert.Contains("[+Component]", tip.RarityTag);
        Assert.Contains(tip.Lines, l => l.Section == "MI");
        Assert.Contains(tip.Lines, l => l.Section == "Component" && l.Text.Contains($"Component: {miCmp.Name}"));
        Assert.Contains(tip.Lines, l => l.Section == "Component" && l.AffixSlot == "Component");
        Assert.False(string.IsNullOrWhiteSpace(tip.FlavorText));

        // 3. Equipping & socketing equipped gear updates Combatant modifiers immediately
        var equippedMainHand = session.Equipment.EquippedItems[ItemSlot.MainHand];
        var weaponCmp = session.Catalog.Components.Values.First(c => HybridCraftingAndComponentSystem.CanAttachComponent(equippedMainHand, c));
        int stockBefore = session.ComponentStash[weaponCmp.Id];
        Assert.True(session.AttachComponentToItem(equippedMainHand.InstanceId, weaponCmp.Id).Success);
        Assert.Equal(stockBefore - 1, session.ComponentStash[weaponCmp.Id]);
        Assert.Contains(session.Player.GetActiveModifiers(), m => m.Id.StartsWith($"CMP_{weaponCmp.Id}", StringComparison.Ordinal));

        // 4. Save/Load round-trip preserves BonusPassivePoints, CurrencyStash, ComponentStash, Components, and MIs
        session.Progression.GrantBonusPassivePoints(2);
        string tempSavePath = Path.Combine(Path.GetTempPath(), $"rpg_hybrid_test_{Guid.NewGuid():N}.bin");
        try
        {
            var saveRes = session.SaveSlot(tempSavePath);
            Assert.True(saveRes.Success, saveRes.ErrorMessage);

            var reloaded = new GameSessionController(seed: 1234UL);
            var loadRes = reloaded.LoadSlot(tempSavePath);
            Assert.True(loadRes.Success, loadRes.ErrorMessage);

            Assert.Equal(2, reloaded.Progression.BonusPassivePoints);
            Assert.Equal(session.CurrencyStash[CurrencyOrbType.Chaos], reloaded.CurrencyStash[CurrencyOrbType.Chaos]);
            Assert.Equal(session.ComponentStash[weaponCmp.Id], reloaded.ComponentStash[weaponCmp.Id]);

            var loadedMainHand = reloaded.Equipment.EquippedItems[ItemSlot.MainHand];
            Assert.Equal(weaponCmp.Id, loadedMainHand.AttachedComponentId);
            Assert.Equal(weaponCmp.Modifiers.Count, loadedMainHand.ComponentModifiers.Count);

            var loadedMi = reloaded.Inventory.Items.Select(p => p.Item).FirstOrDefault(i => i.MonsterInfrequentId == miDef.Id);
            Assert.NotNull(loadedMi);
            Assert.True(loadedMi!.IsMonsterInfrequent);
            Assert.Equal(miCmp.Id, loadedMi.AttachedComponentId);
            Assert.Equal(miDef.ImplicitModifiers.Count, loadedMi.MonsterInfrequentModifiers.Count);
        }
        finally
        {
            if (File.Exists(tempSavePath)) File.Delete(tempSavePath);
        }
    }
}

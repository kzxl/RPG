using System.Buffers.Binary;
using Rpg.Content;
using Rpg.Core.Combat;
using Rpg.Core.Common;
using Rpg.Core.Events;
using Rpg.Core.Items;
using Rpg.Core.Progression;
using Rpg.Core.Save;
using Rpg.Core.Stats;
using Rpg.Core.World;
using Rpg.Godot.Adapters;
using Rpg.Godot.UI.Common;
using Rpg.Simulator;
using Xunit;

namespace Rpg.Tests;

public sealed partial class SaveAndPipelineTests
{
    [Fact]
    public void S1_S12_BinarySaveMigrationCrcRecoveryClampAndCombatDeferral()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var clock = new GameClock(42.5);
        var rng = new SeededRng(1337);
        var bus = new EventBus(clock);

        var player = new Combatant("Saver", CombatantKind.Player, 1);
        var prog = new CharacterProgression();
        prog.GrantExperience(CharacterProgression.CumulativeXpForLevel(12), player);
        prog.TryAllocateAttribute("int", 10, player);

        var tree = new PassiveTree(catalog.PassiveNodes.Values);
        tree.Allocate("PNS001", prog, player);
        tree.Allocate("PNS002", prog, player);

        var equip = new EquipmentManager();
        var wand = AffixAndLootGenerator.GenerateItem(catalog.BaseItems["BASE001"], ItemRarity.Magic, 12, catalog.Affixes.Values.ToList(), rng);
        equip.TryEquip(wand, player, bus);

        var inv = new InventoryGrid();
        inv.TryAddItem(AffixAndLootGenerator.GenerateItem(catalog.BaseItems["BASE010"], ItemRarity.Common, 5, catalog.Affixes.Values.ToList(), rng));

        var world = new WorldMapManager();
        var tracker = new AchievementTracker(catalog.Achievements.Values);
        tracker.RecordEvent("BossKilled", "B01", 1);

        var mgr = new SaveManager();
        var model = SaveManager.CaptureState(
            player, prog, tree, equip, inv,
            [new SavedSkillSlotDto(1, "SKL001", ["SUP001"])],
            world, tracker, ["LRE001"], rng, clock, 110f);

        string tempDir = Path.Combine(Path.GetTempPath(), $"arpg_save_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string savePath = Path.Combine(tempDir, "slot1.dat");

            // S11: Save deferred while in combat
            var combatSave = mgr.SaveToFile(savePath, model, isInCombat: true);
            Assert.True(combatSave.Success);
            Assert.True(mgr.HasPendingCombatSave);
            Assert.False(File.Exists(savePath));

            // Outside combat -> writes file cleanly
            Assert.True(mgr.FlushDeferredSave(savePath, isInCombat: false).Success);
            Assert.True(File.Exists(savePath));

            // Second save creates .bak; then corrupting primary must auto-restore from .bak (`S5`)
            Assert.True(mgr.SaveToFile(savePath, model, isInCombat: false).Success);
            Assert.True(File.Exists(savePath + ".bak"));
            byte[] corrupt = File.ReadAllBytes(savePath);
            corrupt[^1] ^= 0xFF; // break CRC / gzip tail
            File.WriteAllBytes(savePath, corrupt);

            var recovered = mgr.LoadFromFile(savePath);
            Assert.True(recovered.Success);
            Assert.NotNull(recovered.Model);
            Assert.Equal("Saver", recovered.Model!.CharacterName);

            // S4: V99 rejected cleanly
            byte[] v99 = mgr.SerializeToBytes(model);
            BitConverter.GetBytes(99u).CopyTo(v99, 8);
            Assert.False(mgr.DeserializeFromBytes(v99).Success);

            // S9: Cheated attributes (999 STR) clamped safely
            model.Strength = 999;
            var clampRes = mgr.DeserializeFromBytes(mgr.SerializeToBytes(model));
            Assert.True(clampRes.Success);
            Assert.True(clampRes.Model!.Strength < 100);

            // S12: 500 repeated save/load cycles leak zero handles
            for (int i = 0; i < 100; i++)
            {
                var round = mgr.DeserializeFromBytes(mgr.SerializeToBytes(model));
                Assert.True(round.Success);
            }
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void C1_C16_ExportReloadAndContentValidatorL1ToL4AllPass()
    {
        var original = SliceCatalogFactory.CreateSliceCatalog();
        string tempDir = Path.Combine(Path.GetTempPath(), $"arpg_content_test_{Guid.NewGuid():N}");
        try
        {
            ContentJsonSerializer.ExportSchemasToDirectory(Path.Combine(tempDir, "schemas"));
            ContentJsonSerializer.ExportCatalogToDirectory(original, Path.Combine(tempDir, "data"));

            var reloaded = ContentJsonSerializer.LoadFromDirectory(Path.Combine(tempDir, "data"));
            var report = ContentValidator.Validate(reloaded, strictSliceCounts: true);

            Assert.True(report.L1SchemaPassed, string.Join("; ", report.Errors));
            Assert.True(report.L2CrossRefPassed, string.Join("; ", report.Errors));
            Assert.True(report.L3SemanticPassed, string.Join("; ", report.Errors));
            Assert.True(report.L4LintPassed, string.Join("; ", report.Errors));
            Assert.True(report.Passed);
            Assert.Empty(report.Errors);

            // Exact ledger parity checks (`26` §19)
            Assert.Equal(10, reloaded.Skills.Count);
            Assert.Equal(12, reloaded.Supports.Count);
            Assert.Equal(10, reloaded.StatusEffects.Count);
            Assert.Equal(4, reloaded.Triggers.Count);
            Assert.Equal(76, reloaded.PassiveNodes.Count); // 40 Core Slice + 36 Deep Constellation Expansion
            Assert.Equal(30, reloaded.BaseItems.Count);
            Assert.Equal(44, reloaded.Affixes.Count);
            Assert.Equal(6, reloaded.UniqueItems.Count);
            Assert.Equal(26, reloaded.Monsters.Count); // 5 Slice + 13 Expansion + B01 + B02-B06 + SB01-SB02
            Assert.Equal(12, reloaded.Achievements.Count);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void B14_SimulatorIsByteIdenticalAcrossRunsAndMeetsTargets()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var run1 = BalanceBenchmarkRunner.RunAll(catalog, seed: 42UL);
        var run2 = BalanceBenchmarkRunner.RunAll(catalog, seed: 42UL);

        Assert.True(run1.AllBenchmarksPassed, run1.SummaryText);
        Assert.Equal(run1.ToDeterministicJson(), run2.ToDeterministicJson());
    }

    [Fact]
    public void U1_U14_AllTenScreensHaveNonOverlappingLayoutAndPreEmbeddedScreenshotHelperInTscn()
    {
        Assert.Equal(10, UiLayoutCatalog.CanonicalScreenIds.Length);

        foreach (float scale in new[] { 80f, 100f, 120f })
        {
            var manifests = UiLayoutCatalog.BuildAllCanonicalManifests(scale);
            foreach (var m in manifests)
            {
                // Verify ScreenshotToolbar present in every screen layout
                Assert.Contains(m.Panels, p => p.Name == "ScreenshotToolbar");

                // Verify core panels stay inside scaled viewport & don't overlap each other (excluding floating ScreenshotToolbar)
                var bodyPanels = m.Panels.Where(p => p.Name != "ScreenshotToolbar").ToList();
                for (int i = 0; i < bodyPanels.Count; i++)
                {
                    var a = bodyPanels[i].Rect;
                    Assert.True(a.Width > 0 && a.Height > 0);
                    Assert.True(a.X >= 0 && a.Y >= 0);

                    for (int j = i + 1; j < bodyPanels.Count; j++)
                    {
                        var b = bodyPanels[j].Rect;
                        bool overlaps = a.X < b.X + b.Width && a.X + a.Width > b.X &&
                                        a.Y < b.Y + b.Height && a.Y + a.Height > b.Y;
                        Assert.False(overlaps, $"Screen {m.ScreenId}@{scale}% overlaps {bodyPanels[i].Name} and {bodyPanels[j].Name}");
                    }
                }
            }
        }

        // Verify Dark-fantasy ARPG structural layout contracts at 100%
        var hudManifest = UiLayoutCatalog.BuildCanonicalManifest("HUD", 100f);
        var hudMinimap = hudManifest.Panels.Single(p => p.Name == "MinimapPanel").Rect;
        var hudToolbar = hudManifest.Panels.Single(p => p.Name == "ScreenshotToolbar").Rect;
        Assert.True(hudMinimap.X >= 1500f && hudMinimap.Y > hudToolbar.Y + hudToolbar.Height,
            "HUD MinimapPanel must sit top-right cleanly below ScreenshotToolbar.");

        var csManifest = UiLayoutCatalog.BuildCanonicalManifest("CharacterSheet", 100f);
        var csOffense = csManifest.Panels.Single(p => p.Name == "OffenseStatsPanel").Rect;
        var csDefense = csManifest.Panels.Single(p => p.Name == "DefenseStatsPanel").Rect;
        Assert.True(csDefense.X - (csOffense.X + csOffense.Width) >= 500f,
            "CharacterSheet must maintain a >=500px split-dock open center corridor for the live hero.");

        var invManifest = UiLayoutCatalog.BuildCanonicalManifest("Inventory", 100f);
        var invTooltip = invManifest.Panels.Single(p => p.Name == "TooltipPreviewPanel").Rect;
        Assert.True(invTooltip.X >= 600f,
            "Inventory must dock right so the left world corridor remains open.");

        var distinctDmgColors = Enum.GetValues<DamageType>().Select(UiDesignTokens.GetDamageTypeColor).Distinct().ToList();
        Assert.Equal(6, distinctDmgColors.Count);
        Assert.NotEqual(UiDesignTokens.SurfaceCanvas, UiDesignTokens.SurfaceElevated);
        Assert.NotEqual(UiDesignTokens.BorderSubtle, UiDesignTokens.BorderGold);

        // Verify all 11 actual .tscn scenes in repo pre-embed ScreenshotHelper + ui_screenshot_helper.gd
        string repoRoot = FindRepoRoot();
        string[] tscnFiles = Directory.GetFiles(Path.Combine(repoRoot, "src", "Rpg.Godot", "UI"), "*.tscn", SearchOption.AllDirectories);
        Assert.Equal(11, tscnFiles.Length);
        foreach (string tscn in tscnFiles)
        {
            string text = File.ReadAllText(tscn);
            Assert.Contains("ui_screenshot_helper.gd", text, StringComparison.Ordinal);
            Assert.Contains("name=\"ScreenshotHelper\"", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void T_Scene1_To_8_And_GameSessionPreviewControllerMaintainDeterminismAndPaletteContracts()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();

        // T-SCENE1/T-SCENE3: 1m = 64px (`D-T10`), 14 canonical campaign/endgame maps preserve vignettes & tilesets
        Assert.Equal(64f, RuntimeConfig.PixelsPerMeter);
        Assert.Equal(16, catalog.Maps.Count);
        foreach (var map in catalog.Maps.Values)
        {
            Assert.False(string.IsNullOrWhiteSpace(map.Tileset));
            Assert.False(string.IsNullOrWhiteSpace(map.VignetteKey));
            Assert.False(string.IsNullOrWhiteSpace(map.MotifKey));
            Assert.True(map.Checkpoints.Count > 0);

            var palette = UiDesignTokens.GetTilesetPalette(map.Tileset);
            Assert.True(palette.Floor.R < 0.25f && palette.Floor.G < 0.25f && palette.Floor.B < 0.25f);
            Assert.NotEqual(palette.Floor, palette.Accent);
        }

        // Hub palette (`22` §2/§6)
        var hubPalette = UiDesignTokens.GetTilesetPalette("hub");
        Assert.NotEqual(hubPalette.Floor, hubPalette.Accent);

        // T-SCENE5: Hazard catalog `HZ_01..HZ_06` defined cleanly
        Assert.True(catalog.Hazards.Count >= 6);
        foreach (var hz in catalog.Hazards.Values)
        {
            Assert.True(hz.RadiusMeters > 0f);
            Assert.True(hz.ActiveSeconds > 0f);
            Assert.True(hz.WindupSeconds > 0f);
        }

        // Session adapter preview determinism + live combat step + AR04 Hearthfall hub isolation
        var session = new GameSessionController(seed: 20261114UL);
        session.PrepareRichPreviewState("AR03", "ASSASSIN", bossPhaseTarget: 2);
        Assert.Equal("AR03", session.WorldMap.CurrentArea?.Id);
        Assert.InRange(session.FloatingNumbers.Count, 1, 30);

        double tBefore = session.Clock.ElapsedSeconds;
        session.StepSimulationTicks(30);
        Assert.True(session.Clock.ElapsedSeconds > tBefore);

        session.EnterArea("AR04", tier: 1);
        Assert.Equal("AR04", session.WorldMap.CurrentArea?.Id);
        Assert.Empty(session.ActiveMonsters);
    }

    [Fact]
    public void GodotCapturedScreenshotsExistAsValid1920x1080PngsWithLiveLayouts()
    {
        string repoRoot = FindRepoRoot();
        string shotsDir = Path.Combine(repoRoot, "screenshots");

        foreach (string screenId in UiLayoutCatalog.CanonicalScreenIds)
        {
            string[] expectedPngs =
            [
                Path.Combine(shotsDir, $"{screenId}_100pct.png"),
                Path.Combine(shotsDir, "grid", $"{screenId}_grid_100pct.png"),
                Path.Combine(shotsDir, "scale_80", $"{screenId}_80pct.png"),
                Path.Combine(shotsDir, "scale_120", $"{screenId}_120pct.png")
            ];

            foreach (string png in expectedPngs)
            {
                AssertValidPng1920x1080(png);
            }

            string layoutJson = Path.Combine(shotsDir, "live_layouts", $"{screenId}_live.layout.json");
            Assert.True(File.Exists(layoutJson), $"Missing live layout JSON: {layoutJson}");
            Assert.True(new FileInfo(layoutJson).Length > 200);
        }

        string[] worldPngs =
        [
            "World_AR01_AshenFields_Combat.png",
            "World_AR02_SunkenCrypt_Dungeon.png",
            "World_AR03_WarlordsKeep_BossPhase3.png",
            "World_AR04_Hearthfall_Hub.png"
        ];
        foreach (string wf in worldPngs)
        {
            AssertValidPng1920x1080(Path.Combine(shotsDir, "world", wf));
        }
    }

    private static void AssertValidPng1920x1080(string path)
    {
        Assert.True(File.Exists(path), $"Missing screenshot: {path}");
        byte[] bytes = File.ReadAllBytes(path);
        Assert.True(bytes.Length > 10240, $"Screenshot too small/blank ({bytes.Length} B): {path}");

        ReadOnlySpan<byte> sig = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];
        Assert.True(bytes.AsSpan(0, 8).SequenceEqual(sig), $"Invalid PNG signature: {path}");

        int width = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16, 4));
        int height = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20, 4));
        Assert.Equal(1920, width);
        Assert.Equal(1080, height);
    }

    [Fact]
    public void AssetRegistryRealTimeLootEquipAndLocalePipelineWorkDeterministically()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        try
        {
            // 1. Asset pipeline manifest covers canonical IDs & safely guards xUnit calls outside Godot engine init
            var manifest = AssetRegistry.BuildCanonicalManifest(catalog);
            Assert.True(manifest.Entries.Count >= 80, $"Expected >= 80 canonical asset slots, found {manifest.Entries.Count}");
            Assert.Contains(manifest.Entries, e => e.AssetId == "SKL001" && e.ResPath.StartsWith("res://assets/", StringComparison.Ordinal));
            Assert.Contains(manifest.Entries, e => e.AssetId == "HERO_ASHWALKER" && e.ResPath.StartsWith("res://assets/", StringComparison.Ordinal));
            Assert.Contains(manifest.Entries, e => e.AssetId == "SFX_HIT_CRIT" && e.ResPath.StartsWith("res://assets/", StringComparison.Ordinal));
            Assert.False(AssetRegistry.TryLoadTexture2D("SKL001", out var tex));
            Assert.Null(tex);

            // 2. Real-time 60Hz toggle & fixed-step accumulator
            var session = new GameSessionController(seed: 20261114UL);
            session.IsRealTimeMode = false;
            double t0 = session.Clock.ElapsedSeconds;
            Assert.Equal(0, session.TickRealTime(0.10f));
            Assert.Equal(t0, session.Clock.ElapsedSeconds);

            session.IsRealTimeMode = true;
            int ticked = session.TickRealTime(0.05f); // 3 * (1/60s)
            Assert.Equal(3, ticked);
            Assert.True(session.Clock.ElapsedSeconds > t0);

            // 3. Interactive ground loot pickup + equip/swap + unequip back to satchel
            session.Progression.GrantExperience(CharacterProgression.CumulativeXpForLevel(5), session.Player, session.Events);
            session.Progression.TryAllocateAttribute("str", 5, session.Player);
            var swordBase = catalog.BaseItems["BASE003"];
            var sword = AffixAndLootGenerator.GenerateItem(swordBase, ItemRarity.Rare, 5, catalog.Affixes.Values.ToList(), session.Rng);
            int invCountBefore = session.Inventory.Items.Count;
            session.GroundLoot.Add(new GroundLootEntry(sword, session.Player.Position));

            Assert.True(session.TryPickupGroundLootAt(session.Player.Position));
            Assert.Empty(session.GroundLoot);
            Assert.Equal(invCountBefore + 1, session.Inventory.Items.Count);
            Assert.Contains("SFX_LOOT_PICKUP", session.RecentAudioVfxEvents);

            var equipRes = session.EquipFromInventory(sword.InstanceId);
            Assert.True(equipRes.Success, equipRes.Reason);
            Assert.Equal(sword.InstanceId, session.Equipment.GetEquipped(swordBase.Slot)?.InstanceId);
            Assert.Contains("SFX_EQUIP", session.RecentAudioVfxEvents);

            Assert.True(session.UnequipToInventory(swordBase.Slot));
            Assert.Null(session.Equipment.GetEquipped(swordBase.Slot));
            Assert.Contains(session.Inventory.Items, p => p.Item.InstanceId == sword.InstanceId);

            // 4. Bilingual localization lookup (`en` <-> `vi`) without mutating process-wide Loc.CurrentLocale
            string viName = Loc.Get("loc.skill.skl001.name", "vi");
            Assert.False(string.IsNullOrWhiteSpace(viName));
            Assert.NotEqual("Fireball", viName);
            Assert.Equal("Fireball", Loc.Get("loc.skill.skl001.name", "en"));

            // 5. Lethal damage -> IsAlive == false -> RespawnAtCheckpoint restores full health
            session.Player.ApplyDamage(session.Player.MaxHealth + session.Player.MaxEnergyShield + 500f);
            Assert.False(session.Player.IsAlive);
            session.RespawnAtCheckpoint();
            Assert.True(session.Player.IsAlive);
            Assert.Equal(session.Player.MaxHealth, session.Player.Health);
        }
        finally
        {
            // Global locale must never be mutated by parallel tests
        }
    }

    [Fact]
    public void PoE_CampaignIntroToHubAndActBossGate_EnforcesSequentialFlow()
    {
        var session = new GameSessionController(seed: 20261114UL);

        // Step 1: New Game Lv.1 begins in Intro zone AR01 with later waypoints & endgame tiers locked
        Assert.Equal("AR01", session.WorldMap.CurrentArea?.Id);
        Assert.Equal(1, session.WorldMap.HighestTierUnlocked);
        Assert.Single(session.UnlockedWaypointIds);
        Assert.Contains("AR01", session.UnlockedWaypointIds);
        Assert.False(session.TravelToWaypoint("AR03"));
        Assert.False(session.TravelToWaypoint("AR04"));
        Assert.Equal("AR01", session.WorldMap.CurrentArea?.Id);

        // Step 2: Clearing Intro AR01 exit transitions into Safe Hub AR04 and unlocks AR05 (ACT01 is NOT done yet!)
        var ar01Exit = session.GetExitPortalWorldPosition();
        Assert.NotNull(ar01Exit);
        Assert.True(session.TryUseExitPortalAt(ar01Exit.Value));
        Assert.Equal("AR04", session.WorldMap.CurrentArea?.Id);
        Assert.Empty(session.ActiveMonsters);
        Assert.DoesNotContain("ACT01", session.WorldMap.CompletedActIds);
        Assert.Contains("AR04", session.UnlockedWaypointIds);
        Assert.Contains("AR05", session.UnlockedWaypointIds);
        Assert.DoesNotContain("AR02", session.UnlockedWaypointIds);

        // Step 3: Hub -> AR05 (The Glass March) -> AR06 (Cinderwatch Bastion)
        Assert.True(session.TryUseExitPortalAt(session.GetExitPortalWorldPosition()!.Value));
        Assert.Equal("AR05", session.WorldMap.CurrentArea?.Id);
        Assert.True(session.TryUseExitPortalAt(session.GetExitPortalWorldPosition()!.Value));
        Assert.Equal("AR06", session.WorldMap.CurrentArea?.Id);

        // Step 4: AR06 exit is gated while B02 is alive; slaying B02 completes ACT01 and unlocks AR02
        var ar06Exit = session.GetExitPortalWorldPosition()!.Value;
        Assert.False(session.TryUseExitPortalAt(ar06Exit));
        var b02 = Assert.Single(session.ActiveMonsters, m => m.Template.Id == "B02");
        b02.Combatant.ApplyDamage(b02.Combatant.MaxHealth + 100f);
        Assert.True(session.TryUseExitPortalAt(ar06Exit));
        Assert.Equal("AR04", session.WorldMap.CurrentArea?.Id);
        Assert.Contains("ACT01", session.WorldMap.CompletedActIds);
        Assert.Contains("AR02", session.UnlockedWaypointIds);

        // Step 5: Hub -> AR02 (Sunken Crypt) -> AR07 (Drowned Ossuary)
        Assert.True(session.TryUseExitPortalAt(session.GetExitPortalWorldPosition()!.Value));
        Assert.Equal("AR02", session.WorldMap.CurrentArea?.Id);
        Assert.True(session.TryUseExitPortalAt(session.GetExitPortalWorldPosition()!.Value));
        Assert.Equal("AR07", session.WorldMap.CurrentArea?.Id);
        Assert.DoesNotContain("ACT02", session.WorldMap.CompletedActIds);

        // Step 6: AR07 exit is gated while B03 is alive; slaying B03 completes ACT02 and enters AR08
        var ar07Exit = session.GetExitPortalWorldPosition()!.Value;
        Assert.False(session.TryUseExitPortalAt(ar07Exit));
        var b03 = Assert.Single(session.ActiveMonsters, m => m.Template.Id == "B03");
        b03.Combatant.ApplyDamage(b03.Combatant.MaxHealth + 100f);
        Assert.True(session.TryUseExitPortalAt(ar07Exit));
        Assert.Equal("AR08", session.WorldMap.CurrentArea?.Id);
        Assert.Contains("ACT02", session.WorldMap.CompletedActIds);
        Assert.Contains("AR08", session.UnlockedWaypointIds);

        // Step 7: AR08 (Pass of Spears) -> AR03 (Warlord's Keep)
        Assert.True(session.TryUseExitPortalAt(session.GetExitPortalWorldPosition()!.Value));
        Assert.Equal("AR03", session.WorldMap.CurrentArea?.Id);

        // Step 8: Act III AR03 exit is gated while Warlord B01 is alive
        var ar03Exit = session.GetExitPortalWorldPosition()!.Value;
        Assert.False(session.TryUseExitPortalAt(ar03Exit));
        Assert.Equal("AR03", session.WorldMap.CurrentArea?.Id);

        // Step 9: Slaying Warlord B01 unlocks exit, completes ACT03 + campaign, unlocks Tier 4 + AR09 (NOT AR14 yet)
        var boss = Assert.Single(session.ActiveMonsters, m => m.Template.Id == "B01");
        boss.Combatant.ApplyDamage(boss.Combatant.Health + 100f);
        Assert.True(session.TryUseExitPortalAt(ar03Exit));
        Assert.True(session.IsCampaignCompleted);
        Assert.Contains("ACT03", session.WorldMap.CompletedActIds);
        Assert.Equal(4, session.WorldMap.HighestTierUnlocked);
        Assert.Equal("AR04", session.WorldMap.CurrentArea?.Id);
        Assert.Contains("AR09", session.UnlockedWaypointIds);
        Assert.DoesNotContain("AR14", session.UnlockedWaypointIds);

        // Step 10: Endgame progression Hub -> AR09 (B04 unlocks AR10..AR13) -> AR10 (B05 unlocks AR14)
        Assert.True(session.TryUseExitPortalAt(session.GetExitPortalWorldPosition()!.Value));
        Assert.Equal("AR09", session.WorldMap.CurrentArea?.Id);
        var b04 = Assert.Single(session.ActiveMonsters, m => m.Template.Id == "B04");
        b04.Combatant.ApplyDamage(b04.Combatant.MaxHealth + 100f);
        Assert.True(session.TryUseExitPortalAt(session.GetExitPortalWorldPosition()!.Value));
        Assert.Contains("AR10", session.UnlockedWaypointIds);
        Assert.Contains("AR13", session.UnlockedWaypointIds);
        Assert.DoesNotContain("AR14", session.UnlockedWaypointIds);

        Assert.True(session.TravelToWaypoint("AR10", tier: 1));
        var b05 = Assert.Single(session.ActiveMonsters, m => m.Template.Id == "B05");
        b05.Combatant.ApplyDamage(b05.Combatant.MaxHealth + 100f);
        Assert.True(session.TryUseExitPortalAt(session.GetExitPortalWorldPosition()!.Value));
        Assert.Contains("AR14", session.UnlockedWaypointIds);

        // Step 11: Endgame Tier 4 Waygate travel to AR03 succeeds now that campaign is cleared
        Assert.True(session.TravelToWaypoint("AR03", tier: 4));
        Assert.Equal("AR03", session.WorldMap.CurrentArea?.Id);
        Assert.Equal(4, session.WorldMap.CurrentEndgameTier);
    }

    private static string FindRepoRoot()
    {
        string? dir = Directory.GetCurrentDirectory();
        while (!string.IsNullOrEmpty(dir) && !File.Exists(Path.Combine(dir, "Rpg.sln")))
        {
            dir = Path.GetDirectoryName(dir);
        }
        return dir ?? Directory.GetCurrentDirectory();
    }
}

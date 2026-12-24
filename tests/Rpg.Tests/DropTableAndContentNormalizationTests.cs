using Rpg.Application.Session;
using Rpg.Content;
using Rpg.Core.AI;
using Rpg.Core.Common;
using Rpg.Core.Items;
using Xunit;

namespace Rpg.Tests;

public sealed class DropTableAndContentNormalizationTests
{
    [Fact]
    public void DropTableResolver_NestedTableRef_IsDeterministic_AndGatesMythicComponents()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var ctxLow = new ResolvedDropContext("MON001", "NormalMonster", AreaLevel: 5, EndgameTier: 0, IsFirstKill: false, AllowMythic: false);
        var ctxBoss = new ResolvedDropContext("B01", "Boss", AreaLevel: 20, EndgameTier: 4, IsFirstKill: true, AllowMythic: true);

        var low1 = DropTableResolver.ResolveTable(DropTableCatalogFactory.IdMonsterBoss, catalog.DropTables, ctxLow, new SeededRng(12345));
        var low2 = DropTableResolver.ResolveTable(DropTableCatalogFactory.IdMonsterBoss, catalog.DropTables, ctxLow, new SeededRng(12345));
        Assert.Equal(low1.Currencies, low2.Currencies);
        Assert.Equal(low1.Components, low2.Components);
        Assert.DoesNotContain(low1.Components, c => c.ComponentId is "CMP007" or "CMP008");

        var bossRes = DropTableResolver.ResolveTable(DropTableCatalogFactory.IdMonsterBoss, catalog.DropTables, ctxBoss, new SeededRng(777));
        Assert.Single(bossRes.UniqueIds);
        Assert.Equal(3, bossRes.BaseItemOrRarityRolls.Count);
        Assert.Single(bossRes.GemIds);
        Assert.Equal(2, bossRes.Currencies.Sum(c => c.Count));
        Assert.True(bossRes.Components.Sum(c => c.Count) >= 1);
        Assert.NotEmpty(bossRes.AshmarkedRelicIds);

        // Verify mythic component stays excluded across 300 rolls at areaLevel 5
        var rng = new SeededRng(99);
        var compTable = catalog.DropTables[DropTableCatalogFactory.IdComponentPool];
        for (int i = 0; i < 300; i++)
        {
            string? cid = DropTableResolver.RollComponentFromTable(compTable, areaLevel: 5, allowMythic: false, rng);
            Assert.NotNull(cid);
            Assert.DoesNotContain(cid, new[] { "CMP007", "CMP008" });
        }
    }

    [Fact]
    public void MonsterRarityWeights_MatchLootSpec_InSeedAndDataDirectory()
    {
        string dataDir = ContentCatalogLoader.ResolveDataDirectory() ?? throw new DirectoryNotFoundException("data/ directory not found");
        foreach (var catalog in new[] { SliceCatalogFactory.CreateSliceCatalog(), ContentJsonSerializer.LoadFromDirectory(dataDir) })
        {
            // `14` §6.2: normal weights 600/300/95/5.
            var normal = catalog.DropTables[DropTableCatalogFactory.IdMonsterNormal];
            Assert.Equal((600, 300, 95, 5), (normal.CommonWeight, normal.MagicWeight, normal.RareWeight, normal.UniqueWeight));

            // `14` §6.3/§6.4: elite = x3 Rare, x2 Magic, same Common; unique ~0.25% per elite item.
            var elite = catalog.DropTables[DropTableCatalogFactory.IdMonsterElite];
            Assert.Equal(normal.CommonWeight, elite.CommonWeight);
            Assert.Equal(normal.MagicWeight * 2, elite.MagicWeight);
            Assert.Equal(normal.RareWeight * 3, elite.RareWeight);
            float eliteUnique = elite.UniqueWeight / (float)(elite.CommonWeight + elite.MagicWeight + elite.RareWeight + elite.UniqueWeight);
            Assert.InRange(eliteUnique, 0.0015f, 0.0035f);
        }
    }

    [Fact]
    public void DropTableResolver_TierScalingIncreasesHighTierCurrencyRate()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var table = catalog.DropTables[DropTableCatalogFactory.IdCurrencyPool];
        var rng0 = new SeededRng(5050);
        var rng10 = new SeededRng(5050);
        int highT0 = 0, highT10 = 0;
        for (int i = 0; i < 500; i++)
        {
            if (DropTableResolver.RollCurrencyFromTable(table, 0, rng0) is CurrencyOrbType.Chaos or CurrencyOrbType.Exalted) highT0++;
            if (DropTableResolver.RollCurrencyFromTable(table, 10, rng10) is CurrencyOrbType.Chaos or CurrencyOrbType.Exalted) highT10++;
        }
        Assert.True(highT10 > highT0, $"Expected T10 high-currency count ({highT10}) > T0 ({highT0}).");
    }

    [Fact]
    public void ContentValidator_RejectsCyclicDropTableRefs_AndBrokenRefs()
    {
        var reg = SliceCatalogFactory.CreateSliceCatalog();
        reg.DropTables["DRP_CYCLE_A"] = new DropTableV2("DRP_CYCLE_A", "A", Pools:
        [
            new DropPoolDef("P_A", DropPoolMode.GuaranteedAll, Entries: [new(DropEntryKind.TableRef, "DRP_CYCLE_B")])
        ]);
        reg.DropTables["DRP_CYCLE_B"] = new DropTableV2("DRP_CYCLE_B", "B", Pools:
        [
            new DropPoolDef("P_B", DropPoolMode.GuaranteedAll, Entries: [new(DropEntryKind.TableRef, "DRP_CYCLE_A")])
        ]);
        var report = ContentValidator.Validate(reg, strictSliceCounts: true);
        Assert.False(report.L3SemanticPassed);
        Assert.Contains(report.Errors, e => e.Contains("DropTable cycle detected", StringComparison.OrdinalIgnoreCase));

        reg.DropTables.Remove("DRP_CYCLE_A");
        reg.DropTables.Remove("DRP_CYCLE_B");
        reg.DropTables["DRP_BROKEN"] = new DropTableV2("DRP_BROKEN", "Broken", Pools:
        [
            new DropPoolDef("P_X", DropPoolMode.GuaranteedAll, Entries: [new(DropEntryKind.TableRef, "DRP_DOES_NOT_EXIST")])
        ]);
        var report2 = ContentValidator.Validate(reg, strictSliceCounts: true);
        Assert.False(report2.L2CrossRefPassed);
        Assert.Contains(report2.Errors, e => e.Contains("DRP_DOES_NOT_EXIST", StringComparison.Ordinal));
    }

    [Fact]
    public void ContentJsonSerializer_RoundTripsDropTablesAndCurrencies()
    {
        var original = SliceCatalogFactory.CreateSliceCatalog();
        string tempDir = Path.Combine(Path.GetTempPath(), $"arpg_drp_test_{Guid.NewGuid():N}");
        try
        {
            ContentJsonSerializer.ExportCatalogToDirectory(original, tempDir);
            var reloaded = ContentJsonSerializer.LoadFromDirectory(tempDir);

            Assert.Equal(original.DropTables.Count, reloaded.DropTables.Count);
            Assert.Equal(original.Currencies.Count, reloaded.Currencies.Count);
            Assert.Contains(DropTableCatalogFactory.IdMonsterBoss, reloaded.DropTables.Keys);
            Assert.Contains(FlameCrystalEconomy.IdFlameCrystal, reloaded.Currencies.Keys);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Phase2_ComponentsRelicsAndItemRules_RoundTripAndDriveCrafting()
    {
        var original = SliceCatalogFactory.CreateSliceCatalog();
        string tempDir = Path.Combine(Path.GetTempPath(), $"arpg_p2_test_{Guid.NewGuid():N}");
        try
        {
            ContentJsonSerializer.ExportCatalogToDirectory(original, tempDir);
            Assert.True(File.Exists(Path.Combine(tempDir, "Rules", "item_rules.json")));
            Assert.True(Directory.GetFiles(Path.Combine(tempDir, "Components"), "*.json").Length >= 8);
            Assert.True(Directory.GetFiles(Path.Combine(tempDir, "AshmarkedRelics"), "*.json").Length >= 6);

            var reloaded = ContentJsonSerializer.LoadFromDirectory(tempDir);
            Assert.Equal(original.Components.Count, reloaded.Components.Count);
            Assert.Equal(original.MonsterInfrequents.Count, reloaded.MonsterInfrequents.Count);
            Assert.Equal(6, reloaded.ItemRules.CraftingRules.Count);
            Assert.Equal(4, reloaded.Components["CMP007"].Tier);

            // Ashen Seal (Regal) rule enforces T1-T2 upgrade window from data
            var regalRule = reloaded.ItemRules.CraftingRules.Single(r => r.OrbType == CurrencyOrbType.Regal);
            Assert.Equal(1, regalRule.MinTier);
            Assert.Equal(2, regalRule.MaxTier);

            // Custom crafting rule overrides affix counts without changing C# code
            var baseItem = reloaded.BaseItems.Values.First();
            var affixes = reloaded.Affixes.Values.ToList();
            var commonItem = AffixAndLootGenerator.GenerateItem(baseItem, ItemRarity.Common, 50, affixes, new SeededRng(10));
            var customRules = new[]
            {
                new CraftingOrbRuleDef(
                    FlameCrystalEconomy.IdKindlingMark, CurrencyOrbType.Transmutation, "Custom Mark",
                    "Custom rule test", ItemRarity.Common, ItemRarity.Magic, ClearExistingAffixes: true,
                    TargetPrefixes: 2, TargetSuffixes: 2, AddSingleAffixCount: 0, MinTier: 1, MaxTier: 2)
            };
            var res = HybridCraftingAndComponentSystem.ApplyCurrencyOrb(commonItem, CurrencyOrbType.Transmutation, affixes, new SeededRng(20), customRules);
            Assert.True(res.Success);
            Assert.Contains("Custom Mark", res.Message);
            Assert.Equal(ItemRarity.Magic, commonItem.Rarity);
            Assert.True(commonItem.Prefixes.Count >= 2 && commonItem.Suffixes.Count >= 2);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Phase3_BossEncounters_RoundTrip_DriveChoreographyAndOnKill_AndExcludeConflictingMods()
    {
        var original = SliceCatalogFactory.CreateSliceCatalog();
        string tempDir = Path.Combine(Path.GetTempPath(), $"arpg_p3_test_{Guid.NewGuid():N}");
        try
        {
            ContentJsonSerializer.ExportCatalogToDirectory(original, tempDir);
            Assert.True(Directory.GetFiles(Path.Combine(tempDir, "BossEncounters"), "ENC_*.json").Length == 8);

            var reloaded = ContentJsonSerializer.LoadFromDirectory(tempDir);
            var report = ContentValidator.Validate(reloaded, strictSliceCounts: true);
            Assert.True(report.Passed, string.Join("; ", report.Errors));
            Assert.Equal(8, reloaded.BossEncounters.Count);
            Assert.Contains(reloaded.BossEncounters["ENC_B01"].OnKillEffects, e => e.Kind == BossOnKillEffectKind.CompleteAct && e.RefId == "ACT03");

            // Mutual exclusion: MM02 and MM08 must never co-roll onto the same elite
            var modPool = new[] { reloaded.MonsterMods["MM02"], reloaded.MonsterMods["MM08"] };
            for (int seed = 1; seed <= 30; seed++)
            {
                var rolled = MonsterModRoller.RollForElite(modPool, new SeededRng((ulong)seed), count: 2);
                Assert.Single(rolled);
            }

            // Data-driven B01 encounter progression triggers ACT03 + waypoints + story flag
            var session = new GameSessionController(seed: 42UL, initializeStarterLoadout: false);
            session.PrepareRichPreviewState("AR03", "ASHWALKER_MALE");
            session.UnlockedWaypointIds.Clear();
            var boss = session.ActiveMonsters.Single(m => m.Template.Id == "B01");
            var actions = session.TickBossChoreography(boss, dt: 0.1f, aliveTransitionAdds: 0);
            Assert.NotNull(session.ActiveBossChoreographer);
            boss.Combatant.ApplyDamage(boss.Combatant.MaxHealth * 10f);
            session.StepSimulationTicks(1);
            Assert.Contains("ACT03", session.WorldMap.CompletedActIds);
            Assert.Contains("B01_DEFEATED", session.StoryFlags);
            Assert.Contains("AR09", session.UnlockedWaypointIds);
            Assert.DoesNotContain("AR14", session.UnlockedWaypointIds);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }
}

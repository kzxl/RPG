using Rpg.Application.Session;
using Rpg.Content;
using Rpg.Core.AI;
using Rpg.Core.Common;
using Rpg.Core.Items;
using Rpg.Core.Stats;
using Rpg.Core.World;
using Xunit;

namespace Rpg.Tests;

public sealed class PackageAEndgameTests
{
    [Fact]
    public void ContentValidator_EnAndViLocales_HaveZeroWarnings_And34Lore_9Quests()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        try
        {
            Assert.Equal(58, catalog.LoreEntries.Count);
            Assert.Equal(16, catalog.Quests.Count);
            Assert.Equal(8, CrucibleRecipeCatalog.AllRecipes.Count);

            Loc.SetLocale("en");
            var enReport = ContentValidator.Validate(catalog, strictSliceCounts: true);
            Assert.True(enReport.Passed, string.Join(" | ", enReport.Errors));
            Assert.Empty(enReport.Warnings);

            Loc.SetLocale("vi");
            var viReport = ContentValidator.Validate(catalog, strictSliceCounts: true);
            Assert.True(viReport.Passed, string.Join(" | ", viReport.Errors));
            Assert.Empty(viReport.Warnings);
        }
        finally
        {
            Loc.SetLocale("en");
        }
    }

    [Fact]
    public void AshCrucible_Experiment_Discovery_PartialClue_Byproduct_And_CraftBlueprint()
    {
        var session = new GameSessionController(seed: 1337UL);
        session.ComponentStash["MAT_IRONSHARD"] = 6;
        session.ComponentStash["MAT_FALLGLASSDUST"] = 6;
        session.ComponentStash["MAT_ASHHIDE"] = 4;
        session.ComponentStash["MAT_VOIDESSENCE"] = 4;

        int cmpBefore = session.ComponentStash.GetValueOrDefault("CMP001", 0);

        // Partial clue (1 matching material, wrong combo)
        var partial = session.ExperimentInCrucible(["MAT_IRONSHARD"]);
        Assert.Equal(CrucibleOutcomeKind.PartialClue, partial.Outcome);
        Assert.True(partial.MatchedMaterials >= 1);

        // Byproduct (unmatched material)
        session.ComponentStash["MAT_ASH_SLAG"] = 2;
        var byproduct = session.ExperimentInCrucible(["MAT_ASH_SLAG"]);
        Assert.Equal(CrucibleOutcomeKind.ByproductSalvaged, byproduct.Outcome);
        Assert.Equal(ComponentCraftingWorkbench.ByproductMaterialId, byproduct.ProducedMaterialOrComponentId);

        // Discover BP_CMP001 -> grants +1 CMP001 and mastery XP
        var discovered = session.ExperimentInCrucible(["MAT_IRONSHARD", "MAT_FALLGLASSDUST"]);
        Assert.Equal(CrucibleOutcomeKind.BlueprintDiscovered, discovered.Outcome);
        Assert.Equal("BP_CMP001", discovered.BlueprintId);
        Assert.Contains("BP_CMP001", session.UnlockedCraftingBlueprints);
        Assert.Equal(cmpBefore + 1, session.ComponentStash["CMP001"]);
        Assert.True(session.MaterialMastery.GetXp(MaterialFamily.IronShard) >= 15);

        // Craft known blueprint consumes materials and yields +1 CMP001
        int ironBefore = session.ComponentStash["MAT_IRONSHARD"];
        int dustBefore = session.ComponentStash["MAT_FALLGLASSDUST"];
        var crafted = session.CraftKnownBlueprint("BP_CMP001");
        Assert.True(crafted.Success, crafted.Message);
        Assert.Equal(ironBefore - 1, session.ComponentStash["MAT_IRONSHARD"]);
        Assert.Equal(dustBefore - 1, session.ComponentStash["MAT_FALLGLASSDUST"]);
        Assert.Equal(cmpBefore + 2, session.ComponentStash["CMP001"]);

        // Rank requirement blocks BP_CMP007 (Rank 2) at Rank 0
        session.UnlockedCraftingBlueprints.Add("BP_CMP007");
        var blocked = session.CraftKnownBlueprint("BP_CMP007");
        Assert.False(blocked.Success);
    }

    [Fact]
    public void EndlessSpire_NonMilestoneExcludesBoss_Floor5SpawnsMilestoneBoss_ClearsAndAbandons()
    {
        var session = new GameSessionController(seed: 424242UL);
        session.UnlockedWaypointIds.Add("AR04");

        var f1 = session.EnterEndlessSpireFloor(advanceNext: false, runSeed: 9999UL);
        Assert.Equal(1, f1.FloorNumber);
        Assert.False(f1.IsBossMilestone);
        Assert.NotNull(session.ActiveSpireFloor);
        Assert.DoesNotContain(session.ActiveMonsters, m => m.Template.Kind == CombatantKind.Boss);

        // Clear all monsters on floor 1 and step to trigger clear rewards
        foreach (var m in session.ActiveMonsters)
            m.Combatant.ApplyDamage(m.Combatant.MaxHealth * 2f);
        session.StepSimulationTicks(1);
        Assert.True(session.IsCurrentSpireFloorCleared);
        Assert.Equal(1, session.SpireRun.HighestFloorCleared);

        // Advance to floor 5 directly to verify milestone boss spawn
        session.SpireRun.StartRun(9999UL, startFloor: 5);
        var f5 = session.EnterEndlessSpireFloor(advanceNext: false);
        Assert.True(f5.IsBossMilestone);
        Assert.NotNull(f5.MilestoneBossId);
        Assert.Contains(session.ActiveMonsters, m =>
            m.Template.Kind == CombatantKind.Boss &&
            m.Template.Id.Equals(f5.MilestoneBossId, StringComparison.OrdinalIgnoreCase));

        // Accept QST_ENDGAME_03 prerequisite state and clear floor 5
        session.StoryFlags.Add("ACT3_COMPLETE");
        session.Quests.RestoreRaw(
            session.StoryFlags,
            [("QST_ACT3_01", "Completed", 0, new Dictionary<string, int>())],
            session.Progression.Level);
        session.AcceptQuest("QST_ENDGAME_03");
        foreach (var m in session.ActiveMonsters)
            m.Combatant.ApplyDamage(m.Combatant.MaxHealth * 2f);
        session.StepSimulationTicks(1);
        Assert.Equal(5, session.SpireRun.HighestFloorCleared);
        Assert.Equal(QuestStatus.ReadyToTurnIn, session.Quests.States["QST_ENDGAME_03"].Status);

        session.AbandonSpireAndReturnToHub();
        Assert.Null(session.ActiveSpireFloor);
        Assert.Equal("AR04", session.WorldMap.CurrentArea?.Id);
        Assert.Equal(5, session.SpireRun.HighestFloorCleared);
    }

    [Fact]
    public void LiveG1RarePacks_G2BossChoreography_G3BossAggroLore_And_SaveRoundTrip()
    {
        var session = new GameSessionController(seed: 7777UL);
        session.EnterArea("AR09", tier: 1);

        // G1: Every spawned elite receives a Rare Affix Pack
        var elites = session.ActiveMonsters.Where(m => m.Template.Kind == CombatantKind.EliteMonster).ToList();
        foreach (var elite in elites)
        {
            Assert.True(session.ActiveRarePacks.ContainsKey(elite.Combatant.Id));
        }

        // G2 & G3: Boss aggro unlocks BossAggro lore + V5 intro toast and advances choreographer
        var boss = session.ActiveMonsters.First(m => m.Template.Kind == CombatantKind.Boss);
        boss.Combatant.ApplyDamage(boss.Combatant.MaxHealth * 0.45f); // below 0.66 phase 2 threshold
        boss.State = MonsterAiState.Chase;
        session.StepSimulationTicks(10);
        Assert.Contains("LRE025", session.UnlockedLoreIds); // B04 lore
        Assert.NotNull(session.ActiveBossChoreographer);
        Assert.True(session.ActiveBossChoreographer!.CurrentPhase >= 2);
        Assert.NotEqual(BossChoreographyState.Combat, session.ActiveBossChoreographer.State);

        // Save round-trip preserves G3-G5 state AND salvage materials (MAT_*)
        session.ComponentStash["MAT_IRONSHARD"] = 9;
        session.BestiaryMastery.RecordKill("MON001");
        session.BestiaryMastery.RecordKill("MON001");
        session.MaterialMastery.AddXp(MaterialFamily.FallglassDust, 120);
        session.UnlockedCraftingBlueprints.Add("BP_CMP004");
        session.SpireRun.RestoreHighestFloor(7);

        var saved = session.CaptureSaveModel();
        var reloaded = new GameSessionController(seed: 8888UL);
        reloaded.LoadFromSaveModel(saved);
        Assert.Equal(9, reloaded.ComponentStash.GetValueOrDefault("MAT_IRONSHARD", 0));
        Assert.Equal(2, reloaded.BestiaryMastery.GetEntry("MON001").KillCount);
        Assert.Equal(120, reloaded.MaterialMastery.GetXp(MaterialFamily.FallglassDust));
        Assert.Contains("BP_CMP004", reloaded.UnlockedCraftingBlueprints);
        Assert.Equal(7, reloaded.SpireRun.HighestFloorCleared);
        Assert.Contains("LRE025", reloaded.UnlockedLoreIds);
    }
}

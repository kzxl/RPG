using Rpg.Application.Session;
using Rpg.Content;
using Rpg.Core.Common;
using Rpg.Core.World;
using Xunit;

namespace Rpg.Tests;

public sealed class QuestEngineTests
{
    [Fact]
    public void QuestEngine_CampaignFlow_Flags_UnlockCondition_And_CanonHudText()
    {
        var session = new GameSessionController(seed: 1001UL, initializeStarterLoadout: false);
        session.StartNewCampaignCharacter("AshHero", "ASHWALKER_MALE", trueLevel1Starter: true);

        // Prologue auto-accepted
        Assert.Equal(QuestStatus.Active, session.Quests.States["QST_PROLOGUE_01"].Status);
        string ar01Hud = session.GetActiveQuestObjectiveText();
        Assert.Contains("Ashen Fields", ar01Hud);

        // Enter AR04 -> ready to turn in at NPC_ODVAR
        session.EnterArea("AR04", tier: 1);
        Assert.Equal(QuestStatus.ReadyToTurnIn, session.Quests.States["QST_PROLOGUE_01"].Status);
        Assert.Equal("TurnIn", session.Quests.GetNpcMarker("NPC_ODVAR"));

        // Strict NPC turn-in guard rejects null or wrong npcId when TurnInNpcId is required
        Assert.False(session.TurnInQuest("QST_PROLOGUE_01", null).Success);
        Assert.False(session.TurnInQuest("QST_PROLOGUE_01", "NPC_SMITH").Success);
        Assert.Equal(QuestStatus.ReadyToTurnIn, session.Quests.States["QST_PROLOGUE_01"].Status);

        int chaosBefore = session.CurrencyStash.GetValueOrDefault(Rpg.Core.Items.CurrencyOrbType.Chaos, 0);
        var turnIn = session.TurnInQuest("QST_PROLOGUE_01", "NPC_ODVAR");
        Assert.True(turnIn.Success);
        Assert.Equal(50, session.FlameDustBalance);
        Assert.Equal(chaosBefore, session.CurrencyStash.GetValueOrDefault(Rpg.Core.Items.CurrencyOrbType.Chaos, 0));
        Assert.Contains("PROLOGUE_DONE", session.StoryFlags);
        Assert.Equal(QuestStatus.Available, session.Quests.States["QST_ACT1_01"].Status);
        Assert.Equal("Available", session.Quests.GetNpcMarker("NPC_ODVAR"));

        // Accept & complete Act 1 Road -> auto-starts QST_ACT1_02 (The Answering Flame, zero High Cantor drift)
        Assert.True(session.AcceptQuest("QST_ACT1_01").Success);
        session.Quests.RecordProgress(QuestObjectiveKind.KillBoss, "SB01", 1, playerLevel: session.Progression.Level);
        session.EnterArea("AR06", tier: 1);
        Assert.True(session.TurnInQuest("QST_ACT1_01", "NPC_ODVAR").Success);
        Assert.Equal(QuestStatus.Active, session.Quests.States["QST_ACT1_02"].Status);

        string act1Hud = session.GetActiveQuestObjectiveText();
        Assert.Contains("The Answering Flame", act1Hud);
        Assert.DoesNotContain("High Cantor", act1Hud, StringComparison.OrdinalIgnoreCase);

        // Defeating B02 enables Rook's post-Act-I dialogue line via UnlockCondition
        Assert.DoesNotContain(session.TalkToNpc("NPC_ROOK").Lines, l => l.Id == "ROK_3");
        session.Quests.RecordProgress(QuestObjectiveKind.KillBoss, "B02", 1, playerLevel: session.Progression.Level);
        Assert.Contains("B02_DEFEATED", session.StoryFlags);
        Assert.Contains(session.TalkToNpc("NPC_ROOK").Lines, l => l.Id == "ROK_3");
    }

    [Fact]
    public void QuestEngine_SaveAndReload_PreservesQuestStatesAndStoryFlags()
    {
        var session = new GameSessionController(seed: 42UL, initializeStarterLoadout: false);
        session.StartNewCampaignCharacter("SaveHero", "ASHWALKER_FEMALE", trueLevel1Starter: true);
        session.EnterArea("AR04", tier: 1);
        Assert.True(session.TurnInQuest("QST_PROLOGUE_01", "NPC_ODVAR").Success);
        Assert.True(session.AcceptQuest("QST_ACT1_01").Success);

        var saved = session.CaptureSaveModel();
        Assert.Contains("PROLOGUE_DONE", saved.StoryFlags);
        Assert.Contains(saved.QuestStates, q => q.QuestId == "QST_PROLOGUE_01" && q.Status == "Completed");

        var reloaded = new GameSessionController(seed: 99UL, initializeStarterLoadout: false);
        reloaded.LoadFromSaveModel(saved, "ASHWALKER_FEMALE");
        Assert.Contains("PROLOGUE_DONE", reloaded.StoryFlags);
        Assert.Equal(QuestStatus.Completed, reloaded.Quests.States["QST_PROLOGUE_01"].Status);
        Assert.Equal(QuestStatus.Active, reloaded.Quests.States["QST_ACT1_01"].Status);
    }

    [Fact]
    public void ContentValidator_DetectsQuestCyclesAndMissingNpcs_AndRoundTripsJson()
    {
        var original = SliceCatalogFactory.CreateSliceCatalog();
        string tempDir = Path.Combine(Path.GetTempPath(), $"arpg_p4_test_{Guid.NewGuid():N}");
        try
        {
            ContentJsonSerializer.ExportCatalogToDirectory(original, tempDir);
            Assert.True(Directory.GetFiles(Path.Combine(tempDir, "Quests"), "QST_*.json").Length == 16);
            Assert.True(Directory.GetFiles(Path.Combine(tempDir, "Npcs"), "NPC_*.json").Length == 15);
            Assert.True(Directory.GetFiles(Path.Combine(tempDir, "FishboneNodes"), "*.json").Length >= 1);

            var reloaded = ContentJsonSerializer.LoadFromDirectory(tempDir);
            var okReport = ContentValidator.Validate(reloaded, strictSliceCounts: true);
            Assert.True(okReport.Passed, string.Join("; ", okReport.Errors));

            reloaded.Quests["QST_CYC_A"] = new QuestDefinition("QST_CYC_A", "ACT01", QuestCategory.Side, "loc.a", "loc.a", 1, ["QST_CYC_B"], [], "NPC_MISSING", null, false, [new("S1", "loc.s", "AR04", [new("O1", QuestObjectiveKind.EnterArea, "AR04")])], new());
            reloaded.Quests["QST_CYC_B"] = new QuestDefinition("QST_CYC_B", "ACT01", QuestCategory.Side, "loc.b", "loc.b", 1, ["QST_CYC_A"], [], null, null, false, [new("S2", "loc.s", "AR04", [new("O2", QuestObjectiveKind.EnterArea, "AR04")])], new());
            var badReport = ContentValidator.Validate(reloaded, strictSliceCounts: true);
            Assert.False(badReport.L2CrossRefPassed);
            Assert.False(badReport.L3SemanticPassed);
            Assert.Contains(badReport.Errors, e => e.Contains("NPC_MISSING", StringComparison.Ordinal));
            Assert.Contains(badReport.Errors, e => e.Contains("Quest prerequisite cycle detected", StringComparison.OrdinalIgnoreCase));

            // Validator catches missing quest prereqs and unreachable orphan maps
            reloaded.Quests["QST_BAD_PREREQ"] = new QuestDefinition("QST_BAD_PREREQ", "ACT01", QuestCategory.Side, "loc.a", "loc.a", 1, ["QST_DOES_NOT_EXIST"], [], null, null, false, [new("S1", "loc.s", "AR04", [new("O1", QuestObjectiveKind.EnterArea, "AR04")])], new());
            reloaded.Maps["AR99"] = reloaded.Maps["AR01"] with { Id = "AR99", Exits = [] };
            var orphanReport = ContentValidator.Validate(reloaded, strictSliceCounts: false);
            Assert.Contains(orphanReport.Errors, e => e.Contains("QST_DOES_NOT_EXIST", StringComparison.Ordinal));
            Assert.Contains(orphanReport.Errors, e => e.Contains("Unreachable maps detected", StringComparison.OrdinalIgnoreCase) && e.Contains("AR99", StringComparison.Ordinal));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ManualLore_AllSevenEntries_UnlockThroughGameplay_AndSplitQuestStepsWork()
    {
        var session = new GameSessionController(seed: 777UL, initializeStarterLoadout: false);
        session.StartNewCampaignCharacter("LoreHero", "ASHWALKER_MALE", trueLevel1Starter: true);

        // LRE013 via SKL001 supply cache / cast
        Assert.True(session.TryInteractWorldObjectAt(new System.Numerics.Vector2(6f, 2f), out _));
        Assert.Contains("LRE013", session.UnlockedLoreIds);

        // LRE016 via Odvar / Prologue completion
        session.EnterArea("AR04", tier: 1);
        Assert.True(session.TalkToNpc("NPC_ODVAR").Success);
        Assert.Contains("LRE016", session.UnlockedLoreIds);

        // LRE010 & LRE015 via Corvin
        session.EnterArea("AR06", tier: 1);
        Assert.True(session.TalkToNpc("NPC_CORVIN").Success);
        Assert.Contains("LRE010", session.UnlockedLoreIds);
        Assert.Contains("LRE015", session.UnlockedLoreIds);

        // LRE011 & LRE014 via Ilvara Lectern
        session.EnterArea("AR02", tier: 1);
        Assert.True(session.TalkToNpc("NPC_ILVARA_LECTERN").Success);
        Assert.Contains("LRE011", session.UnlockedLoreIds);
        Assert.Contains("LRE014", session.UnlockedLoreIds);

        // LRE012 via Pass of Spears (AR08) / Warlord's Keep (AR03)
        session.EnterArea("AR08", tier: 1);
        Assert.Contains("LRE012", session.UnlockedLoreIds);

        // Split quest steps have distinct target areas matching each boss
        Assert.Equal(2, session.Catalog.Quests["QST_ACT3_01"].Steps.Count);
        Assert.Equal("AR08", session.Catalog.Quests["QST_ACT3_01"].Steps[0].TargetAreaId);
        Assert.Equal("AR03", session.Catalog.Quests["QST_ACT3_01"].Steps[1].TargetAreaId);
        Assert.Equal(2, session.Catalog.Quests["QST_ENDGAME_02"].Steps.Count);
        Assert.Equal("AR10", session.Catalog.Quests["QST_ENDGAME_02"].Steps[0].TargetAreaId);
        Assert.Equal("AR14", session.Catalog.Quests["QST_ENDGAME_02"].Steps[1].TargetAreaId);
    }
}

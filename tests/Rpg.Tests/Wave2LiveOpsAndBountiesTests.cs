using System.Text.Json;
using Rpg.Application.Runtime;
using Rpg.Application.Session;
using Rpg.Content;
using Rpg.Core.Common;
using Rpg.Core.Stats;
using Rpg.Core.World;
using Xunit;

namespace Rpg.Tests;

public sealed class Wave2LiveOpsAndBountiesTests
{
    private static readonly string[] BountyIds = ["QST_BNT_01", "QST_BNT_02", "QST_BNT_03"];

    private static void Kill(Rpg.Core.AI.MonsterEntity monster)
        => monster.Combatant.ApplyDamage((monster.Combatant.MaxHealth + monster.Combatant.MaxEnergyShield) * 4f);

    /// <summary>Mirrors WorldMapManager's roll clamp: requested count capped by the map's limit and the modifier pool size.</summary>
    private static int ExpectedRolledModifiers(GameSessionController session, int requested)
    {
        var area = session.WorldMap.CurrentArea!;
        if (!area.MapModifiersAllowed) return 0;
        int cap = Math.Clamp(area.MaxMapModifiers, 0, RuntimeConfig.MaxMapModifiers);
        return Math.Min(cap, Math.Min(requested, session.Catalog.MapModifierPool.Count));
    }

    private static void KillAll(GameSessionController session)
    {
        foreach (var m in session.ActiveMonsters)
            Kill(m);
    }

    // ---------------------------------------------------------------------------------------------
    // SpireSurge
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void SpireSurge_ResolverDefaultsToZero_AndClampsInvalidValues()
    {
        var session = new GameSessionController(seed: 11UL);
        Assert.Equal(0f, session.GetEffectiveSpireSurgeBonus());
        Assert.Equal(0f, session.GetEffectiveBossInvasionModifier());

        session.SpireSurgeBonusResolver = () => float.NaN;
        Assert.Equal(0f, session.GetEffectiveSpireSurgeBonus());
        session.SpireSurgeBonusResolver = () => -3f;
        Assert.Equal(0f, session.GetEffectiveSpireSurgeBonus());
        session.SpireSurgeBonusResolver = () => 99f;
        Assert.Equal(GameSessionController.MaxSpireSurgeBonus, session.GetEffectiveSpireSurgeBonus());

        session.BossInvasionModifierResolver = () => 50f;
        Assert.Equal(GameSessionController.MaxBossInvasionModifier, session.GetEffectiveBossInvasionModifier());

        Assert.Equal(3, GameSessionController.ScaleSpireSurgeReward(3, 0f));
        Assert.Equal(3, GameSessionController.ScaleSpireSurgeReward(3, float.NaN));
        Assert.Equal(5, GameSessionController.ScaleSpireSurgeReward(3, 0.5f)); // 4.5 rounds away from zero
        Assert.Equal(6, GameSessionController.ScaleSpireSurgeReward(3, 1f));
        Assert.Equal(9, GameSessionController.ScaleSpireSurgeReward(3, 10f)); // clamped to +200%
        Assert.Equal(0, GameSessionController.ScaleSpireSurgeReward(0, 1f));
    }

    [Fact]
    public void SpireSurge_AddsBonusMapModifier_AndScalesFloorRewards()
    {
        const ulong runSeed = 0x5EED5UL;

        var baseline = new GameSessionController(seed: 8080UL);
        baseline.UnlockedWaypointIds.Add("AR04");
        var baseFloor = baseline.EnterEndlessSpireFloor(runSeed: runSeed);
        Assert.Equal(0f, baseline.ActiveSpireSurgeBonus);
        Assert.Equal(baseFloor.MapModifierCount, baseline.ActiveSpireMapModifierCount);
        Assert.Equal(ExpectedRolledModifiers(baseline, baseline.ActiveSpireMapModifierCount), baseline.WorldMap.ActiveMapModifiers.Count);

        var surged = new GameSessionController(seed: 8080UL) { SpireSurgeBonusResolver = () => 1f };
        surged.UnlockedWaypointIds.Add("AR04");
        var surgedFloor = surged.EnterEndlessSpireFloor(runSeed: runSeed);
        Assert.Equal(baseFloor, surgedFloor);
        Assert.Equal(1f, surged.ActiveSpireSurgeBonus);
        Assert.Equal(surgedFloor.MapModifierCount + 1, surged.ActiveSpireMapModifierCount);

        Assert.Equal(ExpectedRolledModifiers(surged, surged.ActiveSpireMapModifierCount), surged.WorldMap.ActiveMapModifiers.Count);
        Assert.True(surged.WorldMap.ActiveMapModifiers.Count >= baseline.WorldMap.ActiveMapModifiers.Count);

        KillAll(baseline);
        baseline.StepSimulationTicks(1);
        KillAll(surged);
        surged.StepSimulationTicks(1);

        Assert.True(baseline.IsCurrentSpireFloorCleared);
        Assert.True(surged.IsCurrentSpireFloorCleared);
        var baseRewards = baseline.LastSpireRewardSummary!;
        var surgeRewards = surged.LastSpireRewardSummary!;
        Assert.Equal(baseFloor.RewardComponentCount, baseRewards.ComponentCount);
        Assert.Equal(1, baseRewards.IronShard);
        Assert.Equal(1, baseRewards.FallglassDust);
        Assert.Equal(baseRewards.ComponentCount * 2, surgeRewards.ComponentCount);
        Assert.Equal(2, surgeRewards.IronShard);
        Assert.Equal(2, surgeRewards.FallglassDust);
        Assert.Equal(1f, surgeRewards.SurgeBonus);
        // StepSimulationTicks may overwrite LastStatusToast with simultaneous Lore/Achievement milestone toasts.
        Assert.Equal(1f, surged.ActiveSpireSurgeBonus);
    }

    // ---------------------------------------------------------------------------------------------
    // BossInvasion
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void BossInvasion_SpawnsRoamingBossInFieldZoneOnly_AndGrantsFlameDustOnKill()
    {
        var session = new GameSessionController(seed: 7070UL);
        session.EnterArea("AR01", 1);
        Assert.Null(session.TrySpawnInvasionBoss()); // inactive event => no spawn

        session.BossInvasionModifierResolver = () => 1f;
        session.EnterArea("AR04", 1);
        Assert.Null(session.TrySpawnInvasionBoss()); // town => no spawn

        session.EnterArea("AR01", 1);
        var boss = session.TrySpawnInvasionBoss();
        Assert.NotNull(boss);
        Assert.Same(boss, session.ActiveInvasionBoss);
        Assert.Contains(boss, session.ActiveMonsters);
        Assert.NotEqual(CombatantKind.Boss, boss!.Template.Kind); // never a story boss
        Assert.Equal(GameSessionController.InvasionBossLifetimeSeconds, session.InvasionBossRemainingSeconds);
        Assert.Equal(300, session.ActiveInvasionBossFlameDustReward); // 150 * (1 + 1)
        Assert.Contains("Boss Invasion", session.LastStatusToast, StringComparison.Ordinal);
        Assert.Null(session.TrySpawnInvasionBoss()); // one invasion at a time

        // The leash anchor roams deterministically while the timer runs down.
        var anchor = boss.SpawnPosition;
        bool moved = false;
        for (int i = 0; i < 20; i++)
        {
            session.TickInvasionBoss(1f);
            moved |= System.Numerics.Vector2.DistanceSquared(anchor, boss.SpawnPosition) > 0.0001f;
        }
        Assert.True(moved);
        Assert.Equal(GameSessionController.InvasionBossLifetimeSeconds - 20f, session.InvasionBossRemainingSeconds, 3);

        long dustBefore = session.FlameDustBalance;
        Kill(boss);
        Assert.False(boss.Combatant.IsAlive);
        long granted = session.TickInvasionBoss(0.1f);
        Assert.Equal(300, granted);
        Assert.Equal(dustBefore + 300, session.FlameDustBalance);
        Assert.Null(session.ActiveInvasionBoss);
        Assert.Equal(GameSessionController.InvasionBossRespawnCooldownSeconds, session.InvasionCooldownRemainingSeconds);
        Assert.Contains("+300 Flame Dust", session.LastStatusToast, StringComparison.Ordinal);

        // Cooldown gates the next automatic spawn.
        session.TickInvasionBoss(1f);
        Assert.Null(session.ActiveInvasionBoss);
    }

    [Fact]
    public void BossInvasion_IsDeterministic_AndEscapesWhenTimerExpires()
    {
        GameSessionController Make()
        {
            var s = new GameSessionController(seed: 4242UL) { BossInvasionModifierResolver = () => 0.5f };
            s.EnterArea("AR01", 1);
            return s;
        }

        var a = Make();
        var b = Make();
        var bossA = a.TrySpawnInvasionBoss()!;
        var bossB = b.TrySpawnInvasionBoss()!;
        Assert.Equal(bossA.Template.Id, bossB.Template.Id);
        Assert.Equal(bossA.Combatant.Position, bossB.Combatant.Position);
        Assert.Equal(bossA.Combatant.MaxHealth, bossB.Combatant.MaxHealth);

        for (int i = 0; i < (int)GameSessionController.InvasionBossLifetimeSeconds + 1; i++)
            a.TickInvasionBoss(1f);
        Assert.Null(a.ActiveInvasionBoss);
        Assert.DoesNotContain(bossA, a.ActiveMonsters);
        Assert.Contains("escaped", a.LastStatusToast, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BossInvasion_SharedFieldZone_SpawnsAndDistributesBonusDustToOccupants()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        await using var zone = new SharedFieldZoneActor(
            FieldZoneRegistry.BuildOwnerKey(null, Guid.NewGuid()),
            partyId: null,
            ownerCharacterId: Guid.NewGuid(),
            channelId: "ch-01",
            areaId: "AR05",
            tier: 1,
            areaSeed: 13579UL,
            catalog: catalog);
        zone.StartLoop();

        GameSessionController.ExternalKillRewardEvent? bonus = null;
        zone.OnZoneReward = (_, reward) =>
        {
            if (reward.FlameDust > 0 && string.IsNullOrEmpty(reward.MonsterTemplateId)) bonus = reward;
        };

        Assert.Null(await zone.TrySpawnInvasionBossAsync()); // no live event attached

        zone.BossInvasionModifierResolver = () => 2f;
        var bossId = await zone.TrySpawnInvasionBossAsync();
        Assert.NotNull(bossId);
        Assert.NotNull(zone.LatestSnapshot);

        long granted = await zone.ExecuteAsync(s =>
        {
            var boss = s.ActiveMonsters.Single(m => m.Combatant.Id == bossId!.Value);
            Kill(boss);
            return s.TickInvasionBoss(0.05f);
        });

        Assert.Equal(450, granted); // 150 * (1 + 2)
        Assert.NotNull(bonus);
        Assert.Equal(450, bonus!.FlameDust);
        Assert.Equal(0, bonus.XpReward);
    }

    // ---------------------------------------------------------------------------------------------
    // Branching choice groups
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void ChoiceGroup_AcceptingOneOption_LocksOutSibling()
    {
        var session = new GameSessionController(seed: 1UL);
        Assert.Equal(QuestStatus.Available, session.Quests.States["QST_BNT_01"].Status);
        Assert.Equal(QuestStatus.Available, session.Quests.States["QST_BNT_02"].Status);
        Assert.Null(session.GetChosenQuestOption(QuestCatalogFactory.DailyHuntChoiceGroupId));

        Assert.True(session.AcceptQuest("QST_BNT_01").Success);
        Assert.Equal("UNDEAD", session.GetChosenQuestOption(QuestCatalogFactory.DailyHuntChoiceGroupId));
        Assert.Contains(QuestEngine.BuildChoiceFlag(QuestCatalogFactory.DailyHuntChoiceGroupId, "UNDEAD"), session.StoryFlags);
        Assert.Equal(QuestStatus.Locked, session.Quests.States["QST_BNT_02"].Status);
        Assert.False(session.AcceptQuest("QST_BNT_02").Success);
        Assert.DoesNotContain(session.Quests.GetQuestsForNpc("NPC_KESTREL"), q => q.Id == "QST_BNT_02");

        // Completing the chosen option keeps the sibling locked.
        session.Quests.RecordProgress(QuestObjectiveKind.KillByTag, "MON001", 8, ["Undead"], session.Progression.Level);
        Assert.True(session.TurnInQuest("QST_BNT_01", "NPC_KESTREL").Success);
        session.Quests.InitializeAndEvaluateAutoAccepts(session.Progression.Level);
        Assert.Equal(QuestStatus.Locked, session.Quests.States["QST_BNT_02"].Status);
    }

    [Fact]
    public void ChoiceGroup_EngineLevel_SurvivesFlagRestore_AndAutoAcceptPicksFirstOrdinalOption()
    {
        static QuestDefinition Option(string id, string option, bool autoAccept) => new(
            id, "ACT01", QuestCategory.Side, "loc.a", "loc.a", 1, [], [], null, null, autoAccept,
            [new QuestStepDef("S_" + id, "loc.s", null, [new QuestObjectiveDef("O_" + id, QuestObjectiveKind.EnterArea, "AR04")])],
            new QuestRewardDef(), ChoiceGroupId: "GRP", ChoiceOptionId: option);

        var catalog = new Dictionary<string, QuestDefinition>(StringComparer.Ordinal)
        {
            ["QST_OPT_A"] = Option("QST_OPT_A", "A", autoAccept: false),
            ["QST_OPT_B"] = Option("QST_OPT_B", "B", autoAccept: false)
        };
        var engine = new QuestEngine(catalog);
        engine.InitializeAndEvaluateAutoAccepts(1);
        Assert.True(engine.AcceptQuest("QST_OPT_B", 1));
        Assert.Equal(QuestStatus.Locked, engine.States["QST_OPT_A"].Status);
        Assert.False(engine.AcceptQuest("QST_OPT_A", 1));

        // Restoring flags + states (save/load) preserves the lock-out.
        var restored = new QuestEngine(catalog);
        restored.RestoreRaw(engine.StoryFlags, engine.CaptureRaw(), 1);
        Assert.Equal("B", restored.GetChosenOption("GRP"));
        Assert.Equal(QuestStatus.Locked, restored.States["QST_OPT_A"].Status);

        var autoCatalog = new Dictionary<string, QuestDefinition>(StringComparer.Ordinal)
        {
            ["QST_AUTO_B"] = Option("QST_AUTO_B", "B", autoAccept: true),
            ["QST_AUTO_A"] = Option("QST_AUTO_A", "A", autoAccept: true)
        };
        var auto = new QuestEngine(autoCatalog);
        auto.InitializeAndEvaluateAutoAccepts(1);
        Assert.Equal(QuestStatus.Active, auto.States["QST_AUTO_A"].Status);
        Assert.Equal(QuestStatus.Locked, auto.States["QST_AUTO_B"].Status);
    }

    // ---------------------------------------------------------------------------------------------
    // Repeatable bounties
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void RepeatableBounties_ResetMakesCompletedBountiesReacceptable_WithoutTouchingMainOrOtherPolicies()
    {
        var session = new GameSessionController(seed: 2UL);
        int lvl() => session.Progression.Level;

        // Main quest progress that must survive every bounty reset.
        session.Quests.RecordProgress(QuestObjectiveKind.InteractProp, "SUPPLY_CACHE", 1, playerLevel: lvl());
        var mainBefore = session.Quests.States["QST_PROLOGUE_01"];
        var mainStatus = mainBefore.Status;
        var mainCounts = new Dictionary<string, int>(mainBefore.ObjectiveCounts);
        Assert.Equal(QuestStatus.Active, mainStatus);

        // Daily: complete the Undead hunt.
        Assert.True(session.AcceptQuest("QST_BNT_01").Success);
        session.Quests.RecordProgress(QuestObjectiveKind.KillByTag, "MON001", 8, ["Undead"], lvl());
        Assert.True(session.TurnInQuest("QST_BNT_01", "NPC_KESTREL").Success);
        Assert.Equal(QuestStatus.Completed, session.Quests.States["QST_BNT_01"].Status);

        // Weekly: in progress via CollectItem.
        Assert.True(session.AcceptQuest("QST_BNT_03").Success);
        session.RecordQuestItemCollected("MAT_IRONSHARD", 2);
        Assert.Equal(2, session.Quests.States["QST_BNT_03"].ObjectiveCounts["OBJ_BNT_03_IRONSHARD"]);

        var dailyReset = session.ResetRepeatableBounties(RepeatablePolicy.Daily);
        Assert.Equal(new[] { "QST_BNT_01" }, dailyReset);
        Assert.Equal(QuestStatus.Available, session.Quests.States["QST_BNT_01"].Status);
        Assert.Empty(session.Quests.States["QST_BNT_01"].ObjectiveCounts);
        Assert.Equal(QuestStatus.Available, session.Quests.States["QST_BNT_02"].Status); // choice group reopened
        Assert.Null(session.GetChosenQuestOption(QuestCatalogFactory.DailyHuntChoiceGroupId));

        // Weekly + Main untouched by the daily reset.
        Assert.Equal(QuestStatus.Active, session.Quests.States["QST_BNT_03"].Status);
        Assert.Equal(2, session.Quests.States["QST_BNT_03"].ObjectiveCounts["OBJ_BNT_03_IRONSHARD"]);
        Assert.Equal(mainStatus, session.Quests.States["QST_PROLOGUE_01"].Status);
        Assert.Equal(mainCounts, session.Quests.States["QST_PROLOGUE_01"].ObjectiveCounts);

        // Daily may now pick the other branch.
        Assert.True(session.AcceptQuest("QST_BNT_02").Success);
        Assert.Equal("BEAST", session.GetChosenQuestOption(QuestCatalogFactory.DailyHuntChoiceGroupId));

        // Weekly completes, resets, and is re-acceptable.
        session.RecordQuestItemCollected("MAT_IRONSHARD", 3);
        Assert.Equal(QuestStatus.ReadyToTurnIn, session.Quests.States["QST_BNT_03"].Status);
        Assert.Empty(session.ResetRepeatableBounties(RepeatablePolicy.Weekly)); // pending turn-in is preserved
        Assert.True(session.TurnInQuest("QST_BNT_03", "NPC_ASSAYER").Success);
        Assert.Equal(new[] { "QST_BNT_03" }, session.ResetRepeatableBounties(RepeatablePolicy.Weekly));
        Assert.True(session.AcceptQuest("QST_BNT_03").Success);

        // Non-repeatable quests can never be reset individually.
        Assert.False(session.Quests.TryResetRepeatableQuest("QST_PROLOGUE_01", lvl()));
        Assert.Equal(mainStatus, session.Quests.States["QST_PROLOGUE_01"].Status);
    }

    [Fact]
    public void RepeatableBounties_UtcRollover_AnchorsFirstPeriod_ThenResetsOncePerDay()
    {
        var session = new GameSessionController(seed: 3UL);
        var monday = new DateTimeOffset(2026, 12, 21, 8, 0, 0, TimeSpan.Zero);

        var first = session.RolloverRepeatableBounties(monday);
        Assert.Empty(first.DailyReset);
        Assert.Empty(first.WeeklyReset);

        Assert.True(session.AcceptQuest("QST_BNT_01").Success);
        session.Quests.RecordProgress(QuestObjectiveKind.KillByTag, "MON001", 8, ["Undead"], session.Progression.Level);
        Assert.True(session.TurnInQuest("QST_BNT_01", "NPC_KESTREL").Success);

        Assert.Empty(session.RolloverRepeatableBounties(monday.AddHours(10)).DailyReset); // same UTC day
        var tuesday = session.RolloverRepeatableBounties(monday.AddDays(1));
        Assert.Equal(new[] { "QST_BNT_01" }, tuesday.DailyReset);
        Assert.Empty(tuesday.WeeklyReset); // same Monday-based week
        Assert.Equal(QuestStatus.Available, session.Quests.States["QST_BNT_01"].Status);

        // Going back in time never re-triggers a reset.
        Assert.Empty(session.RolloverRepeatableBounties(monday).DailyReset);
    }

    // ---------------------------------------------------------------------------------------------
    // Content
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void BountyQuests_LoadFromFactoryAndJson_ValidateAndHaveEnViLocaleParity()
    {
        var factory = SliceCatalogFactory.CreateSliceCatalog();
        string dataDir = ContentCatalogLoader.ResolveDataDirectory() ?? throw new DirectoryNotFoundException("data/ directory not found");
        var runtime = ContentJsonSerializer.LoadFromDirectory(dataDir);

        foreach (var catalog in new[] { factory, runtime })
        {
            foreach (string id in BountyIds)
            {
                Assert.True(catalog.Quests.TryGetValue(id, out var q), $"Missing bounty {id}");
                Assert.Equal(QuestCategory.Bounty, q!.Category);
                Assert.NotEqual(RepeatablePolicy.None, q.GetRepeatablePolicy());
                Assert.All(q.Steps.SelectMany(s => s.Objectives),
                    o => Assert.True(o.Kind is QuestObjectiveKind.KillByTag or QuestObjectiveKind.CollectItem));
            }
            Assert.Equal(RepeatablePolicy.Daily, catalog.Quests["QST_BNT_01"].GetRepeatablePolicy());
            Assert.Equal(RepeatablePolicy.Daily, catalog.Quests["QST_BNT_02"].GetRepeatablePolicy());
            Assert.Equal(RepeatablePolicy.Weekly, catalog.Quests["QST_BNT_03"].GetRepeatablePolicy());
            Assert.Equal(QuestCatalogFactory.DailyHuntChoiceGroupId, catalog.Quests["QST_BNT_01"].ChoiceGroupId);
            Assert.Equal(QuestCatalogFactory.DailyHuntChoiceGroupId, catalog.Quests["QST_BNT_02"].ChoiceGroupId);
            Assert.Null(catalog.Quests["QST_BNT_03"].ChoiceGroupId);
        }

        // Factory and JSON definitions agree field-for-field (steps compared by content).
        foreach (string id in BountyIds)
        {
            var f = factory.Quests[id];
            var r = runtime.Quests[id];
            Assert.Equal(
                JsonSerializer.Serialize(f with { Steps = [], PrerequisiteQuestIds = [], RequiredFlags = [] }),
                JsonSerializer.Serialize(r with { Steps = [], PrerequisiteQuestIds = [], RequiredFlags = [] }));
            Assert.Equal(JsonSerializer.Serialize(f.Steps), JsonSerializer.Serialize(r.Steps));
        }

        var factoryReport = ContentValidator.Validate(factory, strictSliceCounts: true);
        Assert.True(factoryReport.Passed, string.Join(" | ", factoryReport.Errors));
        var runtimeReport = ContentValidator.Validate(runtime, strictSliceCounts: false);
        Assert.True(runtimeReport.Passed, string.Join(" | ", runtimeReport.Errors));

        string localeDir = Path.Combine(dataDir, "locales");
        var en = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(localeDir, "en.json")))!;
        var vi = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(localeDir, "vi.json")))!;
        Assert.True(ContentPackValidator.ValidateLocaleParity(en, vi).Passed);
        foreach (string id in BountyIds)
        {
            var q = runtime.Quests[id];
            var keys = new List<string> { q.TitleKey, q.SummaryKey };
            keys.AddRange(q.Steps.SelectMany(s => s.Objectives).Select(o => o.DescriptionKey!));
            foreach (string key in keys)
            {
                Assert.True(en.TryGetValue(key, out var enText) && !string.IsNullOrWhiteSpace(enText), $"EN missing {key}");
                Assert.True(vi.TryGetValue(key, out var viText) && !string.IsNullOrWhiteSpace(viText), $"VI missing {key}");
                Assert.NotEqual(enText, viText);
            }
        }
    }
}

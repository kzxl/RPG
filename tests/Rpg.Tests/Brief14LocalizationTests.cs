using System.Numerics;
using System.Text.Json;
using Rpg.Application.Contracts;
using Rpg.Application.Session;
using Rpg.Content;
using Rpg.Core.AI;
using Rpg.Core.Common;
using Rpg.Core.Skills;
using Rpg.Core.World;
using Xunit;

namespace Rpg.Tests;

public sealed class Brief14LocalizationTests
{
    private static Dictionary<string, string> ReadLocaleJson(string path)
        => JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))
           ?? throw new InvalidOperationException($"Failed to parse locale JSON: {path}");

    [Fact]
    public void CatalogSkillsSupportsMonstersAndQuests_HaveValidEnAndViKeys_AndAllFourLocaleFilesMatch()
    {
        string dataDir = ContentCatalogLoader.ResolveDataDirectory()
            ?? throw new InvalidOperationException("Could not resolve data/ directory.");
        var catalog = ContentCatalogLoader.LoadRuntimeCatalog(dataDir, validate: true, freeze: true);
        Assert.True(ContentCatalogLoader.TryLoadLocalesFromDataDirectory(dataDir));

        var enLocales = ReadLocaleJson(Path.Combine(dataDir, "locales", "en.json"));
        var viLocales = ReadLocaleJson(Path.Combine(dataDir, "locales", "vi.json"));
        var enMirror = ReadLocaleJson(Path.Combine(dataDir, "locale_en.json"));
        var viMirror = ReadLocaleJson(Path.Combine(dataDir, "locale_vi.json"));

        Assert.Equal(enLocales, enMirror);
        Assert.Equal(viLocales, viMirror);
        Assert.Equal(enLocales.Keys.OrderBy(k => k, StringComparer.Ordinal), viLocales.Keys.OrderBy(k => k, StringComparer.Ordinal));

        Assert.Equal("Strike", enLocales["loc.skill.basic_melee.name"]);
        Assert.Equal("Công Kích", viLocales["loc.skill.basic_melee.name"]);

        // 1. Every monster skillId across all monsters & bosses + BASIC_MELEE
        var monsterSkillIds = new SortedSet<string>(StringComparer.Ordinal) { EnemyAiSystem.BasicMeleeSkillId };
        foreach (var mon in catalog.GetCombinedMonsters().Values)
        {
            foreach (string sid in mon.SkillIds)
                if (!string.IsNullOrWhiteSpace(sid)) monsterSkillIds.Add(sid);
            foreach (var entry in mon.SkillEntries)
                if (!string.IsNullOrWhiteSpace(entry.SkillId)) monsterSkillIds.Add(entry.SkillId);
        }

        Assert.NotEmpty(monsterSkillIds);
        foreach (string skillId in monsterSkillIds)
        {
            string key = GameSnapshotMapper.ResolveMonsterSkillNameKey(catalog, skillId);
            Assert.True(enLocales.TryGetValue(key, out string? enVal) && !string.IsNullOrWhiteSpace(enVal),
                $"Missing EN locale key '{key}' for monster skill '{skillId}'.");
            Assert.True(viLocales.TryGetValue(key, out string? viVal) && !string.IsNullOrWhiteSpace(viVal),
                $"Missing VI locale key '{key}' for monster skill '{skillId}'.");
        }

        // 2. Every player skill name & description
        Assert.NotEmpty(catalog.Skills);
        foreach (var skill in catalog.Skills.Values)
        {
            Assert.True(enLocales.TryGetValue(skill.Name, out string? enName) && !string.IsNullOrWhiteSpace(enName),
                $"Missing EN skill name key '{skill.Name}' for '{skill.Id}'.");
            Assert.True(viLocales.TryGetValue(skill.Name, out string? viName) && !string.IsNullOrWhiteSpace(viName),
                $"Missing VI skill name key '{skill.Name}' for '{skill.Id}'.");
            Assert.True(enLocales.TryGetValue(skill.Description, out string? enDesc) && !string.IsNullOrWhiteSpace(enDesc),
                $"Missing EN skill desc key '{skill.Description}' for '{skill.Id}'.");
            Assert.True(viLocales.TryGetValue(skill.Description, out string? viDesc) && !string.IsNullOrWhiteSpace(viDesc),
                $"Missing VI skill desc key '{skill.Description}' for '{skill.Id}'.");
        }

        // 3. Every support gem name & description
        Assert.NotEmpty(catalog.Supports);
        foreach (var sup in catalog.Supports.Values)
        {
            Assert.True(enLocales.TryGetValue(sup.Name, out string? enName) && !string.IsNullOrWhiteSpace(enName),
                $"Missing EN support name key '{sup.Name}' for '{sup.Id}'.");
            Assert.True(viLocales.TryGetValue(sup.Name, out string? viName) && !string.IsNullOrWhiteSpace(viName),
                $"Missing VI support name key '{sup.Name}' for '{sup.Id}'.");
            Assert.True(enLocales.TryGetValue(sup.Description, out string? enDesc) && !string.IsNullOrWhiteSpace(enDesc),
                $"Missing EN support desc key '{sup.Description}' for '{sup.Id}'.");
            Assert.True(viLocales.TryGetValue(sup.Description, out string? viDesc) && !string.IsNullOrWhiteSpace(viDesc),
                $"Missing VI support desc key '{sup.Description}' for '{sup.Id}'.");
        }

        // 4. Every quest title, summary, and step objective description
        Assert.NotEmpty(catalog.Quests);
        foreach (var quest in catalog.Quests.Values)
        {
            Assert.True(enLocales.TryGetValue(quest.TitleKey, out string? enTitle) && !string.IsNullOrWhiteSpace(enTitle),
                $"Missing EN quest title key '{quest.TitleKey}' for '{quest.Id}'.");
            Assert.True(viLocales.TryGetValue(quest.TitleKey, out string? viTitle) && !string.IsNullOrWhiteSpace(viTitle),
                $"Missing VI quest title key '{quest.TitleKey}' for '{quest.Id}'.");
            Assert.True(enLocales.TryGetValue(quest.SummaryKey, out string? enSum) && !string.IsNullOrWhiteSpace(enSum),
                $"Missing EN quest summary key '{quest.SummaryKey}' for '{quest.Id}'.");
            Assert.True(viLocales.TryGetValue(quest.SummaryKey, out string? viSum) && !string.IsNullOrWhiteSpace(viSum),
                $"Missing VI quest summary key '{quest.SummaryKey}' for '{quest.Id}'.");

            foreach (var step in quest.Steps)
            {
                foreach (var obj in step.Objectives)
                {
                    Assert.False(string.IsNullOrWhiteSpace(obj.DescriptionKey),
                        $"Missing objective DescriptionKey for '{quest.Id}/{obj.Id}'.");
                    string descKey = obj.DescriptionKey!;
                    Assert.True(enLocales.TryGetValue(descKey, out string? enObj) && !string.IsNullOrWhiteSpace(enObj),
                        $"Missing EN objective key '{descKey}' for '{quest.Id}/{obj.Id}'.");
                    Assert.True(viLocales.TryGetValue(descKey, out string? viObj) && !string.IsNullOrWhiteSpace(viObj),
                        $"Missing VI objective key '{descKey}' for '{quest.Id}/{obj.Id}'.");
                }
            }
        }
    }

    [Fact]
    public void SnapshotsCarryLocKeys_ForMonsterTelegraph_ActiveCast_SkillBar_TrackedQuest_AndQuests()
    {
        string dataDir = ContentCatalogLoader.ResolveDataDirectory()
            ?? throw new InvalidOperationException("Could not resolve data/ directory.");
        var catalog = ContentCatalogLoader.LoadRuntimeCatalog(dataDir, validate: true, freeze: true);
        Assert.True(ContentCatalogLoader.TryLoadLocalesFromDataDirectory(dataDir));

        var session = new GameSessionController(seed: 101UL, initializeStarterLoadout: true, catalog);
        session.EnterArea("AR01", 1);

        // Monster telegraph with catalog skill + BASIC_MELEE
        var thrall = MonsterEntity.CreateScaled(catalog.Monsters["MON001"], 1, new Vector2(4f, 0f), 11);
        thrall.PendingSkill = catalog.Monsters["MON001"].SkillEntries[0];
        thrall.State = MonsterAiState.Windup;
        thrall.StateRemainingSeconds = 0.35;

        var basicMob = MonsterEntity.CreateScaled(catalog.Monsters["MON001"], 1, new Vector2(6f, 0f), 12);
        basicMob.PendingSkill = new MonsterSkillEntry { SkillId = EnemyAiSystem.BasicMeleeSkillId, WindupMs = 450 };
        basicMob.State = MonsterAiState.Windup;
        basicMob.StateRemainingSeconds = 0.25;

        session.ActiveMonsters.Clear();
        session.ActiveMonsters.Add(thrall);
        session.ActiveMonsters.Add(basicMob);

        // Player active cast with windup
        session.UseCastWindup = true;
        var castRes = session.CastSlotSkillAtTarget(1, new Vector2(4f, 0f), standStill: true);
        Assert.True(castRes.Success);

        var terrain = GameSnapshotMapper.BuildMapTerrain(session);
        var tick = GameSnapshotMapper.BuildWorldTick(session, Guid.NewGuid(), Guid.NewGuid(), includeExplored: false);
        var build = GameSnapshotMapper.BuildInventoryAndBuild(session, Guid.NewGuid());

        Assert.Equal("en", Loc.CurrentLocale);

        // Monster wind-up keys + English fallbacks
        var thrallDto = Assert.Single(tick.Monsters, m => m.Id == thrall.Combatant.Id);
        Assert.Equal("Thrall Claw", thrallDto.TelegraphSkillName);
        Assert.Equal("loc.skill.ms_thrall_claw.name", thrallDto.TelegraphSkillNameKey);

        var basicDto = Assert.Single(tick.Monsters, m => m.Id == basicMob.Combatant.Id);
        Assert.Equal("Strike", basicDto.TelegraphSkillName);
        Assert.Equal("loc.skill.basic_melee.name", basicDto.TelegraphSkillNameKey);

        // Player active cast
        Assert.NotNull(tick.Player.ActiveCast);
        Assert.Equal(catalog.Skills[tick.Player.ActiveCast!.SkillId].Name, tick.Player.ActiveCast.SkillNameKey);

        // Channeling structured toast
        Assert.NotNull(tick.LastStatusToastStructured);
        Assert.Equal("toast.skill.channeling", tick.LastStatusToastStructured!.MessageKey);
        Assert.Equal(catalog.Skills[tick.Player.ActiveCast.SkillId].Name, tick.LastStatusToastStructured.Args![0].Key);

        // Skill bar carries SkillNameKey
        Assert.NotEmpty(build.SkillBar);
        foreach (var slot in build.SkillBar)
        {
            Assert.Equal(catalog.Skills[slot.SkillId].Name, slot.SkillNameKey);
        }

        // Tracked quest carries translatable fields in live WorldTick (MapTerrain does not cache stale TrackedQuest)
        Assert.NotNull(tick.TrackedQuest);
        Assert.False(string.IsNullOrWhiteSpace(tick.TrackedQuest!.TitleKey));
        Assert.False(string.IsNullOrWhiteSpace(tick.TrackedQuest.ObjectiveKey));
        Assert.NotNull(tick.TrackedQuest.ObjectiveCurrentCount);
        Assert.NotNull(tick.TrackedQuest.ObjectiveRequiredCount);
        Assert.False(tick.TrackedQuest.IsReadyToTurnIn);

        // Quest list carries title/summary/objective keys
        Assert.NotNull(build.Quests);
        Assert.NotEmpty(build.Quests!);
        foreach (var q in build.Quests!)
        {
            Assert.False(string.IsNullOrWhiteSpace(q.TitleKey));
            Assert.False(string.IsNullOrWhiteSpace(q.SummaryKey));
            foreach (var obj in q.Objectives)
            {
                Assert.False(string.IsNullOrWhiteSpace(obj.DescriptionKey));
            }
        }
    }

    [Fact]
    public void StructuredToast_PopulatedForSkillsAndQuests_AndClearedOnPlainLastStatusToast()
    {
        string dataDir = ContentCatalogLoader.ResolveDataDirectory()
            ?? throw new InvalidOperationException("Could not resolve data/ directory.");
        var catalog = ContentCatalogLoader.LoadRuntimeCatalog(dataDir, validate: true, freeze: true);
        Assert.True(ContentCatalogLoader.TryLoadLocalesFromDataDirectory(dataDir));

        var session = new GameSessionController(seed: 202UL, initializeStarterLoadout: true, catalog);
        session.UseCastWindup = false;
        session.EnterArea("AR01", 1);

        // 1. Cast skill -> toast.skill.cast
        var okCast = session.CastSlotSkillAtTarget(1, new Vector2(3f, 0f), standStill: true);
        Assert.True(okCast.Success);
        Assert.NotNull(session.LastStatusToastStructured);
        Assert.Equal("toast.skill.cast", session.LastStatusToastStructured!.MessageKey);
        Assert.StartsWith("loc.skill.", session.LastStatusToastStructured.Args![0].Key);

        // 2. Immediate second cast on cooldown -> toast.skill.failed with translated failure key
        var cdCast = session.CastSlotSkillAtTarget(1, new Vector2(3f, 0f), standStill: true);
        if (!cdCast.Success)
        {
            Assert.NotNull(session.LastStatusToastStructured);
            Assert.Equal("toast.skill.failed", session.LastStatusToastStructured!.MessageKey);
            Assert.Equal("toast.skill.fail.on_cooldown", session.LastStatusToastStructured.Args![1].Key);
        }

        // 3. Bind skill to slot -> toast.skill.bound
        string unlockedSkill = session.Progression.UnlockedSkillIds.First();
        Assert.True(session.AssignSkillBarSlot(2, unlockedSkill, []));
        Assert.NotNull(session.LastStatusToastStructured);
        Assert.Equal("toast.skill.bound", session.LastStatusToastStructured!.MessageKey);
        Assert.Equal(catalog.Skills[unlockedSkill].Name, session.LastStatusToastStructured.Args![0].Key);
        Assert.Equal("2", session.LastStatusToastStructured.Args[1].Value);

        // 4. Quest not ready / cannot accept -> structured quest toasts
        var (acceptedInvalid, _) = session.AcceptQuest("QST_ACT1_02");
        Assert.False(acceptedInvalid);
        Assert.NotNull(session.LastStatusToastStructured);
        Assert.Equal("toast.quest.cannot_accept", session.LastStatusToastStructured!.MessageKey);
        Assert.Equal(catalog.Quests["QST_ACT1_02"].TitleKey, session.LastStatusToastStructured.Args![0].Key);

        var (turnInNotReady, _) = session.TurnInQuest("QST_PROLOGUE_01");
        Assert.False(turnInNotReady);
        Assert.NotNull(session.LastStatusToastStructured);
        Assert.Equal("toast.quest.not_ready", session.LastStatusToastStructured!.MessageKey);
        Assert.Equal(catalog.Quests["QST_PROLOGUE_01"].TitleKey, session.LastStatusToastStructured.Args![0].Key);

        // 5. Setting a plain LastStatusToast MUST clear LastStatusToastStructured so it never goes stale
        session.SetStatusToast("Plain unrelated status toast", null);
        Assert.Equal("Plain unrelated status toast", session.LastStatusToast);
        Assert.Null(session.LastStatusToastStructured);

        var tick = GameSnapshotMapper.BuildWorldTick(session, Guid.NewGuid(), Guid.NewGuid(), includeExplored: false);
        var build = GameSnapshotMapper.BuildInventoryAndBuild(session, Guid.NewGuid());
        Assert.Null(tick.LastStatusToastStructured);
        Assert.Null(build.LastStatusToastStructured);
    }
}

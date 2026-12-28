using System.Text.Json;
using Rpg.Application.Session;
using Rpg.Content;
using Rpg.Core.AI;
using Rpg.Core.Common;
using Rpg.Core.Stats;
using Rpg.Core.World;
using Xunit;

namespace Rpg.Tests;

public sealed class Wave1LoreAchievementAndOnDeathTests
{
    private static readonly HashSet<string> DiscoverableEvents = new(StringComparer.Ordinal) { "MonsterKilled", "AreaEntered", "BossAggro" };
    private const string StarterManualLoreId = "LRE013";

    // ---------- Data-driven OnDeath monster mods ----------

    [Fact]
    public void SyntheticOnDeathMod_DetonatesWithDataDrivenTypeRadiusAndMultiplier()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        catalog.MonsterMods["MM90"] = new MonsterModData
        {
            Id = "MM90",
            Name = "loc.mm.mm90.name",
            Scope = MonsterModScope.OnDeath,
            OnDeathExplosionDamageType = DamageType.Lightning,
            OnDeathExplosionMultiplier = 2.0f,
            OnDeathExplosionRadiusMeters = 5.5f,
        };
        var session = new GameSessionController(seed: 4242UL, catalog: catalog);
        var tmpl = session.Catalog.Monsters["MON001"];
        Assert.DoesNotContain("Volatile", tmpl.Tags, StringComparer.OrdinalIgnoreCase);

        session.ActiveMonsters.Clear();
        session.VisualPings.Clear();
        var mob = MonsterEntity.CreateScaled(tmpl, 5, session.Player.Position + new System.Numerics.Vector2(20f, 0f), 2001);
        mob.AppliedModIds.Add("MM90");
        session.ActiveMonsters.Add(mob);
        mob.Combatant.ApplyDamage(mob.Combatant.MaxHealth * 10f);
        session.StepSimulationTicks(1);

        var ping = Assert.Single(session.VisualPings, p => p.SkillId == "VOLATILE_DEATH");
        Assert.Equal(DamageType.Lightning, ping.DamageType);
        Assert.Equal(5.5f, ping.RadiusMeters);
    }

    [Fact]
    public void MonsterWithoutOnDeathData_DoesNotDetonate()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        catalog.MonsterMods["MM91"] = new MonsterModData { Id = "MM91", Name = "loc.mm.mm91.name", Scope = MonsterModScope.OnDeath };
        var session = new GameSessionController(seed: 4243UL, catalog: catalog);
        var tmpl = session.Catalog.Monsters["MON001"];

        session.ActiveMonsters.Clear();
        session.VisualPings.Clear();
        var mob = MonsterEntity.CreateScaled(tmpl, 5, session.Player.Position + new System.Numerics.Vector2(20f, 0f), 2002);
        mob.AppliedModIds.Add("MM91");
        session.ActiveMonsters.Add(mob);
        mob.Combatant.ApplyDamage(mob.Combatant.MaxHealth * 10f);
        session.StepSimulationTicks(1);

        Assert.DoesNotContain(session.VisualPings, p => p.SkillId == "VOLATILE_DEATH");
        Assert.Null(session.ResolveOnDeathExplosionMod(["MM91", "MM01"]));
    }

    [Theory]
    [InlineData("MM05", null)]
    [InlineData("MM28", DamageType.Cold)]
    [InlineData("MM29", DamageType.Acid)]
    public void LegacyOnDeathMods_KeepExistingBurstParameters(string modId, DamageType? expectedType)
    {
        foreach (var catalog in new[] { SliceCatalogFactory.CreateSliceCatalog(), new GameSessionController(seed: 1UL).Catalog })
        {
            var mod = catalog.MonsterMods[modId];
            Assert.Equal(expectedType, mod.OnDeathExplosionDamageType);
            Assert.Equal(1.15f, mod.OnDeathExplosionMultiplier);
            Assert.Equal(3.6f, mod.OnDeathExplosionRadiusMeters);
            Assert.Null(mod.OnDeathHazardId);
        }
    }

    [Fact]
    public void Mm05Burst_DefaultsToFireForNonAcidTemplate()
    {
        var session = new GameSessionController(seed: 4244UL);
        var tmpl = session.Catalog.Monsters["MON001"];
        session.ActiveMonsters.Clear();
        session.VisualPings.Clear();
        var mob = MonsterEntity.CreateScaled(tmpl, 5, session.Player.Position + new System.Numerics.Vector2(20f, 0f), 2003);
        mob.AppliedModIds.Add("MM05");
        session.ActiveMonsters.Add(mob);
        mob.Combatant.ApplyDamage(mob.Combatant.MaxHealth * 10f);
        session.StepSimulationTicks(1);

        var ping = Assert.Single(session.VisualPings, p => p.SkillId == "VOLATILE_DEATH");
        Assert.Equal(DamageType.Fire, ping.DamageType);
        Assert.Equal(3.6f, ping.RadiusMeters);
    }

    // ---------- Hidden lore visibility ----------

    [Fact]
    public void DiscoverableLoreJson_IsHidden()
    {
        string dataDir = ContentCatalogLoader.ResolveDataDirectory() ?? throw new DirectoryNotFoundException("data/ directory not found");
        var files = Directory.GetFiles(Path.Combine(dataDir, "Lore"), "LRE*.json");
        Assert.NotEmpty(files);
        foreach (string file in files)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            var root = doc.RootElement;
            string id = root.GetProperty("id").GetString()!;
            string unlockEvent = root.GetProperty("unlockEvent").GetString()!;
            bool hidden = root.GetProperty("hidden").GetBoolean();
            bool discoverable = DiscoverableEvents.Contains(unlockEvent) || (unlockEvent == "Manual" && id != StarterManualLoreId);
            if (discoverable) Assert.True(hidden, $"{id} ({unlockEvent}) must be hidden until discovered.");
        }
    }

    [Fact]
    public void DiscoverableLoreCatalog_IsHiddenInFactoryAndRuntime()
    {
        foreach (var catalog in new[] { SliceCatalogFactory.CreateSliceCatalog(), new GameSessionController(seed: 2UL).Catalog })
        {
            foreach (var lore in catalog.LoreEntries.Values)
            {
                bool discoverable = DiscoverableEvents.Contains(lore.UnlockEvent) || (lore.UnlockEvent == "Manual" && lore.Id != StarterManualLoreId);
                if (discoverable) Assert.True(lore.Hidden, $"{lore.Id} must be hidden.");
            }
        }
    }

    // ---------- Reward evaluators ----------

    [Fact]
    public void AchievementRewardEvaluator_ResolvesDataAndFallsBackForLegacyEntries()
    {
        var withData = new AchievementData { Id = "ACHX1", RewardFlameDust = 77, RewardBonusXp = 333, RewardTitleKey = "loc.title" };
        Assert.Equal(new AchievementRewardGrant(77, 333, "loc.title"), AchievementRewardEvaluator.Resolve(withData));

        var legacy = new AchievementData { Id = "ACHX2" };
        var fallback = AchievementRewardEvaluator.Resolve(legacy);
        Assert.True(fallback.FlameDust > 0);
        Assert.True(fallback.BonusXp > 0);
        Assert.Null(fallback.TitleKey);
    }

    [Fact]
    public void AchievementRewardEvaluator_NeverReturnsClaimedAchievements()
    {
        var catalog = new Dictionary<string, AchievementData>(StringComparer.Ordinal)
        {
            ["ACHX1"] = new() { Id = "ACHX1", RewardFlameDust = 10, RewardBonusXp = 20 },
            ["ACHX2"] = new() { Id = "ACHX2", RewardFlameDust = 30, RewardBonusXp = 40 },
        };
        var claimed = new HashSet<string>(StringComparer.Ordinal);

        var first = AchievementRewardEvaluator.EvaluateUnclaimed(["ACHX2", "ACHX1", "UNKNOWN"], catalog, claimed);
        Assert.Equal(new[] { "ACHX1", "ACHX2" }, first.Select(x => x.AchievementId).ToArray());
        foreach (var g in first) claimed.Add(g.FlagId);

        Assert.Empty(AchievementRewardEvaluator.EvaluateUnclaimed(["ACHX1", "ACHX2"], catalog, claimed));
    }

    [Fact]
    public void AllCatalogAchievements_DefineConcretePositiveRewards()
    {
        var runtime = new GameSessionController(seed: 3UL).Catalog;
        Assert.Equal(12, runtime.Achievements.Count);
        foreach (var catalog in new[] { SliceCatalogFactory.CreateSliceCatalog(), runtime })
        {
            foreach (var ach in catalog.Achievements.Values)
            {
                Assert.True(ach.RewardFlameDust > 0, $"{ach.Id} rewardFlameDust");
                Assert.True(ach.RewardBonusXp > 0, $"{ach.Id} rewardBonusXp");
            }
        }
    }

    [Fact]
    public void LoreCodexRewardEvaluator_GrantsEachMilestoneExactlyOnce()
    {
        Assert.Equal(new[] { 5, 10, 20, 25, 35, 50 }, LoreCodexRewardEvaluator.Milestones.Select(m => m.RequiredCount).ToArray());
        Assert.Equal(new[] { 25, 50 }, LoreCodexRewardEvaluator.Milestones.Where(m => m.BonusPassivePoints == 1).Select(m => m.RequiredCount).ToArray());

        var claimed = new HashSet<string>(StringComparer.Ordinal);
        Assert.Empty(LoreCodexRewardEvaluator.EvaluateNewMilestones(4, claimed));

        var atTwelve = LoreCodexRewardEvaluator.EvaluateNewMilestones(12, claimed);
        Assert.Equal(new[] { 5, 10 }, atTwelve.Select(m => m.RequiredCount).ToArray());
        foreach (var m in atTwelve) claimed.Add(m.FlagId);

        Assert.Empty(LoreCodexRewardEvaluator.EvaluateNewMilestones(12, claimed));

        var atFifty = LoreCodexRewardEvaluator.EvaluateNewMilestones(58, claimed);
        Assert.Equal(new[] { 20, 25, 35, 50 }, atFifty.Select(m => m.RequiredCount).ToArray());
        foreach (var m in atFifty) claimed.Add(m.FlagId);
        Assert.Empty(LoreCodexRewardEvaluator.EvaluateNewMilestones(58, claimed));
    }

    // ---------- Session wiring ----------

    [Fact]
    public void Session_GrantsFlameDustAndXpOnceWhenAchievementUnlocks()
    {
        var session = new GameSessionController(seed: 5150UL);
        session.ProcessAchievementAndLoreRewards();
        Assert.DoesNotContain("ACH001", session.Achievements.UnlockedIds);

        long dustBefore = session.FlameDustBalance;
        long xpBefore = session.Progression.ExperienceTotal;
        Assert.Contains("ACH001", session.Achievements.RecordEvent("MonsterKilled", "MON001"));
        session.ProcessAchievementAndLoreRewards();

        var expected = AchievementRewardEvaluator.Resolve(session.Catalog.Achievements["ACH001"]);
        Assert.Equal(dustBefore + expected.FlameDust, session.FlameDustBalance);
        Assert.Equal(xpBefore + expected.BonusXp, session.Progression.ExperienceTotal);
        Assert.Contains(AchievementRewardEvaluator.ClaimFlagFor("ACH001"), session.StoryFlags);

        session.ProcessAchievementAndLoreRewards();
        Assert.Equal(dustBefore + expected.FlameDust, session.FlameDustBalance);
    }

    [Fact]
    public void Session_GrantsLoreMilestoneOnce_AndSurvivesReloadWithoutDoubleGrant()
    {
        var session = new GameSessionController(seed: 5151UL);
        session.ProcessAchievementAndLoreRewards();
        long dustBefore = session.FlameDustBalance;
        int bonusPointsBefore = session.Progression.BonusPassivePoints;
        var achievementsBefore = session.Achievements.UnlockedIds.ToHashSet(StringComparer.Ordinal);

        var ids = session.Catalog.LoreEntries.Keys.OrderBy(x => x, StringComparer.Ordinal).Take(25).ToList();
        foreach (string id in ids) session.UnlockedLoreIds.Add(id);
        session.ProcessAchievementAndLoreRewards();

        // Milestone XP may level the player into LevelReached achievements; those are granted in the same call.
        long achievementDust = session.Achievements.UnlockedIds
            .Where(id => !achievementsBefore.Contains(id))
            .Sum(id => AchievementRewardEvaluator.Resolve(session.Catalog.Achievements[id]).FlameDust);
        long expectedDust = LoreCodexRewardEvaluator.Milestones.Where(m => m.RequiredCount <= 25).Sum(m => m.FlameDust) + achievementDust;
        Assert.Equal(dustBefore + expectedDust, session.FlameDustBalance);
        Assert.Equal(Math.Min(RuntimeConfig.MaxBonusPassivePoints, bonusPointsBefore + 1), session.Progression.BonusPassivePoints);
        Assert.Contains("LORE_CODEX_MILESTONE_25", session.StoryFlags);

        session.ProcessAchievementAndLoreRewards();
        Assert.Equal(dustBefore + expectedDust, session.FlameDustBalance);

        // Simulated reload: claim flags persist through StoryFlags, so a fresh session grants nothing again.
        var reloaded = new GameSessionController(seed: 5152UL);
        reloaded.ProcessAchievementAndLoreRewards();
        foreach (string flag in session.StoryFlags) reloaded.StoryFlags.Add(flag);
        foreach (string id in ids) reloaded.UnlockedLoreIds.Add(id);
        long reloadedDust = reloaded.FlameDustBalance;
        reloaded.ProcessAchievementAndLoreRewards();
        Assert.Equal(reloadedDust, reloaded.FlameDustBalance);
    }
}

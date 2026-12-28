using System.Numerics;
using System.Text.Json;
using Rpg.Application.Contracts;
using Rpg.Application.Runtime;
using Rpg.Application.Session;
using Rpg.Content;
using Rpg.Core.AI;
using Rpg.Core.Common;
using Rpg.Core.World;
using Xunit;
using Xunit.Abstractions;

namespace Rpg.Tests;

public sealed class Brief12DefectTests
{
    private readonly ITestOutputHelper _output;

    public Brief12DefectTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public async Task SupplyCache_ZoneOpen_CreditsPlayerOnce_AndNonZoneUnchanged()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();

        // 1. Zone path: first open credits acting player's quest, lore, and +60 XP once.
        var player = new GameSessionController(seed: 1001UL, initializeStarterLoadout: true, catalog);
        player.StartNewCampaignCharacter("ZoneHero", "ASHWALKER_MALE", trueLevel1Starter: true);
        long xpBefore = player.Progression.ExperienceTotal;
        Assert.Equal(0, player.Quests.States["QST_PROLOGUE_01"].ObjectiveCounts.GetValueOrDefault("OBJ_PRO_CACHE", 0));

        await using var zone1 = new SharedFieldZoneActor(
            "solo:1", null, Guid.NewGuid(), "ch-01", "AR01", 1, areaSeed: 101UL, catalog);
        zone1.StartLoop();

        var res1 = await zone1.InteractByIdAsync("AR01_CACHE", new Vector2(6f, 2f));
        Assert.True(res1.Success);
        Assert.NotNull(res1.PersonalCredit);
        Assert.Equal(GameSessionController.InteractiveCreditKind.SupplyCache, res1.PersonalCredit!.Kind);

        player.ApplyInteractivePersonalCredit(res1.PersonalCredit, res1.Toast);
        Assert.Equal(1, player.Quests.States["QST_PROLOGUE_01"].ObjectiveCounts.GetValueOrDefault("OBJ_PRO_CACHE", 0));
        Assert.Contains("LRE013", player.UnlockedLoreIds);
        Assert.Equal(xpBefore + 60, player.Progression.ExperienceTotal);

        // 2. Second zone instance: chest drops loot again, but gives no second XP/quest credit.
        await using var zone2 = new SharedFieldZoneActor(
            "solo:2", null, Guid.NewGuid(), "ch-01", "AR01", 1, areaSeed: 202UL, catalog);
        zone2.StartLoop();

        var res2 = await zone2.InteractByIdAsync("AR01_CACHE", new Vector2(6f, 2f));
        Assert.True(res2.Success);
        Assert.NotNull(res2.PersonalCredit);
        var snap2 = await zone2.CaptureSnapshotNow();
        Assert.True(snap2.GroundLoot.Count >= 2);

        long xpAfterFirst = player.Progression.ExperienceTotal;
        player.ApplyInteractivePersonalCredit(res2.PersonalCredit!, res2.Toast);
        Assert.Equal(xpAfterFirst, player.Progression.ExperienceTotal);
        Assert.Equal(1, player.Quests.States["QST_PROLOGUE_01"].ObjectiveCounts.GetValueOrDefault("OBJ_PRO_CACHE", 0));

        // 3. Character with completed prologue quest gets no XP/quest credit from zone chest.
        var completedHero = new GameSessionController(seed: 1002UL, initializeStarterLoadout: true, catalog);
        completedHero.StartNewCampaignCharacter("DoneHero", "VANGUARD", trueLevel1Starter: true);
        completedHero.EnterArea("AR04", 1);
        Assert.True(completedHero.TurnInQuest("QST_PROLOGUE_01", "NPC_ODVAR").Success);
        Assert.Equal(QuestStatus.Completed, completedHero.Quests.States["QST_PROLOGUE_01"].Status);
        long completedXp = completedHero.Progression.ExperienceTotal;

        await using var zone3 = new SharedFieldZoneActor(
            "solo:3", null, Guid.NewGuid(), "ch-01", "AR01", 1, areaSeed: 303UL, catalog);
        zone3.StartLoop();
        var res3 = await zone3.InteractByIdAsync("AR01_CACHE", new Vector2(6f, 2f));
        Assert.True(res3.Success);
        completedHero.ApplyInteractivePersonalCredit(res3.PersonalCredit!, res3.Toast);
        Assert.Equal(completedXp, completedHero.Progression.ExperienceTotal);

        // 4. Non-zone path unchanged.
        var local = new GameSessionController(seed: 1003UL, initializeStarterLoadout: true, catalog);
        local.StartNewCampaignCharacter("LocalHero", "ARCANIST", trueLevel1Starter: true);
        local.Player.Position = new Vector2(6f, 2f);
        long localXpBefore = local.Progression.ExperienceTotal;
        Assert.True(local.TryInteractById("AR01_CACHE", out var nav));
        Assert.Null(nav);
        Assert.True(local.IntroSupplyCacheOpened);
        Assert.Equal(2, local.GroundLoot.Count);
        Assert.Equal(1, local.Quests.States["QST_PROLOGUE_01"].ObjectiveCounts.GetValueOrDefault("OBJ_PRO_CACHE", 0));
        Assert.Contains("LRE013", local.UnlockedLoreIds);
        Assert.Equal(localXpBefore + 60, local.Progression.ExperienceTotal);
    }

    [Fact]
    public async Task FieldZone_OtherInteractives_TransferPersonalCreditToActingPlayer()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var player = new GameSessionController(seed: 2001UL, initializeStarterLoadout: true, catalog);
        player.StartNewCampaignCharacter("FieldHero", "VANGUARD", trueLevel1Starter: true);
        player.Player.Health = 10f;

        await using var zone = new SharedFieldZoneActor(
            "solo:field", null, Guid.NewGuid(), "ch-01", "AR01", 1, areaSeed: 404UL, catalog);
        zone.StartLoop();

        await zone.ExecuteAsync(s =>
        {
            var inst = s.WorldMap.CurrentMapInstance!;
            inst.Interactives.Add(new MapInteractiveObject { Id = "TEST_VEIN", Kind = MapInteractiveKind.FlameVein, Position = new Vector2(2f, 2f), DisplayName = "Flame Vein" });
            inst.Interactives.Add(new MapInteractiveObject { Id = "TEST_WELL", Kind = MapInteractiveKind.HealingWell, Position = new Vector2(3f, 2f), DisplayName = "Healing Well" });
            inst.Interactives.Add(new MapInteractiveObject { Id = "TEST_SHRINE", Kind = MapInteractiveKind.DevotionShrine, Position = new Vector2(4f, 2f), DisplayName = "Devotion Shrine", IsCorruptedShrine = false });
            inst.Interactives.Add(new MapInteractiveObject { Id = "TEST_TROVE", Kind = MapInteractiveKind.TreasureTrove, Position = new Vector2(0f, 2f), DisplayName = "Treasure Trove" });
            return true;
        });

        long dustBefore = player.FlameDustBalance;
        var veinRes = await zone.InteractByIdAsync("TEST_VEIN", new Vector2(2f, 2f));
        Assert.True(veinRes.Success);
        player.ApplyInteractivePersonalCredit(veinRes.PersonalCredit!, veinRes.Toast);
        Assert.True(player.FlameDustBalance > dustBefore);

        var wellRes = await zone.InteractByIdAsync("TEST_WELL", new Vector2(3f, 2f));
        Assert.True(wellRes.Success);
        player.ApplyInteractivePersonalCredit(wellRes.PersonalCredit!, wellRes.Toast);
        Assert.Equal(player.Player.MaxHealth, player.Player.Health);

        int bonusBefore = player.Progression.BonusPassivePoints;
        var shrineRes = await zone.InteractByIdAsync("TEST_SHRINE", new Vector2(4f, 2f));
        Assert.True(shrineRes.Success);
        player.ApplyInteractivePersonalCredit(shrineRes.PersonalCredit!, shrineRes.Toast);
        Assert.Equal(bonusBefore + 1, player.Progression.BonusPassivePoints);

        long xpBeforeTrove = player.Progression.ExperienceTotal;
        var troveRes = await zone.InteractByIdAsync("TEST_TROVE", new Vector2(0f, 2f));
        Assert.True(troveRes.Success);
        player.ApplyInteractivePersonalCredit(troveRes.PersonalCredit!, troveRes.Toast);
        Assert.Equal(xpBeforeTrove + 80, player.Progression.ExperienceTotal);
    }

    [Fact]
    public void MonsterSkillNames_ResolveInEnAndVi_AndFallbackIsReadable()
    {
        string dataDir = ContentCatalogLoader.ResolveDataDirectory()
            ?? throw new InvalidOperationException("Could not resolve data/ directory.");
        var catalog = ContentCatalogLoader.LoadRuntimeCatalog(dataDir, validate: true, freeze: true);
        Assert.True(ContentCatalogLoader.TryLoadLocalesFromDataDirectory(dataDir));

        string monstersDir = Path.Combine(dataDir, "Monsters");
        var monsterSkillIds = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string file in Directory.GetFiles(monstersDir, "*.json"))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            if (doc.RootElement.TryGetProperty("skillIds", out var sids) && sids.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in sids.EnumerateArray())
                {
                    string? id = el.GetString();
                    if (!string.IsNullOrWhiteSpace(id)) monsterSkillIds.Add(id);
                }
            }
            if (doc.RootElement.TryGetProperty("skillEntries", out var entries) && entries.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in entries.EnumerateArray())
                {
                    if (entry.TryGetProperty("skillId", out var sidProp))
                    {
                        string? id = sidProp.GetString();
                        if (!string.IsNullOrWhiteSpace(id)) monsterSkillIds.Add(id);
                    }
                }
            }
        }

        Assert.NotEmpty(monsterSkillIds);
        foreach (string skillId in monsterSkillIds)
        {
            foreach (string locale in new[] { "en", "vi" })
            {
                string resolved = GameSnapshotMapper.ResolveMonsterSkillName(catalog, skillId, locale);
                Assert.False(string.IsNullOrWhiteSpace(resolved), $"Empty name for {skillId} ({locale})");
                Assert.NotEqual(skillId, resolved);
                Assert.DoesNotContain("loc.skill.", resolved, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("_", resolved, StringComparison.Ordinal);
            }
        }

        // Verify fallback when a skill id is missing from Catalog.Skills and Loc.
        Assert.Equal("Void Slash", GameSnapshotMapper.ResolveMonsterSkillName(catalog, "MS_VOID_SLASH", "en"));
        Assert.Equal("Thrall Claw", GameSnapshotMapper.ResolveMonsterSkillName(catalog, "MS_THRALL_CLAW", "en"));
        Assert.Equal(Loc.Get("loc.skill.ms_thrall_claw.name", "vi"), GameSnapshotMapper.ResolveMonsterSkillName(catalog, "MS_THRALL_CLAW", "vi"));

        // Verify BuildWorldTick keeps TelegraphSkillName non-null and localized when PendingSkill != null.
        var session = new GameSessionController(seed: 55UL, initializeStarterLoadout: false, catalog);
        session.EnterArea("AR01", 1);
        var thrall = MonsterEntity.CreateScaled(catalog.Monsters["MON001"], 1, new Vector2(4f, 0f), 123);
        thrall.PendingSkill = catalog.Monsters["MON001"].SkillEntries[0];
        thrall.State = MonsterAiState.Windup;
        thrall.StateRemainingSeconds = 0.4;
        session.ActiveMonsters.Clear();
        session.ActiveMonsters.Add(thrall);

        var tick = GameSnapshotMapper.BuildWorldTick(session, Guid.NewGuid(), Guid.NewGuid(), includeExplored: false);
        var monster = Assert.Single(tick.Monsters);
        Assert.Equal("Thrall Claw", monster.TelegraphSkillName);
        Assert.Equal("loc.skill.ms_thrall_claw.name", monster.TelegraphSkillNameKey);
        Assert.Equal("Vuốt Xác Nô", Loc.Get(monster.TelegraphSkillNameKey, "vi"));
    }

    [Fact]
    public void ResolveMovement_AR01StraightWalksToCache_ZeroStuckOnProps_AndZeroOver600Steps()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var ar01 = catalog.Maps["AR01"];
        ulong[] seeds = [1UL, 42UL, 77UL, 1001UL];
        var goal = new Vector2(6f, 2f);
        const float stepSize = 0.2f;
        const float reachMeters = 3.6f;
        const int maxSteps = 600;

        int totalStarts = 0;
        int reachedCount = 0;
        int stuckOnPropCount = 0;
        int stuckOnWallCount = 0;
        int overMaxStepsCount = 0;
        int maxStepsObserved = 0;

        foreach (ulong seed in seeds)
        {
            var map = ProceduralMapGenerator.Generate(ar01, seed);
            for (int x = -4; x <= 14; x++)
            {
                for (int y = -8; y <= 8; y++)
                {
                    var start = new Vector2(x, y);
                    if (!map.IsFootprintWalkable(start)) continue;
                    totalStarts++;

                    var pos = start;
                    bool reached = false;
                    bool stuck = false;
                    int steps = 0;

                    for (; steps < maxSteps; steps++)
                    {
                        var toGoal = goal - pos;
                        float dist = toGoal.Length();
                        if (dist <= reachMeters)
                        {
                            reached = true;
                            break;
                        }

                        var candidate = dist <= stepSize ? goal : pos + (toGoal / dist) * stepSize;
                        var next = map.ResolveMovement(pos, candidate);
                        Assert.True(map.IsFootprintWalkable(next), $"Non-walkable footprint returned at seed={seed}, start=({x},{y}), step={steps}");
                        Assert.True(Vector2.Distance(pos, next) <= stepSize + 1e-4f, "Resolved step exceeded wanted step length.");

                        if (Vector2.DistanceSquared(next, pos) < 0.00001f)
                        {
                            stuck = true;
                            bool blockedByProp = map.OverlapsBlockingProp(candidate);
                            if (blockedByProp) stuckOnPropCount++;
                            else stuckOnWallCount++;
                            break;
                        }
                        pos = next;
                    }

                    if (reached)
                    {
                        reachedCount++;
                        if (steps > maxStepsObserved) maxStepsObserved = steps;
                    }
                    else if (!stuck)
                    {
                        overMaxStepsCount++;
                    }
                }
            }
        }

        _output.WriteLine(
            $"AR01 walks: total={totalStarts}, reached={reachedCount}, stuckOnProp={stuckOnPropCount}, stuckOnWall={stuckOnWallCount}, over600={overMaxStepsCount}, maxSteps={maxStepsObserved}");

        Assert.True(totalStarts > 0);
        Assert.Equal(0, stuckOnPropCount);
        Assert.Equal(0, overMaxStepsCount);
    }

    [Fact]
    public void ResolveMovement_HeadOnBlockingProp_PicksSideDeterministically_AndClearsProp()
    {
        var tiles = new MapTileType[24, 24];
        var explored = new bool[24, 24];
        for (int x = 0; x < 24; x++)
            for (int y = 0; y < 24; y++)
                tiles[x, y] = MapTileType.Floor;

        var map = new GeneratedMapInstance
        {
            AreaId = "TEST",
            Seed = 1UL,
            Layout = MapLayoutKey.Linear,
            OriginX = -12,
            OriginY = -12,
            Width = 24,
            Height = 24,
            Tiles = tiles,
            Explored = explored
        };
        map.Props.Add(new MapPropObject("URN_1", "stone_urn", new Vector2(0f, 0f), 1f, BlocksMovement: true, CollisionRadius: 0.7f));

        float combinedR = GeneratedMapInstance.PlayerCollisionRadiusMeters + 0.7f;
        var headOnStart = new Vector2(-(combinedR + 0.05f), 0f);
        var headOnStepTo = headOnStart + new Vector2(0.2f, 0f);

        var firstA = map.ResolveMovement(headOnStart, headOnStepTo);
        var firstB = map.ResolveMovement(headOnStart, headOnStepTo);
        Assert.Equal(firstA, firstB);
        Assert.True(map.IsFootprintWalkable(firstA));
        Assert.True(Vector2.Distance(headOnStart, firstA) <= 0.2f + 1e-4f);
        Assert.True(MathF.Abs(firstA.Y - headOnStart.Y) > 0.1f);

        // Full walk straight from left of urn to right of urn clears it smoothly without oscillation.
        var pos = new Vector2(-3f, 0f);
        var goal = new Vector2(3f, 0f);
        int steps = 0;
        for (; steps < 200; steps++)
        {
            var delta = goal - pos;
            float dist = delta.Length();
            if (dist <= 0.25f) break;
            var cand = pos + (delta / dist) * 0.2f;
            var next = map.ResolveMovement(pos, cand);
            Assert.True(map.IsFootprintWalkable(next));
            Assert.True(Vector2.DistanceSquared(next, pos) > 0.00001f);
            pos = next;
        }
        Assert.True(Vector2.Distance(pos, goal) <= 0.25f, $"Did not reach goal past head-on prop; ended at {pos} after {steps} steps.");
        Assert.True(steps < 100, $"Too many steps ({steps}) to clear single round prop.");
    }
}

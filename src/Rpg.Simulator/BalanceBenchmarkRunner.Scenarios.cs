using System.Numerics;
using Rpg.Content;
using Rpg.Core.AI;
using Rpg.Core.Combat;
using Rpg.Core.Common;
using Rpg.Core.Events;
using Rpg.Core.Items;
using Rpg.Core.Skills;
using Rpg.Core.Stats;
using Rpg.Core.Status;
using Rpg.Core.World;

namespace Rpg.Simulator;

public static partial class BalanceBenchmarkRunner
{
    private static ScenarioBenchmarkResult RunVsTrashPack(ContentRegistry catalog, string id, string archetype, ulong seed, out int ticks)
    {
        var (player, _, equip, skills, supports) = BuildArchetype(catalog, archetype, seed);
        var clock = new GameClock();
        var events = new EventBus(clock);
        var dots = new DoTManager();
        var executor = new SkillExecutor();
        var rng = new SeededRng(seed);

        var monTemplate = catalog.Monsters["MON001"];
        var pack = Enumerable.Range(0, 5)
            .Select(i => MonsterEntity.CreateScaled(monTemplate, 40, new Vector2(3f + i * 0.6f, 0f), i).Combatant)
            .ToList();

        float totalDirect = 0f;
        float totalDot = 0f;
        int peakDots = 0;

        float totalMaxHp = pack.Sum(m => m.MaxHealth);
        ticks = SimulateFight(clock, rng, events, dots, executor, player, equip.GetEquippedWeaponAverageDamage(),
            pack, skills, supports, catalog.StatusEffects, maxSeconds: 30f, bossCtrl: null, bossEntity: null,
            ref totalDirect, ref totalDot, ref peakDots);

        float ttk = (float)clock.ElapsedSeconds;
        float activeDps = ttk > 0.01f ? (totalDirect + totalDot) / ttk : totalDirect + totalDot;
        bool passed = pack.All(m => !m.IsAlive) && ttk <= 10.0f; // Verify quick AoE clear & kills complete

        return new ScenarioBenchmarkResult
        {
            ScenarioId = id,
            Archetype = archetype,
            TargetDescription = "5x MON001 Lv40 Trash Pack",
            Passed = passed,
            TtkSeconds = MathF.Round(ttk, 2),
            EffectiveDps = MathF.Round(activeDps, 1),
            DirectHitDamageTotal = MathF.Round(totalDirect, 1),
            DotDamageTotal = MathF.Round(totalDot, 1),
            DotSharePercent = (totalDirect + totalDot) > 0f ? MathF.Round(totalDot / (totalDirect + totalDot) * 100f, 1) : 0f,
            PeakConcurrentDots = peakDots,
            PlayerEhp = MathF.Round(player.Derived.EffectiveHealthPool, 1),
            TicksSimulated = ticks,
            Notes = $"Pack Total HP={totalMaxHp:F0}; RemainingAlive={pack.Count(m => m.IsAlive)}"
        };
    }

    private static ScenarioBenchmarkResult RunVsElite(ContentRegistry catalog, string id, string archetype, ulong seed, out int ticks)
    {
        var (player, _, equip, skills, supports) = BuildArchetype(catalog, archetype, seed);
        var clock = new GameClock();
        var events = new EventBus(clock);
        var dots = new DoTManager();
        var executor = new SkillExecutor();
        var rng = new SeededRng(seed);

        var elite = MonsterEntity.CreateScaled(catalog.Monsters["MON004"], 40, new Vector2(2f, 0f), 1).Combatant;
        float totalDirect = 0f;
        float totalDot = 0f;
        int peakDots = 0;

        ticks = SimulateFight(clock, rng, events, dots, executor, player, equip.GetEquippedWeaponAverageDamage(),
            [elite], skills, supports, catalog.StatusEffects, maxSeconds: 60f, bossCtrl: null, bossEntity: null,
            ref totalDirect, ref totalDot, ref peakDots);

        float ttk = (float)clock.ElapsedSeconds;
        float dps = ttk > 0.01f ? (totalDirect + totalDot) / ttk : 0f;
        bool passed = !elite.IsAlive && ttk <= 30.0f;

        return new ScenarioBenchmarkResult
        {
            ScenarioId = id,
            Archetype = archetype,
            TargetDescription = "MON004 Bone Guard Lv40 Elite",
            Passed = passed,
            TtkSeconds = MathF.Round(ttk, 2),
            EffectiveDps = MathF.Round(dps, 1),
            DirectHitDamageTotal = MathF.Round(totalDirect, 1),
            DotDamageTotal = MathF.Round(totalDot, 1),
            DotSharePercent = (totalDirect + totalDot) > 0f ? MathF.Round(totalDot / (totalDirect + totalDot) * 100f, 1) : 0f,
            PeakConcurrentDots = peakDots,
            PlayerEhp = MathF.Round(player.Derived.EffectiveHealthPool, 1),
            TicksSimulated = ticks,
            Notes = $"Elite HP={elite.MaxHealth:F0}"
        };
    }

    private static ScenarioBenchmarkResult RunVsBoss(ContentRegistry catalog, string id, string archetype, ulong seed, out int ticks)
    {
        var (player, _, equip, skills, supports) = BuildArchetype(catalog, archetype, seed);
        var clock = new GameClock();
        var events = new EventBus(clock);
        var dots = new DoTManager();
        var executor = new SkillExecutor();
        var rng = new SeededRng(seed);

        // Authored B01 Warlord (`15` §7 / `19` §3.1) scaled at Lv 40
        var bossEntity = MonsterEntity.CreateScaled(catalog.Monsters["B01"], 40, new Vector2(2f, 0f), 1);
        var bossCtrl = new BossController(bossEntity.Template.PhaseThresholds);
        bossEntity.State = MonsterAiState.Chase;
        bossCtrl.OnBossAggro(bossEntity, events);

        float totalDirect = 0f;
        float totalDot = 0f;
        int peakDots = 0;

        ticks = SimulateFight(clock, rng, events, dots, executor, player, equip.GetEquippedWeaponAverageDamage(),
            [bossEntity.Combatant], skills, supports, catalog.StatusEffects, maxSeconds: 180f, bossCtrl, bossEntity,
            ref totalDirect, ref totalDot, ref peakDots);

        float ttk = (float)clock.ElapsedSeconds;
        float totalDmg = totalDirect + totalDot;
        float dps = ttk > 0.01f ? totalDmg / ttk : 0f;
        float dotShare = totalDmg > 0f ? totalDot / totalDmg * 100f : 0f;

        bool isAssassin = archetype.StartsWith("ASSASSIN", StringComparison.OrdinalIgnoreCase);
        bool dotCheck = isAssassin ? dotShare >= 30f : dotShare <= 25f;
        bool passed = !bossEntity.Combatant.IsAlive && ttk <= 180f && dps >= 150f && dotCheck;

        return new ScenarioBenchmarkResult
        {
            ScenarioId = id,
            Archetype = archetype,
            TargetDescription = "B01 The Warlord (Lv40 Boss + Phase 3 10s Immune Window)",
            Passed = passed,
            TtkSeconds = MathF.Round(ttk, 2),
            EffectiveDps = MathF.Round(dps, 1),
            DirectHitDamageTotal = MathF.Round(totalDirect, 1),
            DotDamageTotal = MathF.Round(totalDot, 1),
            DotSharePercent = MathF.Round(dotShare, 1),
            PeakConcurrentDots = peakDots,
            PlayerEhp = MathF.Round(player.Derived.EffectiveHealthPool, 1),
            TicksSimulated = ticks,
            Notes = $"Boss HP={bossEntity.Combatant.MaxHealth:F0}; FinalPhase={bossCtrl.CurrentPhase}; Transitions={bossCtrl.PhaseTransitionCount}"
        };
    }

    private static ScenarioBenchmarkResult RunWhiteVsRareCheck(ContentRegistry catalog, ulong seed, out int ticks)
    {
        var (rarePlayer, _, rareEquip, rareSkills, rareSups) = BuildArchetype(catalog, "ARCANIST-B", seed, forceCommonGear: false);
        var (whitePlayer, _, whiteEquip, whiteSkills, whiteSups) = BuildArchetype(catalog, "ARCANIST-B", seed, forceCommonGear: true);

        var rareComp = SkillComposer.Compose(rareSkills[0], rareSups[0], rarePlayer, rareEquip.GetEquippedWeaponAverageDamage());
        var whiteComp = SkillComposer.Compose(whiteSkills[0], whiteSups[0], whitePlayer, whiteEquip.GetEquippedWeaponAverageDamage());

        float ehpRatio = rarePlayer.Derived.EffectiveHealthPool / MathF.Max(1f, whitePlayer.Derived.EffectiveHealthPool);
        float dpsRatio = rareComp.PreviewEstimatedDps / MathF.Max(1f, whiteComp.PreviewEstimatedDps);
        ticks = 1;

        return new ScenarioBenchmarkResult
        {
            ScenarioId = "B13",
            Archetype = "ARCANIST-B White vs Rare",
            TargetDescription = "Lv40 White vs Rare Gear Progression Multiplier (>=2x DPS or EHP)",
            Passed = MathF.Max(ehpRatio, dpsRatio) >= 2.0f,
            TtkSeconds = 0f,
            EffectiveDps = rareComp.PreviewEstimatedDps,
            PlayerEhp = rarePlayer.Derived.EffectiveHealthPool,
            TicksSimulated = 1,
            Notes = $"DPS Ratio={dpsRatio:F2}x, EHP Ratio={ehpRatio:F2}x"
        };
    }

    /// <summary>Boss ids covered by the extended Wave 2 balance matrix (`B02–B06`, `SB01–SB02`).</summary>
    public static IReadOnlyList<string> ExtendedBossIds { get; } = ["B02", "B03", "B04", "B05", "B06", "SB01", "SB02"];

    /// <summary>Spire floors sampled by the milestone scaling scenario (every 5th floor is a boss milestone).</summary>
    private static readonly int[] SpireMilestoneFloors = [5, 10, 15, 20, 25, 30, 40, 50];

    /// <summary>
    /// Extended deterministic balance matrix (Wave 2): per-boss kill checks for `B02–B06` / `SB01–SB02`,
    /// Endless Spire milestone scaling monotonicity and Crucible crafting yield.
    /// Kept separate from <see cref="RunAll"/> so the pinned `report.json` and PerfProbe SHA-256 stay byte-identical.
    /// </summary>
    public static SimulationReport RunExtendedScenarios(ContentRegistry catalog, ulong seed = 42UL)
    {
        long totalTicks = 0;
        var results = new List<ScenarioBenchmarkResult>();

        for (int i = 0; i < ExtendedBossIds.Count; i++)
        {
            string bossId = ExtendedBossIds[i];
            string archetype = i % 2 == 0 ? "ARCANIST-B" : "ASSASSIN-B";
            results.Add(RunVsAuthoredBoss(catalog, bossId, archetype, seed + 100UL + (ulong)i, out int t));
            totalTicks += t;
        }

        results.Add(RunSpireMilestoneScaling(seed + 200UL));
        totalTicks += 1;
        results.Add(RunCrucibleYield(catalog, seed + 300UL));
        totalTicks += 1;

        bool passed = results.All(r => r.Passed);
        return new SimulationReport
        {
            MasterSeed = seed,
            AllBenchmarksPassed = passed,
            TotalTicks = totalTicks,
            Scenarios = results,
            SummaryText = $"Extended scenarios passed: {results.Count(r => r.Passed)}/{results.Count}."
        };
    }

    private static ScenarioBenchmarkResult RunVsAuthoredBoss(ContentRegistry catalog, string bossId, string archetype, ulong seed, out int ticks)
    {
        var (player, _, equip, skills, supports) = BuildArchetype(catalog, archetype, seed);
        var clock = new GameClock();
        var events = new EventBus(clock);
        var dots = new DoTManager();
        var executor = new SkillExecutor();
        var rng = new SeededRng(seed);

        var bossEntity = MonsterEntity.CreateScaled(catalog.Monsters[bossId], 40, new Vector2(2f, 0f), 1);
        var bossCtrl = new BossController(bossEntity.Template.PhaseThresholds);
        bossEntity.State = MonsterAiState.Chase;
        bossCtrl.OnBossAggro(bossEntity, events);

        float totalDirect = 0f;
        float totalDot = 0f;
        int peakDots = 0;
        // TTK budget scales with authored HP relative to the B01 reference (180 s for 5000 HP) plus 50% headroom.
        float referenceHp = catalog.Monsters.TryGetValue("B01", out var b01) ? MathF.Max(1f, b01.MaxHealth) : 5000f;
        float maxSeconds = MathF.Min(420f, 180f * MathF.Max(1f, bossEntity.Template.MaxHealth / referenceHp) * 1.5f);

        ticks = SimulateFight(clock, rng, events, dots, executor, player, equip.GetEquippedWeaponAverageDamage(),
            [bossEntity.Combatant], skills, supports, catalog.StatusEffects, maxSeconds, bossCtrl, bossEntity,
            ref totalDirect, ref totalDot, ref peakDots);

        float ttk = (float)clock.ElapsedSeconds;
        float totalDmg = totalDirect + totalDot;
        float dps = ttk > 0.01f ? totalDmg / ttk : 0f;
        bool passed = !bossEntity.Combatant.IsAlive && ttk <= maxSeconds && dps > 0f;

        return new ScenarioBenchmarkResult
        {
            ScenarioId = $"X_{bossId}",
            Archetype = archetype,
            TargetDescription = $"{bossId} {bossEntity.Template.Name} (Lv40 Boss, authored phases)",
            Passed = passed,
            TtkSeconds = MathF.Round(ttk, 2),
            EffectiveDps = MathF.Round(dps, 1),
            DirectHitDamageTotal = MathF.Round(totalDirect, 1),
            DotDamageTotal = MathF.Round(totalDot, 1),
            DotSharePercent = totalDmg > 0f ? MathF.Round(totalDot / totalDmg * 100f, 1) : 0f,
            PeakConcurrentDots = peakDots,
            PlayerEhp = MathF.Round(player.Derived.EffectiveHealthPool, 1),
            TicksSimulated = ticks,
            Notes = $"Boss HP={bossEntity.Combatant.MaxHealth:F0}; Budget={maxSeconds:F0}s; FinalPhase={bossCtrl.CurrentPhase}; Transitions={bossCtrl.PhaseTransitionCount}"
        };
    }

    private static ScenarioBenchmarkResult RunSpireMilestoneScaling(ulong seed)
    {
        var floors = SpireMilestoneFloors.Select(f => EndlessSpireEngine.GenerateFloor(seed, f)).ToList();
        var replay = SpireMilestoneFloors.Select(f => EndlessSpireEngine.GenerateFloor(seed, f)).ToList();

        bool deterministic = floors.SequenceEqual(replay);
        bool allMilestones = floors.All(f => f.IsBossMilestone && !string.IsNullOrEmpty(f.MilestoneBossId));
        bool monotonic = true;
        for (int i = 1; i < floors.Count; i++)
        {
            var prev = floors[i - 1];
            var cur = floors[i];
            monotonic &= cur.EffectiveMonsterLevel >= prev.EffectiveMonsterLevel
                && cur.HpMultiplier >= prev.HpMultiplier
                && cur.DamageMultiplier >= prev.DamageMultiplier
                && cur.RewardComponentCount > prev.RewardComponentCount
                && cur.MapModifierCount >= prev.MapModifierCount;
        }
        var last = floors[^1];
        bool capped = last.HpMultiplier <= 12f && last.DamageMultiplier <= 4f && last.EffectiveMonsterLevel <= 100 && last.MapModifierCount <= 4;

        return new ScenarioBenchmarkResult
        {
            ScenarioId = "X_SPIRE",
            Archetype = "Endless Spire",
            TargetDescription = "Milestone floors 5–50: monotonic HP/DMG/level/reward scaling within caps",
            Passed = deterministic && allMilestones && monotonic && capped,
            TicksSimulated = 1,
            Notes = $"F{last.FloorNumber}: Lv={last.EffectiveMonsterLevel} HPx={last.HpMultiplier:F2} DMGx={last.DamageMultiplier:F2} Mods={last.MapModifierCount} Rewards={last.RewardComponentCount}; Bosses={string.Join(",", floors.Select(f => f.MilestoneBossId))}"
        };
    }

    private static ScenarioBenchmarkResult RunCrucibleYield(ContentRegistry catalog, ulong seed)
    {
        var rng = new SeededRng(seed);
        var unlocked = new HashSet<string>(StringComparer.Ordinal);
        long dust = 100_000L;
        long spent = 0L;
        int discovered = 0;
        int forged = 0;

        foreach (var recipe in CrucibleRecipeCatalog.AllRecipes)
        {
            var res = ComponentCraftingWorkbench.ExperimentInCrucible(recipe.RequiredMaterials, CrucibleRecipeCatalog.AllRecipes, unlocked, rng,
                catalog.Components, dust, out long charged);
            if (res.Outcome == CrucibleOutcomeKind.BlueprintDiscovered && res.ProducedMaterialOrComponentId == recipe.ResultComponentId) discovered++;
            if (catalog.Components.ContainsKey(recipe.ResultComponentId)) forged++;
            dust -= charged;
            spent += charged;
        }

        // Partial clue + byproduct paths must stay non-rewarding.
        var clue = ComponentCraftingWorkbench.ExperimentInCrucible(["MAT_IRONSHARD"], CrucibleRecipeCatalog.AllRecipes, new HashSet<string>(), rng);
        var slag = ComponentCraftingWorkbench.ExperimentInCrucible(["MAT_UNKNOWN"], CrucibleRecipeCatalog.AllRecipes, new HashSet<string>(), rng);

        int total = CrucibleRecipeCatalog.AllRecipes.Count;
        bool passed = discovered == total
            && unlocked.Count == total
            && forged == total
            && dust >= 0
            && clue.Outcome == CrucibleOutcomeKind.PartialClue
            && slag.Outcome == CrucibleOutcomeKind.ByproductSalvaged;

        return new ScenarioBenchmarkResult
        {
            ScenarioId = "X_CRUCIBLE",
            Archetype = "Ash Crucible",
            TargetDescription = "All blueprint recipes discover + forge their component; clue/slag paths yield nothing",
            Passed = passed,
            TicksSimulated = 1,
            Notes = $"Discovered={discovered}/{total}; Forgeable={forged}/{total}; DustSpent={spent}"
        };
    }

    private static int SimulateFight(
        GameClock clock,
        SeededRng rng,
        EventBus events,
        DoTManager dots,
        SkillExecutor executor,
        Combatant player,
        float weaponAvgDmg,
        IReadOnlyList<Combatant> targets,
        SkillData[] rotationSkills,
        SupportData[][] rotationSupports,
        IReadOnlyDictionary<string, StatusEffectDefinition> statusCatalog,
        float maxSeconds,
        BossController? bossCtrl,
        MonsterEntity? bossEntity,
        ref float totalDirect,
        ref float totalDot,
        ref int peakDots)
    {
        int ticks = 0;
        int maxTicks = (int)(maxSeconds / RuntimeConfig.FixedTickDelta);
        float dt = (float)RuntimeConfig.FixedTickDelta;

        var combatantMap = new Dictionary<Guid, Combatant> { [player.Id] = player };
        foreach (var t in targets) combatantMap[t.Id] = t;
        float[] hpBefore = new float[targets.Count];

        while (ticks < maxTicks && targets.Any(t => t.IsAlive))
        {
            clock.Advance(RuntimeConfig.FixedTickDelta);
            ticks++;

            // Keep mana topped dynamically as passive regen/flask proxy in pure offensive throughput measurement
            if (player.Mana < 40f) player.Mana = player.MaxMana;

            if (bossCtrl != null && bossEntity != null)
            {
                bossCtrl.Tick(bossEntity, dt, events);
            }

            // Finish pending windup cast or cast first ready rotation skill
            if (executor.GetActiveCast(player.Id) != null)
            {
                var execRes = executor.TickCastAndExecuteIfReady(player, targets, clock, rng, dots, events, statusCatalog, weaponAvgDmg);
                if (execRes.Success)
                {
                    foreach (var h in execRes.Hits) totalDirect += h.FinalDamage;
                }
            }
            else
            {
                for (int s = 0; s < rotationSkills.Length; s++)
                {
                    var sk = rotationSkills[s];
                    if (executor.IsOnCooldown(player.Id, sk.Id, clock.ElapsedSeconds)) continue;
                    var sups = rotationSupports[s];
                    if (executor.BeginCast(player, sk, sups, targets[0].Position, clock, out _))
                    {
                        var comp = SkillComposer.Compose(sk, sups, player, weaponAvgDmg);
                        if (comp.EffectiveCastTime <= 0f)
                        {
                            var execRes = executor.Execute(player, sk, sups, targets, targets[0].Position, clock, rng, dots, events, statusCatalog, weaponAvgDmg);
                            if (execRes.Success)
                            {
                                foreach (var h in execRes.Hits) totalDirect += h.FinalDamage;
                            }
                        }
                        break;
                    }
                }
            }

            // Tick all active DoTs across targets (`D-C10-C13`)
            for (int i = 0; i < targets.Count; i++)
            {
                hpBefore[i] = targets[i].Health;
                if (targets[i].IsAlive)
                {
                    int cnt = dots.GetEffectsOnTarget(targets[i].Id).Count(e => e.Category == StatusCategory.DamageOverTime);
                    if (cnt > peakDots) peakDots = cnt;
                }
            }

            dots.Tick(RuntimeConfig.FixedTickDelta, combatantMap, events);

            for (int i = 0; i < targets.Count; i++)
            {
                totalDot += MathF.Max(0f, hpBefore[i] - targets[i].Health);
            }
        }

        return ticks;
    }
}

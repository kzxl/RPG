using System.Numerics;
using Rpg.Core.AI;
using Rpg.Core.Combat;
using Rpg.Core.Common;
using Rpg.Core.Events;
using Rpg.Core.Modifiers;
using Rpg.Core.Stats;

namespace Rpg.Core.World;

/// <summary>
/// Manages area transitions, Endgame Tier scaling (T1-T4), map modifier additive stacking & cleanup,
/// and Act progression gates (`16` §4–§6, `23` §4, Tests W4–W7, W13, T-3).
/// </summary>
public sealed partial class WorldMapManager
{
    public const int MaxEndgameTier = 20;

    public MapData? CurrentArea { get; private set; }
    public GeneratedMapInstance? CurrentMapInstance { get; private set; }
    public ulong CurrentAreaSeed { get; private set; }
    public int CurrentEndgameTier { get; private set; } = 1;
    public int HighestTierUnlocked { get; private set; } = 4; // `16` §5.1: slice unlocks T1-T4 for testing
    public Vector2 ActiveCheckpoint { get; private set; }
    public bool TookDamageInCurrentArea { get; set; }
    public bool IsBossDoorLocked => CurrentBossController is { AreArenaDoorsLocked: true, IsBossDefeated: false };

    public HashSet<string> ClearedAreaIds { get; } = new(StringComparer.Ordinal);
    public HashSet<string> CompletedActIds { get; } = new(StringComparer.Ordinal);
    public HashSet<string> KilledBossIds { get; } = new(StringComparer.Ordinal);
    public List<MapModifierData> ActiveMapModifiers { get; } = [];
    public BossController? CurrentBossController { get; private set; }

    public int EffectiveMonsterLevel
        => CurrentArea == null
            ? 1
            : CurrentArea.Kind == MapKind.EndgameMap
                ? CurrentArea.EndgameTierBase + (CurrentEndgameTier - 1) * 5
                : CurrentArea.RecommendedLevel;

    public int MinimumLootItemLevel
        => CurrentArea?.Kind == MapKind.EndgameMap ? CurrentEndgameTier * 8 : Math.Max(1, EffectiveMonsterLevel);

    public float EndgameXpMultiplier
        => CurrentArea?.Kind == MapKind.EndgameMap ? 1f + 0.25f * (CurrentEndgameTier - 1) : 1f;

    public float RareAndUniqueWeightMultiplier { get; private set; } = 1f;

    /// <summary>
    /// One-shot rolled map-modifier count consumed by the next <see cref="EnterArea"/> call that does not pass
    /// <c>explicitModifierCount</c> (lets session-level entry flows such as the Endless Spire forward a floor count).
    /// </summary>
    public int? PendingExplicitModifierCount { get; set; }

    public List<MonsterEntity> EnterArea(
        MapData map,
        Combatant player,
        IReadOnlyDictionary<string, LootTableData> lootTables,
        IReadOnlyDictionary<string, MonsterData> monsters,
        IReadOnlyList<MapModifierData> mapModPool,
        IReadOnlyList<MonsterModData> eliteModPool,
        SpawnSystem spawnSystem,
        SeededRng masterRng,
        EventBus events,
        int endgameTier = 1,
        IReadOnlyList<MapModifierData>? explicitModifiers = null,
        ulong? explicitAreaSeed = null,
        int? explicitModifierCount = null)
    {
        int? modifierCount = explicitModifierCount ?? PendingExplicitModifierCount;
        PendingExplicitModifierCount = null;

        // Clear any player-side map modifiers from the previous area (`16` §4.3, Test W6)
        LeaveCurrentArea(player);

        CurrentArea = map;
        CurrentEndgameTier = Math.Clamp(endgameTier, 1, Math.Max(1, HighestTierUnlocked));
        TookDamageInCurrentArea = false;
        ActiveCheckpoint = map.Checkpoints.Count > 0 ? map.Checkpoints[0] : Vector2.Zero;
        player.Position = ActiveCheckpoint;

        // Fresh area seed drawn from persistent RNG stream (`16` §6, Test W13), or shared channel seed when supplied.
        ulong areaSeed = explicitAreaSeed ?? ((uint)masterRng.NextInt(1, int.MaxValue) | ((ulong)(uint)masterRng.NextInt(1, int.MaxValue) << 32));
        CurrentAreaSeed = areaSeed;
        var areaRng = new SeededRng(areaSeed);

        CurrentMapInstance = ProceduralMapGenerator.Generate(map, areaSeed);
        CurrentMapInstance.RevealAround(player.Position);

        RollOrApplyMapModifiers(map, player, mapModPool, areaRng, explicitModifiers, modifierCount);

        var monsterModList = BuildSummedMonsterModifiers();
        var spawnTable = lootTables[map.SpawnTableId];
        var entities = spawnSystem.SpawnInitialAreaWaves(
            map, spawnTable, monsters, player.Position, EffectiveMonsterLevel, areaRng, monsterModList, eliteModPool,
            CurrentMapInstance, CurrentEndgameTier, ActiveMapModifiers.Count);

        CurrentBossController = !string.IsNullOrEmpty(map.BossId)
            ? new BossController(monsters[map.BossId].PhaseThresholds)
            : null;

        events.Publish(new CombatEvent(CombatEventKind.AreaEntered, player.Id, player.Id, RefId: map.Id), player, player);
        return entities;
    }

    public void LeaveCurrentArea(Combatant player)
    {
        ActiveMapModifiers.Clear();
        RareAndUniqueWeightMultiplier = 1f;
        player.ClearTemporaryModifiers();
        CurrentBossController = null;
    }

    public bool CanUseExit(MapExitDef exit, IReadOnlyDictionary<string, ActData> acts)
    {
        bool exitAllowed = exit.Gate switch
        {
            ExitGateType.None => true,
            ExitGateType.BossAlive => CurrentBossController == null || CurrentBossController.IsBossDefeated ||
                                      (!string.IsNullOrEmpty(CurrentArea?.BossId) && KilledBossIds.Contains(CurrentArea.BossId)),
            ExitGateType.ActCompleted => acts.Values.Any(a => a.AreaIds.Contains(CurrentArea?.Id ?? "") && CompletedActIds.Contains(a.Id)),
            _ => true
        };
        if (!exitAllowed) return false;

        var currentAct = CurrentArea == null
            ? null
            : acts.Values.FirstOrDefault(a => a.AreaIds.Contains(CurrentArea.Id));
        var targetAct = acts.Values.FirstOrDefault(a => a.AreaIds.Contains(exit.ToAreaId));
        if (targetAct != null &&
            targetAct != currentAct &&
            targetAct.GateInType == ActGateType.ActCompleted &&
            !string.IsNullOrEmpty(targetAct.GateInRefId) &&
            !CompletedActIds.Contains(targetAct.GateInRefId))
        {
            return false;
        }

        return true;
    }

    public bool HasReflectDoTModifier => ActiveMapModifiers.Any(m =>
        m.Modifier.AppliesTo.Equals("ReflectDoT", StringComparison.OrdinalIgnoreCase) ||
        m.Id.Equals("MPD_REFLECT_DOT", StringComparison.OrdinalIgnoreCase));

    public int ExtraTriggerDepthBonus => ActiveMapModifiers.Count(m =>
        m.Modifier.AppliesTo.Equals("TriggerDepth", StringComparison.OrdinalIgnoreCase) ||
        m.Id.Equals("MPD_TRIGGER_DEPTH", StringComparison.OrdinalIgnoreCase));

    public void OnBossKilled(string bossId, Combatant player)
    {
        KilledBossIds.Add(bossId);
        if (CurrentArea != null &&
            (CurrentArea.Id == "AR03" || CurrentArea.Kind == MapKind.EndgameMap) &&
            CurrentEndgameTier >= HighestTierUnlocked &&
            HighestTierUnlocked < MaxEndgameTier)
        {
            HighestTierUnlocked++;
        }
    }

    public void ResetCampaignProgress(int initialTierUnlocked = 1)
    {
        ClearedAreaIds.Clear();
        CompletedActIds.Clear();
        KilledBossIds.Clear();
        HighestTierUnlocked = Math.Clamp(initialTierUnlocked, 1, MaxEndgameTier);
    }

    public void UnlockEndgameTiers(int maxTier = MaxEndgameTier)
    {
        HighestTierUnlocked = Math.Clamp(Math.Max(HighestTierUnlocked, maxTier), 1, MaxEndgameTier);
    }

    private void RollOrApplyMapModifiers(
        MapData map,
        Combatant player,
        IReadOnlyList<MapModifierData> pool,
        SeededRng rng,
        IReadOnlyList<MapModifierData>? explicitModifiers,
        int? explicitModifierCount = null)
    {
        ActiveMapModifiers.Clear();
        if (!map.MapModifiersAllowed) return;

        int cap = Math.Clamp(map.MaxMapModifiers, 0, RuntimeConfig.MaxMapModifiers);
        if (explicitModifiers != null)
        {
            ActiveMapModifiers.AddRange(explicitModifiers.Take(cap));
        }
        else if (pool.Count > 0)
        {
            int rollCount = explicitModifierCount.HasValue
                ? Math.Max(0, explicitModifierCount.Value)
                : ResolveDefaultModifierRollCount(map, cap);
            rollCount = Math.Min(cap, Math.Min(rollCount, pool.Count));

            // Weighted selection without replacement (weight floor of 1 keeps zero-weight entries rollable)
            var candidates = pool.ToList();
            for (int i = 0; i < rollCount && candidates.Count > 0; i++)
            {
                int idx = PickWeightedModifierIndex(candidates, rng);
                ActiveMapModifiers.Add(candidates[idx]);
                candidates.RemoveAt(idx);
            }
        }

        // Player-side modifiers sum into additive groups (`16` §4.1, Test W6)
        foreach (var playerModGroup in ActiveMapModifiers.Where(m => m.Scope == MapModifierScope.Player)
                                                         .GroupBy(m => (m.Modifier.Type, m.Modifier.Mode, m.Modifier.AppliesTo)))
        {
            float summed = playerModGroup.Sum(g => g.Modifier.Value);
            player.AddTemporaryModifier(new Modifier
            {
                Id = $"MAP_PLAYER_{playerModGroup.Key.Type}_{playerModGroup.Key.AppliesTo}",
                Type = playerModGroup.Key.Type,
                Mode = playerModGroup.Key.Mode,
                AppliesTo = playerModGroup.Key.AppliesTo,
                Value = summed
            });
        }

        float lootBonus = 1f;
        foreach (var lootMod in ActiveMapModifiers.Where(m => m.Scope == MapModifierScope.Loot))
        {
            lootBonus *= MathF.Max(1f, lootMod.Modifier.Value);
        }
        if (map.Kind == MapKind.EndgameMap && CurrentEndgameTier > 1)
        {
            lootBonus *= 1f + 0.10f * (CurrentEndgameTier - 1);
        }
        RareAndUniqueWeightMultiplier = lootBonus;
    }

    /// <summary>
    /// Slice rule `16` §4.1: fixed 2 on AR02 and 3 on AR03; 2 on the AR07 / AR08 dungeon-campaign maps; endgame maps
    /// (AR09-AR14) scale with tier as <c>min(cap, max(2, 1 + tier))</c>; everything else rolls 1.
    /// </summary>
    private int ResolveDefaultModifierRollCount(MapData map, int cap) => map.Id switch
    {
        "AR02" => 2,
        "AR03" => 3,
        "AR07" or "AR08" => 2,
        _ when map.Kind == MapKind.EndgameMap => Math.Min(cap, Math.Max(2, 1 + CurrentEndgameTier)),
        _ => 1
    };

    private static int PickWeightedModifierIndex(IReadOnlyList<MapModifierData> candidates, SeededRng rng)
    {
        int total = 0;
        foreach (var c in candidates) total += Math.Max(1, c.Weight);
        int roll = rng.NextInt(0, total);
        int acc = 0;
        for (int i = 0; i < candidates.Count; i++)
        {
            acc += Math.Max(1, candidates[i].Weight);
            if (roll < acc) return i;
        }
        return candidates.Count - 1;
    }

    /// <summary>Sums all monster-side map modifiers of the same target type into one additive group (`16` §4.1, Test W5).</summary>
    public List<Modifier> BuildSummedMonsterModifiers()
    {
        var result = new List<Modifier>();
        foreach (var grp in ActiveMapModifiers.Where(m => m.Scope == MapModifierScope.Monster)
                                              .GroupBy(m => (m.Modifier.Type, m.Modifier.Mode, m.Modifier.AppliesTo)))
        {
            result.Add(new Modifier
            {
                Id = $"MAP_MON_{grp.Key.Type}_{grp.Key.AppliesTo}",
                Type = grp.Key.Type,
                Mode = grp.Key.Mode,
                AppliesTo = grp.Key.AppliesTo,
                Value = grp.Sum(x => x.Modifier.Value)
            });
        }
        return result;
    }
}

/// <summary>
/// Event-driven achievement evaluator (`16` §7, Tests W8–W11).
/// </summary>
public sealed partial class AchievementTracker
{
    private readonly Dictionary<string, AchievementData> _catalog = new(StringComparer.Ordinal);
    private readonly HashSet<string> _unlocked = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _counters = new(StringComparer.Ordinal);
    private readonly List<string> _newlyUnlocked = [];

    public IReadOnlyCollection<string> UnlockedIds => _unlocked;
    public IReadOnlyDictionary<string, int> ProgressCounters => _counters;
    public IReadOnlyList<string> RecentUnlocks => _newlyUnlocked;

    public AchievementTracker(IEnumerable<AchievementData> definitions)
    {
        foreach (var def in definitions) _catalog[def.Id] = def;
    }

    public void RegisterHandlers(EventBus events, WorldMapManager world, Combatant player)
    {
        events.RegisterHandler(new TriggerHandlerEntry("ACH_KILL", CombatEventKind.OnKill, 900, (ev, _, _) =>
        {
            string mobId = !string.IsNullOrEmpty(ev.MonsterId) ? ev.MonsterId : ev.RefId;
            IncrementAndEvaluate("MonsterKilled", mobId, 1, world, ev.SourceId);
            if (!string.IsNullOrEmpty(mobId) && (mobId.StartsWith("B", StringComparison.Ordinal) || mobId.StartsWith("SB", StringComparison.Ordinal)))
            {
                IncrementAndEvaluate("BossKilled", mobId, 1, world, ev.SourceId);
            }
        }));

        events.RegisterHandler(new TriggerHandlerEntry("ACH_LVL", CombatEventKind.LevelUp, 900, (ev, _, _) =>
        {
            SetMaxAndEvaluate("LevelReached", "", (int)ev.Value, world, player.Id, events, player);
        }));

        events.RegisterHandler(new TriggerHandlerEntry("ACH_ITEM", CombatEventKind.ItemEquipped, 900, (ev, _, _) =>
        {
            // Equips and finds handled explicitly too
        }));
    }

    public List<string> RecordEvent(
        string eventName,
        string refId = "",
        int valueOrIncrement = 1,
        bool isAbsoluteMax = false,
        int activeMapModifiers = 0,
        int tier = 1,
        bool flawlessArea = false)
    {
        var unlockedNow = new List<string>();
        foreach (var ach in _catalog.Values)
        {
            if (_unlocked.Contains(ach.Id)) continue;

            bool allMet = true;
            foreach (var req in ach.Requirements)
            {
                if (!string.Equals(req.Event, eventName, StringComparison.Ordinal))
                {
                    if (!IsRequirementAlreadySatisfied(ach.Id, req))
                    {
                        allMet = false;
                        break;
                    }
                    continue;
                }

                if (!string.IsNullOrEmpty(req.RefId) && !string.Equals(req.RefId, refId, StringComparison.Ordinal))
                {
                    allMet = false;
                    break;
                }

                if (req.Modifiers > 0 && activeMapModifiers < req.Modifiers)
                {
                    allMet = false;
                    break;
                }

                // Special checks for Tier-4 kill (`ACH010`) and no-damage AR01 clear (`ACH003`)
                if (ach.Id == "ACH010" && tier < 4)
                {
                    allMet = false;
                    break;
                }
                if (ach.Id == "ACH003" && !flawlessArea)
                {
                    allMet = false;
                    break;
                }

                string key = $"{ach.Id}:{req.Event}:{req.RefId}";
                _counters.TryGetValue(key, out int curr);
                int updated = isAbsoluteMax ? Math.Max(curr, valueOrIncrement) : curr + valueOrIncrement;
                _counters[key] = updated;

                if (updated < req.Count)
                {
                    allMet = false;
                }
            }

            if (allMet)
            {
                _unlocked.Add(ach.Id);
                _newlyUnlocked.Add(ach.Id);
                unlockedNow.Add(ach.Id);
            }
        }
        return unlockedNow;
    }

    public void RestoreState(IEnumerable<string> unlockedIds, IReadOnlyDictionary<string, int>? counters = null)
    {
        _unlocked.Clear();
        _counters.Clear();
        // Tolerance rule (`13` §4.3 / `16` W11): unknown achievement IDs are ignored safely without crash
        foreach (var id in unlockedIds)
        {
            if (_catalog.ContainsKey(id))
            {
                _unlocked.Add(id);
            }
        }
        if (counters != null)
        {
            foreach (var kv in counters)
            {
                string achId = kv.Key.Split(':')[0];
                if (_catalog.ContainsKey(achId)) _counters[kv.Key] = kv.Value;
            }
        }
    }

    private bool IsRequirementAlreadySatisfied(string achId, AchievementRequirement req)
    {
        string key = $"{achId}:{req.Event}:{req.RefId}";
        return _counters.TryGetValue(key, out int val) && val >= req.Count;
    }

    private void IncrementAndEvaluate(string eventName, string refId, int delta, WorldMapManager world, Guid playerId)
        => RecordEvent(eventName, refId, delta, false, world.ActiveMapModifiers.Count, world.CurrentEndgameTier, !world.TookDamageInCurrentArea);

    private void SetMaxAndEvaluate(string eventName, string refId, int absValue, WorldMapManager world, Guid playerId, EventBus events, Combatant player)
        => RecordEvent(eventName, refId, absValue, true, world.ActiveMapModifiers.Count, world.CurrentEndgameTier, !world.TookDamageInCurrentArea);
}

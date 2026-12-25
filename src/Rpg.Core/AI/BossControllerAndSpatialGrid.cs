using System.Numerics;
using Rpg.Core.Events;
using Rpg.Core.Modifiers;
using Rpg.Core.Stats;

namespace Rpg.Core.AI;

/// <summary>
/// Fixed-cell uniform spatial hash grid for fast proximity queries (`15` §8, Test A12).
/// </summary>
public sealed partial class SpatialHashGrid
{
    private readonly float _cellSize;
    private readonly Dictionary<(int X, int Y), List<MonsterEntity>> _cells = new();

    public SpatialHashGrid(float cellSizeMeters = 6.0f)
    {
        _cellSize = MathF.Max(1.0f, cellSizeMeters);
    }

    public void Clear() => _cells.Clear();

    public void Insert(MonsterEntity entity)
    {
        var key = ToCell(entity.Combatant.Position);
        if (!_cells.TryGetValue(key, out var list))
        {
            list = [];
            _cells[key] = list;
        }
        list.Add(entity);
    }

    public void Rebuild(IEnumerable<MonsterEntity> entities)
    {
        Clear();
        foreach (var e in entities)
        {
            if (e.State != MonsterAiState.Dead && e.Combatant.IsAlive)
            {
                Insert(e);
            }
        }
    }

    public List<MonsterEntity> QueryRadius(Vector2 center, float radiusMeters)
    {
        var results = new List<MonsterEntity>();
        float rSq = radiusMeters * radiusMeters;
        int cellRadius = (int)MathF.Ceiling(radiusMeters / _cellSize);
        var c = ToCell(center);

        for (int dy = -cellRadius; dy <= cellRadius; dy++)
        {
            for (int dx = -cellRadius; dx <= cellRadius; dx++)
            {
                if (!_cells.TryGetValue((c.X + dx, c.Y + dy), out var bucket)) continue;
                foreach (var entity in bucket)
                {
                    if (Vector2.DistanceSquared(center, entity.Combatant.Position) <= rSq)
                    {
                        results.Add(entity);
                    }
                }
            }
        }

        return results;
    }

    private (int X, int Y) ToCell(Vector2 pos)
        => ((int)MathF.Floor(pos.X / _cellSize), (int)MathF.Floor(pos.Y / _cellSize));
}

/// <summary>
/// Manages boss phases (100-67 / 66-33 / 33-0), Phase 3 10s immune / 5s vulnerable channel cycle,
/// arena door lock contract (`23` §3.4), and deterministic reset on wipe (`15` §7, Tests A9-A11, T-ACT6).
/// </summary>
/// <summary>Shared monotonic phase evaluation helper used by both BossController and BossEncounterChoreographer.</summary>
public static class BossPhaseEvaluator
{
    public static int ResolveDesiredPhase(float hpRatio, IReadOnlyList<float> thresholds)
    {
        int desiredPhase = 1;
        for (int i = 0; i < thresholds.Count; i++)
        {
            if (hpRatio <= thresholds[i])
                desiredPhase = i + 2;
        }
        return desiredPhase;
    }
}

public sealed partial class BossController
{
    public const float Phase3ImmuneSeconds = 10.0f;
    public const float Phase3VulnerableSeconds = 5.0f;

    public int CurrentPhase { get; private set; } = 1;
    public bool IsAggroLocked { get; private set; }
    public bool AreArenaDoorsLocked { get; private set; }
    public bool IsBossDefeated { get; private set; }
    public bool Phase2AddsSpawned { get; private set; }
    public bool IsInPhase3ImmuneWindow { get; private set; }
    public double Phase3CycleElapsed { get; private set; }
    public int PhaseTransitionCount { get; private set; }

    /// <summary>
    /// Set by the session while <see cref="BossEncounterChoreographer.IsVulnerable"/> is true. The Phase 3
    /// immune/vulnerable cycle pauses and yields immunity so the two windows never overlap.
    /// </summary>
    public bool IsExternalVulnerableActive { get; set; }

    public int MaxPhases { get; }
    public IReadOnlyList<float> PhaseThresholds { get; }

    public BossController(IReadOnlyList<float>? phaseThresholds = null)
    {
        PhaseThresholds = phaseThresholds is { Count: > 0 } ? phaseThresholds : [0.66f, 0.33f];
        MaxPhases = PhaseThresholds.Count + 1;
    }

    public void OnBossAggro(MonsterEntity boss, EventBus events)
    {
        if (IsAggroLocked || IsBossDefeated) return;
        IsAggroLocked = true;
        AreArenaDoorsLocked = true;
        events.Publish(new CombatEvent(CombatEventKind.BossAggro, boss.Combatant.Id, boss.Combatant.Id, RefId: boss.Template.Id), boss.Combatant, boss.Combatant);
    }

    public void Tick(MonsterEntity boss, float dt, EventBus events)
    {
        if (!boss.Combatant.IsAlive || boss.State == MonsterAiState.Dead)
        {
            if (!IsBossDefeated)
            {
                IsBossDefeated = true;
                AreArenaDoorsLocked = false;
                boss.Combatant.IsImmuneToDamage = false;
            }
            return;
        }

        float hpRatio = boss.Combatant.MaxHealth > 0f ? boss.Combatant.Health / boss.Combatant.MaxHealth : 0f;

        // Monotonic forward phase advancement only (`15` §7.2, Test A10: healing back above 66% does not revert or re-trigger!)
        int desiredPhase = BossPhaseEvaluator.ResolveDesiredPhase(hpRatio, PhaseThresholds);

        while (CurrentPhase < desiredPhase && CurrentPhase < MaxPhases)
        {
            CurrentPhase++;
            PhaseTransitionCount++;
            events.Publish(
                new CombatEvent(CombatEventKind.BossPhaseChanged, boss.Combatant.Id, boss.Combatant.Id, Phase: CurrentPhase, RefId: boss.Template.Id),
                boss.Combatant, boss.Combatant);

            if (CurrentPhase == 2 && !Phase2AddsSpawned)
            {
                Phase2AddsSpawned = true;
                boss.Combatant.AddTemporaryModifier(new Modifier
                {
                    Id = $"{boss.Template.Id}_PHASE2_HASTE",
                    Type = ModifierType.AttackSpeed,
                    Mode = ModifierMode.Increased,
                    AppliesTo = "Attack",
                    Value = 0.15f
                });
            }
            else if (CurrentPhase == 3)
            {
                Phase3CycleElapsed = 0.0;
                IsInPhase3ImmuneWindow = true;
                boss.Combatant.IsImmuneToDamage = true;
            }
        }

        // Phase 3 immunity cycle: 10s Immune -> 5s Vulnerable repeat (`15` §7.4, Test A11)
        if (CurrentPhase >= 3 && MaxPhases >= 3 && IsExternalVulnerableActive)
        {
            // Choreographed vulnerable window owns the boss: pause the cycle clock and drop immunity.
            IsInPhase3ImmuneWindow = false;
            boss.Combatant.IsImmuneToDamage = false;
        }
        else if (CurrentPhase >= 3 && MaxPhases >= 3)
        {
            Phase3CycleElapsed += dt;
            double cycleLen = Phase3ImmuneSeconds + Phase3VulnerableSeconds;
            double posInCycle = Phase3CycleElapsed % cycleLen;
            bool shouldBeImmune = posInCycle < Phase3ImmuneSeconds;
            IsInPhase3ImmuneWindow = shouldBeImmune;
            boss.Combatant.IsImmuneToDamage = shouldBeImmune;
        }
        else
        {
            IsInPhase3ImmuneWindow = false;
            boss.Combatant.IsImmuneToDamage = false;
        }
    }

    public void ResetOnPlayerWipe(MonsterEntity boss, Vector2 spawnPos)
    {
        CurrentPhase = 1;
        IsAggroLocked = false;
        AreArenaDoorsLocked = false;
        Phase2AddsSpawned = false;
        IsInPhase3ImmuneWindow = false;
        IsExternalVulnerableActive = false;
        Phase3CycleElapsed = 0.0;

        boss.ResetCooldownsAndThreat();
        boss.Combatant.IsImmuneToDamage = false;
        boss.Combatant.ClearTemporaryModifiers();
        boss.Combatant.Position = spawnPos;
        boss.Combatant.RestoreFullResources();
        boss.State = MonsterAiState.Idle;
    }
}

namespace Rpg.Core.AI;

public enum BossChoreographyState
{
    Combat,
    Telegraphing,
    TransitionChannel,
    Vulnerable,
    Enraged,
    Defeated
}

public enum BossTransitionActionKind
{
    EmitTelegraph,
    SpawnArenaHazard,
    SpawnAddWave,
    OpenVulnerableWindow,
    TriggerEnrage,
    EndTransition
}

public sealed record BossTransitionAction(
    BossTransitionActionKind Kind,
    int Phase,
    string RefId,
    float DurationSeconds,
    int Count = 0,
    float Value = 0f);

public sealed record BossPhaseScript(
    int Phase,
    float HpThreshold,
    float TelegraphSeconds,
    string HazardId,
    string AddMonsterId,
    int AddCount,
    float TransitionMaxSeconds,
    float VulnerableWindowSeconds);

/// <summary>
/// Deterministic game-clock boss choreography state machine emitting presentation/spawn actions
/// for telegraphs, arena hazards, add waves, vulnerable windows, and enrage without Godot dependencies.
/// </summary>
public sealed class BossEncounterChoreographer
{
    public const float DefaultEnrageSeconds = 180.0f;
    public const float DefaultEnrageBonus = 0.25f;

    private readonly IReadOnlyList<BossPhaseScript> _scripts;
    private readonly float _enrageSeconds;
    private readonly HashSet<int> _triggeredPhases = [];
    private readonly Queue<BossPhaseScript> _pendingScripts = new();
    private BossPhaseScript? _activeScript;

    public int CurrentPhase { get; private set; } = 1;
    public BossChoreographyState State { get; private set; } = BossChoreographyState.Combat;
    public float EncounterElapsedSeconds { get; private set; }
    public float PhaseTimerSeconds { get; private set; }
    public bool IsEnraged { get; private set; }
    public bool IsDefeated => State == BossChoreographyState.Defeated;
    public bool IsVulnerable => State == BossChoreographyState.Vulnerable;

    /// <summary>Seconds left in the open vulnerable window (0 when not vulnerable).</summary>
    public float VulnerableRemainingSeconds => IsVulnerable && _activeScript != null
        ? MathF.Max(0f, _activeScript.VulnerableWindowSeconds - PhaseTimerSeconds)
        : 0f;

    /// <summary>Phase scripts ordered by phase (read-only view for diagnostics and tests).</summary>
    public IReadOnlyList<BossPhaseScript> Scripts => _scripts;

    public static IReadOnlyList<BossPhaseScript> DefaultScripts { get; } =
    [
        new(
            Phase: 2,
            HpThreshold: 0.66f,
            TelegraphSeconds: 1.5f,
            HazardId: "HZ_01",
            AddMonsterId: "MON001",
            AddCount: 2,
            TransitionMaxSeconds: 8.0f,
            VulnerableWindowSeconds: 4.0f),
        new(
            Phase: 3,
            HpThreshold: 0.33f,
            TelegraphSeconds: 2.0f,
            HazardId: "HZ_02",
            AddMonsterId: "MON002",
            AddCount: 3,
            TransitionMaxSeconds: 10.0f,
            VulnerableWindowSeconds: 5.0f)
    ];

    public BossEncounterChoreographer(IReadOnlyList<BossPhaseScript>? scripts = null, float enrageSeconds = DefaultEnrageSeconds)
    {
        var source = scripts is { Count: > 0 } ? scripts : DefaultScripts;
        _scripts = source.OrderBy(s => s.Phase).ToList();
        _enrageSeconds = MathF.Max(1.0f, enrageSeconds);
    }

    public IReadOnlyList<BossTransitionAction> Tick(float hpRatio, float dt, int aliveTransitionAdds)
    {
        var actions = new List<BossTransitionAction>();
        if (IsDefeated) return actions;

        if (hpRatio <= 0f)
        {
            State = BossChoreographyState.Defeated;
            _activeScript = null;
            _pendingScripts.Clear();
            return actions;
        }

        float step = MathF.Max(0f, dt);
        EncounterElapsedSeconds += step;

        // Monotonic forward phase advancement only (healing never reverts or re-triggers phases).
        var orderedThresholds = _scripts.Select(s => s.HpThreshold).ToList();
        int desiredPhase = BossPhaseEvaluator.ResolveDesiredPhase(hpRatio, orderedThresholds);
        for (int i = 0; i < _scripts.Count; i++)
        {
            var script = _scripts[i];
            if (desiredPhase >= i + 2 && _triggeredPhases.Add(script.Phase))
            {
                if (script.Phase > CurrentPhase)
                {
                    CurrentPhase = script.Phase;
                }
                _pendingScripts.Enqueue(script);
            }
        }

        if (!IsEnraged && EncounterElapsedSeconds >= _enrageSeconds)
        {
            IsEnraged = true;
            actions.Add(new BossTransitionAction(
                BossTransitionActionKind.TriggerEnrage,
                CurrentPhase,
                RefId: "ENRAGE",
                DurationSeconds: 0f,
                Count: 0,
                Value: DefaultEnrageBonus));

            if (State == BossChoreographyState.Combat)
            {
                State = BossChoreographyState.Enraged;
            }
        }

        if (State is BossChoreographyState.Combat or BossChoreographyState.Vulnerable or BossChoreographyState.Enraged)
        {
            if (_pendingScripts.Count > 0)
            {
                BeginScript(_pendingScripts.Dequeue(), actions);
                return actions;
            }
        }

        switch (State)
        {
            case BossChoreographyState.Telegraphing:
                PhaseTimerSeconds += step;
                if (_activeScript != null && PhaseTimerSeconds >= _activeScript.TelegraphSeconds)
                {
                    State = BossChoreographyState.TransitionChannel;
                    PhaseTimerSeconds = 0f;
                    actions.Add(new BossTransitionAction(
                        BossTransitionActionKind.SpawnArenaHazard,
                        _activeScript.Phase,
                        _activeScript.HazardId,
                        _activeScript.TransitionMaxSeconds));

                    if (_activeScript.AddCount > 0)
                    {
                        actions.Add(new BossTransitionAction(
                            BossTransitionActionKind.SpawnAddWave,
                            _activeScript.Phase,
                            _activeScript.AddMonsterId,
                            _activeScript.TransitionMaxSeconds,
                            Count: _activeScript.AddCount));
                    }
                }
                break;

            case BossChoreographyState.TransitionChannel:
                PhaseTimerSeconds += step;
                if (_activeScript != null &&
                    (aliveTransitionAdds <= 0 || PhaseTimerSeconds >= _activeScript.TransitionMaxSeconds))
                {
                    actions.Add(new BossTransitionAction(
                        BossTransitionActionKind.EndTransition,
                        _activeScript.Phase,
                        _activeScript.HazardId,
                        0f));
                    actions.Add(new BossTransitionAction(
                        BossTransitionActionKind.OpenVulnerableWindow,
                        _activeScript.Phase,
                        _activeScript.HazardId,
                        _activeScript.VulnerableWindowSeconds));
                    State = BossChoreographyState.Vulnerable;
                    PhaseTimerSeconds = 0f;
                }
                break;

            case BossChoreographyState.Vulnerable:
                PhaseTimerSeconds += step;
                if (_activeScript != null && PhaseTimerSeconds >= _activeScript.VulnerableWindowSeconds)
                {
                    _activeScript = null;
                    PhaseTimerSeconds = 0f;
                    State = IsEnraged ? BossChoreographyState.Enraged : BossChoreographyState.Combat;
                }
                break;
        }

        return actions;
    }

    public void ResetOnWipe()
    {
        CurrentPhase = 1;
        State = BossChoreographyState.Combat;
        EncounterElapsedSeconds = 0f;
        PhaseTimerSeconds = 0f;
        IsEnraged = false;
        _activeScript = null;
        _pendingScripts.Clear();
        _triggeredPhases.Clear();
    }

    private void BeginScript(BossPhaseScript script, List<BossTransitionAction> actions)
    {
        _activeScript = script;
        State = BossChoreographyState.Telegraphing;
        PhaseTimerSeconds = 0f;
        actions.Add(new BossTransitionAction(
            BossTransitionActionKind.EmitTelegraph,
            script.Phase,
            script.HazardId,
            script.TelegraphSeconds));
    }
}

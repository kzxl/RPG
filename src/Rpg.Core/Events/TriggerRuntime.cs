using Rpg.Core.Combat;
using Rpg.Core.Common;
using Rpg.Core.Skills;
using Rpg.Core.Stats;
using Rpg.Core.Status;

namespace Rpg.Core.Events;

/// <summary>
/// Core-side trigger definition (mapped from content `TriggerData`, `18` §3.1).
/// </summary>
public sealed record TriggerRuntimeDefinition
{
    public string Id { get; init; } = string.Empty;
    public CombatEventKind EventKind { get; init; } = CombatEventKind.OnHit;
    public float Chance { get; init; } = 1f;
    public int Priority { get; init; }
    public float MinIntervalSeconds { get; init; } = 0.1f;
    public IReadOnlyList<SkillEffectDef> Effects { get; init; } = [];

    /// <summary>Optional shared cooldown group; defaults to the trigger Id (per owner).</summary>
    public string? SelfGuardKey { get; init; }
}

/// <summary>
/// A skill linked with a trigger support (`SupportData.IsTriggerSupport` + `ExecutionBehavior`) that the runtime
/// may auto-cast for <see cref="OwnerId"/>.
/// </summary>
public sealed record LinkedSkillTrigger(Guid OwnerId, SkillData Skill, IReadOnlyList<SupportData> Supports);

/// <summary>
/// Deterministic runtime wiring content triggers (`TRG001–TRG004`) and trigger-support linked skills onto the
/// <see cref="EventBus"/> (`Slice 2A`). Enforces Chance (dedicated <see cref="SeededRng"/> stream so the session RNG
/// is never perturbed), MinIntervalSeconds, SelfGuardKey, and recursion depth.
/// </summary>
public sealed class TriggerRuntime
{
    /// <summary>Maximum chained linked-skill trigger depth (a triggered skill triggering another).</summary>
    public const int MaxLinkedTriggerDepth = 3;

    /// <summary>Floor for linked-skill auto-cast cooldowns.</summary>
    public const float MinLinkedSkillCooldownSeconds = 0.25f;

    private readonly EventBus _bus;
    private readonly GameClock _clock;
    private readonly SeededRng _rng;
    private readonly DoTManager _dots;
    private readonly IReadOnlyDictionary<string, StatusEffectDefinition> _statusCatalog;
    private readonly SkillExecutor _executor;
    private readonly Dictionary<string, double> _lastFiredAt = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (int Depth, double At)> _linkedDepthBySkill = new(StringComparer.Ordinal);
    private readonly List<TriggerRuntimeDefinition> _definitions = [];
    private int _activeDepth;
    private bool _linkedHandlersRegistered;

    public TriggerRuntime(
        EventBus bus,
        GameClock clock,
        SeededRng rng,
        DoTManager dots,
        IReadOnlyDictionary<string, StatusEffectDefinition> statusCatalog,
        SkillExecutor? executor = null)
    {
        _bus = bus;
        _clock = clock;
        _rng = rng;
        _dots = dots;
        _statusCatalog = statusCatalog;
        _executor = executor ?? new SkillExecutor();
    }

    /// <summary>Only owners passing this filter fire triggers (default: player combatants).</summary>
    public Func<Combatant, bool> OwnerFilter { get; set; } = c => c.Kind == CombatantKind.Player;

    /// <summary>Supplies the owner's current linked skills (evaluated lazily at event time).</summary>
    public Func<IEnumerable<LinkedSkillTrigger>>? LinkedSkillProvider { get; set; }

    /// <summary>Resolves weapon average damage for an auto-cast linked attack.</summary>
    public Func<Combatant, float>? WeaponDamageResolver { get; set; }

    public IReadOnlyList<TriggerRuntimeDefinition> Definitions => _definitions;
    public int FiredCount { get; private set; }
    public int DroppedChanceCount { get; private set; }
    public int DroppedIntervalCount { get; private set; }
    public int DroppedDepthCount { get; private set; }
    public int LinkedCastCount { get; private set; }
    public List<string> FiredLog { get; } = [];

    /// <summary>Registers every definition onto the bus (ordered by Priority, then Id for determinism).</summary>
    public void RegisterAll(IEnumerable<TriggerRuntimeDefinition> definitions)
    {
        foreach (var def in definitions.OrderBy(d => d.Priority).ThenBy(d => d.Id, StringComparer.Ordinal))
        {
            Register(def);
        }
    }

    public void Register(TriggerRuntimeDefinition def)
    {
        _definitions.Add(def);
        _bus.RegisterHandler(new TriggerHandlerEntry(
            def.Id,
            def.EventKind,
            def.Priority,
            (ev, src, dst) => OnTriggerEvent(def, ev, src, dst),
            def.SelfGuardKey ?? def.Id));
    }

    /// <summary>Registers the OnHit/OnCritical/OnKill handlers driving trigger-support linked skills.</summary>
    public void RegisterLinkedSkillHandlers(int priority = 50)
    {
        if (_linkedHandlersRegistered) return;
        _linkedHandlersRegistered = true;
        _bus.RegisterHandler(new TriggerHandlerEntry("LINKED_ON_HIT", CombatEventKind.OnHit, priority, (ev, src, dst) => OnLinkedEvent(SupportTriggerKind.OnHit, ev, src, dst)));
        _bus.RegisterHandler(new TriggerHandlerEntry("LINKED_ON_CRIT", CombatEventKind.OnCritical, priority, (ev, src, dst) => OnLinkedEvent(SupportTriggerKind.OnCrit, ev, src, dst)));
        _bus.RegisterHandler(new TriggerHandlerEntry("LINKED_ON_KILL", CombatEventKind.OnKill, priority, (ev, src, dst) => OnLinkedEvent(SupportTriggerKind.OnKill, ev, src, dst)));
    }

    private void OnTriggerEvent(TriggerRuntimeDefinition def, CombatEvent ev, ICombatant? src, ICombatant? dst)
    {
        // Event convention: src is the trigger owner (attacker for OnHit/OnCritical/OnKill, damaged entity for OnDamageTaken).
        if (src is not Combatant owner || !owner.IsAlive || !OwnerFilter(owner)) return;
        if (_activeDepth >= RuntimeConfig.MaxTriggerDepth)
        {
            DroppedDepthCount++;
            return;
        }

        string guardKey = $"{def.SelfGuardKey ?? def.Id}:{owner.Id:N}";
        double interval = Math.Max(def.MinIntervalSeconds, RuntimeConfig.SelfTriggerCooldownSeconds);
        if (_lastFiredAt.TryGetValue(guardKey, out double last) && (_clock.ElapsedSeconds - last) < interval)
        {
            DroppedIntervalCount++;
            return;
        }

        if (!RollChance(def.Chance))
        {
            DroppedChanceCount++;
            return;
        }

        _lastFiredAt[guardKey] = _clock.ElapsedSeconds;
        var target = dst as Combatant ?? owner;
        _activeDepth++;
        try
        {
            var ctx = new EffectApplicationContext
            {
                HitBaseDamage = MathF.Max(0f, ev.Value),
                HitFinalDamage = MathF.Max(0f, ev.Value),
                SourceHitWasCritical = ev.IsCritical,
                SkillDamageType = ev.DamageType,
                EvalContext = SkillExecutor.BuildEvalContext(owner, target, _dots, _clock.ElapsedSeconds),
                Rng = _rng
            };
            SkillExecutor.ApplyEffects(owner, target, def.Effects, ctx, _clock, _dots, _statusCatalog, null, selfOnly: null);
            FiredCount++;
            FiredLog.Add(def.Id);
            if (FiredLog.Count > 64) FiredLog.RemoveAt(0);
        }
        finally
        {
            _activeDepth--;
        }
    }

    private void OnLinkedEvent(SupportTriggerKind kind, CombatEvent ev, ICombatant? src, ICombatant? dst)
    {
        if (LinkedSkillProvider == null) return;
        if (src is not Combatant owner || !owner.IsAlive || !OwnerFilter(owner)) return;
        if (dst is not Combatant target) return;

        // Recursion depth: a skill auto-cast at depth d may only chain into depth d+1 within the same game-clock instant.
        int parentDepth = 0;
        if (!string.IsNullOrEmpty(ev.RefId) &&
            _linkedDepthBySkill.TryGetValue(LinkKey(owner.Id, ev.RefId), out var origin) &&
            origin.At == _clock.ElapsedSeconds)
        {
            parentDepth = origin.Depth;
        }

        int depth = parentDepth + 1;
        foreach (var link in LinkedSkillProvider())
        {
            if (link.OwnerId != owner.Id) continue;
            if (string.Equals(link.Skill.Id, ev.RefId, StringComparison.Ordinal)) continue; // no direct self-trigger

            var trigger = link.Supports.FirstOrDefault(s => s.ResolveTriggerKind() == kind);
            if (trigger == null) continue;

            if (depth > MaxLinkedTriggerDepth)
            {
                DroppedDepthCount++;
                continue;
            }

            string cdKey = $"LINK:{LinkKey(owner.Id, link.Skill.Id)}";
            double cooldown = Math.Max(
                MinLinkedSkillCooldownSeconds,
                trigger.TriggerCooldownSeconds > 0f ? trigger.TriggerCooldownSeconds : link.Skill.Cooldown);
            if (_lastFiredAt.TryGetValue(cdKey, out double last) && (_clock.ElapsedSeconds - last) < cooldown)
            {
                DroppedIntervalCount++;
                continue;
            }

            if (!target.IsAlive) break;

            _lastFiredAt[cdKey] = _clock.ElapsedSeconds;
            _linkedDepthBySkill[LinkKey(owner.Id, link.Skill.Id)] = (depth, _clock.ElapsedSeconds);

            var composed = SkillComposer.Compose(link.Skill, link.Supports, owner);
            float weapon = WeaponDamageResolver?.Invoke(owner) ?? 0f;
            _executor.ExecuteComposedAgainstTargets(owner, link.Skill, composed, [target], target.Position, _clock, _rng, _dots, _bus, _statusCatalog, weapon);
            LinkedCastCount++;
            FiredLog.Add($"{link.Skill.Id}@{kind}");
            if (FiredLog.Count > 64) FiredLog.RemoveAt(0);
        }
    }

    private bool RollChance(float chance)
    {
        if (chance >= 1f) return true;
        if (chance <= 0f) return false;
        return _rng.NextFloat() < chance;
    }

    private static string LinkKey(Guid ownerId, string skillId) => $"{ownerId:N}:{skillId}";

    /// <summary>Maps a content trigger event name (`OnHit`, `OnCritical`, ...) onto <see cref="CombatEventKind"/>.</summary>
    public static CombatEventKind MapEventKind(string eventName)
        => Enum.TryParse<CombatEventKind>(eventName, ignoreCase: true, out var kind) ? kind : CombatEventKind.OnHit;
}

using Rpg.Core.Combat;
using Rpg.Core.Common;
using Rpg.Core.Events;
using Rpg.Core.Modifiers;

namespace Rpg.Core.Status;

/// <summary>
/// Deterministic 60 Hz DoT & status effect manager (`11` §6, `D-C10–C13`, `X47`).
/// </summary>
public sealed class DoTManager
{
    private readonly Dictionary<Guid, List<ActiveStatusInstance>> _byTarget = new();
    private int _totalActiveCount;

    public int TotalActiveCount => _totalActiveCount;

    public IReadOnlyList<ActiveStatusInstance> GetEffectsOnTarget(Guid targetId)
        => _byTarget.TryGetValue(targetId, out var list) ? list : [];

    public float GetTotalDoTDps(Guid targetId)
    {
        if (!_byTarget.TryGetValue(targetId, out var list)) return 0f;
        float sum = 0f;
        foreach (var inst in list)
        {
            if (inst.Category == StatusCategory.DamageOverTime)
                sum += inst.SnapshottedDps;
        }
        return sum;
    }

    /// <summary>Hit damage (as a fraction of target max life) that earns the full authored Freeze duration.</summary>
    public const float FreezeFullDurationLifeFraction = 0.10f;
    public const float FreezeMinDurationSeconds = 0.1f;
    public const float FreezeCapNormalSeconds = 1.8f;
    public const float FreezeCapEliteSeconds = 1.2f;
    public const float FreezeCapBossSeconds = 0.8f;

    public static float FreezeCapFor(Stats.CombatantKind kind) => kind switch
    {
        Stats.CombatantKind.Boss => FreezeCapBossSeconds,
        Stats.CombatantKind.EliteMonster => FreezeCapEliteSeconds,
        _ => FreezeCapNormalSeconds
    };

    /// <summary>
    /// Freeze (`STE005`) duration scaled by hit damage vs target max life and `AilmentEffect` magnitude,
    /// capped at 1.8s normal / 1.2s elite / 0.8s boss. A non-positive hit (no hit info) keeps the authored base.
    /// </summary>
    public static float ResolveFreezeDuration(float baseDurationSeconds, float hitDamage, float targetMaxLife, Stats.CombatantKind targetKind, float ailmentEffectMultiplier = 1f)
    {
        float scale = 1f;
        if (hitDamage > 0f && targetMaxLife > 0f)
        {
            scale = Math.Clamp(hitDamage / (targetMaxLife * FreezeFullDurationLifeFraction), 0f, 1f);
        }

        float duration = MathF.Max(0f, baseDurationSeconds) * scale * MathF.Max(0f, ailmentEffectMultiplier);
        return Math.Clamp(duration, FreezeMinDurationSeconds, FreezeCapFor(targetKind));
    }

    /// <summary>Live stack count of <paramref name="statusId"/> on a target.</summary>
    public int CountStacks(Guid targetId, string statusId)
    {
        if (!_byTarget.TryGetValue(targetId, out var list)) return 0;
        int count = 0;
        foreach (var inst in list)
        {
            if (string.Equals(inst.StatusId, statusId, StringComparison.OrdinalIgnoreCase)) count++;
        }
        return count;
    }

    /// <summary>Builds a conditional-modifier context from the target's live statuses (`Slice 2A`).</summary>
    public ModifierEvalContext BuildEvalContext(Guid targetId, float casterLifeRatio, bool recentlyCrit)
    {
        var stacks = new Dictionary<string, int>(StringComparer.Ordinal);
        if (_byTarget.TryGetValue(targetId, out var list))
        {
            foreach (var inst in list)
            {
                stacks[inst.StatusId] = stacks.TryGetValue(inst.StatusId, out int n) ? n + 1 : 1;
            }
        }

        return new ModifierEvalContext
        {
            TargetStatusIds = stacks.Keys.ToArray(),
            TargetStatusStacks = stacks,
            CasterLifeRatio = casterLifeRatio,
            RecentlyCrit = recentlyCrit
        };
    }

    /// <param name="ailmentEffectMultiplier">`AilmentEffect` magnitude: scales DoT DPS, and CC durations unless already scaled.</param>
    /// <param name="durationAlreadyScaled">True when the caller resolved the final duration (e.g. Freeze cap); skips boss multipliers.</param>
    public bool ApplyStatus(
        StatusEffectDefinition def,
        Combatant source,
        Combatant target,
        float snapshottedDps,
        double gameClockSeconds,
        float? durationOverrideSeconds = null,
        float ailmentEffectMultiplier = 1f,
        bool durationAlreadyScaled = false)
    {
        float duration = durationOverrideSeconds ?? def.DurationSeconds;
        float effectMult = MathF.Max(0f, ailmentEffectMultiplier);
        if (effectMult != 1f)
        {
            if (def.Category == StatusCategory.DamageOverTime) snapshottedDps *= effectMult;
            else if (def.Category == StatusCategory.CrowdControl && !durationAlreadyScaled) duration *= effectMult;
        }

        float bossMult = def.BossDurationMultiplier != 1.0f
            ? def.BossDurationMultiplier
            : (def.Id == "STE005" ? 0.5f : 1.0f);
        if (!durationAlreadyScaled && target.Kind == Stats.CombatantKind.Boss && bossMult != 1.0f)
        {
            duration *= bossMult;
        }

        if (!_byTarget.TryGetValue(target.Id, out var targetList))
        {
            targetList = [];
            _byTarget[target.Id] = targetList;
        }

        switch (def.Stacking)
        {
            case StatusStackingRule.HighestOnly:
                var existingHigh = targetList.FirstOrDefault(x => x.StatusId == def.Id);
                if (existingHigh != null)
                {
                    if (snapshottedDps > existingHigh.SnapshottedDps)
                    {
                        existingHigh.SnapshottedDps = snapshottedDps;
                        existingHigh.RemainingSeconds = duration;
                        SyncCombatantStates(target);
                        return true;
                    }
                    if (existingHigh.SourceId == source.Id)
                    {
                        existingHigh.RemainingSeconds = duration;
                    }
                    return false;
                }
                break;

            case StatusStackingRule.SingleRefresh:
                var existingSingle = targetList.FirstOrDefault(x => x.StatusId == def.Id);
                if (existingSingle != null)
                {
                    existingSingle.RemainingSeconds = MathF.Max(existingSingle.RemainingSeconds, duration);
                    existingSingle.SnapshottedDps = snapshottedDps;
                    SyncCombatantStates(target);
                    return true;
                }
                break;
        }

        // Enforce `D-C13` caps: 20 per target, 100 total
        if (targetList.Count >= RuntimeConfig.MaxDoTPerTarget || _totalActiveCount >= RuntimeConfig.MaxDoTsTotal)
        {
            return false;
        }

        int sameStatusCount = targetList.Count(x => x.StatusId == def.Id);
        if (def.Stacking == StatusStackingRule.Independent && sameStatusCount >= def.MaxStacks)
        {
            return false;
        }

        var inst = new ActiveStatusInstance
        {
            StatusId = def.Id,
            Name = def.Name,
            Category = def.Category,
            Stacking = def.Stacking,
            DamageType = def.DamageType,
            SourceId = source.Id,
            TargetId = target.Id,
            SnapshottedDps = snapshottedDps,
            AppliedAtSeconds = gameClockSeconds,
            DurationSeconds = duration,
            RemainingSeconds = duration,
            Modifiers = def.Modifiers,
            AppliesFreeze = def.AppliesFreeze || def.Id == "STE005",
            AppliesStun = def.AppliesStun || def.Id == "STE007"
        };

        targetList.Add(inst);
        _totalActiveCount++;
        SyncCombatantStates(target);
        return true;
    }

    /// <summary>
    /// Advances all active effects by deltaSeconds (normally 1/60s).
    /// Suppresses damage & freezes remaining duration while target is immune (`15` §7.4, Test A11).
    /// Credits kill (`OnKill`) to earliest live instance (`11` §6.5, D-C12, Test T14).
    /// </summary>
    public void Tick(
        double deltaSeconds,
        IReadOnlyDictionary<Guid, Combatant> combatants,
        EventBus? events = null)
    {
        if (deltaSeconds <= 0.0 || _byTarget.Count == 0) return;
        float dt = (float)deltaSeconds;

        var targetIds = _byTarget.Keys.OrderBy(id => id).ToList();
        List<Guid>? toRemove = null;
        foreach (Guid targetId in targetIds)
        {
            if (!_byTarget.TryGetValue(targetId, out var list)) continue;
            if (list.Count == 0)
            {
                (toRemove ??= []).Add(targetId);
                continue;
            }
            if (!combatants.TryGetValue(targetId, out var target) || !target.IsAlive)
            {
                _totalActiveCount -= list.Count;
                list.Clear();
                (toRemove ??= []).Add(targetId);
                continue;
            }

            // `15` §7.4 / A11: While boss is immune, DoT damage is suppressed and durations freeze.
            if (target.IsImmuneToDamage)
            {
                continue;
            }

            // Find earliest applied live DoT for D-C12 kill credit
            ActiveStatusInstance? earliestDoT = null;
            for (int i = 0; i < list.Count; i++)
            {
                var inst = list[i];
                if (inst.Category != StatusCategory.DamageOverTime) continue;
                if (earliestDoT == null || inst.AppliedAtSeconds < earliestDoT.AppliedAtSeconds)
                {
                    earliestDoT = inst;
                }
            }

            bool wasAlive = target.IsAlive;
            float totalTickDamage = 0f;
            for (int i = 0; i < list.Count; i++)
            {
                var inst = list[i];
                if (inst.Category == StatusCategory.DamageOverTime && inst.SnapshottedDps > 0f)
                {
                    totalTickDamage += inst.SnapshottedDps * dt;
                }
            }

            if (totalTickDamage > 0f)
            {
                target.ApplyDamage(totalTickDamage);
                if (wasAlive && !target.IsAlive && earliestDoT != null)
                {
                    combatants.TryGetValue(earliestDoT.SourceId, out var killer);
                    events?.Publish(new CombatEvent(
                        CombatEventKind.OnKill,
                        earliestDoT.SourceId,
                        target.Id,
                        totalTickDamage,
                        earliestDoT.DamageType,
                        IsDotKill: true,
                        StatusId: earliestDoT.StatusId,
                        RefId: target.ContentId,
                        MonsterId: target.ContentId), killer, target);
                }
            }

            bool expiredAny = false;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                list[i].RemainingSeconds -= dt;
                if (list[i].RemainingSeconds <= 0f)
                {
                    list.RemoveAt(i);
                    _totalActiveCount--;
                    expiredAny = true;
                }
            }

            if (expiredAny)
            {
                SyncCombatantStates(target);
                if (list.Count == 0) (toRemove ??= []).Add(targetId);
            }
        }

        if (toRemove != null)
        {
            foreach (Guid deadId in toRemove)
                _byTarget.Remove(deadId);
        }
    }

    public bool RemoveStatus(Combatant target, string statusId)
    {
        if (!_byTarget.TryGetValue(target.Id, out var list)) return false;
        int removed = list.RemoveAll(x => string.Equals(x.StatusId, statusId, StringComparison.OrdinalIgnoreCase));
        if (removed <= 0) return false;
        _totalActiveCount -= removed;
        if (list.Count == 0) _byTarget.Remove(target.Id);
        SyncCombatantStates(target);
        return true;
    }

    public void ClearTarget(Guid targetId)
    {
        if (_byTarget.TryGetValue(targetId, out var list))
        {
            _totalActiveCount -= list.Count;
            list.Clear();
            _byTarget.Remove(targetId);
        }
    }

    private void SyncCombatantStates(Combatant target)
    {
        if (!_byTarget.TryGetValue(target.Id, out var list))
        {
            target.IsFrozen = false;
            target.IsStunned = false;
            target.SetStatusModifiers([]);
            return;
        }

        bool frozen = false;
        bool stunned = false;
        var mods = new List<Modifier>();
        foreach (var inst in list)
        {
            if (inst.AppliesFreeze || inst.StatusId == "STE005") frozen = true;
            if (inst.AppliesStun || inst.StatusId == "STE007") stunned = true;
            mods.AddRange(inst.Modifiers);
        }

        target.IsFrozen = frozen;
        target.IsStunned = stunned;
        target.SetStatusModifiers(mods);
    }
}

using System.Numerics;
using Rpg.Core.Combat;
using Rpg.Core.Common;
using Rpg.Core.Modifiers;
using Rpg.Core.Skills;
using Rpg.Core.Stats;

namespace Rpg.Core.AI;

public enum MonsterAiState
{
    Idle,
    Chase,
    Windup,
    Casting,
    Recovery,
    Retreat,
    Returning,
    Stunned,
    Dead
}

public enum MonsterLeashMode
{
    HomeRadius,
    ArenaBound
}

public enum MonsterRarity { Normal = 0, Magic = 1, Rare = 2, Boss = 3 }

public enum MonsterAiBehavior
{
    Aggressive,
    Defensive,
    Ranged,
    Boss
}

public enum MonsterModScope
{
    Defensive,
    Offensive,
    OnDeath,
    Aura,
    OnHit,
    ControlImmune,
    Damage
}

/// <summary>
/// Committed ground geometry of a monster attack telegraph. Circle is centered on the caster (legacy reach check);
/// Cone and Line are anchored at the caster position and direction captured when the windup starts, so the
/// target can dodge out of them perpendicularly before the cast resolves.
/// </summary>
public enum TelegraphShape { Circle, Cone, Line }

public sealed record MonsterSkillEntry
{
    public string SkillId { get; init; } = string.Empty;
    public float Weight { get; init; } = 1f;
    public float MinRangeMeters { get; init; }
    public float MaxRangeMeters { get; init; } = 3f;
    public float IdealRangeMeters { get; init; } = 1.8f;
    public int WindupMs { get; init; } = 450;
    public int RecoveryMs { get; init; } = 300;
    public float CooldownSeconds { get; init; } = 2.0f;
    public float DamageScale { get; init; } = 1.0f;
    public DamageType DamageType { get; init; } = DamageType.Physical;
    public float ExecuteTargetHpBelow { get; init; } = 1.0f;
    public int UnlockPhase { get; init; } = 1;

    /// <summary>Committed telegraph geometry; Circle keeps the responsive legacy reach check.</summary>
    public TelegraphShape Shape { get; init; } = TelegraphShape.Circle;

    /// <summary>Line/Cone length in meters; 0 derives from <see cref="MaxRangeMeters"/>.</summary>
    public float TelegraphRadiusMeters { get; init; }

    /// <summary>Line full width in meters, or Cone full arc in degrees; 0 uses the shape default.</summary>
    public float TelegraphWidth { get; init; }
}

public sealed record MonsterModData
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public MonsterModScope Scope { get; init; } = MonsterModScope.Offensive;
    public int Weight { get; init; } = 100;
    public IReadOnlyList<Modifier> Modifiers { get; init; } = [];
    public IReadOnlyList<SkillEffectDef> Effects { get; init; } = [];
    public IReadOnlyList<string> AllowedTags { get; init; } = [];
    public IReadOnlyList<string> ExcludedModIds { get; init; } = [];
    public int MinAreaLevel { get; init; } = 1;
    public float RewardBonusMultiplier { get; init; } = 0f;

    /// <summary>Damage type of the on-death burst; null falls back to Fire (or Acid for Acid-tagged templates).</summary>
    public DamageType? OnDeathExplosionDamageType { get; init; }

    /// <summary>Burst damage as a multiple of the level-scaled template base damage; 0 disables the burst.</summary>
    public float OnDeathExplosionMultiplier { get; init; }

    /// <summary>Burst radius in meters; 0 disables the burst.</summary>
    public float OnDeathExplosionRadiusMeters { get; init; }

    /// <summary>Optional hazard id spawned at the death position.</summary>
    public string? OnDeathHazardId { get; init; }
}

public sealed record MonsterData
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public CombatantKind Kind { get; init; } = CombatantKind.NormalMonster;
    public float MaxHealth { get; init; } = 150f;
    public float BaseDamage { get; init; } = 14f;
    public float AttackSpeed { get; init; } = 1.0f;
    public IReadOnlyDictionary<DamageType, float> BaseResistances { get; init; } = new Dictionary<DamageType, float>();
    public float MoveSpeedMeters { get; init; } = 3.2f;
    public float AggroRadiusMeters { get; init; } = 12f;
    public float LeashRadiusMeters { get; init; } = RuntimeConfig.NormalLeashRadiusMeters;
    public long ExperienceReward { get; init; } = 30;
    public int SpawnCost { get; init; } = 1;
    public float RetreatThreshold { get; init; }
    public bool CanFlee { get; init; }
    public bool HasBasicAttack { get; init; } = true;
    public int CastGapMs { get; init; } = 200;
    public bool IsImmuneToStun { get; init; }
    public bool IsImmuneToFreeze { get; init; }
    public MonsterAiBehavior AiBehavior { get; init; } = MonsterAiBehavior.Aggressive;
    public IReadOnlyList<string> SkillIds { get; init; } = [];
    public IReadOnlyList<MonsterSkillEntry> SkillEntries { get; init; } = [];
    public IReadOnlyList<float> PhaseThresholds { get; init; } = [];
    public IReadOnlyList<string> Tags { get; init; } = [];
    public IReadOnlyList<string> DropTableIds { get; init; } = [];

    public MonsterLeashMode GetEffectiveLeashMode()
        => Kind == CombatantKind.Boss ? MonsterLeashMode.ArenaBound : MonsterLeashMode.HomeRadius;
}

public enum AiIntentKind
{
    MoveIntent,
    CastIntent,
    BasicAttackIntent,
    LeashResetIntent,
    StateTransitionIntent
}

public sealed record AiIntent(
    Guid MonsterId,
    AiIntentKind Kind,
    Vector2 TargetPosition,
    Guid? TargetEntityId = null,
    MonsterSkillEntry? Skill = null,
    MonsterAiState? FromState = null,
    MonsterAiState? ToState = null);

/// <summary>
/// Per-monster entity combining Combatant stats, AI blackboard, threat table, and state machine (`15` §2–§4).
/// </summary>
public sealed class MonsterEntity
{
    private readonly Dictionary<string, double> _skillCooldownReadyAt = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, float> _threatTable = new();
    private readonly Vector2[] _returnBreadcrumbs = new Vector2[8];
    private int _breadcrumbCount;

    public required Combatant Combatant { get; init; }
    public required MonsterData Template { get; init; }
    public Vector2 SpawnPosition { get; set; }
    public MonsterAiState State { get; set; } = MonsterAiState.Idle;
    public Guid? CurrentTargetId { get; set; }
    public double StateRemainingSeconds { get; set; }
    public bool IsReturningToSpawn => State == MonsterAiState.Returning;
    public double ReAggroCooldownUntilSeconds { get; set; } = -1.0;
    public float OutOfRangeSeconds { get; set; }
    public float NoLosSeconds { get; set; }
    public float ChaseStuckSeconds { get; set; }
    public float ChaseBestDist { get; set; } = float.PositiveInfinity;
    public Vector2 ChaseLastGoal { get; set; }
    public bool HasChaseLastGoal { get; set; }
    public float ReturnElapsedSeconds { get; set; }
    public float ReturnStuckSeconds { get; set; }
    public float ReturnBestDist { get; set; } = float.PositiveInfinity;
    public Vector2 ReturnLastTarget { get; set; }
    public bool HasReturnLastTarget { get; set; }
    public int EntityIndex { get; init; }
    public MonsterSkillEntry? PendingSkill { get; set; }
    public List<string> AppliedModIds { get; } = [];
    public double DeadAtSeconds { get; set; } = -1.0;
    public MonsterRarity Rarity { get; set; } = MonsterRarity.Normal;
    public RareAffixRollResult? RarePack { get; set; }
    public float RewardExperienceMultiplier { get; set; } = 1.0f;
    public float RewardLootMultiplier { get; set; } = 1.0f;

    public const float DefaultLineWidthMeters = 1.6f;
    public const float DefaultConeArcDegrees = 70f;

    /// <summary>Target ground position snapshotted when the current windup started.</summary>
    public Vector2 CommittedTargetPos { get; set; }

    /// <summary>Caster position snapshotted when the current windup started (Cone/Line anchor).</summary>
    public Vector2 CommittedOrigin { get; set; }

    /// <summary>Unit aim direction snapshotted when the current windup started.</summary>
    public Vector2 CommittedDirection { get; set; } = Vector2.UnitX;

    public TelegraphShape TelegraphShape { get; set; } = TelegraphShape.Circle;

    /// <summary>Circle: hit reach around the caster. Cone/Line: length from the committed origin.</summary>
    public float TelegraphRadius { get; set; }

    /// <summary>Line: full width in meters. Cone: full arc in degrees. Circle: 0.</summary>
    public float TelegraphWidth { get; set; }

    public float TelegraphTotalSeconds { get; set; }

    public bool HasDirectionalTelegraph => TelegraphShape != TelegraphShape.Circle;

    /// <summary>Skill whose geometry is currently committed (null before the first windup).</summary>
    public MonsterSkillEntry? CommittedSkill { get; private set; }

    /// <summary>Snapshots the telegraph ground geometry on entering Windup so the resolution cannot track the target.</summary>
    public void CommitTelegraph(MonsterSkillEntry skill, Vector2 targetPos)
    {
        CommittedSkill = skill;
        var origin = Combatant.Position;
        var toTarget = targetPos - origin;
        CommittedOrigin = origin;
        CommittedTargetPos = targetPos;
        CommittedDirection = toTarget.LengthSquared() > 0.0001f ? Vector2.Normalize(toTarget) : Vector2.UnitX;
        TelegraphShape = skill.Shape;
        TelegraphTotalSeconds = MathF.Max(0.01f, skill.WindupMs / 1000f);
        switch (skill.Shape)
        {
            case TelegraphShape.Line:
                TelegraphRadius = skill.TelegraphRadiusMeters > 0f ? skill.TelegraphRadiusMeters : skill.MaxRangeMeters + 1.0f;
                TelegraphWidth = skill.TelegraphWidth > 0f ? skill.TelegraphWidth : DefaultLineWidthMeters;
                break;
            case TelegraphShape.Cone:
                TelegraphRadius = skill.TelegraphRadiusMeters > 0f ? skill.TelegraphRadiusMeters : skill.MaxRangeMeters + 0.6f;
                TelegraphWidth = Math.Clamp(skill.TelegraphWidth > 0f ? skill.TelegraphWidth : DefaultConeArcDegrees, 5f, 360f);
                break;
            default:
                TelegraphRadius = EnemyAiSystem.ComputeHitReachMeters(skill);
                TelegraphWidth = 0f;
                break;
        }
    }

    /// <summary>
    /// Evaluates whether <paramref name="point"/> lies inside the committed telegraph. Circle is measured from the
    /// caster's current position (responsive legacy reach); Cone/Line use the geometry committed at windup start.
    /// </summary>
    public bool IsInsideCommittedTelegraph(Vector2 point)
    {
        switch (TelegraphShape)
        {
            case TelegraphShape.Line:
            {
                var rel = point - CommittedOrigin;
                float along = Vector2.Dot(rel, CommittedDirection);
                if (along < -0.5f || along > TelegraphRadius) return false;
                float perp = MathF.Abs(CommittedDirection.X * rel.Y - CommittedDirection.Y * rel.X);
                return perp <= TelegraphWidth * 0.5f;
            }
            case TelegraphShape.Cone:
            {
                var rel = point - CommittedOrigin;
                float dist = rel.Length();
                if (dist > TelegraphRadius) return false;
                if (dist <= 0.5f) return true;
                float cos = Vector2.Dot(rel / dist, CommittedDirection);
                float halfArcRad = TelegraphWidth * 0.5f * (MathF.PI / 180f);
                return cos >= MathF.Cos(halfArcRad);
            }
            default:
                return Vector2.Distance(Combatant.Position, point) <= TelegraphRadius;
        }
    }

    public IReadOnlyDictionary<Guid, float> ThreatTable => _threatTable;

    public static MonsterEntity CreateScaled(
        MonsterData template,
        int level,
        Vector2 spawnPos,
        int entityIndex,
        IReadOnlyList<Modifier>? mapModifiers = null,
        IReadOnlyList<MonsterModData>? eliteMods = null,
        MonsterRarity? rarityOverride = null,
        RareAffixRollResult? rarePack = null)
    {
        var rarity = rarityOverride ?? (template.Kind == CombatantKind.Boss ? MonsterRarity.Boss : template.Kind == CombatantKind.EliteMonster ? MonsterRarity.Rare : MonsterRarity.Normal);
        float hpScale = ComputeLevelHpScale(level, template.Kind);
        float dmgScale = ComputeLevelDmgScale(level);
        if (template.Kind == CombatantKind.NormalMonster && rarity == MonsterRarity.Magic) hpScale *= RuntimeConfig.MagicMonsterHpMultiplier;
        if (template.Kind == CombatantKind.NormalMonster && rarity == MonsterRarity.Rare) hpScale *= RuntimeConfig.RareMonsterHpMultiplier;

        var combatant = new Combatant(template.Name, template.Kind, level)
        {
            ContentId = template.Id,
            BaseHealthOverride = template.MaxHealth * hpScale,
            BaseManaOverride = 100f,
            BaseMoveSpeed = template.MoveSpeedMeters,
            Position = spawnPos
        };

        if (template.BaseResistances.Count > 0)
        {
            combatant.SetBaseResistances(template.BaseResistances);
        }

        var innate = new List<Modifier>
        {
            new()
            {
                Id = $"{template.Id}_DMG_SCALE",
                Type = ModifierType.DamageMultiplier,
                Mode = ModifierMode.More,
                AppliesTo = "All",
                Value = dmgScale - 1f
            }
        };

        if (mapModifiers != null)
        {
            innate.AddRange(mapModifiers);
        }

        var appliedIds = new List<string>();
        if (template.Kind == CombatantKind.NormalMonster && rarity is MonsterRarity.Magic or MonsterRarity.Rare)
            innate[0] = innate[0] with { Value = innate[0].Value + (rarity == MonsterRarity.Magic ? RuntimeConfig.MagicMonsterDamageMultiplier : RuntimeConfig.RareMonsterDamageMultiplier) - 1f };
        if (eliteMods != null)
        {
            foreach (var mm in eliteMods)
            {
                appliedIds.Add(mm.Id);
                innate.AddRange(mm.Modifiers);
                if (mm.Scope == MonsterModScope.ControlImmune)
                {
                    combatant.SetStatusModifiers(mm.Modifiers);
                }
            }
        }

        if (rarePack != null)
        {
            innate.AddRange(rarePack.Pack.PackAuraModifiers);
            foreach (var mm in rarePack.SelectedMods.Where(mm => !appliedIds.Contains(mm.Id, StringComparer.Ordinal)))
            {
                appliedIds.Add(mm.Id);
                innate.AddRange(mm.Modifiers);
                if (mm.Scope == MonsterModScope.ControlImmune) combatant.SetStatusModifiers(mm.Modifiers);
            }
        }

        float modRewardBonus = (eliteMods ?? []).Concat(rarePack?.SelectedMods ?? []).DistinctBy(m => m.Id).Sum(m => MathF.Max(0f, m.RewardBonusMultiplier));

        combatant.SetInnateModifiers(innate);
        combatant.RestoreFullResources();

        var entity = new MonsterEntity
        {
            Combatant = combatant,
            Template = template,
            SpawnPosition = spawnPos,
            EntityIndex = entityIndex
            ,Rarity = template.Kind == CombatantKind.EliteMonster ? MonsterRarity.Rare : rarity
            ,RarePack = rarePack
            ,RewardExperienceMultiplier = (template.Kind == CombatantKind.EliteMonster ? 2.25f : rarity == MonsterRarity.Magic ? RuntimeConfig.MagicMonsterXpMultiplier : rarity == MonsterRarity.Rare ? RuntimeConfig.RareMonsterXpMultiplier : 1f) * (1f + modRewardBonus)
            ,RewardLootMultiplier = (template.Kind == CombatantKind.EliteMonster ? 2f : rarity == MonsterRarity.Magic ? RuntimeConfig.MagicMonsterLootMultiplier : rarity == MonsterRarity.Rare ? RuntimeConfig.RareMonsterLootMultiplier : 1f) * (1f + modRewardBonus)
        };
        entity.AppliedModIds.AddRange(appliedIds);
        return entity;
    }

    /// <summary>`19` §3.3 HP scaling keeping TTK balanced at lv 1/10/40/80.</summary>
    public static float ComputeLevelHpScale(int level, CombatantKind kind)
    {
        float baseScale = 1f + Math.Max(0, level - 1) * 0.14f + MathF.Pow(Math.Max(0, level - 1), 1.35f) * 0.04f;
        return kind switch
        {
            CombatantKind.EliteMonster => baseScale * 1.35f,
            CombatantKind.Boss => Math.Max(1f, 1f + (level - 1) * 0.06f),
            _ => baseScale
        };
    }

    public static float ComputeLevelDmgScale(int level)
        => 1f + Math.Max(0, level - 1) * 0.06f;

    public void RegisterThreat(Guid attackerId, float amount, double nowSeconds)
    {
        if (State == MonsterAiState.Dead || State == MonsterAiState.Returning || Combatant.IsImmuneToDamage) return;
        _threatTable.TryGetValue(attackerId, out float existing);
        _threatTable[attackerId] = existing + MathF.Max(1f, amount);
        CurrentTargetId ??= attackerId;
        OutOfRangeSeconds = 0f;
        NoLosSeconds = 0f;
        ChaseStuckSeconds = 0f;
        ChaseBestDist = float.PositiveInfinity;
        HasChaseLastGoal = false;
        ReAggroCooldownUntilSeconds = -1.0;

        if (State == MonsterAiState.Idle)
        {
            State = MonsterAiState.Chase;
            Combatant.MarkCombatAction(nowSeconds);
        }
    }

    public void RecordBreadcrumb(Vector2 pos)
    {
        if (_breadcrumbCount > 0 && Vector2.DistanceSquared(_returnBreadcrumbs[_breadcrumbCount - 1], pos) < 16.0f)
            return;
        if (_breadcrumbCount == _returnBreadcrumbs.Length)
        {
            for (int i = 1; i < _returnBreadcrumbs.Length; i++)
                _returnBreadcrumbs[i - 1] = _returnBreadcrumbs[i];
            _breadcrumbCount--;
        }
        _returnBreadcrumbs[_breadcrumbCount++] = pos;
    }

    public bool TryPeekBreadcrumb(out Vector2 pos)
    {
        if (_breadcrumbCount > 0)
        {
            pos = _returnBreadcrumbs[_breadcrumbCount - 1];
            return true;
        }
        pos = default;
        return false;
    }

    public void PopBreadcrumb()
    {
        if (_breadcrumbCount > 0) _breadcrumbCount--;
    }

    public void ClearBreadcrumbs() => _breadcrumbCount = 0;

    public void AddThreat(Guid targetId, float amount)
    {
        if (targetId == Guid.Empty || amount <= 0f) return;
        _threatTable[targetId] = _threatTable.GetValueOrDefault(targetId, 0f) + amount;
    }

    public void RemoveThreat(Guid targetId) => _threatTable.Remove(targetId);

    public void DecayThreat(float dt)
    {
        if (_threatTable.Count == 0) return;
        float factor = MathF.Pow(0.9f, dt);
        var keys = _threatTable.Keys.ToList();
        foreach (var k in keys)
        {
            float v = _threatTable[k] * factor;
            if (v < 0.05f) _threatTable.Remove(k);
            else _threatTable[k] = v;
        }
    }

    public bool IsSkillReady(string skillId, double nowSeconds)
        => !_skillCooldownReadyAt.TryGetValue(skillId, out double readyAt) || nowSeconds >= readyAt;

    public float GetSkillCooldownRemaining(string skillId, double nowSeconds)
        => _skillCooldownReadyAt.TryGetValue(skillId, out double readyAt) ? MathF.Max(0f, (float)(readyAt - nowSeconds)) : 0f;

    public void PutSkillOnCooldown(string skillId, float cooldownSeconds, double nowSeconds)
        => _skillCooldownReadyAt[skillId] = nowSeconds + cooldownSeconds;

    public void ResetCooldownsAndThreat()
    {
        _skillCooldownReadyAt.Clear();
        _threatTable.Clear();
        CurrentTargetId = null;
        PendingSkill = null;
        OutOfRangeSeconds = 0f;
        NoLosSeconds = 0f;
        ChaseStuckSeconds = 0f;
        ChaseBestDist = float.PositiveInfinity;
        HasChaseLastGoal = false;
        ReturnElapsedSeconds = 0f;
        ReturnStuckSeconds = 0f;
        ReturnBestDist = float.PositiveInfinity;
        HasReturnLastTarget = false;
        ClearBreadcrumbs();
    }
}

/// <summary>
/// Rolls distinct MonsterMod entries for Elite monsters without duplicates (`15` §6.2, Test A15).
/// </summary>
public static class MonsterModRoller
{
    public static List<MonsterModData> RollForElite(
        IReadOnlyList<MonsterModData> pool,
        SeededRng rng,
        int count = 2,
        IReadOnlyList<string>? monsterTags = null,
        int areaLevel = 1)
    {
        if (pool.Count == 0 || count <= 0) return [];
        var eligible = pool
            .Where(m => m.MinAreaLevel <= areaLevel &&
                        (m.AllowedTags.Count == 0 || monsterTags == null || monsterTags.Count == 0 ||
                         m.AllowedTags.Any(t => monsterTags.Contains(t, StringComparer.OrdinalIgnoreCase))))
            .ToList();
        var available = eligible.Count > 0 ? eligible : pool.ToList();
        var picked = new List<MonsterModData>(count);

        for (int i = 0; i < count && available.Count > 0; i++)
        {
            var nonExcluded = available
                .Where(cand => picked.All(p =>
                    !p.ExcludedModIds.Contains(cand.Id, StringComparer.OrdinalIgnoreCase) &&
                    !cand.ExcludedModIds.Contains(p.Id, StringComparer.OrdinalIgnoreCase)))
                .ToList();
            if (nonExcluded.Count == 0) break;

            int totalWeight = nonExcluded.Sum(m => Math.Max(1, m.Weight));
            int roll = rng.NextInt(0, totalWeight);
            int acc = 0;
            MonsterModData chosen = nonExcluded[^1];
            for (int j = 0; j < nonExcluded.Count; j++)
            {
                acc += Math.Max(1, nonExcluded[j].Weight);
                if (roll < acc)
                {
                    chosen = nonExcluded[j];
                    break;
                }
            }
            picked.Add(chosen);
            available.Remove(chosen);
        }

        return picked;
    }
}

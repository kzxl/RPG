using System.Numerics;
using Rpg.Core.Combat;
using Rpg.Core.Common;
using Rpg.Core.Events;
using Rpg.Core.Stats;

namespace Rpg.Core.AI;

/// <summary>
/// Pure-C# 60 Hz Enemy AI finite state machine (`15` §2–§8, Tests A1–A15).
/// </summary>
public sealed partial class EnemyAiSystem
{
    public const float ClosePerceptionRadiusMeters = 30.0f;
    public const string BasicMeleeSkillId = "BASIC_MELEE";
    public const float BasicMeleeRangeMeters = 1.6f;
    public const float BasicAttackIntervalScale = 1.5f;
    public const float MinMonsterSeparationMeters = 0.9f;
    public const float SeparationPushMetersPerSecond = 3.0f;

    public static float ComputeHitReachMeters(MonsterSkillEntry skill)
        => skill.MaxRangeMeters + (skill.MaxRangeMeters <= 3.5f ? 0.6f : 1.5f);

    public static float BasicAttackIntervalSeconds(MonsterData template)
        => BasicAttackIntervalScale / MathF.Max(0.2f, template.AttackSpeed);

    public List<AiIntent> Tick(
        float dt,
        GameClock clock,
        Combatant player,
        IReadOnlyList<MonsterEntity> monsters,
        SeededRng rng,
        EventBus events,
        Func<Vector2, Vector2, bool>? hasLineOfSight = null,
        BossController? bossController = null)
    {
        var intents = new List<AiIntent>();
        long tick = clock.TickCount;

        foreach (var monster in monsters)
        {
            if (monster.State == MonsterAiState.Dead || !monster.Combatant.IsAlive)
            {
                if (monster.State != MonsterAiState.Dead)
                {
                    var prev = monster.State;
                    monster.State = MonsterAiState.Dead;
                    monster.DeadAtSeconds = clock.ElapsedSeconds;
                    if (monster.Template.Kind == CombatantKind.Boss)
                    {
                        bossController?.Tick(monster, dt, events);
                    }
                    intents.Add(new AiIntent(monster.Combatant.Id, AiIntentKind.StateTransitionIntent, monster.Combatant.Position, FromState: prev, ToState: MonsterAiState.Dead));
                }
                continue;
            }

            // Crowd-control interruption (`15` §3.1: AI cannot self-cancel Windup, only Stun/Freeze interrupts)
            if (monster.Combatant.IsStunned || monster.Combatant.IsFrozen)
            {
                if (monster.State != MonsterAiState.Stunned)
                {
                    var prev = monster.State;
                    monster.State = MonsterAiState.Stunned;
                    monster.PendingSkill = null;
                    monster.StateRemainingSeconds = 0.5;
                    intents.Add(new AiIntent(monster.Combatant.Id, AiIntentKind.StateTransitionIntent, monster.Combatant.Position, FromState: prev, ToState: MonsterAiState.Stunned));
                }
                continue;
            }

            if (monster.State == MonsterAiState.Stunned)
            {
                TransitionState(monster, MonsterAiState.Chase, intents);
            }

            monster.DecayThreat(dt);

            float distToSpawn = Vector2.Distance(monster.Combatant.Position, monster.SpawnPosition);
            float distToPlayer = Vector2.Distance(monster.Combatant.Position, player.Position);

            // Leash check (> 30m returns to spawn and heals to full) (`15` §4.1, Test A2)
            if (monster.State != MonsterAiState.Idle &&
                !monster.IsReturningToSpawn &&
                distToSpawn > monster.Template.LeashRadiusMeters)
            {
                monster.IsReturningToSpawn = true;
                monster.PendingSkill = null;
                TransitionState(monster, MonsterAiState.Chase, intents);
            }

            if (monster.IsReturningToSpawn)
            {
                var dir = monster.SpawnPosition - monster.Combatant.Position;
                float len = dir.Length();
                float step = monster.Combatant.Derived.MaxHealth > 0 ? monster.Template.MoveSpeedMeters * 1.4f * dt : 0f;
                if (len <= MathF.Max(0.5f, step))
                {
                    monster.Combatant.Position = monster.SpawnPosition;
                    monster.Combatant.RestoreFullResources();
                    monster.ResetCooldownsAndThreat();
                    TransitionState(monster, MonsterAiState.Idle, intents);
                    intents.Add(new AiIntent(monster.Combatant.Id, AiIntentKind.LeashResetIntent, monster.SpawnPosition));
                }
                else
                {
                    monster.Combatant.Position += Vector2.Normalize(dir) * step;
                    intents.Add(new AiIntent(monster.Combatant.Id, AiIntentKind.MoveIntent, monster.SpawnPosition));
                }
                continue;
            }

            if (monster.Template.Kind == CombatantKind.Boss && bossController != null && monster.State != MonsterAiState.Idle)
            {
                bossController.Tick(monster, dt, events);
            }

            switch (monster.State)
            {
                case MonsterAiState.Idle:
                    // Staggered perception (`15` §2.2, Test A13): within 30m every tick, beyond 30m every 10 ticks
                    bool shouldCheckPerception = distToPlayer <= ClosePerceptionRadiusMeters || (tick + monster.EntityIndex) % 10 == 0;
                    if (shouldCheckPerception &&
                        player.IsAlive &&
                        !player.IsImmuneToDamage &&
                        distToPlayer <= monster.Template.AggroRadiusMeters &&
                        (hasLineOfSight == null || hasLineOfSight(monster.Combatant.Position, player.Position)))
                    {
                        monster.RegisterThreat(player.Id, 10f, clock.ElapsedSeconds);
                        if (monster.Template.Kind == CombatantKind.Boss)
                        {
                            bossController?.OnBossAggro(monster, events);
                        }
                        intents.Add(new AiIntent(monster.Combatant.Id, AiIntentKind.StateTransitionIntent, monster.Combatant.Position, player.Id, FromState: MonsterAiState.Idle, ToState: MonsterAiState.Chase));
                    }
                    break;

                case MonsterAiState.Chase:
                    if (!player.IsAlive || player.IsImmuneToDamage)
                    {
                        monster.ResetCooldownsAndThreat();
                        TransitionState(monster, MonsterAiState.Idle, intents);
                        break;
                    }

                    // Retreat check before re-engaging (`15` §3)
                    float hpRatio = monster.Combatant.MaxHealth > 0f ? monster.Combatant.Health / monster.Combatant.MaxHealth : 1f;
                    if (monster.Template.CanFlee && hpRatio < monster.Template.RetreatThreshold)
                    {
                        monster.StateRemainingSeconds = 1.5;
                        TransitionState(monster, MonsterAiState.Retreat, intents);
                        break;
                    }

                    var selectedSkill = SelectSkill(monster, player, distToPlayer, clock.ElapsedSeconds, rng, bossController?.CurrentPhase ?? 1);
                    if (selectedSkill != null)
                    {
                        monster.PendingSkill = selectedSkill;
                        monster.StateRemainingSeconds = Math.Max(0.01f, selectedSkill.WindupMs / 1000f);
                        TransitionState(monster, MonsterAiState.Windup, intents);
                    }
                    else if (distToPlayer <= BasicMeleeRangeMeters && monster.Template.HasBasicAttack)
                    {
                        if (!monster.IsSkillReady(BasicMeleeSkillId, clock.ElapsedSeconds)) break;
                        var basicSkill = new MonsterSkillEntry
                        {
                            SkillId = BasicMeleeSkillId,
                            MaxRangeMeters = 1.8f,
                            WindupMs = 400,
                            RecoveryMs = Math.Max(350, monster.Template.CastGapMs),
                            CooldownSeconds = BasicAttackIntervalSeconds(monster.Template),
                            DamageScale = 1.0f,
                            DamageType = DamageType.Physical
                        };
                        monster.PendingSkill = basicSkill;
                        monster.StateRemainingSeconds = basicSkill.WindupMs / 1000f;
                        TransitionState(monster, MonsterAiState.Windup, intents);
                    }
                    else
                    {
                        var toPlayer = player.Position - monster.Combatant.Position;
                        if (toPlayer.LengthSquared() > 0.001f)
                        {
                            float moveStep = monster.Template.MoveSpeedMeters * dt;
                            monster.Combatant.Position += Vector2.Normalize(toPlayer) * MathF.Min(moveStep, toPlayer.Length());
                            intents.Add(new AiIntent(monster.Combatant.Id, AiIntentKind.MoveIntent, player.Position, player.Id));
                        }
                    }
                    break;

                case MonsterAiState.Windup:
                    monster.StateRemainingSeconds -= dt;
                    if (monster.StateRemainingSeconds <= 0.0)
                    {
                        TransitionState(monster, MonsterAiState.Casting, intents);
                        // Casting fires exactly once on transition (`15` §3.1)
                        var castSkill = monster.PendingSkill;
                        if (castSkill != null && player.IsAlive && !player.IsImmuneToDamage)
                        {
                            monster.PutSkillOnCooldown(castSkill.SkillId, castSkill.CooldownSeconds, clock.ElapsedSeconds);
                            if (castSkill.SkillId != BasicMeleeSkillId)
                            {
                                monster.PutSkillOnCooldown(BasicMeleeSkillId, BasicAttackIntervalSeconds(monster.Template), clock.ElapsedSeconds);
                            }

                            bool isSelfOrSupport = castSkill.DamageScale <= 0f;
                            bool inReach = distToPlayer <= ComputeHitReachMeters(castSkill);
                            bool hasLos = hasLineOfSight == null || hasLineOfSight(monster.Combatant.Position, player.Position);
                            if (isSelfOrSupport || (inReach && hasLos))
                            {
                                intents.Add(new AiIntent(monster.Combatant.Id, AiIntentKind.CastIntent, player.Position, player.Id, castSkill));
                            }
                        }
                        monster.StateRemainingSeconds = Math.Max(0.2, (castSkill?.RecoveryMs ?? monster.Template.CastGapMs) / 1000.0);
                        monster.PendingSkill = null;
                        TransitionState(monster, MonsterAiState.Recovery, intents);
                    }
                    break;

                case MonsterAiState.Recovery:
                    monster.StateRemainingSeconds -= dt;
                    if (monster.StateRemainingSeconds <= 0.0)
                    {
                        float postRatio = monster.Combatant.MaxHealth > 0f ? monster.Combatant.Health / monster.Combatant.MaxHealth : 1f;
                        var nextState = (monster.Template.CanFlee && postRatio < monster.Template.RetreatThreshold)
                            ? MonsterAiState.Retreat
                            : MonsterAiState.Chase;
                        if (nextState == MonsterAiState.Retreat) monster.StateRemainingSeconds = 1.2;
                        TransitionState(monster, nextState, intents);
                    }
                    break;

                case MonsterAiState.Retreat:
                    monster.StateRemainingSeconds -= dt;
                    var awayDir = monster.Combatant.Position - player.Position;
                    if (awayDir.LengthSquared() > 0.001f)
                    {
                        monster.Combatant.Position += Vector2.Normalize(awayDir) * monster.Template.MoveSpeedMeters * dt;
                        intents.Add(new AiIntent(monster.Combatant.Id, AiIntentKind.MoveIntent, monster.Combatant.Position, player.Id));
                    }
                    if (monster.StateRemainingSeconds <= 0.0)
                    {
                        TransitionState(monster, MonsterAiState.Chase, intents);
                    }
                    break;
            }
        }

        SeparateEngagedMonsters(monsters, dt);
        return intents;
    }

    private static void SeparateEngagedMonsters(IReadOnlyList<MonsterEntity> monsters, float dt)
    {
        float maxPush = SeparationPushMetersPerSecond * dt;
        for (int i = 0; i < monsters.Count; i++)
        {
            var a = monsters[i];
            if (!a.Combatant.IsAlive || a.Template.Kind == CombatantKind.Boss) continue;
            for (int j = i + 1; j < monsters.Count; j++)
            {
                var b = monsters[j];
                if (!b.Combatant.IsAlive || b.Template.Kind == CombatantKind.Boss) continue;
                if (a.State == MonsterAiState.Idle && b.State == MonsterAiState.Idle) continue;

                var delta = b.Combatant.Position - a.Combatant.Position;
                float distSq = delta.LengthSquared();
                if (distSq >= MinMonsterSeparationMeters * MinMonsterSeparationMeters) continue;

                float dist = MathF.Sqrt(distSq);
                Vector2 dir;
                if (dist > 0.0001f)
                {
                    dir = delta / dist;
                }
                else
                {
                    float ang = (a.EntityIndex * 2.399963f) - (b.EntityIndex * 1.1f);
                    dir = new Vector2(MathF.Cos(ang), MathF.Sin(ang));
                }

                float push = MathF.Min(maxPush, (MinMonsterSeparationMeters - dist) * 0.5f);
                a.Combatant.Position -= dir * push;
                b.Combatant.Position += dir * push;
            }
        }
    }

    private static MonsterSkillEntry? SelectSkill(
        MonsterEntity monster,
        Combatant target,
        float distance,
        double nowSeconds,
        SeededRng rng,
        int bossPhase)
    {
        if (monster.Template.SkillEntries.Count == 0) return null;

        float targetHpRatio = target.MaxHealth > 0f ? target.Health / target.MaxHealth : 1f;
        MonsterSkillEntry? best = null;
        float bestScore = -1f;

        foreach (var entry in monster.Template.SkillEntries)
        {
            if (entry.UnlockPhase > bossPhase) continue;
            if (!monster.IsSkillReady(entry.SkillId, nowSeconds)) continue;
            if (distance < entry.MinRangeMeters || distance > entry.MaxRangeMeters) continue;
            if (targetHpRatio > entry.ExecuteTargetHpBelow) continue;

            float span = MathF.Max(0.5f, (entry.MaxRangeMeters - entry.MinRangeMeters) * 0.5f);
            float rangeFit = Math.Clamp(1.0f - MathF.Abs(distance - entry.IdealRangeMeters) / span, 0.1f, 1.0f);
            float hpFit = entry.ExecuteTargetHpBelow < 0.99f ? 1.5f : 1.0f;
            float score = entry.Weight * rangeFit * hpFit * (1.0f + rng.NextFloat() * 0.01f);

            if (score > bestScore)
            {
                bestScore = score;
                best = entry;
            }
        }

        return best;
    }

    private static void TransitionState(MonsterEntity m, MonsterAiState to, List<AiIntent> intents)
    {
        var from = m.State;
        if (from == to) return;
        m.State = to;
        intents.Add(new AiIntent(m.Combatant.Id, AiIntentKind.StateTransitionIntent, m.Combatant.Position, m.CurrentTargetId, FromState: from, ToState: to));
    }
}

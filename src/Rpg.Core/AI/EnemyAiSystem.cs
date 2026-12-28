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

    /// <summary>Records threat from <paramref name="targetId"/> onto <paramref name="monster"/> (ignores non-positive values).</summary>
    public static void RecordThreat(MonsterEntity monster, Guid targetId, float amount)
        => monster.AddThreat(targetId, amount);

    /// <summary>Prunes dead/missing targets from a monster's threat table and selects the highest-threat alive target (proximity tie-break).</summary>
    public static Combatant SelectThreatTarget(MonsterEntity monster, IReadOnlyList<Combatant> candidates, Combatant fallback)
    {
        var aliveIds = new HashSet<Guid>();
        foreach (var c in candidates)
        {
            if (c.IsAlive && !c.IsImmuneToDamage) aliveIds.Add(c.Id);
        }

        if (monster.ThreatTable.Count > 0)
        {
            foreach (var stale in monster.ThreatTable.Keys.Where(id => !aliveIds.Contains(id)).ToList())
            {
                monster.RemoveThreat(stale);
            }
        }

        Combatant? best = null;
        float bestThreat = -1f;
        float bestDistSq = float.MaxValue;
        foreach (var c in candidates)
        {
            if (!c.IsAlive || c.IsImmuneToDamage) continue;
            float threat = monster.ThreatTable.GetValueOrDefault(c.Id, 0f);
            float distSq = Vector2.DistanceSquared(monster.Combatant.Position, c.Position);
            if (threat > bestThreat + 0.001f || (MathF.Abs(threat - bestThreat) <= 0.001f && distSq < bestDistSq))
            {
                best = c;
                bestThreat = threat;
                bestDistSq = distSq;
            }
        }

        return best ?? fallback;
    }

    /// <summary>Multi-occupant overload selecting each monster's target via threat table with proximity tie-break.</summary>
    public List<AiIntent> Tick(
        float dt,
        GameClock clock,
        IReadOnlyList<Combatant> targets,
        IReadOnlyList<MonsterEntity> monsters,
        SeededRng rng,
        EventBus events,
        Func<Vector2, Vector2, bool>? hasLineOfSight = null,
        BossController? bossController = null,
        Func<Vector2, Vector2, Vector2>? resolveMove = null,
        Func<Vector2, float, Vector2>? findNearestWalkable = null,
        Func<Vector2, bool>? isInsideBossArena = null)
    {
        if (targets.Count == 0) return [];
        Combatant fallback = targets[0];
        var combined = new List<AiIntent>();
        var single = new MonsterEntity[1];
        foreach (var m in monsters)
        {
            var chosen = SelectThreatTarget(m, targets, fallback);
            single[0] = m;
            combined.AddRange(Tick(dt, clock, chosen, single, rng, events, hasLineOfSight, bossController, resolveMove, findNearestWalkable, isInsideBossArena));
        }
        return combined;
    }

    public List<AiIntent> Tick(
        float dt,
        GameClock clock,
        Combatant player,
        IReadOnlyList<MonsterEntity> monsters,
        SeededRng rng,
        EventBus events,
        Func<Vector2, Vector2, bool>? hasLineOfSight = null,
        BossController? bossController = null,
        Func<Vector2, Vector2, Vector2>? resolveMove = null,
        Func<Vector2, float, Vector2>? findNearestWalkable = null,
        Func<Vector2, bool>? isInsideBossArena = null)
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

            // Returning takes strict precedence over CC & damage (evade state).
            if (monster.State == MonsterAiState.Returning)
            {
                TickReturning(monster, dt, clock, hasLineOfSight, bossController, resolveMove, findNearestWalkable, intents);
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

            float distToSpawn = Vector2.Distance(monster.Combatant.Position, monster.SpawnPosition);
            float distToPlayer = Vector2.Distance(monster.Combatant.Position, player.Position);

            if (monster.State == MonsterAiState.Stunned)
            {
                bool shouldChase = player.IsAlive && !player.IsImmuneToDamage &&
                    (monster.ThreatTable.Count > 0 ||
                     (distToPlayer <= monster.Template.AggroRadiusMeters &&
                      (hasLineOfSight == null || hasLineOfSight(monster.Combatant.Position, player.Position))));
                TransitionState(monster, shouldChase ? MonsterAiState.Chase : MonsterAiState.Idle, intents);
            }

            monster.DecayThreat(dt);

            bool isElite = monster.Template.Kind == CombatantKind.EliteMonster || monster.Rarity == MonsterRarity.Rare;
            float leashRadius = monster.Template.LeashRadiusMeters > 0f
                ? monster.Template.LeashRadiusMeters
                : (isElite ? RuntimeConfig.EliteLeashRadiusMeters : RuntimeConfig.NormalLeashRadiusMeters);

            // Multi-trigger ARPG leash evaluation
            if (monster.State != MonsterAiState.Idle)
            {
                if (monster.Template.GetEffectiveLeashMode() == MonsterLeashMode.ArenaBound)
                {
                    if (isInsideBossArena != null && !isInsideBossArena(player.Position))
                    {
                        monster.OutOfRangeSeconds += dt;
                        if (monster.OutOfRangeSeconds >= RuntimeConfig.BossArenaResetSeconds)
                        {
                            EnterReturning(monster, intents);
                            continue;
                        }
                    }
                    else
                    {
                        monster.OutOfRangeSeconds = 0f;
                    }
                }
                else
                {
                    if (distToSpawn > leashRadius)
                    {
                        EnterReturning(monster, intents);
                        continue;
                    }

                    float maxChase = isElite ? RuntimeConfig.EliteMaxChaseDistanceMeters : RuntimeConfig.NormalMaxChaseDistanceMeters;
                    float maxSepSec = isElite ? RuntimeConfig.EliteDisengageSeconds : RuntimeConfig.NormalDisengageSeconds;
                    if (distToPlayer > maxChase)
                    {
                        monster.OutOfRangeSeconds += dt;
                        if (monster.OutOfRangeSeconds >= maxSepSec)
                        {
                            EnterReturning(monster, intents);
                            continue;
                        }
                    }
                    else
                    {
                        monster.OutOfRangeSeconds = 0f;
                    }

                    if (hasLineOfSight != null &&
                        distToSpawn > monster.Template.AggroRadiusMeters &&
                        !hasLineOfSight(monster.Combatant.Position, player.Position))
                    {
                        monster.NoLosSeconds += dt;
                        float maxNoLosSec = isElite ? RuntimeConfig.EliteNoLosLeashSeconds : RuntimeConfig.NormalNoLosLeashSeconds;
                        if (monster.NoLosSeconds >= maxNoLosSec)
                        {
                            EnterReturning(monster, intents);
                            continue;
                        }
                    }
                    else
                    {
                        monster.NoLosSeconds = 0f;
                    }
                }
            }

            if (monster.Template.Kind == CombatantKind.Boss && bossController != null && monster.State != MonsterAiState.Idle)
            {
                bossController.Tick(monster, dt, events);
            }

            switch (monster.State)
            {
                case MonsterAiState.Idle:
                    if (clock.ElapsedSeconds < monster.ReAggroCooldownUntilSeconds) break;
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
                        monster.CommitTelegraph(selectedSkill, player.Position);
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
                        monster.CommitTelegraph(basicSkill, player.Position);
                        monster.StateRemainingSeconds = basicSkill.WindupMs / 1000f;
                        TransitionState(monster, MonsterAiState.Windup, intents);
                    }
                    else
                    {
                        var toPlayer = player.Position - monster.Combatant.Position;
                        if (toPlayer.LengthSquared() > 0.001f)
                        {
                            var prevPos = monster.Combatant.Position;
                            monster.RecordBreadcrumb(prevPos);
                            float desiredStep = MathF.Min(monster.Template.MoveSpeedMeters * dt, toPlayer.Length());
                            var desiredPos = prevPos + Vector2.Normalize(toPlayer) * desiredStep;
                            var nextPos = resolveMove != null ? resolveMove(prevPos, desiredPos) : desiredPos;
                            monster.Combatant.Position = nextPos;
                            float actualMoved = Vector2.Distance(prevPos, nextPos);
                            float postDist = Vector2.Distance(nextPos, player.Position);
                            bool stalledOnObstacle = actualMoved < desiredStep * 0.25f;

                            if (!monster.HasChaseLastGoal || Vector2.DistanceSquared(player.Position, monster.ChaseLastGoal) > 0.25f * 0.25f)
                            {
                                monster.ChaseLastGoal = player.Position;
                                monster.HasChaseLastGoal = true;
                                monster.ChaseBestDist = postDist;
                                if (!stalledOnObstacle) monster.ChaseStuckSeconds = 0f;
                            }
                            else if (postDist < monster.ChaseBestDist - 0.05f)
                            {
                                monster.ChaseBestDist = postDist;
                                monster.ChaseStuckSeconds = 0f;
                            }
                            else if (distToPlayer > BasicMeleeRangeMeters)
                            {
                                monster.ChaseStuckSeconds += dt;
                                float orbitThreshold = MathF.Max(
                                    RuntimeConfig.MonsterChaseStuckSeconds,
                                    MathF.PI * (0.9f + RuntimeConfig.PlayerCollisionRadiusMeters) / MathF.Max(1.0f, monster.Template.MoveSpeedMeters));
                                float stuckThreshold = stalledOnObstacle ? RuntimeConfig.MonsterChaseStuckSeconds : orbitThreshold;
                                if (monster.ChaseStuckSeconds >= stuckThreshold)
                                {
                                    if (monster.Template.GetEffectiveLeashMode() == MonsterLeashMode.HomeRadius &&
                                        distToSpawn > monster.Template.AggroRadiusMeters * 0.5f)
                                    {
                                        EnterReturning(monster, intents);
                                        break;
                                    }
                                    if (!stalledOnObstacle)
                                    {
                                        monster.Combatant.Position = prevPos;
                                    }
                                }
                            }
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
                            // Committed ground geometry (`Circle` = responsive caster reach; `Cone`/`Line` = dodgeable snapshot).
                            if (!ReferenceEquals(monster.CommittedSkill, castSkill))
                                monster.CommitTelegraph(castSkill, player.Position);
                            bool inReach = monster.IsInsideCommittedTelegraph(player.Position);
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
                        var prevPos = monster.Combatant.Position;
                        var desiredPos = prevPos + Vector2.Normalize(awayDir) * monster.Template.MoveSpeedMeters * dt;
                        if (monster.Template.GetEffectiveLeashMode() == MonsterLeashMode.HomeRadius)
                        {
                            float clampRadius = MathF.Max(2f, leashRadius - 2.0f);
                            var fromSpawn = desiredPos - monster.SpawnPosition;
                            if (fromSpawn.LengthSquared() > clampRadius * clampRadius)
                            {
                                TransitionState(monster, MonsterAiState.Chase, intents);
                                break;
                            }
                        }
                        monster.Combatant.Position = resolveMove != null ? resolveMove(prevPos, desiredPos) : desiredPos;
                        intents.Add(new AiIntent(monster.Combatant.Id, AiIntentKind.MoveIntent, monster.Combatant.Position, player.Id));
                    }
                    if (monster.StateRemainingSeconds <= 0.0)
                    {
                        TransitionState(monster, MonsterAiState.Chase, intents);
                    }
                    break;
            }
        }

        SeparateEngagedMonsters(monsters, dt, resolveMove);
        return intents;
    }

    private static void EnterReturning(MonsterEntity monster, List<AiIntent> intents)
    {
        monster.PendingSkill = null;
        monster.ResetCooldownsAndThreat();
        monster.Combatant.IsImmuneToDamage = true;
        TransitionState(monster, MonsterAiState.Returning, intents);
    }

    private static void TickReturning(
        MonsterEntity monster,
        float dt,
        GameClock clock,
        Func<Vector2, Vector2, bool>? hasLineOfSight,
        BossController? bossController,
        Func<Vector2, Vector2, Vector2>? resolveMove,
        Func<Vector2, float, Vector2>? findNearestWalkable,
        List<AiIntent> intents)
    {
        monster.ReturnElapsedSeconds += dt;
        var pos = monster.Combatant.Position;

        Vector2 target;
        if (hasLineOfSight == null || hasLineOfSight(pos, monster.SpawnPosition))
        {
            monster.ClearBreadcrumbs();
            target = monster.SpawnPosition;
        }
        else
        {
            while (monster.TryPeekBreadcrumb(out var crumb) && Vector2.DistanceSquared(pos, crumb) <= 1.2f * 1.2f)
            {
                monster.PopBreadcrumb();
            }
            target = monster.TryPeekBreadcrumb(out var nextCrumb) ? nextCrumb : monster.SpawnPosition;
        }

        float returnSpeed = MathF.Max(
            RuntimeConfig.MonsterMinReturnSpeedMeters,
            monster.Template.MoveSpeedMeters * RuntimeConfig.MonsterReturnSpeedMultiplier);
        float step = returnSpeed * dt;

        if (Vector2.Distance(pos, monster.SpawnPosition) <= MathF.Max(0.55f, step))
        {
            CompleteReturn(monster, clock, bossController, findNearestWalkable, intents);
            return;
        }

        var toTarget = target - pos;
        float distToTarget = toTarget.Length();
        if (distToTarget > 0.001f)
        {
            if (!monster.HasReturnLastTarget || Vector2.DistanceSquared(target, monster.ReturnLastTarget) > 0.01f)
            {
                monster.ReturnLastTarget = target;
                monster.HasReturnLastTarget = true;
                monster.ReturnBestDist = distToTarget;
            }

            float desiredStep = MathF.Min(step, distToTarget);
            var dir = toTarget / distToTarget;
            var desiredPos = pos + dir * desiredStep;
            var nextPos = resolveMove != null ? resolveMove(pos, desiredPos) : desiredPos;
            float actualMoved = Vector2.Distance(pos, nextPos);

            if (actualMoved < desiredStep * 0.25f && resolveMove != null)
            {
                float side = monster.EntityIndex % 2 == 0 ? 1f : -1f;
                var perpA = new Vector2(-dir.Y * side, dir.X * side);
                var altA = resolveMove(pos, pos + perpA * desiredStep);
                if (Vector2.Distance(pos, altA) >= desiredStep * 0.25f)
                {
                    nextPos = altA;
                }
                else
                {
                    var perpB = new Vector2(dir.Y * side, -dir.X * side);
                    var altB = resolveMove(pos, pos + perpB * desiredStep);
                    if (Vector2.Distance(pos, altB) >= desiredStep * 0.25f)
                    {
                        nextPos = altB;
                    }
                }
            }

            float postDist = Vector2.Distance(nextPos, target);
            if (postDist < monster.ReturnBestDist - 0.05f)
            {
                monster.ReturnBestDist = postDist;
                monster.ReturnStuckSeconds = 0f;
            }
            else
            {
                monster.ReturnStuckSeconds += dt;
            }

            monster.Combatant.Position = nextPos;
            intents.Add(new AiIntent(monster.Combatant.Id, AiIntentKind.MoveIntent, target));
        }
        else
        {
            monster.ReturnStuckSeconds += dt;
        }

        if (monster.ReturnStuckSeconds >= RuntimeConfig.MonsterReturnStuckSnapSeconds ||
            monster.ReturnElapsedSeconds >= RuntimeConfig.MonsterReturnMaxSeconds)
        {
            CompleteReturn(monster, clock, bossController, findNearestWalkable, intents);
        }
    }

    private static void CompleteReturn(
        MonsterEntity monster,
        GameClock clock,
        BossController? bossController,
        Func<Vector2, float, Vector2>? findNearestWalkable,
        List<AiIntent> intents)
    {
        var homePos = findNearestWalkable != null
            ? findNearestWalkable(monster.SpawnPosition, 6f)
            : monster.SpawnPosition;
        monster.Combatant.Position = homePos;
        monster.Combatant.RestoreFullResources();
        monster.Combatant.IsImmuneToDamage = false;
        monster.ResetCooldownsAndThreat();
        monster.PendingSkill = null;
        if (monster.Template.Kind == CombatantKind.Boss && bossController != null)
        {
            bossController.ResetOnPlayerWipe(monster, homePos);
        }
        monster.ReAggroCooldownUntilSeconds = clock.ElapsedSeconds + RuntimeConfig.MonsterReAggroGraceSeconds;
        TransitionState(monster, MonsterAiState.Idle, intents);
        intents.Add(new AiIntent(monster.Combatant.Id, AiIntentKind.LeashResetIntent, homePos));
    }

    private static void SeparateEngagedMonsters(
        IReadOnlyList<MonsterEntity> monsters,
        float dt,
        Func<Vector2, Vector2, Vector2>? resolveMove)
    {
        float maxPush = SeparationPushMetersPerSecond * dt;
        for (int i = 0; i < monsters.Count; i++)
        {
            var a = monsters[i];
            if (!a.Combatant.IsAlive || a.Template.Kind == CombatantKind.Boss || a.State == MonsterAiState.Returning) continue;
            for (int j = i + 1; j < monsters.Count; j++)
            {
                var b = monsters[j];
                if (!b.Combatant.IsAlive || b.Template.Kind == CombatantKind.Boss || b.State == MonsterAiState.Returning) continue;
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
                var nextA = a.Combatant.Position - dir * push;
                var nextB = b.Combatant.Position + dir * push;
                a.Combatant.Position = resolveMove != null ? resolveMove(a.Combatant.Position, nextA) : nextA;
                b.Combatant.Position = resolveMove != null ? resolveMove(b.Combatant.Position, nextB) : nextB;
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

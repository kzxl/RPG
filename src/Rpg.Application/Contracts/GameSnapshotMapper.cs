using System.Numerics;
using Rpg.Application.Channels;
using Rpg.Application.Session;
using Rpg.Core.Common;
using Rpg.Core.Items;
using Rpg.Core.Progression;
using Rpg.Core.Stats;
using Rpg.Core.World;

namespace Rpg.Application.Contracts;

/// <summary>
/// Maps live `GameSessionController` state into JSON-safe DTO snapshots (`Vec2Dto`, Base64 tiles).
/// Must only be called from inside the owning `GameInstanceActor` single-writer loop.
/// </summary>
public static class GameSnapshotMapper
{
    public static Vec2Dto ToDto(Vector2 v) => new(v.X, v.Y);

    public static MapTerrainSnapshot BuildMapTerrain(
        GameSessionController session,
        string channelId = "",
        string channelName = "")
    {
        var map = session.WorldMap.CurrentArea;
        var inst = session.WorldMap.CurrentMapInstance;
        string areaId = map?.Id ?? "AR01";
        string areaName = map != null ? Loc.Key(map.Name) : areaId;
        string tileset = map?.Tileset ?? "fields";
        bool isTown = map?.Layout == MapLayoutKey.Hub || areaId == "AR04";

        int originX = inst?.OriginX ?? -8;
        int originY = inst?.OriginY ?? -10;
        int width = inst?.Width ?? 0;
        int height = inst?.Height ?? 0;
        string tilesBase64 = string.Empty;

        if (inst != null && width > 0 && height > 0)
        {
            var raw = new byte[width * height];
            for (int y = 0; y < height; y++)
            {
                int rowOffset = y * width;
                for (int x = 0; x < width; x++)
                {
                    raw[rowOffset + x] = (byte)inst.Tiles[x, y];
                }
            }
            tilesBase64 = Convert.ToBase64String(raw);
        }

        var exitPos = session.GetExitPortalWorldPosition();
        string? nextExitAreaId = session.GetNextExitAreaId();
        string? nextExitAreaNameKey = !string.IsNullOrWhiteSpace(nextExitAreaId)
            ? (session.Catalog.Maps.TryGetValue(nextExitAreaId, out var nextMap)
                ? nextMap.Name
                : $"loc.map.{nextExitAreaId.ToLowerInvariant()}.name")
            : null;
        bool isExitUnlocked = map != null && map.Exits.Count > 0 &&
            session.WorldMap.CanUseExit(map.Exits[0], session.Catalog.Acts);
        var trackedQuest = BuildTrackedQuestSummary(session);
        var mapModKeys = session.WorldMap.ActiveMapModifiers.Select(m => m.NameKey).ToList();

        return new MapTerrainSnapshot(
            AreaId: areaId,
            AreaName: areaName,
            Tileset: tileset,
            AreaSeed: session.WorldMap.CurrentAreaSeed,
            OriginX: originX,
            OriginY: originY,
            Width: width,
            Height: height,
            TilesBase64: tilesBase64,
            ActiveCheckpoint: ToDto(session.WorldMap.ActiveCheckpoint),
            ExitPortalPosition: exitPos.HasValue ? ToDto(exitPos.Value) : null,
            NextExitAreaId: nextExitAreaId,
            IsExitUnlocked: isExitUnlocked,
            EffectiveMonsterLevel: session.WorldMap.EffectiveMonsterLevel,
            CurrentEndgameTier: session.WorldMap.CurrentEndgameTier,
            HighestTierUnlocked: session.WorldMap.HighestTierUnlocked,
            ActiveMapModifiers: session.WorldMap.ActiveMapModifiers.Select(m => Loc.Key(m.NameKey)).ToList(),
            QuestObjective: session.GetActiveQuestObjectiveText(),
            Interactives: MapInteractives(session),
            Props: inst?.Props.Select(p => new MapPropDto(p.Id, p.PropType, ToDto(p.Position), p.Scale, p.BlocksMovement, p.CollisionRadius, p.Variant)).ToList(),
            Scenes: inst?.Scenes.Select(scene => new MapSceneDto(scene.Id, scene.SceneKind, ToDto(scene.Center), scene.RadiusMeters, scene.BiomeProfile, scene.Label, scene.HasAmbush,
                scene.HasAmbush && inst.Interactives.Any(i => i.Kind == MapInteractiveKind.AmbushBeacon && (i.GuardingWaveSpawned || i.IsActivated)))).ToList(),
            BiomeProfile: inst?.BiomeProfile,
            ChannelId: channelId,
            ChannelName: channelName,
            IsPrivateInstance: session.IsPrivateMapInstance,
            IsTown: isTown,
            QuestObjectiveKey: trackedQuest == null ? "quest.explore_complete" : null,
            AreaNameKey: map?.Name ?? $"loc.map.{areaId.ToLowerInvariant()}.name",
            ActiveMapModifierKeys: mapModKeys.Count > 0 ? mapModKeys : null,
            NextExitAreaNameKey: nextExitAreaNameKey,
            ExitPortalPositions: inst is { ExitPortalPositions.Count: > 0 }
                ? inst.ExitPortalPositions.ToDictionary(kv => kv.Key, kv => ToDto(kv.Value), StringComparer.Ordinal)
                : null,
            ElevationBase64: inst?.GetElevationBase64());
    }

    public static WorldTickSnapshot BuildWorldTick(
        GameSessionController session,
        Guid instanceId,
        Guid characterId,
        bool includeExplored,
        string channelId = "",
        string channelName = "",
        IReadOnlyList<OtherPlayerDto>? otherPlayers = null)
    {
        double now = session.Clock.ElapsedSeconds;
        var player = session.Player;
        var map = session.WorldMap.CurrentArea;

        var skillCooldowns = new Dictionary<int, float>(session.SkillBar.Count);
        foreach (var kv in session.SkillBar)
        {
            float rem = session.SkillExecutor.GetCooldownRemaining(player.Id, kv.Value.SkillId, now);
            if (rem > 0.01f) skillCooldowns[kv.Key] = MathF.Round(rem, 2);
        }
        float basicRem = session.SkillExecutor.GetCooldownRemaining(player.Id, session.BasicAttackSkill.Id, now);
        if (basicRem > 0.01f) skillCooldowns[Rpg.Core.Skills.BasicAttack.SlotIndex] = MathF.Round(basicRem, 2);

        var flaskCooldowns = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in session.FlaskCooldownUntil)
        {
            float rem = MathF.Max(0f, (float)(kv.Value - now));
            if (rem > 0.01f) flaskCooldowns[kv.Key] = MathF.Round(rem, 2);
        }

        var flaskStates = new Dictionary<string, FlaskStateDto>(StringComparer.OrdinalIgnoreCase);
        foreach (string fname in new[] { "Life", "Mana" }.Concat(session.FlaskCharges.Keys).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            int curCharges = session.FlaskCharges.TryGetValue(fname, out int ch) ? ch : GameSessionController.MaxFlaskCharges;
            float remCd = flaskCooldowns.TryGetValue(fname, out float rc) ? rc : 0f;
            flaskStates[fname] = new FlaskStateDto(fname, curCharges, GameSessionController.MaxFlaskCharges, remCd, GameSessionController.DefaultFlaskCooldownSeconds);
        }

        var rawActiveCast = session.SkillExecutor.GetActiveCast(player.Id);
        ActiveCastDto? activeCastDto = rawActiveCast == null
            ? null
            : new ActiveCastDto(
                rawActiveCast.Skill.Id,
                Loc.Key(rawActiveCast.Skill.Name),
                MathF.Max(0f, (float)(now - rawActiveCast.StartedAt)),
                MathF.Max(0.01f, (float)(rawActiveCast.CompletesAt - rawActiveCast.StartedAt)),
                ToDto(rawActiveCast.TargetPosition),
                rawActiveCast.Skill.Name);

        bool esRecharging = player.MaxEnergyShield > 0f &&
            player.EnergyShield < player.MaxEnergyShield - 0.1f &&
            !player.InCombat(now) &&
            (now - player.LastDamageTakenAt) >= RuntimeConfig.OutOfCombatEnergyShieldDelaySeconds;

        int level = session.Progression.Level;
        long floorXp = CharacterProgression.CumulativeXpForLevel(level);
        long nextXp = level >= RuntimeConfig.MaxLevel
            ? floorXp
            : CharacterProgression.CumulativeXpForLevel(level + 1);

        var playerDto = new PlayerTickDto(
            Id: player.Id,
            Name: player.Name,
            Archetype: session.ActiveBuildArchetype,
            Level: level,
            ExperienceTotal: session.Progression.ExperienceTotal,
            CurrentLevelFloorXp: floorXp,
            NextLevelXp: nextXp,
            Position: ToDto(player.Position),
            MoveTarget: session.MoveTargetWorld.HasValue ? ToDto(session.MoveTargetWorld.Value) : null,
            Health: player.Health,
            MaxHealth: player.MaxHealth,
            Mana: player.Mana,
            MaxMana: player.MaxMana,
            EnergyShield: player.EnergyShield,
            MaxEnergyShield: player.MaxEnergyShield,
            IsAlive: player.IsAlive,
            InCombat: player.InCombat(now),
            UnspentAttributePoints: session.Progression.UnspentAttributePoints,
            UnspentPassivePoints: session.PassiveTree.GetAvailablePoints(session.Progression),
            SkillCooldowns: skillCooldowns,
            FlaskCooldowns: flaskCooldowns,
            RespawnGraceRemainingSeconds: MathF.Round(session.RespawnGraceRemainingSeconds, 1),
            Energy: player.Energy,
            MaxEnergy: player.MaxEnergy,
            IsEnergyShieldRecharging: esRecharging,
            MoveSpeedMeters: player.BaseMoveSpeed,
            IsStunned: player.IsStunned,
            IsFrozen: player.IsFrozen,
            ActiveCast: activeCastDto,
            ActiveStatuses: MapActiveStatuses(session, player.Id),
            Flasks: flaskStates,
            BuildVersion: session.BuildVersion,
            TownReturnAreaId: session.TownReturnAreaId,
            BasicAttackRangeMeters: Rpg.Core.Skills.SkillExecutor.ResolveCastRangeMeters(session.BasicAttackSkill));

        int bossPhase = session.WorldMap.CurrentBossController?.CurrentPhase ?? 1;
        int bossMaxPhases = session.WorldMap.CurrentBossController?.MaxPhases ?? 0;
        var monsters = new List<MonsterTickDto>(session.ActiveMonsters.Count);
        foreach (var m in session.ActiveMonsters)
        {
            if (!m.Combatant.IsAlive) continue;
            var statuses = MapActiveStatuses(session, m.Combatant.Id);
            var affixNames = m.AppliedModIds
                .Select(id => session.Catalog.MonsterMods.TryGetValue(id, out var mod) ? Loc.Key(mod.Name) : id)
                .ToList();
            var affixNameKeys = m.AppliedModIds
                .Select(id => session.Catalog.MonsterMods.TryGetValue(id, out var mod) ? mod.Name : id)
                .ToList();
            var mRes = m.Combatant.Derived.Resistances.Count > 0
                ? m.Combatant.Derived.Resistances.ToDictionary(kv => kv.Key.ToString(), kv => MathF.Round(kv.Value, 1))
                : null;
            string? teleSkill = m.PendingSkill != null
                ? ResolveMonsterSkillName(session.Catalog, m.PendingSkill.SkillId)
                : null;
            string? teleSkillKey = m.PendingSkill != null
                ? ResolveMonsterSkillNameKey(session.Catalog, m.PendingSkill.SkillId)
                : null;
            float teleTotal = m.PendingSkill != null ? MathF.Max(0.05f, m.PendingSkill.WindupMs / 1000f) : 0f;
            float teleRem = m.PendingSkill != null ? MathF.Max(0f, (float)m.StateRemainingSeconds) : 0f;
            float teleRadius = m.PendingSkill != null ? Rpg.Core.AI.EnemyAiSystem.ComputeHitReachMeters(m.PendingSkill) : 0f;
            bool isBoss = m.Template.Kind == CombatantKind.Boss;
            session.ActiveRarePacks.TryGetValue(m.Combatant.Id, out var rarePack);
            var choreo = isBoss ? session.ActiveBossChoreographer : null;
            bool hasTelegraph = m.PendingSkill != null && m.State == Rpg.Core.AI.MonsterAiState.Windup;

            monsters.Add(new MonsterTickDto(
                Id: m.Combatant.Id,
                TemplateId: m.Template.Id,
                Name: Loc.Key(m.Template.Name),
                Kind: m.Template.Kind.ToString(),
                Level: m.Combatant.Level,
                Position: ToDto(m.Combatant.Position),
                Health: m.Combatant.Health,
                MaxHealth: m.Combatant.MaxHealth,
                IsImmuneToDamage: m.Combatant.IsImmuneToDamage,
                DotCount: session.DoTs.GetEffectsOnTarget(m.Combatant.Id).Count,
                BossPhase: isBoss ? (choreo != null ? Math.Max(bossPhase, choreo.CurrentPhase) : bossPhase) : 0,
                AiState: m.State.ToString(),
                AffixNames: affixNames.Count > 0 ? affixNames : null,
                ActiveStatuses: statuses.Count > 0 ? statuses : null,
                Resistances: mRes,
                IsStunned: m.Combatant.IsStunned,
                IsFrozen: m.Combatant.IsFrozen,
                TelegraphSkillName: teleSkill,
                TelegraphRemainingSeconds: teleRem,
                TelegraphTotalSeconds: teleTotal,
                BossMaxPhases: isBoss ? bossMaxPhases : 0,
                RarePackId: rarePack?.Pack.PackId,
                RarePackNameKey: rarePack?.Pack.NameKey,
                RarePackColorHex: rarePack?.Pack.TelegraphColorHex,
                RarePackCounterplayKey: rarePack?.Pack.CounterplayHintKey,
                BossChoreographyState: choreo?.State.ToString(),
                BossIsVulnerable: choreo?.IsVulnerable ?? false,
                BossIsEnraged: choreo?.IsEnraged ?? false,
                Rarity: m.Rarity.ToString(),
                TelegraphRadiusMeters: teleRadius,
                TelegraphSkillNameKey: teleSkillKey,
                NameKey: m.Template.Name,
                AffixNameKeys: affixNameKeys.Count > 0 ? affixNameKeys : null,
                TelegraphShape: hasTelegraph ? m.TelegraphShape.ToString() : null,
                TelegraphOrigin: hasTelegraph ? ToDto(m.HasDirectionalTelegraph ? m.CommittedOrigin : m.Combatant.Position) : null,
                TelegraphDirection: hasTelegraph ? ToDto(m.CommittedDirection) : null,
                TelegraphTargetPosition: hasTelegraph ? ToDto(m.CommittedTargetPos) : null,
                TelegraphRadius: hasTelegraph ? m.TelegraphRadius : 0f,
                TelegraphWidth: hasTelegraph ? m.TelegraphWidth : 0f,
                BossVulnerableRemainingSeconds: choreo?.VulnerableRemainingSeconds ?? 0f));
        }

        var loot = session.GroundLoot
            .Select(g => new GroundLootDto(
                g.Item.InstanceId,
                g.Item.DisplayName,
                g.Item.BaseItem.Id,
                g.Item.UniqueId,
                g.Item.Rarity.ToString(),
                ToDto(g.WorldPosition),
                ClassifyLootCategory(g.Item),
                g.Item.MonsterInfrequentId,
                g.Item.ItemLevel,
                g.Item.BaseItem.Slot.ToString(),
                g.Item.BaseItem.ItemClass.ToString(),
                g.Item.BaseItem.RequiredLevel,
                g.Item.AttachedComponentId,
                BuildAffixPreview(g.Item),
                BuildItemNameParts(g.Item, session.Catalog)))
            .ToList();

        var hazards = session.HazardSystem.Zones
            .Select(z =>
            {
                double phaseRem = z.IsTelegraphing
                    ? z.Data.WindupSeconds - z.CycleElapsed
                    : z.IsActive
                        ? (z.Data.WindupSeconds + z.Data.ActiveSeconds) - z.CycleElapsed
                        : (z.Data.WindupSeconds + z.Data.ActiveSeconds + z.Data.CooldownSeconds) - z.CycleElapsed;
                float phaseTotal = z.IsTelegraphing
                    ? z.Data.WindupSeconds
                    : z.IsActive
                        ? z.Data.ActiveSeconds
                        : z.Data.CooldownSeconds;
                return new ActiveHazardDto(
                    z.Data.Id,
                    Loc.Key(z.Data.Name),
                    ToDto(z.Center),
                    z.Data.RadiusMeters,
                    z.Data.DamageType.ToString(),
                    z.IsTelegraphing,
                    z.IsActive,
                    MathF.Max(0f, (float)phaseRem),
                    PhaseTotalSeconds: MathF.Max(0f, phaseTotal),
                    ZoneIndex: z.ZoneIndex,
                    NameKey: $"loc.hz.{z.Data.Id.ToLowerInvariant()}.name",
                    TotalSeconds: MathF.Max(0f, phaseTotal),
                    Shape: z.Data.LineWidthMeters > 0f ? "Line" : "Circle",
                    Direction: z.Data.LineWidthMeters > 0f ? ToDto(z.LineAxis) : null,
                    Width: z.Data.LineWidthMeters > 0f ? z.Data.LineWidthMeters : z.Data.RadiusMeters * 2f);
            })
            .ToList();

        var floating = session.FloatingNumbers
            .Select(f => new FloatingNumberDto(
                f.Text,
                ToDto(f.WorldPosition),
                f.IsCritical,
                f.IsDot,
                f.IsImmune,
                f.RemainingSeconds,
                f.TotalSeconds,
                f.DelaySeconds,
                f.Structured?.MessageKey,
                f.Structured?.Args))
            .ToList();

        var pings = session.VisualPings
            .Select(p => new VisualPingDto(
                ToDto(p.CenterMeters),
                p.RadiusMeters,
                p.DamageType.ToString(),
                p.IsBeneficial,
                p.RemainingSeconds,
                p.TotalSeconds,
                p.SkillId,
                ToDto(p.OriginMeters),
                p.ImpactDelaySeconds,
                p.HitTargetIds,
                p.HitPositions?.Select(ToDto).ToList(),
                p.AnyCritical,
                p.Sequence,
                p.RangeMeters,
                p.LineWidthMeters,
                p.ConeAngleDegrees))
            .ToList();

        string? exploredBase64 = includeExplored ? EncodeExplored(session.WorldMap.CurrentMapInstance) : null;
        bool isExitUnlocked = map != null && map.Exits.Count > 0 &&
            session.WorldMap.CanUseExit(map.Exits[0], session.Catalog.Acts);

        return new WorldTickSnapshot(
            InstanceId: instanceId,
            CharacterId: characterId,
            ServerTick: session.Clock.TickCount,
            ElapsedSeconds: now,
            AreaId: map?.Id ?? "AR01",
            AreaSeed: session.WorldMap.CurrentAreaSeed,
            IsBossDoorLocked: session.WorldMap.IsBossDoorLocked,
            IsExitUnlocked: isExitUnlocked,
            Player: playerDto,
            Monsters: monsters,
            GroundLoot: loot,
            FloatingNumbers: floating,
            VisualPings: pings,
            ExploredBase64: exploredBase64,
            RecentAudioVfx: session.RecentAudioVfxEvents.TakeLast(6).ToList(),
            LastStatusToast: session.LastStatusToast,
            Interactives: MapInteractives(session),
            ChannelId: channelId,
            ChannelName: channelName,
            IsPrivateInstance: session.IsPrivateMapInstance,
            OtherPlayers: otherPlayers ?? [],
            ActiveHazards: hazards.Count > 0 ? hazards : null,
            TrackedQuest: BuildTrackedQuestSummary(session),
            AudioVfxEvents: session.SequencedAudioVfxEvents.TakeLast(12).ToList(),
            SpireFloor: MapSpireFloor(session),
            Breakables: session.WorldMap.CurrentMapInstance?.Breakables.Select(b => new MapBreakableDto(b.Id, b.BreakableType, ToDto(b.Position), b.IsBroken)).ToList(),
            LastStatusToastStructured: session.LastStatusToastStructured,
            LastStatusToastSequence: session.LastStatusToastSequence);
    }

    public static InventoryAndBuildSnapshot BuildInventoryAndBuild(GameSessionController session, Guid characterId)
    {
        var equipment = new Dictionary<string, ItemSummaryDto>(session.Equipment.EquippedItems.Count);
        foreach (var kv in session.Equipment.EquippedItems)
        {
            equipment[kv.Key.ToString()] = MapItem(session, kv.Value, 0, 0);
        }

        var bag = session.Inventory.Items
            .Select(p => MapItem(session, p.Item, p.GridX, p.GridY))
            .ToList();

        var overflow = session.Inventory.OverflowItems
            .Select(i => MapItem(session, i, -1, -1))
            .ToList();

        var currencies = session.CurrencyStash.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value);
        if (session.FlameDustBalance > 0)
        {
            currencies["CUR_FLAME_DUST"] = (int)Math.Min(int.MaxValue, session.FlameDustBalance);
        }
        var components = new Dictionary<string, int>(session.ComponentStash, StringComparer.Ordinal);

        var skillBar = session.SkillBar
            .OrderBy(kv => kv.Key)
            .Select(kv =>
            {
                var composed = session.GetComposedSlotSkill(kv.Key);
                session.Catalog.Skills.TryGetValue(kv.Value.SkillId, out var sk);
                string skillName = sk != null ? Loc.Key(sk.Name) : kv.Value.SkillId;
                return new SkillSlotDto(
                    kv.Key,
                    kv.Value.SkillId,
                    skillName,
                    kv.Value.SupportIds.ToList(),
                    composed?.EffectiveResourceCost ?? 0f,
                    composed?.EffectiveCooldown ?? 0f,
                    composed?.PreviewEstimatedDps ?? 0f,
                    (composed?.EffectiveDamageType ?? DamageType.Physical).ToString(),
                    sk != null ? Rpg.Core.Skills.SkillExecutor.ResolveCastRangeMeters(sk) : 11.5f,
                    composed?.EffectiveAreaOfEffect ?? sk?.AreaOfEffect ?? 1f,
                    composed?.EffectiveCastTime ?? sk?.CastTime ?? 0f,
                    (sk?.ResourceType ?? Rpg.Core.Stats.ResourceType.Mana).ToString(),
                    (sk?.Targeting ?? Rpg.Core.Skills.SkillTargeting.SingleTarget).ToString(),
                    sk?.Tags.ToList(),
                    sk?.Name);
            })
            .ToList();

        var d = session.Player.Derived;
        int level = session.Progression.Level;
        int armourTotal = d.Armour;
        var resistances = Enum.GetValues<DamageType>()
            .ToDictionary(dt => dt.ToString(), dt => d.Resistances.TryGetValue(dt, out float val) ? val : 0f);
        var rawResistances = Enum.GetValues<DamageType>()
            .ToDictionary(dt => dt.ToString(), dt => d.RawResistances.TryGetValue(dt, out float val) ? MathF.Round(val, 1) : (d.Resistances.TryGetValue(dt, out float clampedVal) ? MathF.Round(clampedVal, 1) : 0f));
        var penetrations = Enum.GetValues<DamageType>()
            .ToDictionary(dt => dt.ToString(), dt => d.Penetrations.TryGetValue(dt, out float val) ? MathF.Round(val, 1) : 0f);

        float refEnemyAcc = RuntimeConfig.BaseAccuracy + Math.Max(0, level - 1) * RuntimeConfig.AccuracyPerLevel;
        float refEnemyEva = Math.Max(0, level - 1) * RuntimeConfig.ReferenceEnemyEvasionPerLevel;
        float estPhysDrPct = MathF.Round(DerivedStats.CalculateArmourPhysicalReduction(armourTotal, level) * 100f, 1);
        float estHitChancePct = MathF.Round(DerivedStats.CalculateHitChance(d.Accuracy, refEnemyEva), 1);
        float estEvadeChancePct = MathF.Round(DerivedStats.CalculateEvadeChance(d.Evasion, refEnemyAcc), 1);

        var statsDto = new DerivedStatsDto(
            d.MaxHealth,
            d.MaxMana,
            d.MaxEnergyShield,
            d.Strength,
            d.Dexterity,
            d.Intelligence,
            d.Accuracy,
            d.Evasion,
            armourTotal,
            d.CritChance,
            d.CritMultiplier,
            d.BlockChance,
            resistances,
            BlockEffectiveness: MathF.Round(d.BlockEffectiveness, 1),
            CritAvoidance: MathF.Round(d.CritAvoidance * 100f, 1),
            AttackSpeedMultiplier: MathF.Round(d.AttackSpeedMultiplier, 2),
            SpellSpeedMultiplier: MathF.Round(d.SpellSpeedMultiplier, 2),
            CooldownReductionPercent: MathF.Round(d.CooldownReductionFraction * 100f, 1),
            ResourceCostMultiplier: MathF.Round(d.ResourceCostMultiplier, 2),
            EstimatedPhysicalReduction: estPhysDrPct,
            EstimatedHitChance: estHitChancePct,
            EstimatedEvadeChance: estEvadeChancePct,
            HealthRegenInCombat: MathF.Round(d.MaxHealth * RuntimeConfig.InCombatHealthRegenFraction, 1),
            HealthRegenOutOfCombat: MathF.Round(d.MaxHealth * RuntimeConfig.OutOfCombatHealthRegenFraction, 1),
            ManaRegenInCombat: MathF.Round(d.MaxMana * RuntimeConfig.InCombatManaRegenFraction, 1),
            ManaRegenOutOfCombat: MathF.Round(d.MaxMana * RuntimeConfig.OutOfCombatManaRegenFraction, 1),
            EnergyShieldRechargePerSecond: MathF.Round(d.MaxEnergyShield * RuntimeConfig.OutOfCombatEnergyShieldRechargeFraction, 1),
            BaseStrength: d.BaseStrength,
            BaseDexterity: d.BaseDexterity,
            BaseIntelligence: d.BaseIntelligence,
            RawResistances: rawResistances,
            Penetrations: penetrations);

        var quests = session.Quests.Catalog.Values
            .OrderBy(q => q.Category == Rpg.Core.World.QuestCategory.Main ? 0 : 1)
            .ThenBy(q => q.Id, StringComparer.Ordinal)
            .Select(q =>
            {
                session.Quests.States.TryGetValue(q.Id, out var st);
                int stepIdx = st?.CurrentStepIndex ?? 0;
                var step = stepIdx < q.Steps.Count ? q.Steps[stepIdx] : q.Steps.LastOrDefault();
                var objs = (step?.Objectives ?? [])
                    .Select(o =>
                    {
                        int cur = st?.ObjectiveCounts.GetValueOrDefault(o.Id, 0) ?? 0;
                        string? descKey = !string.IsNullOrEmpty(o.DescriptionKey) ? o.DescriptionKey : null;
                        string desc = descKey != null ? Loc.Key(descKey) : $"{o.Kind}: {o.RefId}";
                        return new QuestObjectiveSnapshotDto(o.Id, desc, cur, o.RequiredCount, o.Optional, cur >= o.RequiredCount, descKey);
                    })
                    .ToList();
                return new QuestSnapshotDto(
                    q.Id, q.ActId, q.Category.ToString(), Loc.Key(q.TitleKey), Loc.Key(q.SummaryKey),
                    (st?.Status ?? Rpg.Core.World.QuestStatus.Locked).ToString(),
                    q.GiverNpcId, q.TurnInNpcId, step?.TargetAreaId, objs, q.Rewards.Xp, q.Rewards.FlameDust,
                    q.TitleKey, q.SummaryKey);
            })
            .ToList();

        var npcMarkers = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var npcId in session.Catalog.Npcs.Keys)
        {
            string? marker = session.Quests.GetNpcMarker(npcId);
            if (!string.IsNullOrEmpty(marker)) npcMarkers[npcId] = marker;
        }

        return new InventoryAndBuildSnapshot(
            CharacterId: characterId,
            CharacterName: session.Player.Name,
            Archetype: session.ActiveBuildArchetype,
            Level: session.Progression.Level,
            UnspentAttributePoints: session.Progression.UnspentAttributePoints,
            UnspentPassivePoints: session.PassiveTree.GetAvailablePoints(session.Progression),
            TotalPassivePointsEarned: session.Progression.TotalPassivePointsEarned,
            Equipment: equipment,
            BagItems: bag,
            OverflowItems: overflow,
            CurrencyStash: currencies,
            ComponentStash: components,
            SkillBar: skillBar,
            UnlockedSkillIds: session.Progression.UnlockedSkillIds.ToList(),
            UnlockedSupportIds: session.Progression.UnlockedSupportIds.ToList(),
            AllocatedPassiveIds: session.PassiveTree.AllocatedNodeIds.ToList(),
            FishboneNodeRanks: new Dictionary<string, int>(session.FishboneTree.AllocatedRanks, StringComparer.Ordinal),
            DerivedStats: statsDto,
            UnlockedWaypointIds: session.UnlockedWaypointIds.OrderBy(x => x, StringComparer.Ordinal).ToList(),
            ClearedAreaIds: session.WorldMap.ClearedAreaIds.OrderBy(x => x, StringComparer.Ordinal).ToList(),
            CompletedActIds: session.WorldMap.CompletedActIds.OrderBy(x => x, StringComparer.Ordinal).ToList(),
            CurrentAreaId: session.WorldMap.CurrentArea?.Id ?? "AR01",
            CurrentEndgameTier: session.WorldMap.CurrentEndgameTier,
            HighestTierUnlocked: session.WorldMap.HighestTierUnlocked,
            LastStatusToast: session.LastStatusToast,
            Quests: quests,
            NpcQuestMarkers: npcMarkers,
            UnlockedLoreIds: session.UnlockedLoreIds.OrderBy(x => x, StringComparer.Ordinal).ToList(),
            UnlockedAchievementIds: session.Achievements.UnlockedIds.OrderBy(x => x, StringComparer.Ordinal).ToList(),
            TownReturnAreaId: session.TownReturnAreaId,
            BestiaryEntries: session.BestiaryMastery.GetAllEntries()
                .Select(b => new BestiaryEntryDto(b.MonsterId, b.KillCount, b.IntelLevel.ToString(), b.WeaknessIntelUnlocked, b.TacticalIntelUnlocked))
                .ToList(),
            MaterialMastery: Enum.GetValues<MaterialFamily>()
                .Select(f => new MaterialMasteryDto(f.ToString(), session.MaterialMastery.GetXp(f), session.MaterialMastery.GetRank(f), session.MaterialMastery.GetYieldMultiplier(f)))
                .ToList(),
            UnlockedBlueprintIds: session.UnlockedCraftingBlueprints.OrderBy(x => x, StringComparer.Ordinal).ToList(),
            HighestSpireFloor: session.SpireRun.HighestFloorCleared,
            ActiveSpireFloor: MapSpireFloor(session),
            LastStatusToastStructured: session.LastStatusToastStructured,
            LastStatusToastSequence: session.LastStatusToastSequence,
            LastTownAreaId: session.ResolveLastVisitedTownAreaId(),
            Vigor: session.Vigor,
            MaxVigor: VigorConstants.MaxVigor,
            GatheringMastery: Enum.GetValues<GatheringProfession>()
                .ToDictionary(p => p.ToString(), p => session.GatheringMastery.GetRank(p), StringComparer.Ordinal),
            ActiveElixirs: new Dictionary<string, float>(session.ActiveElixirs, StringComparer.Ordinal),
            FamilyMasteries: session.BestiaryMastery.GetFamilyMasterySummary()
                .Select(f => new FamilyMasteryDto(f.Family.ToString(), f.TotalKills, f.Tier, f.DamageBonusPercent, f.NextTierKills))
                .ToList());
    }

    private static SpireFloorDto? MapSpireFloor(GameSessionController session)
    {
        if (session.ActiveSpireFloor is not { } f) return null;
        return new SpireFloorDto(
            f.FloorNumber,
            f.FloorSeed,
            f.EffectiveMonsterLevel,
            f.HpMultiplier,
            f.DamageMultiplier,
            f.MapModifierCount,
            f.IsBossMilestone,
            f.MilestoneBossId,
            f.RewardComponentCount,
            session.IsCurrentSpireFloorCleared);
    }

    public static ItemNamePartsDto BuildItemNameParts(ItemInstance item, Rpg.Content.ContentRegistry? catalog)
    {
        string baseNameKey = item.BaseItem.Name;
        string? uniqueNameKey = null;
        string? uniqueFlavorKey = null;
        if (!string.IsNullOrWhiteSpace(item.UniqueId))
        {
            if (catalog != null && catalog.UniqueItems.TryGetValue(item.UniqueId, out var uDef))
            {
                uniqueNameKey = uDef.Name;
                uniqueFlavorKey = !string.IsNullOrWhiteSpace(uDef.FlavorText) ? uDef.FlavorText : null;
            }
            else
            {
                string uidLower = item.UniqueId.ToLowerInvariant();
                uniqueNameKey = $"loc.uni.{uidLower}.name";
                uniqueFlavorKey = $"loc.uni.{uidLower}.flavor";
            }
        }

        var (topPrefix, topSuffix) = AffixAndLootGenerator.SelectDisplayNameAffixes(item);

        bool isMi = item.IsMonsterInfrequent || !string.IsNullOrWhiteSpace(item.MonsterInfrequentId);
        bool hasMiPrefix = isMi || item.DisplayName.StartsWith("[MI] ", StringComparison.Ordinal);
        string? miNameKey = null;
        string? miNameFallback = null;
        string? miFlavorKey = null;

        if (!string.IsNullOrWhiteSpace(item.MonsterInfrequentId))
        {
            string miLower = item.MonsterInfrequentId.ToLowerInvariant();
            miFlavorKey = $"loc.mi.{miLower}.flavor";
            if (catalog != null && catalog.MonsterInfrequents.TryGetValue(item.MonsterInfrequentId, out var miDef) &&
                !string.IsNullOrWhiteSpace(miDef.Name) &&
                item.DisplayName.StartsWith($"[MI] {miDef.Name} (", StringComparison.Ordinal))
            {
                miNameKey = $"loc.mi.{miLower}.name";
                miNameFallback = miDef.Name;
            }
        }

        return new ItemNamePartsDto(
            BaseNameKey: baseNameKey,
            TopPrefixNameKey: topPrefix?.DisplayName,
            TopSuffixNameKey: topSuffix?.DisplayName,
            UniqueNameKey: uniqueNameKey,
            UniqueFlavorKey: uniqueFlavorKey,
            HasMiPrefix: hasMiPrefix,
            MiNameKey: miNameKey,
            MiNameFallback: miNameFallback,
            MiFlavorKey: miFlavorKey);
    }

    private static ItemSummaryDto MapItem(GameSessionController session, ItemInstance item, int gridX, int gridY)
    {
        var tooltip = session.BuildTooltip(item);
        return new ItemSummaryDto(
            item.InstanceId,
            item.BaseItem.Id,
            item.UniqueId,
            item.DisplayName,
            item.BaseItem.Slot.ToString(),
            item.BaseItem.ItemClass.ToString(),
            item.Rarity.ToString(),
            item.ItemLevel,
            item.BaseItem.Width,
            item.BaseItem.Height,
            gridX,
            gridY,
            item.AttachedComponentId,
            item.MonsterInfrequentId,
            item.BaseItem.RequiredLevel,
            MapTooltipLines(tooltip.Lines),
            MapTooltipLines(tooltip.CompareDiffLines),
            BuildItemNameParts(item, session.Catalog));
    }

    public static IReadOnlyList<TooltipLineDto> MapTooltipLines(IReadOnlyList<TooltipLine> lines)
    {
        var result = new List<TooltipLineDto>(lines.Count);
        foreach (var l in lines)
        {
            IReadOnlyList<StatusToastArgDto>? mappedArgs = null;
            if (l.MessageArgs is { Count: > 0 })
            {
                mappedArgs = l.MessageArgs.Select(MapTooltipArg).ToList();
            }
            result.Add(new TooltipLineDto(
                l.Text, l.ColorHex, l.ModeLabel,
                l.Section, l.AffixSlot, l.AffixName, l.Tier, l.Scope, l.RollRange, l.IsAugmented,
                l.MessageKey, mappedArgs));
        }
        return result;
    }

    private static StatusToastArgDto MapTooltipArg(TooltipMessageArg a)
    {
        IReadOnlyList<StatusToastDto>? items = a.Items is { Count: > 0 }
            ? a.Items.Select(sub => new StatusToastDto(
                sub.MessageKey,
                sub.Args is { Count: > 0 } ? sub.Args.Select(MapTooltipArg).ToList() : null)).ToList()
            : null;
        return new StatusToastArgDto(a.Value, a.Key, Items: items);
    }

    private static List<MapInteractiveDto> MapInteractives(GameSessionController session)
    {
        var list = new List<MapInteractiveDto>();
        string areaId = session.WorldMap.CurrentArea?.Id ?? string.Empty;

        if (areaId == "AR01" && !session.IntroSupplyCacheOpened)
        {
            list.Add(new MapInteractiveDto(
                "AR01_CACHE",
                "SupplyCache",
                new Vec2Dto(6f, 2f),
                "Wayfarer Supply Cache",
                false,
                false,
                false,
                "loc.world.supply_cache"));
        }
        else if (session.WorldMap.CurrentArea?.Layout == MapLayoutKey.Hub || areaId == "AR04")
        {
            var (wellLabel, wellKey, stashLabel, stashKey, crucibleLabel, crucibleKey, obeliskLabel, obeliskKey) = areaId.ToUpperInvariant() switch
            {
                "AR15" => (
                    "Ironwatch Basin", "loc.world.ironwatch_basin",
                    "Camp Quartermaster Stash", "loc.world.camp_stash",
                    "Camp Field Crucible", "loc.world.field_crucible",
                    "Ironwatch Waygate Obelisk", "loc.world.ironwatch_obelisk"),
                "AR16" => (
                    "Frosthollow Spring", "loc.world.frosthollow_spring",
                    "Courier Stash", "loc.world.courier_stash",
                    "Sanctum Ash Crucible", "loc.world.sanctum_crucible",
                    "Frosthollow Waygate Obelisk", "loc.world.frosthollow_obelisk"),
                _ => (
                    "Hearthfall Wellspring", "loc.world.hearthfall_wellspring",
                    "Caravan Stash", "loc.world.caravan_stash",
                    "Ash Crucible", "loc.world.ash_crucible",
                    "Hearthfall Waygate Obelisk", "loc.world.hearthfall_obelisk")
            };
            list.Add(new MapInteractiveDto($"{areaId}_WELL", "Wellspring", new Vec2Dto(-2.2f, 3.8f), wellLabel, false, false, false, wellKey));
            list.Add(new MapInteractiveDto($"{areaId}_STASH", "Stash", new Vec2Dto(-0.8f, -5.2f), stashLabel, false, false, false, stashKey));
            list.Add(new MapInteractiveDto($"{areaId}_VAULT", "AccountVault", new Vec2Dto(2.4f, -5.4f), "Account Shared Vault", false, false, false, "loc.world.account_vault"));
            list.Add(new MapInteractiveDto($"{areaId}_CRUCIBLE", "Crucible", new Vec2Dto(5.4f, -2.4f), crucibleLabel, false, false, false, crucibleKey));
            list.Add(new MapInteractiveDto($"{areaId}_OBELISK", "Obelisk", new Vec2Dto(5.2f, 3.2f), obeliskLabel, false, false, false, obeliskKey));
        }

        if (session.WorldMap.CurrentMapInstance is { } inst)
        {
            foreach (var obj in inst.Interactives)
            {
                var (displayNameKey, displayNameArgs) = ResolveInteractiveDisplayName(obj, areaId);
                list.Add(new MapInteractiveDto(
                    obj.Id,
                    obj.Kind.ToString(),
                    ToDto(obj.Position),
                    obj.DisplayName,
                    obj.IsActivated,
                    obj.IsCorruptedShrine,
                    obj.GuardingWaveSpawned,
                    DisplayNameKey: displayNameKey,
                    DisplayNameArgs: displayNameArgs,
                    ResourceCategory: string.IsNullOrEmpty(obj.ResourceCategory) ? null : obj.ResourceCategory,
                    ResourceTier: obj.ResourceTier,
                    IsRareNode: obj.IsRareNode,
                    GuardianActive: obj.Kind == MapInteractiveKind.RareResourceVein && session.IsRareVeinGuardianActive(obj.Id)));
            }
        }
        return list;
    }

    private static (string? Key, IReadOnlyList<StatusToastArgDto>? Args) ResolveInteractiveDisplayName(MapInteractiveObject obj, string areaId)
    {
        if (obj.Id == "SHRINE_HUB_BLESSING")
        {
            string k = areaId.ToUpperInvariant() switch
            {
                "AR15" => "loc.world.ironwatch_shrine",
                "AR16" => "loc.world.frosthollow_shrine",
                _ => "loc.world.hearthfall_shrine"
            };
            return (k, null);
        }
        if (obj.Kind == MapInteractiveKind.ResourceNode)
        {
            string k = obj.ResourceCategory switch
            {
                "Herbalism" => "loc.world.node_ember_herb",
                "Relic" => "loc.world.node_fallglass_seam",
                _ => "loc.world.node_ash_iron"
            };
            return (k, [new(Math.Max(1, obj.ResourceTier).ToString())]);
        }
        if (obj.Kind == MapInteractiveKind.RareResourceVein)
        {
            string k = obj.DisplayName.Contains("Frost", StringComparison.OrdinalIgnoreCase)
                ? "loc.world.vein_frost_heartstone"
                : obj.DisplayName.Contains("Molten", StringComparison.OrdinalIgnoreCase)
                    ? "loc.world.vein_molten_heartstone"
                    : "loc.world.vein_sovereign_heartstone";
            return (k, [new(Math.Max(1, obj.ResourceTier).ToString())]);
        }
        string? simple = obj.Kind switch
        {
            MapInteractiveKind.AmbushBeacon => "loc.world.ambush_beacon",
            MapInteractiveKind.FlameVein => "loc.world.flame_vein",
            MapInteractiveKind.HealingWell => "loc.world.healing_well",
            MapInteractiveKind.DevotionShrine => "loc.world.devotion_shrine",
            MapInteractiveKind.SecretBarrier => "loc.world.secret_wall",
            MapInteractiveKind.TreasureTrove => "loc.world.treasure_trove",
            _ => null
        };
        return (simple, null);
    }

    private static List<ActiveStatusDto> MapActiveStatuses(GameSessionController session, Guid targetId)
    {
        var active = session.DoTs.GetEffectsOnTarget(targetId);
        if (active.Count == 0) return [];
        return active
            .GroupBy(s => s.StatusId, StringComparer.Ordinal)
            .Select(g =>
            {
                var best = g.OrderByDescending(x => x.RemainingSeconds).First();
                float totalDps = g.Sum(x => x.SnapshottedDps);
                string statusNameKey = !string.IsNullOrWhiteSpace(best.Name) && best.Name.StartsWith("loc.", StringComparison.Ordinal)
                    ? best.Name
                    : $"loc.ste.{best.StatusId.ToLowerInvariant()}.name";
                return new ActiveStatusDto(
                    best.StatusId,
                    string.IsNullOrWhiteSpace(best.Name) ? best.StatusId : Loc.Key(best.Name),
                    best.Category.ToString(),
                    best.DamageType.ToString(),
                    MathF.Max(0f, MathF.Round(best.RemainingSeconds, 2)),
                    MathF.Max(0.1f, MathF.Round(best.DurationSeconds, 2)),
                    g.Count(),
                    MathF.Round(totalDps, 1),
                    statusNameKey);
            })
            .ToList();
    }

    private static IReadOnlyList<string>? BuildAffixPreview(ItemInstance item)
    {
        var lines = item.Prefixes.Concat(item.Suffixes)
            .Take(4)
            .Select(a => Loc.Key(a.DisplayName))
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToList();
        return lines.Count > 0 ? lines : null;
    }

    private static TrackedQuestSummaryDto? BuildTrackedQuestSummary(GameSessionController session)
    {
        var candidate = session.Quests.Catalog.Values
            .Select(q => (Def: q, State: session.Quests.States.TryGetValue(q.Id, out var st) ? st : null))
            .Where(x => x.State?.Status is Rpg.Core.World.QuestStatus.ReadyToTurnIn or Rpg.Core.World.QuestStatus.Active)
            .OrderBy(x => x.State!.Status == Rpg.Core.World.QuestStatus.ReadyToTurnIn ? 0 : 1)
            .ThenBy(x => x.Def.Category == Rpg.Core.World.QuestCategory.Main ? 0 : 1)
            .ThenBy(x => x.Def.Id, StringComparer.Ordinal)
            .FirstOrDefault();
        if (candidate.Def == null || candidate.State == null) return null;

        var q = candidate.Def;
        var st = candidate.State;
        int stepIdx = st.CurrentStepIndex;
        var step = stepIdx < q.Steps.Count ? q.Steps[stepIdx] : q.Steps.LastOrDefault();
        string? turnInNpc = !string.IsNullOrWhiteSpace(q.TurnInNpcId) && session.Catalog.Npcs.TryGetValue(q.TurnInNpcId, out var npc)
            ? npc.Name
            : q.TurnInNpcId;
        string? turnInNpcKey = !string.IsNullOrWhiteSpace(q.TurnInNpcId)
            ? $"loc.npc.{q.TurnInNpcId.ToLowerInvariant()}.name"
            : null;

        string summary;
        string? objKey = null;
        int? objCur = null;
        int? objReq = null;
        bool isReady = st.Status == Rpg.Core.World.QuestStatus.ReadyToTurnIn;
        if (isReady)
        {
            summary = !string.IsNullOrWhiteSpace(turnInNpc) ? $"Return to {turnInNpc}" : "Ready to turn in";
        }
        else if (step != null && step.Objectives.Count > 0)
        {
            var nextObj = step.Objectives.FirstOrDefault(o => (st.ObjectiveCounts.GetValueOrDefault(o.Id, 0)) < o.RequiredCount) ?? step.Objectives[0];
            int cur = st.ObjectiveCounts.GetValueOrDefault(nextObj.Id, 0);
            objKey = !string.IsNullOrEmpty(nextObj.DescriptionKey) ? nextObj.DescriptionKey : null;
            objCur = cur;
            objReq = nextObj.RequiredCount;
            string desc = objKey != null ? Loc.Key(objKey) : $"{nextObj.Kind}: {nextObj.RefId}";
            summary = $"{desc} ({cur}/{nextObj.RequiredCount})";
        }
        else
        {
            summary = Loc.Key(q.SummaryKey);
        }

        return new TrackedQuestSummaryDto(
            q.Id,
            Loc.Key(q.TitleKey),
            st.Status.ToString(),
            step?.TargetAreaId,
            turnInNpc,
            summary,
            q.TitleKey,
            objKey,
            objCur,
            objReq,
            isReady,
            q.SummaryKey,
            turnInNpcKey);
    }

    public static string ResolveMonsterSkillNameKey(Rpg.Content.ContentRegistry catalog, string? skillId)
    {
        if (string.IsNullOrWhiteSpace(skillId)) return "loc.skill.basic_melee.name";
        if (catalog.Skills.TryGetValue(skillId, out var skill) && !string.IsNullOrWhiteSpace(skill.Name))
            return skill.Name;
        return $"loc.skill.{skillId.ToLowerInvariant()}.name";
    }

    public static string ResolveMonsterSkillName(Rpg.Content.ContentRegistry catalog, string? skillId, string? locale = null)
    {
        if (string.IsNullOrWhiteSpace(skillId)) return "Strike";

        if (catalog.Skills.TryGetValue(skillId, out var skill))
        {
            string resolved = locale == null ? Loc.Key(skill.Name) : Loc.Get(skill.Name, locale);
            if (!string.IsNullOrWhiteSpace(resolved) &&
                !string.Equals(resolved, skill.Name, StringComparison.Ordinal) &&
                !string.Equals(resolved, skillId, StringComparison.Ordinal))
            {
                return resolved;
            }
        }

        string locKey = $"loc.skill.{skillId.ToLowerInvariant()}.name";
        string localized = locale == null ? Loc.Key(locKey) : Loc.Get(locKey, locale);
        if (!string.IsNullOrWhiteSpace(localized) &&
            !string.Equals(localized, locKey, StringComparison.Ordinal))
        {
            return localized;
        }

        return HumanizeSkillId(skillId);
    }

    private static string HumanizeSkillId(string skillId)
    {
        var parts = skillId.Split('_', StringSplitOptions.RemoveEmptyEntries);
        int start = parts.Length > 1 && parts[0].Equals("MS", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        var sb = new System.Text.StringBuilder(skillId.Length);
        for (int i = start; i < parts.Length; i++)
        {
            if (sb.Length > 0) sb.Append(' ');
            string part = parts[i];
            sb.Append(char.ToUpperInvariant(part[0]));
            if (part.Length > 1) sb.Append(part[1..].ToLowerInvariant());
        }
        string readable = sb.ToString();
        return string.IsNullOrWhiteSpace(readable) || string.Equals(readable, skillId, StringComparison.Ordinal)
            ? "Monster Strike"
            : readable;
    }

    private static string ClassifyLootCategory(ItemInstance item)
    {
        string id = $"{item.BaseItem.Id} {item.DisplayName}".ToUpperInvariant();
        if (id.Contains("FLAME CRYSTAL", StringComparison.Ordinal) ||
            id.Contains("FLAME_CRYSTAL", StringComparison.Ordinal) ||
            id.Contains("SOVEREIGN FLAME CORE", StringComparison.Ordinal) ||
            id.Contains("FLAME SAND", StringComparison.Ordinal) ||
            id.Contains("FLAME DUST", StringComparison.Ordinal))
        {
            return "FlameCrystal";
        }
        if (id.Contains("CUR_", StringComparison.Ordinal) ||
            id.Contains("ORB_", StringComparison.Ordinal) ||
            id.Contains("KINDLING MARK", StringComparison.Ordinal) ||
            id.Contains("SUNDERING EMBER", StringComparison.Ordinal) ||
            id.Contains("ASHEN SEAL", StringComparison.Ordinal) ||
            id.Contains("SOVEREIGN BRAND", StringComparison.Ordinal) ||
            id.Contains("FURNACE BLOOM", StringComparison.Ordinal) ||
            id.Contains("CINDERWAKE SPARK", StringComparison.Ordinal))
        {
            return "Currency";
        }
        if (id.Contains("CMP", StringComparison.Ordinal)) return "Component";
        if (!string.IsNullOrWhiteSpace(item.MonsterInfrequentId) ||
            item.DisplayName.StartsWith("[MI]", StringComparison.OrdinalIgnoreCase) ||
            id.Contains("ASHMARKED", StringComparison.Ordinal))
        {
            return "AshmarkedRelic";
        }
        if (item.Rarity == ItemRarity.Unique || !string.IsNullOrWhiteSpace(item.UniqueId))
        {
            return "Unique";
        }
        return "Equipment";
    }

    private static string? EncodeExplored(GeneratedMapInstance? inst)
    {
        if (inst == null || inst.Width <= 0 || inst.Height <= 0) return null;
        int total = inst.Width * inst.Height;
        int byteLen = (total + 7) / 8;
        var bytes = new byte[byteLen];
        for (int y = 0; y < inst.Height; y++)
        {
            int rowOffset = y * inst.Width;
            for (int x = 0; x < inst.Width; x++)
            {
                if (!inst.Explored[x, y]) continue;
                int bitIndex = rowOffset + x;
                bytes[bitIndex >> 3] |= (byte)(1 << (bitIndex & 7));
            }
        }
        return Convert.ToBase64String(bytes);
    }
}

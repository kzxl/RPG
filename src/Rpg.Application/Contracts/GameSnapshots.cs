using Rpg.Application.Channels;

namespace Rpg.Application.Contracts;

public sealed record Vec2Dto(float X, float Y);
public sealed record MapPropDto(string Id, string PropType, Vec2Dto Position, float Scale, bool BlocksMovement, float CollisionRadius, string Variant = "");
public sealed record MapSceneDto(string Id, string SceneKind, Vec2Dto Center, float RadiusMeters, string BiomeProfile, string Label, bool HasAmbush, bool AmbushTriggered = false);
public sealed record MapBreakableDto(string Id, string BreakableType, Vec2Dto Position, bool IsBroken);

public sealed record MapInteractiveDto(
    string Id,
    string Kind,
    Vec2Dto Position,
    string DisplayName,
    bool IsActivated,
    bool IsCorruptedShrine,
    bool GuardingWaveSpawned);

public sealed record MapTerrainSnapshot(
    string AreaId,
    string AreaName,
    string Tileset,
    ulong AreaSeed,
    int OriginX,
    int OriginY,
    int Width,
    int Height,
    string TilesBase64,
    Vec2Dto ActiveCheckpoint,
    Vec2Dto? ExitPortalPosition,
    string? NextExitAreaId,
    bool IsExitUnlocked,
    int EffectiveMonsterLevel,
    int CurrentEndgameTier,
    int HighestTierUnlocked,
    IReadOnlyList<string> ActiveMapModifiers,
    string QuestObjective,
    IReadOnlyList<MapInteractiveDto> Interactives,
    string ChannelId = "",
    string ChannelName = "",
    bool IsPrivateInstance = false,
    IReadOnlyList<MapPropDto>? Props = null,
    IReadOnlyList<MapSceneDto>? Scenes = null,
    string? BiomeProfile = null,
    bool IsTown = false,
    Guid? FieldZoneId = null,
    int? InstanceTtlSeconds = null,
    Dictionary<string, Vec2Dto>? ExitPortalPositions = null);

public sealed record ActiveFieldInstanceDto(Guid ZoneId, string AreaId, int Tier, int OccupantCount, bool IsDormant, int RemainingTtlSeconds, bool IsPartyZone);

public sealed record ActiveStatusDto(
    string StatusId,
    string Name,
    string Category,
    string DamageType,
    float RemainingSeconds,
    float DurationSeconds,
    int Stacks = 1,
    float Dps = 0f);

public sealed record ActiveCastDto(
    string SkillId,
    string SkillName,
    float ElapsedSeconds,
    float TotalSeconds,
    Vec2Dto TargetPosition);

public sealed record FlaskStateDto(
    string Name,
    int CurrentCharges,
    int MaxCharges,
    float CooldownRemainingSeconds,
    float MaxCooldownSeconds);

public sealed record ActiveHazardDto(
    string HazardId,
    string Name,
    Vec2Dto Center,
    float RadiusMeters,
    string DamageType,
    bool IsTelegraphing,
    bool IsActive,
    float PhaseRemainingSeconds,
    float TotalSeconds = 0f,
    string Shape = "Circle",
    Vec2Dto? Direction = null,
    float Width = 0f);

public sealed record TrackedQuestSummaryDto(
    string QuestId,
    string Title,
    string Status,
    string? TargetAreaId,
    string? TurnInNpcName,
    string ObjectiveSummary);

public sealed record AudioVfxEventDto(long Sequence, string Key);

public sealed record PlayerTickDto(
    Guid Id,
    string Name,
    string Archetype,
    int Level,
    long ExperienceTotal,
    long CurrentLevelFloorXp,
    long NextLevelXp,
    Vec2Dto Position,
    Vec2Dto? MoveTarget,
    float Health,
    float MaxHealth,
    float Mana,
    float MaxMana,
    float EnergyShield,
    float MaxEnergyShield,
    bool IsAlive,
    bool InCombat,
    int UnspentAttributePoints,
    int UnspentPassivePoints,
    IReadOnlyDictionary<int, float> SkillCooldowns,
    IReadOnlyDictionary<string, float> FlaskCooldowns,
    float RespawnGraceRemainingSeconds = 0f,
    float Energy = 0f,
    float MaxEnergy = 0f,
    bool IsEnergyShieldRecharging = false,
    float MoveSpeedMeters = 4f,
    bool IsStunned = false,
    bool IsFrozen = false,
    ActiveCastDto? ActiveCast = null,
    IReadOnlyList<ActiveStatusDto>? ActiveStatuses = null,
    IReadOnlyDictionary<string, FlaskStateDto>? Flasks = null,
    long BuildVersion = 0,
    string? TownReturnAreaId = null,
    float BasicAttackRangeMeters = 2.2f);

public sealed record MonsterTickDto(
    Guid Id,
    string TemplateId,
    string Name,
    string Kind,
    int Level,
    Vec2Dto Position,
    float Health,
    float MaxHealth,
    bool IsImmuneToDamage,
    int DotCount,
    int BossPhase,
    string AiState = "Idle",
    IReadOnlyList<string>? AffixNames = null,
    IReadOnlyList<ActiveStatusDto>? ActiveStatuses = null,
    IReadOnlyDictionary<string, float>? Resistances = null,
    bool IsStunned = false,
    bool IsFrozen = false,
    string? TelegraphSkillName = null,
    float TelegraphRemainingSeconds = 0f,
    float TelegraphTotalSeconds = 0f,
    int BossMaxPhases = 0,
    string? RarePackId = null,
    string? RarePackNameKey = null,
    string? RarePackColorHex = null,
    string? RarePackCounterplayKey = null,
    string? BossChoreographyState = null,
    bool BossIsVulnerable = false,
    bool BossIsEnraged = false,
    string Rarity = "Normal",
    string? TelegraphShape = null,
    Vec2Dto? TelegraphOrigin = null,
    Vec2Dto? TelegraphDirection = null,
    Vec2Dto? TelegraphTargetPosition = null,
    float TelegraphRadius = 0f,
    float TelegraphWidth = 0f,
    float BossVulnerableRemainingSeconds = 0f);

public sealed record GroundLootDto(
    Guid ItemInstanceId,
    string DisplayName,
    string BaseItemId,
    string? UniqueId,
    string Rarity,
    Vec2Dto Position,
    string Category = "Equipment",
    string? MonsterInfrequentId = null,
    int ItemLevel = 1,
    string Slot = "",
    string ItemClass = "",
    int RequiredLevel = 1,
    string? AttachedComponentId = null,
    IReadOnlyList<string>? AffixPreview = null);

public sealed record FloatingNumberDto(
    string Text,
    Vec2Dto Position,
    bool IsCritical,
    bool IsDot,
    bool IsImmune,
    float RemainingSeconds,
    float TotalSeconds,
    float DelaySeconds = 0f);

public sealed record VisualPingDto(
    Vec2Dto Center,
    float RadiusMeters,
    string DamageType,
    bool IsBeneficial,
    float RemainingSeconds,
    float TotalSeconds,
    string SkillId = "",
    Vec2Dto? Origin = null,
    float ImpactDelaySeconds = 0f,
    IReadOnlyList<Guid>? HitTargetIds = null,
    IReadOnlyList<Vec2Dto>? HitPositions = null,
    bool AnyCritical = false,
    long Sequence = 0);

public sealed record WorldTickSnapshot(
    Guid InstanceId,
    Guid CharacterId,
    long ServerTick,
    double ElapsedSeconds,
    string AreaId,
    ulong AreaSeed,
    bool IsBossDoorLocked,
    bool IsExitUnlocked,
    PlayerTickDto Player,
    IReadOnlyList<MonsterTickDto> Monsters,
    IReadOnlyList<GroundLootDto> GroundLoot,
    IReadOnlyList<FloatingNumberDto> FloatingNumbers,
    IReadOnlyList<VisualPingDto> VisualPings,
    string? ExploredBase64,
    IReadOnlyList<string> RecentAudioVfx,
    string LastStatusToast,
    IReadOnlyList<MapInteractiveDto> Interactives,
    string ChannelId = "",
    string ChannelName = "",
    bool IsPrivateInstance = false,
    IReadOnlyList<OtherPlayerDto>? OtherPlayers = null,
    IReadOnlyList<ActiveHazardDto>? ActiveHazards = null,
    TrackedQuestSummaryDto? TrackedQuest = null,
    IReadOnlyList<AudioVfxEventDto>? AudioVfxEvents = null,
    SpireFloorDto? SpireFloor = null,
    IReadOnlyList<MapBreakableDto>? Breakables = null);

public sealed record TooltipLineDto(
    string Text,
    string ColorHex,
    string ModeLabel,
    string? Section = null,
    string? AffixSlot = null,
    string? AffixName = null,
    int? Tier = null,
    string? Scope = null,
    string? RollRange = null,
    bool IsAugmented = false);

public sealed record ItemSummaryDto(
    Guid InstanceId,
    string BaseItemId,
    string? UniqueId,
    string DisplayName,
    string Slot,
    string ItemClass,
    string Rarity,
    int ItemLevel,
    int Width,
    int Height,
    int GridX,
    int GridY,
    string? AttachedComponentId,
    string? MonsterInfrequentId,
    int RequiredLevel,
    IReadOnlyList<TooltipLineDto> AffixLines,
    IReadOnlyList<TooltipLineDto> CompareLines);

public sealed record SkillSlotDto(
    int SlotIndex,
    string SkillId,
    string SkillName,
    IReadOnlyList<string> SupportIds,
    float ManaCost,
    float CooldownSeconds,
    float EstimatedDps,
    string DamageType,
    float RangeMeters = 11.5f,
    float AreaOfEffectMeters = 1f,
    float CastTimeSeconds = 0f,
    string ResourceType = "Mana",
    string Targeting = "SingleTarget",
    IReadOnlyList<string>? Tags = null);

public sealed record DerivedStatsDto(
    float MaxHealth,
    float MaxMana,
    float MaxEnergyShield,
    int Strength,
    int Dexterity,
    int Intelligence,
    float Accuracy,
    float Evasion,
    int Armour,
    float CritChance,
    float CritMultiplier,
    float BlockChance,
    IReadOnlyDictionary<string, float> Resistances,
    float BlockEffectiveness = 0f,
    float CritAvoidance = 0f,
    float AttackSpeedMultiplier = 1f,
    float SpellSpeedMultiplier = 1f,
    float CooldownReductionPercent = 0f,
    float ResourceCostMultiplier = 1f,
    float EstimatedPhysicalReduction = 0f,
    float EstimatedHitChance = 100f,
    float EstimatedEvadeChance = 0f,
    float HealthRegenInCombat = 0f,
    float HealthRegenOutOfCombat = 0f,
    float ManaRegenInCombat = 0f,
    float ManaRegenOutOfCombat = 0f,
    float EnergyShieldRechargePerSecond = 0f,
    int BaseStrength = 0,
    int BaseDexterity = 0,
    int BaseIntelligence = 0,
    IReadOnlyDictionary<string, float>? RawResistances = null,
    IReadOnlyDictionary<string, float>? Penetrations = null);

public sealed record QuestObjectiveSnapshotDto(
    string Id,
    string Description,
    int CurrentCount,
    int RequiredCount,
    bool Optional,
    bool Completed);

public sealed record QuestSnapshotDto(
    string Id,
    string ActId,
    string Category,
    string Title,
    string Summary,
    string Status,
    string? GiverNpcId,
    string? TurnInNpcId,
    string? TargetAreaId,
    IReadOnlyList<QuestObjectiveSnapshotDto> Objectives,
    long RewardXp,
    long RewardFlameDust);

public sealed record InventoryAndBuildSnapshot(
    Guid CharacterId,
    string CharacterName,
    string Archetype,
    int Level,
    int UnspentAttributePoints,
    int UnspentPassivePoints,
    int TotalPassivePointsEarned,
    IReadOnlyDictionary<string, ItemSummaryDto> Equipment,
    IReadOnlyList<ItemSummaryDto> BagItems,
    IReadOnlyList<ItemSummaryDto> OverflowItems,
    IReadOnlyDictionary<string, int> CurrencyStash,
    IReadOnlyDictionary<string, int> ComponentStash,
    IReadOnlyList<SkillSlotDto> SkillBar,
    IReadOnlyList<string> UnlockedSkillIds,
    IReadOnlyList<string> UnlockedSupportIds,
    IReadOnlyList<string> AllocatedPassiveIds,
    IReadOnlyDictionary<string, int> FishboneNodeRanks,
    DerivedStatsDto DerivedStats,
    IReadOnlyList<string> UnlockedWaypointIds,
    IReadOnlyList<string> ClearedAreaIds,
    IReadOnlyList<string> CompletedActIds,
    string CurrentAreaId,
    int CurrentEndgameTier,
    int HighestTierUnlocked,
    string LastStatusToast,
    IReadOnlyList<QuestSnapshotDto>? Quests = null,
    IReadOnlyDictionary<string, string>? NpcQuestMarkers = null,
    IReadOnlyList<string>? UnlockedLoreIds = null,
    IReadOnlyList<string>? UnlockedAchievementIds = null,
    string? TownReturnAreaId = null,
    IReadOnlyList<BestiaryEntryDto>? BestiaryEntries = null,
    IReadOnlyList<MaterialMasteryDto>? MaterialMastery = null,
    IReadOnlyList<string>? UnlockedBlueprintIds = null,
    int HighestSpireFloor = 0,
    SpireFloorDto? ActiveSpireFloor = null,
    Guid? ActiveFieldZoneId = null,
    IReadOnlyList<ActiveFieldInstanceDto>? ActiveFieldInstances = null,
    string? LastTownAreaId = null);

public sealed record BestiaryEntryDto(
    string MonsterId,
    int KillCount,
    string IntelLevel,
    bool WeaknessIntelUnlocked,
    bool TacticalIntelUnlocked);

public sealed record MaterialMasteryDto(
    string Family,
    int Xp,
    int Rank,
    float YieldMultiplier);

public sealed record SpireFloorDto(
    int FloorNumber,
    ulong FloorSeed,
    int EffectiveMonsterLevel,
    float HpMultiplier,
    float DamageMultiplier,
    int MapModifierCount,
    bool IsBossMilestone,
    string? MilestoneBossId,
    int RewardComponentCount,
    bool IsCleared);

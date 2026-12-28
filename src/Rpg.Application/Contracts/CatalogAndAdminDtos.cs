using Rpg.Core.World;

namespace Rpg.Application.Contracts;

public sealed record CatalogSkillDto(
    string Id,
    string Name,
    string Description,
    string DamageType,
    float ResourceCost,
    float Cooldown,
    float AreaOfEffect,
    float RangeMeters,
    IReadOnlyList<string> Tags,
    int RequiredLevel,
    string? NameKey = null,
    string? DescriptionKey = null);

public sealed record CatalogSupportDto(
    string Id,
    string Name,
    IReadOnlyList<string> RequiredTags,
    IReadOnlyList<string> ExcludedTags,
    string? NameKey = null,
    string? DescriptionKey = null);

public sealed record CatalogPassiveNodeDto(
    string Id,
    string Name,
    string Description,
    string Branch,
    string Prerequisite,
    string PrerequisiteNodeId,
    IReadOnlyList<string> AlternativeNodes,
    bool IsKeystone,
    float UiX,
    float UiY,
    string? NameKey = null,
    string? DescriptionKey = null);

public sealed record CatalogFishboneNodeDto(
    string Id,
    string CoreSkillId,
    string Name,
    string Description,
    string Lane,
    int ColumnIndex,
    string ParentNodeId,
    string ExclusiveWithNodeId,
    int MaxRank,
    int AddedProjectilesPerRank,
    int AddedPiercePerRank,
    float AreaRadiusBonusPerRank,
    float CooldownReductionPerRank,
    string? ConvertedDamageType,
    string? NameKey = null,
    string? DescriptionKey = null);

public sealed record CatalogMapDto(
    string Id,
    string Name,
    string NameKey,
    string Kind,
    int RecommendedLevel,
    string Tileset,
    string Layout,
    string? BossId,
    IReadOnlyList<string> Exits,
    bool IsHub,
    bool IsPinnacle,
    float AtlasX,
    float AtlasY);

public sealed record CatalogComponentDto(
    string Id,
    string Name,
    IReadOnlyList<string> ApplicableSlots,
    string Description,
    IReadOnlyList<string>? TargetCoreSkillIds,
    string? NameKey = null,
    string? DescriptionKey = null);

public sealed record CatalogCanonicalCurrencyDto(
    string Id,
    string DisplayName,
    string IconId,
    string? LegacyOrb,
    bool IsCraftingOrb,
    int BurnFeePercent,
    long SubunitValue,
    bool IsPrimaryTradeUnit,
    string? NameKey = null,
    string? DescriptionKey = null);

public sealed record CatalogQuestDto(
    string Id,
    string ActId,
    string Category,
    string Title,
    string? GiverNpcId,
    string? TurnInNpcId,
    string? TitleKey = null);

public sealed record CatalogLoreEntryDto(
    string Id,
    string Kind,
    string Name,
    string NameKey,
    string BodyKey,
    string IntroKey,
    string UnlockEvent,
    string UnlockRefId,
    bool Hidden);

public sealed record CatalogAchievementDto(
    string Id,
    string Name,
    string NameKey,
    string Description,
    string DescriptionKey,
    string Category,
    bool Hidden,
    string RewardText,
    string? RewardTextKey = null);

public sealed record CatalogActDto(
    string Id,
    int Order,
    string Title,
    string TitleKey,
    string Flavor,
    string FlavorKey,
    IReadOnlyList<string> AreaIds);

public sealed record CatalogMonsterDto(
    string Id,
    string Name,
    string NameKey,
    string Kind,
    float MaxHealth,
    float BaseDamage,
    IReadOnlyDictionary<string, float> Resistances);

public sealed record CatalogCrucibleRecipeDto(
    string BlueprintId,
    string ResultComponentId,
    IReadOnlyList<string> RequiredMaterials,
    int RequiredMasteryRank,
    string PrimaryFamily);

public sealed record CatalogResponseDto(
    string SchemaVersion,
    string ContentVersion,
    IReadOnlyList<CatalogSkillDto> Skills,
    IReadOnlyList<CatalogSupportDto> Supports,
    IReadOnlyList<CatalogPassiveNodeDto> PassiveNodes,
    IReadOnlyList<CatalogFishboneNodeDto> FishboneNodes,
    IReadOnlyList<CatalogMapDto> Maps,
    IReadOnlyList<CatalogComponentDto> Components,
    IReadOnlyList<string> Currencies,
    IReadOnlyList<CatalogCanonicalCurrencyDto> CanonicalCurrencies,
    IReadOnlyList<NpcDefinition> Npcs,
    IReadOnlyList<CatalogQuestDto> Quests,
    IReadOnlyList<CatalogLoreEntryDto>? LoreEntries = null,
    IReadOnlyList<CatalogAchievementDto>? Achievements = null,
    IReadOnlyList<CatalogMonsterDto>? Monsters = null,
    IReadOnlyList<CatalogCrucibleRecipeDto>? CrucibleRecipes = null,
    string? ContentHash = null,
    IReadOnlyList<CatalogActDto>? Acts = null);

public sealed record LocaleResponseDto(string Locale, IReadOnlyDictionary<string, string> Entries);

public sealed record HealthStatusDto(string Status, int ActiveInstances, IReadOnlyList<string> Modules);

public sealed record StatusMessageDto(string Status);

public sealed record DevPromoteSelfResponseDto(Guid UserId, string Role, string Message);

public sealed record AdminHubMetricsDto(long ActiveConnections, long RateLimitedCalls, long RejectedInvalidPayloads);

public sealed record AdminInstanceSummaryDto(
    int ActiveInstances,
    int TotalConnectedClients,
    double AvgTickMs,
    double MaxTickMs,
    long TotalDroppedBroadcasts);

public sealed record DeepHealthResponseDto(
    bool CanConnect,
    bool DbConnected,
    string? QuickCheck,
    long DatabaseBytes,
    long WalBytes,
    int Users,
    int Characters,
    int ActiveMarketListings,
    int PendingPayouts,
    int LiveEvents,
    int EconomyAuditLogs,
    AdminHubMetricsDto Hub,
    AdminInstanceSummaryDto Instances,
    IReadOnlyList<string> Modules,
    double WorkingSetMb,
    double UptimeSeconds);

public sealed record ServerStatusDto(
    bool IsAcceptingPlayers,
    string Status,
    string? Reason,
    DateTimeOffset? UpdatedAtUtc,
    string? UpdatedBy,
    int ActiveInstances);

public sealed record ServerStopRequestDto(
    string? Reason = null,
    bool DrainInstances = true);

public sealed record ServerControlActionResponseDto(
    ServerStatusDto Server,
    int DrainedInstances,
    string Message);

public sealed record AdminInstanceDetailDto(
    Guid InstanceId,
    Guid CharacterId,
    string CharacterName,
    Guid OwnerUserId,
    string Archetype,
    int PlayerLevel,
    string AreaId,
    string AreaName,
    string ChannelId,
    int ConnectedClients,
    int ActiveMonsters,
    double LastTickDurationMs,
    double MaxTickDurationMs,
    long DroppedBroadcasts,
    bool IsDirty,
    DateTimeOffset LastActivityUtc);

public sealed record AdminCharacterSummaryDto(
    Guid CharacterId,
    string Name,
    string Archetype,
    int Level,
    string CurrentAreaId,
    int HighestEndgameTier,
    int HighestSpireFloor,
    double PlaytimeSeconds,
    DateTimeOffset UpdatedAtUtc);

public sealed record AdminUserSummaryDto(
    Guid UserId,
    string Username,
    string Email,
    string Role,
    DateTimeOffset CreatedAtUtc,
    int CharacterCount,
    int ActiveInstances,
    bool IsOnline,
    IReadOnlyList<AdminCharacterSummaryDto> Characters);

public sealed record AdminUpdateUserRoleRequestDto(string Role);

public sealed record AdminReasonRequestDto(string? Reason = null);

public sealed record AdminCatalogCountsDto(
    int Monsters,
    int MonsterMods,
    int RarePacks,
    int Affixes,
    int MapModifiers,
    int BaseItems,
    int UniqueItems,
    int Skills,
    int Supports,
    int Maps,
    int Quests,
    int Npcs,
    int LoreEntries);

public sealed record AdminMonsterModSummaryDto(
    string Id,
    string Name,
    string Scope,
    int Weight,
    int MinAreaLevel,
    float RewardBonusMultiplier,
    IReadOnlyList<string> AllowedTags,
    IReadOnlyList<string> ExcludedModIds,
    string ModifierSummary);

public sealed record AdminRarePackSummaryDto(
    string PackId,
    string Name,
    string TelegraphColorHex,
    string CounterplayHint,
    float MaxEhpMultiplierCap,
    IReadOnlyList<string> PreferredScopes,
    string AuraSummary);

public sealed record AdminMapModifierSummaryDto(
    string Id,
    string Name,
    string Scope,
    int Weight,
    string ModifierSummary);

public sealed record AdminCatalogOverviewDto(
    string SchemaVersion,
    string ContentVersion,
    string ContentHash,
    string DataSource,
    bool IsFrozen,
    bool ValidationPassed,
    int ValidationErrorCount,
    int ValidationWarningCount,
    IReadOnlyList<string> ValidationWarnings,
    AdminCatalogCountsDto Counts,
    IReadOnlyList<AdminMonsterModSummaryDto> MonsterMods,
    IReadOnlyList<AdminRarePackSummaryDto> RarePacks,
    IReadOnlyList<AdminMapModifierSummaryDto> MapModifiers,
    IReadOnlyList<AdminAffixSummaryDto>? Affixes = null);

/// <summary>Admin Catalog Affix Inspector row; <c>TierSummary</c> condenses tier and roll bounds, e.g. "T4..T1 (iLv 1..60): +15..95 Health".</summary>
public sealed record AdminAffixSummaryDto(
    string Id,
    string Name,
    string Slot,
    string Scope,
    string StatGroup,
    int Weight,
    IReadOnlyList<string> Tags,
    string TierSummary);

public sealed record AdminMarketListingDto(
    Guid Id,
    Guid SellerUserId,
    string SellerCharacterName,
    string DisplayName,
    string BaseItemId,
    string Slot,
    string Rarity,
    int ItemLevel,
    string PriceOrbType,
    int PriceAmount,
    string Status,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? SoldAtUtc);

public sealed record AdminActionResultDto(bool Success, string Message);

export type { components as OpenApiComponents, paths as OpenApiPaths } from "./generated";

export interface Vec2Dto {
  x: number;
  y: number;
}

export interface UserProfileDto {
  id: string;
  username: string;
  email: string;
  role: string;
  createdAtUtc: string;
}

export interface AuthResponse {
  accessToken: string;
  refreshToken: string;
  accessTokenExpiresAtUtc: string;
  user: UserProfileDto;
}

export interface CharacterSummaryDto {
  id: string;
  name: string;
  archetype: string;
  level: number;
  currentAreaId: string;
  playtimeSeconds: number;
  updatedAtUtc: string;
  lastChannelId: string;
}

export interface ChannelSummaryDto { id: string; code: string; name: string; region: string; kind: string; description: string; onlinePlayers: number; maxPlayers: number; loadStatus: "Smooth" | "Busy" | "Crowded" | "Full"; areaPopulation: Record<string, number>; }
export interface OtherPlayerDto { characterId: string; name: string; archetype: string; level: number; position: Vec2Dto; health: number; maxHealth: number; isAlive: boolean; inCombat: boolean; areaId: string; }
export interface ChannelChatMessageDto { id: string; channelId: string; scope: "Channel" | "Area" | "Party"; areaId: string; senderCharacterId: string; senderName: string; senderArchetype: string; message: string; sentAtUtc: string; }

export interface MapInteractiveDto {
  id: string;
  kind: string;
  position: Vec2Dto;
  displayName: string;
  isActivated: boolean;
  isCorruptedShrine: boolean;
  guardingWaveSpawned: boolean;
  displayNameKey?: string | null;
  displayNameArgs?: StatusToastArgDto[] | null;
  resourceCategory?: string | null;
  resourceTier?: number;
  isRareNode?: boolean;
  guardianActive?: boolean;
}

export interface MapSceneDto { id: string; sceneKind: string; center: Vec2Dto; radiusMeters: number; biomeProfile: string; label: string; hasAmbush: boolean; ambushTriggered?: boolean; }
export interface MapBreakableDto { id: string; breakableType: string; position: Vec2Dto; isBroken: boolean; }

export interface MapPropDto {
  id: string;
  propType: string;
  position: Vec2Dto;
  scale: number;
  blocksMovement: boolean;
  collisionRadius: number;
  variant?: string;
}

export interface ActiveFieldInstanceDto {
  zoneId: string; areaId: string; tier: number; occupantCount: number; isDormant: boolean; remainingTtlSeconds: number; isPartyZone: boolean;
}

export interface ItemNamePartsDto {
  baseNameKey: string;
  topPrefixNameKey?: string | null;
  topSuffixNameKey?: string | null;
  uniqueNameKey?: string | null;
  uniqueFlavorKey?: string | null;
  hasMiPrefix?: boolean;
  miNameKey?: string | null;
  miNameFallback?: string | null;
  miFlavorKey?: string | null;
}

export interface StatusToastArgDto {
  value: string;
  key?: string | null;
  itemNameParts?: ItemNamePartsDto | null;
  items?: StatusToastDto[] | null;
}

export interface StatusToastDto {
  messageKey: string;
  args?: StatusToastArgDto[] | null;
}

export interface MapTerrainSnapshot {
  isTown?: boolean; fieldZoneId?: string | null; instanceTtlSeconds?: number | null;
  channelId: string; channelName: string; isPrivateInstance: boolean;
  areaId: string;
  areaName: string;
  areaNameKey?: string | null;
  tileset: string;
  areaSeed: number;
  originX: number;
  originY: number;
  width: number;
  height: number;
  tilesBase64: string;
  activeCheckpoint: Vec2Dto;
  exitPortalPosition: Vec2Dto | null;
  nextExitAreaId: string | null;
  nextExitAreaNameKey?: string | null;
  isExitUnlocked: boolean;
  effectiveMonsterLevel: number;
  currentEndgameTier: number;
  highestTierUnlocked: number;
  activeMapModifiers: string[];
  activeMapModifierKeys?: string[] | null;
  questObjective: string;
  questObjectiveKey?: string | null;
  interactives: MapInteractiveDto[];
  props?: MapPropDto[];
  scenes?: MapSceneDto[];
  biomeProfile?: string;
  /** Wave 2B2: every distinct hub/zone exit portal keyed by destination area id. */
  exitPortalPositions?: Record<string, Vec2Dto> | null;
  elevationBase64?: string | null;
}

/** Ground telegraph geometry kind shared by hazards and committed monster casts. */
export type TelegraphShapeKind = 'Circle' | 'Cone' | 'Line';

export interface ActiveStatusDto {
  statusId: string;
  name: string;
  nameKey?: string | null;
  category: string;
  damageType: string;
  remainingSeconds: number;
  durationSeconds: number;
  stacks?: number;
  dps?: number;
}

export interface ActiveCastDto {
  skillId: string;
  skillName: string;
  skillNameKey?: string | null;
  elapsedSeconds: number;
  totalSeconds: number;
  targetPosition: Vec2Dto;
}

export interface FlaskStateDto {
  name: string;
  currentCharges: number;
  maxCharges: number;
  cooldownRemainingSeconds: number;
  maxCooldownSeconds: number;
}

export interface ActiveHazardDto {
  hazardId: string;
  name: string;
  center: Vec2Dto;
  radiusMeters: number;
  damageType: string;
  isTelegraphing: boolean;
  isActive: boolean;
  phaseRemainingSeconds: number;
  phaseTotalSeconds?: number;
  zoneIndex?: number;
  nameKey?: string | null;
  /** Wave 2B2: full length of the current phase so late joiners render the correct fill ratio. */
  totalSeconds?: number;
  shape?: TelegraphShapeKind | string;
  direction?: Vec2Dto | null;
  /** Line: lane width in meters. Cone: full arc in degrees. */
  width?: number;
}

export interface TrackedQuestSummaryDto {
  questId: string;
  title: string;
  titleKey?: string | null;
  status: string;
  targetAreaId?: string | null;
  turnInNpcName?: string | null;
  turnInNpcNameKey?: string | null;
  objectiveSummary: string;
  objectiveKey?: string | null;
  objectiveCurrentCount?: number | null;
  objectiveRequiredCount?: number | null;
  isReadyToTurnIn?: boolean;
  summaryKey?: string | null;
}

export interface AudioVfxEventDto {
  sequence: number;
  key: string;
}

export interface HubFeedbackDto {
  code: string;
  message: string;
  method: string;
  retryAfterMs?: number;
  messageKey?: string | null;
}

export interface PlayerTickDto {
  id: string;
  name: string;
  archetype: string;
  level: number;
  experienceTotal: number;
  currentLevelFloorXp: number;
  nextLevelXp: number;
  position: Vec2Dto;
  moveTarget: Vec2Dto | null;
  health: number;
  maxHealth: number;
  mana: number;
  maxMana: number;
  energyShield: number;
  maxEnergyShield: number;
  isAlive: boolean;
  inCombat: boolean;
  unspentAttributePoints: number;
  unspentPassivePoints: number;
  skillCooldowns: Record<string, number>;
  flaskCooldowns: Record<string, number>;
  respawnGraceRemainingSeconds?: number;
  energy?: number;
  maxEnergy?: number;
  isEnergyShieldRecharging?: boolean;
  moveSpeedMeters?: number;
  isStunned?: boolean;
  isFrozen?: boolean;
  activeCast?: ActiveCastDto | null;
  activeStatuses?: ActiveStatusDto[];
  flasks?: Record<string, FlaskStateDto>;
  buildVersion?: number;
  townReturnAreaId?: string | null;
  basicAttackRangeMeters?: number;
}

export interface MonsterTickDto {
  id: string;
  templateId: string;
  name: string;
  nameKey?: string | null;
  kind: string;
  rarity?: string;
  level: number;
  position: Vec2Dto;
  health: number;
  maxHealth: number;
  isImmuneToDamage: boolean;
  dotCount: number;
  bossPhase: number;
  aiState?: string;
  affixNames?: string[];
  affixNameKeys?: string[] | null;
  activeStatuses?: ActiveStatusDto[];
  resistances?: Record<string, number>;
  isStunned?: boolean;
  isFrozen?: boolean;
  telegraphSkillName?: string | null;
  telegraphSkillNameKey?: string | null;
  telegraphRemainingSeconds?: number;
  telegraphTotalSeconds?: number;
  telegraphRadiusMeters?: number;
  bossMaxPhases?: number;
  rarePackId?: string | null;
  rarePackNameKey?: string | null;
  rarePackColorHex?: string | null;
  rarePackCounterplayKey?: string | null;
  bossChoreographyState?: string | null;
  bossIsVulnerable?: boolean;
  bossIsEnraged?: boolean;
  telegraphShape?: TelegraphShapeKind | string | null;
  telegraphOrigin?: Vec2Dto | null;
  telegraphDirection?: Vec2Dto | null;
  telegraphTargetPosition?: Vec2Dto | null;
  telegraphRadius?: number;
  telegraphWidth?: number;
  bossVulnerableRemainingSeconds?: number;
}

export interface GroundLootDto {
  itemInstanceId: string;
  displayName: string;
  baseItemId: string;
  uniqueId: string | null;
  rarity: string;
  position: Vec2Dto;
  category?: string;
  monsterInfrequentId?: string | null;
  itemLevel?: number;
  slot?: string;
  itemClass?: string;
  requiredLevel?: number;
  attachedComponentId?: string | null;
  affixPreview?: string[];
  nameParts?: ItemNamePartsDto | null;
}

export interface FloatingNumberDto {
  text: string;
  position: Vec2Dto;
  isCritical: boolean;
  isDot: boolean;
  isImmune: boolean;
  remainingSeconds: number;
  totalSeconds: number;
  delaySeconds?: number;
  messageKey?: string | null;
  args?: StatusToastArgDto[] | null;
  /** Optional damage element used to tint normal hit numbers (Fire, Cold, Lightning, Acid, Chaos, Physical). */
  damageType?: string | null;
}

export interface VisualPingDto {
  center: Vec2Dto;
  radiusMeters: number;
  damageType: string;
  isBeneficial: boolean;
  remainingSeconds: number;
  totalSeconds: number;
  skillId?: string;
  origin?: Vec2Dto | null;
  impactDelaySeconds?: number;
  hitTargetIds?: string[] | null;
  hitPositions?: Vec2Dto[] | null;
  anyCritical?: boolean;
  sequence?: number;
  rangeMeters?: number;
  lineWidthMeters?: number;
  coneAngleDegrees?: number;
}

export interface WorldTickSnapshot {
  channelId: string; channelName: string; isPrivateInstance: boolean; otherPlayers: OtherPlayerDto[];
  instanceId: string;
  characterId: string;
  serverTick: number;
  elapsedSeconds: number;
  areaId: string;
  areaSeed: number;
  isBossDoorLocked: boolean;
  isExitUnlocked: boolean;
  player: PlayerTickDto;
  monsters: MonsterTickDto[];
  groundLoot: GroundLootDto[];
  floatingNumbers: FloatingNumberDto[];
  visualPings: VisualPingDto[];
  exploredBase64: string | null;
  recentAudioVfx: string[];
  lastStatusToast: string;
  lastStatusToastStructured?: StatusToastDto | null;
  lastStatusToastSequence?: number;
  interactives: MapInteractiveDto[];
  activeHazards?: ActiveHazardDto[];
  trackedQuest?: TrackedQuestSummaryDto | null;
  audioVfxEvents?: AudioVfxEventDto[];
  spireFloor?: SpireFloorDto | null;
  breakables?: MapBreakableDto[];
}

export interface TooltipLineDto {
  text: string;
  colorHex: string;
  modeLabel: string;
  section?: string | null;
  affixSlot?: string | null;
  affixName?: string | null;
  tier?: number | null;
  scope?: string | null;
  rollRange?: string | null;
  isAugmented?: boolean;
  messageKey?: string | null;
  messageArgs?: StatusToastArgDto[] | null;
}

export interface ItemSummaryDto {
  instanceId: string;
  baseItemId: string;
  uniqueId: string | null;
  displayName: string;
  slot: string;
  itemClass: string;
  rarity: string;
  itemLevel: number;
  width: number;
  height: number;
  gridX: number;
  gridY: number;
  attachedComponentId: string | null;
  monsterInfrequentId: string | null;
  requiredLevel: number;
  affixLines: TooltipLineDto[];
  compareLines: TooltipLineDto[];
  nameParts?: ItemNamePartsDto | null;
}

export interface SkillSlotDto {
  slotIndex: number;
  skillId: string;
  skillName: string;
  skillNameKey?: string | null;
  supportIds: string[];
  manaCost: number;
  cooldownSeconds: number;
  estimatedDps: number;
  damageType: string;
  rangeMeters?: number;
  areaOfEffectMeters?: number;
  castTimeSeconds?: number;
  resourceType?: string;
  targeting?: string;
  tags?: string[];
}

export interface DerivedStatsDto {
  maxHealth: number;
  maxMana: number;
  maxEnergyShield: number;
  strength: number;
  dexterity: number;
  intelligence: number;
  accuracy: number;
  evasion: number;
  armour: number;
  critChance: number;
  critMultiplier: number;
  blockChance: number;
  resistances: Record<string, number>;
  blockEffectiveness?: number;
  critAvoidance?: number;
  attackSpeedMultiplier?: number;
  spellSpeedMultiplier?: number;
  cooldownReductionPercent?: number;
  resourceCostMultiplier?: number;
  estimatedPhysicalReduction?: number;
  estimatedHitChance?: number;
  estimatedEvadeChance?: number;
  healthRegenInCombat?: number;
  healthRegenOutOfCombat?: number;
  manaRegenInCombat?: number;
  manaRegenOutOfCombat?: number;
  energyShieldRechargePerSecond?: number;
  baseStrength?: number;
  baseDexterity?: number;
  baseIntelligence?: number;
  rawResistances?: Record<string, number>;
  penetrations?: Record<string, number>;
}

export interface InventoryAndBuildSnapshot {
  activeFieldZoneId?: string | null;
  activeFieldInstances?: ActiveFieldInstanceDto[] | null;
  characterId: string;
  characterName: string;
  archetype: string;
  level: number;
  unspentAttributePoints: number;
  unspentPassivePoints: number;
  totalPassivePointsEarned: number;
  equipment: Record<string, ItemSummaryDto>;
  bagItems: ItemSummaryDto[];
  overflowItems: ItemSummaryDto[];
  currencyStash: Record<string, number>;
  componentStash: Record<string, number>;
  skillBar: SkillSlotDto[];
  unlockedSkillIds: string[];
  unlockedSupportIds: string[];
  allocatedPassiveIds: string[];
  fishboneNodeRanks: Record<string, number>;
  derivedStats: DerivedStatsDto;
  unlockedWaypointIds: string[];
  clearedAreaIds: string[];
  completedActIds: string[];
  currentAreaId: string;
  currentEndgameTier: number;
  highestTierUnlocked: number;
  lastStatusToast: string;
  lastStatusToastStructured?: StatusToastDto | null;
  lastStatusToastSequence?: number;
  quests?: QuestSnapshotDto[];
  npcQuestMarkers?: Record<string, string>;
  unlockedLoreIds?: string[];
  unlockedAchievementIds?: string[];
  townReturnAreaId?: string | null;
  bestiaryEntries?: BestiaryEntryDto[];
  materialMastery?: MaterialMasteryDto[];
  unlockedBlueprintIds?: string[];
  highestSpireFloor?: number;
  activeSpireFloor?: SpireFloorDto | null;
  lastTownAreaId?: string | null;
  vigor?: number;
  maxVigor?: number;
  gatheringMastery?: Record<string, number>;
  activeElixirs?: Record<string, number>;
  familyMasteries?: FamilyMasteryDto[];
}

export interface FamilyMasteryDto {
  family: string;
  totalKills: number;
  tier: number;
  damageBonusPercent: number;
  nextTierKills: number;
}

export interface BestiaryEntryDto {
  monsterId: string;
  killCount: number;
  intelLevel: string;
  weaknessIntelUnlocked: boolean;
  tacticalIntelUnlocked: boolean;
}

export interface MaterialMasteryDto {
  family: string;
  xp: number;
  rank: number;
  yieldMultiplier: number;
}

export interface SpireFloorDto {
  floorNumber: number;
  floorSeed: number;
  effectiveMonsterLevel: number;
  hpMultiplier: number;
  damageMultiplier: number;
  mapModifierCount: number;
  isBossMilestone: boolean;
  milestoneBossId?: string | null;
  rewardComponentCount: number;
  isCleared: boolean;
}

export interface CrucibleActionResponse {
  success: boolean;
  message: string;
  outcome: string;
  blueprintId?: string | null;
  producedId?: string | null;
  matchedMaterials: number;
  build: InventoryAndBuildSnapshot;
  messageStructured?: StatusToastDto | null;
}

export interface CatalogLoreEntryDto {
  id: string;
  kind: string;
  name: string;
  nameKey: string;
  bodyKey: string;
  introKey: string;
  unlockEvent: string;
  unlockRefId: string;
  hidden: boolean;
}

export interface CatalogAchievementDto {
  id: string;
  name: string;
  nameKey: string;
  description: string;
  descriptionKey: string;
  category: string;
  hidden: boolean;
  rewardText: string;
  rewardTextKey?: string | null;
}

export interface CatalogActDto {
  id: string;
  order: number;
  title: string;
  titleKey: string;
  flavor: string;
  flavorKey: string;
  areaIds: string[];
}

export interface CatalogMonsterDto {
  id: string;
  name: string;
  nameKey: string;
  kind: string;
  maxHealth: number;
  baseDamage: number;
  resistances: Record<string, number>;
}

export interface CatalogCrucibleRecipeDto {
  blueprintId: string;
  resultComponentId: string;
  requiredMaterials: string[];
  requiredMasteryRank: number;
  primaryFamily: string;
}

export interface QuestObjectiveSnapshotDto {
  id: string;
  description: string;
  descriptionKey?: string | null;
  currentCount: number;
  requiredCount: number;
  optional: boolean;
  completed: boolean;
}

export interface QuestSnapshotDto {
  id: string;
  actId: string;
  category: string;
  title: string;
  titleKey?: string | null;
  summary: string;
  summaryKey?: string | null;
  status: string;
  giverNpcId?: string | null;
  turnInNpcId?: string | null;
  targetAreaId?: string | null;
  objectives: QuestObjectiveSnapshotDto[];
  rewardXp: number;
  rewardFlameDust: number;
}

export interface EnterWorldResponse {
  instanceId: string;
  mapTerrain: MapTerrainSnapshot;
  worldTick: WorldTickSnapshot;
  build: InventoryAndBuildSnapshot;
  channel: ChannelSummaryDto;
  recentChat: ChannelChatMessageDto[];
}
export interface SwitchChannelResponse extends EnterWorldResponse {
  success: boolean;
  message: string;
  messageStructured?: StatusToastDto | null;
}

export interface ActionBuildResponse {
  success: boolean;
  message: string;
  build: InventoryAndBuildSnapshot;
  messageStructured?: StatusToastDto | null;
}

export interface ActionWorldResponse {
  success: boolean;
  message: string;
  mapTerrain: MapTerrainSnapshot;
  worldTick: WorldTickSnapshot;
  build: InventoryAndBuildSnapshot;
  messageStructured?: StatusToastDto | null;
}

export interface CatalogCanonicalCurrencyDto {
  id: string;
  displayName: string;
  iconId: string;
  legacyOrb?: string | null;
  isCraftingOrb: boolean;
  burnFeePercent: number;
  subunitValue: number;
  isPrimaryTradeUnit?: boolean;
  nameKey?: string | null;
  descriptionKey?: string | null;
}

export interface CatalogResponse {
  schemaVersion: string;
  contentVersion: string;
  contentHash?: string | null;
  skills: Array<{
    id: string;
    name: string;
    nameKey?: string | null;
    description: string;
    descriptionKey?: string | null;
    damageType: string;
    resourceCost: number;
    cooldown: number;
    areaOfEffect: number;
    rangeMeters?: number;
    tags: string[];
    requiredLevel: number;
  }>;
  supports: Array<{
    id: string;
    name: string;
    nameKey?: string | null;
    descriptionKey?: string | null;
    requiredTags: string[];
    excludedTags: string[];
  }>;
  passiveNodes: Array<{
    id: string;
    name: string;
    nameKey?: string | null;
    description: string;
    descriptionKey?: string | null;
    branch: string;
    prerequisite: string;
    prerequisiteNodeId: string;
    alternativeNodes: string[];
    isKeystone: boolean;
    uiX?: number;
    uiY?: number;
  }>;
  fishboneNodes: Array<{
    id: string;
    coreSkillId: string;
    name: string;
    nameKey?: string | null;
    description: string;
    descriptionKey?: string | null;
    lane: string;
    columnIndex: number;
    parentNodeId: string;
    exclusiveWithNodeId: string;
    maxRank: number;
    addedProjectilesPerRank?: number;
    addedPiercePerRank?: number;
    areaRadiusBonusPerRank?: number;
    cooldownReductionPerRank?: number;
    convertedDamageType?: string | null;
  }>;
  maps: Array<{
    id: string;
    name: string;
    nameKey?: string;
    kind: string;
    recommendedLevel: number;
    tileset: string;
    layout?: string;
    bossId: string | null;
    exits?: string[];
    isHub?: boolean;
    isPinnacle?: boolean;
    atlasX?: number;
    atlasY?: number;
  }>;
  components: Array<{
    id: string;
    name: string;
    nameKey?: string | null;
    applicableSlots: string[];
    description: string;
    descriptionKey?: string | null;
    targetCoreSkillIds?: string[] | null;
  }>;
  currencies: string[];
  canonicalCurrencies?: CatalogCanonicalCurrencyDto[];
  npcs?: NpcDto[];
  quests?: Array<{
    id: string;
    actId: string;
    category: string;
    title: string;
    titleKey?: string | null;
    giverNpcId?: string | null;
    turnInNpcId?: string | null;
  }>;
  loreEntries?: CatalogLoreEntryDto[];
  achievements?: CatalogAchievementDto[];
  monsters?: CatalogMonsterDto[];
  crucibleRecipes?: CatalogCrucibleRecipeDto[];
  acts?: CatalogActDto[];
}

export interface PartyMemberDto {
  characterId: string;
  userId: string;
  name: string;
  archetype: string;
  level: number;
  areaId: string;
  health: number;
  maxHealth: number;
  isAlive: boolean;
  isLeader: boolean;
}

export interface PartyDto {
  partyId: string;
  leaderCharacterId: string;
  channelId: string;
  members: PartyMemberDto[];
  lootMode?: string;
}

export interface PartyInviteDto {
  inviteId: string;
  partyId: string;
  fromCharacterId: string;
  fromName: string;
  toCharacterId: string;
  channelId: string;
  expiresAtUtc: string;
}

export interface PartyStateDto {
  party: PartyDto | null;
  pendingInvites: PartyInviteDto[];
}

export interface LeaderboardEntryDto {
  rank: number;
  characterId: string;
  characterName: string;
  archetype: string;
  level: number;
  bossKillsCount: number;
  highestEndgameTier: number;
  currentAreaId: string;
  lastChannelId: string;
  playtimeSeconds: number;
  highestSpireFloor?: number;
}

export interface StashItemDto {
  id: string;
  baseItemId: string;
  uniqueId: string | null;
  displayName: string;
  slot: string;
  rarity: string;
  itemLevel: number;
  storedAtUtc: string;
  itemClass?: string;
  requiredLevel?: number;
  attachedComponentId?: string | null;
  monsterInfrequentId?: string | null;
  affixLines?: TooltipLineDto[];
  nameParts?: ItemNamePartsDto | null;
  stackMaterialId?: string | null;
  stackQuantity?: number;
}

export interface MarketListingDto {
  id: string;
  sellerUserId: string;
  sellerCharacterName: string;
  baseItemId: string;
  uniqueId: string | null;
  displayName: string;
  slot: string;
  rarity: string;
  itemLevel: number;
  priceOrbType: string;
  priceAmount: number;
  status: string;
  createdAtUtc: string;
  soldAtUtc: string | null;
  itemClass?: string;
  requiredLevel?: number;
  attachedComponentId?: string | null;
  monsterInfrequentId?: string | null;
  affixLines?: TooltipLineDto[];
  nameParts?: ItemNamePartsDto | null;
  stackMaterialId?: string | null;
  stackQuantity?: number;
}

export interface TownTradeQuoteDto {
  townAreaId: string;
  materialId: string;
  displayName: string;
  tag: "Surplus" | "HighDemand" | "Standard" | string;
  buyPriceDust: number;
  sellPriceDust: number;
  cycleBucket: number;
}

export interface TownTradeBoardDto {
  townAreaId: string;
  cycleBucket: number;
  quotes: TownTradeQuoteDto[];
}

export interface CommissionOrderDto {
  id: string;
  posterUserId: string;
  posterCharacterName: string;
  townAreaId: string;
  materialId: string;
  materialDisplayName: string;
  quantity: number;
  escrowDustAmount: number;
  status: string;
  fulfillerCharacterName?: string | null;
  deliveryClaimed: boolean;
  createdAtUtc: string;
  completedAtUtc?: string | null;
}

export interface PendingPayoutDto {
  id: string;
  orbType: string;
  amount: number;
  sourceDescription: string;
  createdAtUtc: string;
  sourceStructured?: StatusToastDto | null;
}

export interface EconomyActionResult {
  success: boolean;
  message: string;
  statusCode: number;
  build?: InventoryAndBuildSnapshot | null;
  messageStructured?: StatusToastDto | null;
}

export interface LocaleResponse {
  locale: string;
  entries: Record<string, string>;
}

export interface NpcDialogueLineDto {
  id: string;
  voiceCode: string;
  text: string;
  unlockCondition?: string | null;
  textKey?: string | null;
}

export interface NpcDto {
  id: string;
  name: string;
  title: string;
  faction: string;
  areaId: string;
  worldX: number;
  worldY: number;
  role: string;
  quickActionScreen?: string | null;
  spriteId: string;
  lines: NpcDialogueLineDto[];
  nameKey?: string | null;
  titleKey?: string | null;
  factionKey?: string | null;
}

export interface LiveEventDto { id: string; code: string; title: string; description: string; eventType: LiveEventType; modifierValue: number; startsAtUtc: string | null; endsAtUtc: string | null; isActive: boolean; }
export type LiveEventType = "BonusXp" | "BonusComponentDrop" | "SpireSurge" | "BossInvasion" | "Announcement";
export interface CreateLiveEventRequest { code: string; title: string; description: string; eventType: LiveEventType; modifierValue: number; startsAtUtc?: string; endsAtUtc?: string; isActive: boolean; }
export interface DeepHealthDto {
  canConnect: boolean;
  dbConnected: boolean;
  quickCheck: string;
  databaseBytes: number;
  walBytes: number;
  users: number;
  characters: number;
  activeMarketListings: number;
  pendingPayouts: number;
  liveEvents: number;
  economyAuditLogs: number;
  hub: {
    activeConnections: number;
    rateLimitedCalls?: number;
    rejectedInvalidPayloads?: number;
    rejectedRateLimit?: number;
    rejectedInvalidPayload?: number;
  };
  instances: {
    activeInstances: number;
    totalConnectedClients: number;
    avgTickMs: number;
    maxTickMs: number;
    totalDroppedBroadcasts: number;
  };
  modules: string[];
  workingSetMb: number;
  uptimeSeconds: number;
}
export interface AdminInstanceDetailDto {
  instanceId: string;
  characterId: string;
  characterName: string;
  ownerUserId: string;
  archetype: string;
  playerLevel: number;
  areaId: string;
  areaName: string;
  channelId: string;
  connectedClients: number;
  activeMonsters: number;
  lastTickDurationMs: number;
  maxTickDurationMs: number;
  droppedBroadcasts: number;
  isDirty: boolean;
  lastActivityUtc: string;
}
export interface AdminCharacterSummaryDto {
  characterId: string;
  name: string;
  archetype: string;
  level: number;
  currentAreaId: string;
  highestEndgameTier: number;
  highestSpireFloor: number;
  playtimeSeconds: number;
  updatedAtUtc: string;
}
export interface AdminUserSummaryDto {
  userId: string;
  username: string;
  email: string;
  role: string;
  createdAtUtc: string;
  characterCount: number;
  activeInstances: number;
  isOnline: boolean;
  characters: AdminCharacterSummaryDto[];
}
export interface AdminCatalogCountsDto {
  monsters: number;
  monsterMods: number;
  rarePacks: number;
  affixes: number;
  mapModifiers: number;
  baseItems: number;
  uniqueItems: number;
  skills: number;
  supports: number;
  maps: number;
  quests: number;
  npcs: number;
  loreEntries: number;
}
export interface AdminMonsterModSummaryDto {
  id: string;
  name: string;
  scope: string;
  weight: number;
  minAreaLevel: number;
  rewardBonusMultiplier: number;
  allowedTags: string[];
  excludedModIds: string[];
  modifierSummary: string;
}
export interface AdminRarePackSummaryDto {
  packId: string;
  name: string;
  telegraphColorHex: string;
  counterplayHint: string;
  maxEhpMultiplierCap: number;
  preferredScopes: string[];
  auraSummary: string;
}
export interface AdminMapModifierSummaryDto {
  id: string;
  name: string;
  scope: string;
  weight: number;
  modifierSummary: string;
}
export interface AdminAffixSummaryDto {
  id: string;
  name: string;
  slot: string;
  scope: string;
  statGroup: string;
  weight: number;
  tags: string[];
  tierSummary: string;
}
export interface AdminCatalogOverviewDto {
  schemaVersion: string;
  contentVersion: string;
  contentHash: string;
  dataSource: string;
  isFrozen: boolean;
  validationPassed: boolean;
  validationErrorCount: number;
  validationWarningCount: number;
  validationWarnings: string[];
  counts: AdminCatalogCountsDto;
  monsterMods: AdminMonsterModSummaryDto[];
  rarePacks: AdminRarePackSummaryDto[];
  mapModifiers: AdminMapModifierSummaryDto[];
  affixes?: AdminAffixSummaryDto[];
}
export interface AdminMarketListingDto {
  id: string;
  sellerUserId: string;
  sellerCharacterName: string;
  displayName: string;
  baseItemId: string;
  slot: string;
  rarity: string;
  itemLevel: number;
  priceOrbType: string;
  priceAmount: number;
  status: string;
  createdAtUtc: string;
  soldAtUtc: string | null;
}
export interface AdminActionResultDto {
  success: boolean;
  message: string;
}
export interface EconomyAuditLogDto {
  id: string;
  actionType: string;
  actorUserId: string;
  counterpartyUserId?: string | null;
  characterId?: string | null;
  itemInstanceId?: string | null;
  itemDisplayName: string;
  orbType?: string | null;
  orbDelta: number;
  referenceId?: string | null;
  createdAtUtc: string;
}
export interface EconomyCurrencyBreakdownDto { canonicalId: string; displayName: string; listingCount: number; volumeUnits: number; burnedUnits: number; volumeFlameDust: number; burnedFlameDust: number; }
export interface EconomySummaryDto { activeListings: number; soldListings: number; pendingPayouts: number; burnFeePercent: number; totalVolumeFlameDust: number; totalBurnedFlameDust: number; totalVolumeFormatted: string; totalBurnedFormatted: string; byCurrency: EconomyCurrencyBreakdownDto[]; }
export interface TalkNpcResponse {
  success: boolean;
  message: string;
  build: InventoryAndBuildSnapshot;
  lines: NpcDialogueLineDto[];
  messageStructured?: StatusToastDto | null;
}
export interface CharacterSaveAuditEntryDto {
  characterId: string;
  characterName: string;
  hardErrors: number;
  warnings: number;
  codes: string[];
}
export interface AuditSavesResult {
  totalScanned: number;
  cleanCount: number;
  hardErrorCount: number;
  warningCount: number;
  issues: CharacterSaveAuditEntryDto[];
}
export interface DevPromoteSelfResult { userId: string; role: string; message: string; }
export interface ServerStatusDto {
  isAcceptingPlayers: boolean;
  status: string;
  reason?: string | null;
  updatedAtUtc?: string | null;
  updatedBy?: string | null;
  activeInstances: number;
}
export interface ServerControlActionResponseDto {
  server: ServerStatusDto;
  drainedInstances: number;
  message: string;
}

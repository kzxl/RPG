import type {
  ActiveHazardDto,
  CatalogResponse,
  FloatingNumberDto,
  ItemNamePartsDto,
  MapBreakableDto,
  MapInteractiveDto,
  NpcDialogueLineDto,
  NpcDto,
} from "../api/types";
import {
  composeItemNameFromParts,
  formatStatusToast,
  formatTemplate,
  getServerLocaleRevision,
  t,
  tServer,
  type ItemNamePartsLike,
  type UiLang,
} from "../i18n/uiText";

const ARCHETYPE_NAMES: Record<string, Record<UiLang, string>> = {
  ASHWALKER_MALE: { en: "Male Ashwalker", vi: "Tro Hành Giả (Nam)" },
  ASHWALKER_FEMALE: { en: "Female Ashwalker", vi: "Tro Hành Giả (Nữ)" },
  ASHWALKER: { en: "Ashwalker", vi: "Tro Hành Giả" },
  ARCANIST: { en: "Arcanist", vi: "Pháp Sư Tro" },
  VANGUARD: { en: "Vanguard", vi: "Tiên Phong" },
  ASSASSIN: { en: "Assassin", vi: "Sát Thủ" },
};

const SLOT_NAMES: Record<string, Record<UiLang, string>> = {
  MainHand: { en: "Main Hand", vi: "Vũ khí chính" },
  OffHand: { en: "Off Hand", vi: "Tay phụ" },
  Helm: { en: "Helm", vi: "Mũ" },
  Chest: { en: "Chest", vi: "Áo giáp" },
  Gloves: { en: "Gloves", vi: "Găng tay" },
  Boots: { en: "Boots", vi: "Ủng" },
  Amulet: { en: "Amulet", vi: "Dây chuyền" },
  RingLeft: { en: "Left Ring", vi: "Nhẫn trái" },
  RingRight: { en: "Right Ring", vi: "Nhẫn phải" },
  Quiver: { en: "Quiver", vi: "Ống tên" },
};

const RARITY_NAMES: Record<string, Record<UiLang, string>> = {
  Common: { en: "Common", vi: "Thường" },
  Magic: { en: "Magic", vi: "Phép thuật" },
  Rare: { en: "Rare", vi: "Hiếm" },
  Unique: { en: "Unique", vi: "Độc bản" },
};

const ITEM_CLASS_NAMES: Record<string, Record<UiLang, string>> = {
  Wand: { en: "Wand", vi: "Đũa phép" },
  Staff: { en: "Staff", vi: "Trượng" },
  Sword: { en: "Sword", vi: "Kiếm" },
  Dagger: { en: "Dagger", vi: "Dao găm" },
  Bow: { en: "Bow", vi: "Cung" },
  Shield: { en: "Shield", vi: "Khiên" },
  Helm: { en: "Helm", vi: "Mũ" },
  Chest: { en: "Chest", vi: "Áo giáp" },
  Gloves: { en: "Gloves", vi: "Găng tay" },
  Boots: { en: "Boots", vi: "Ủng" },
  Amulet: { en: "Amulet", vi: "Dây chuyền" },
  Ring: { en: "Ring", vi: "Nhẫn" },
  Quiver: { en: "Quiver", vi: "Ống tên" },
};

const MATERIAL_FALLBACK_NAMES: Record<string, Record<UiLang, string>> = {
  MAT_IRONSHARD: { en: "Iron Shard", vi: "Mảnh Sắt" },
  MAT_ASHHIDE: { en: "Ash Hide", vi: "Da Thú Tro" },
  MAT_FALLGLASSDUST: { en: "Fallglass Dust", vi: "Bụi Lưu Ly Tro" },
  MAT_VOIDESSENCE: { en: "Void Essence", vi: "Tinh Hoa Hư Vô" },
  MAT_ASH_SLAG: { en: "Ash Slag", vi: "Xỉ Tro" },
  MAT_ASH_ORE: { en: "Ash Iron Ore", vi: "Quặng Thiết Tro" },
  MAT_EMBER_HERB: { en: "Ember Herb", vi: "Hỏa Tàn Thảo" },
  MAT_FROST_CRYSTAL: { en: "Frost Crystal", vi: "Hàn Băng Tinh" },
  MAT_RARE_HEARTSTONE: { en: "Heartstone Core", vi: "Tâm Thạch Hạch" },
  MAT_ASH_INGOT: { en: "Ash Iron Ingot", vi: "Thỏi Thiết Tro" },
  MAT_FROST_VIAL: { en: "Frost Glass Vial", vi: "Bình Lưu Ly Hàn" },
  CAT_AFFINITY_SEAL: { en: "Affinity Seal Catalyst", vi: "Xúc Tác Ấn Cộng Hưởng" },
  ELX_IRONSKIN: { en: "Ironskin Elixir", vi: "Linh Dược Thiết Bì" },
  ELX_EMBER_FURY: { en: "Ember Fury Elixir", vi: "Linh Dược Hỏa Nộ" },
  ELX_WARD_BREAKER: { en: "Wardbreaker Elixir", vi: "Linh Dược Phá Hộ" },
  ELX_HUNTER_DRAUGHT: { en: "Hunter's Draught", vi: "Huyết Tửu Thợ Săn" },
};

const WORLD_RECIPE_FALLBACK_NAMES: Record<string, Record<UiLang, string>> = {
  RCP_SMELT_ASH_INGOT: { en: "Smelt Ash Iron Ingot", vi: "Luyện Thỏi Thiết Tro" },
  RCP_SMELT_FROST_VIAL: { en: "Blow Frost Glass Vial", vi: "Thổi Bình Lưu Ly Hàn" },
  RCP_BREW_IRONSKIN: { en: "Brew Ironskin Elixir", vi: "Chế Linh Dược Thiết Bì" },
  RCP_BREW_EMBER_FURY: { en: "Brew Ember Fury Elixir", vi: "Chế Linh Dược Hỏa Nộ" },
  RCP_BREW_WARD_BREAKER: { en: "Brew Wardbreaker Elixir", vi: "Chế Linh Dược Phá Hộ" },
  RCP_BREW_HUNTER_DRAUGHT: { en: "Brew Hunter's Draught", vi: "Chế Huyết Tửu Thợ Săn" },
  RCP_FORGE_AFFINITY_SEAL: { en: "Forge Affinity Seal", vi: "Rèn Ấn Cộng Hưởng" },
};

export function getWorldRecipeDisplayName(recipeId: string, fallback: string, lang: UiLang): string {
  const key = `loc.rcp.${recipeId.toLowerCase()}.name`;
  const fb = WORLD_RECIPE_FALLBACK_NAMES[recipeId]?.[lang] ?? fallback;
  return tServer(lang, key, fb);
}

export function getGatheringProfessionLabel(prof: string, lang: UiLang): string {
  switch (prof) {
    case "Mining": return t(lang, "gatheringMining");
    case "Herbalism": return t(lang, "gatheringHerbalism");
    case "RelicSalvaging":
    case "Relic": return t(lang, "gatheringRelic");
    default: return prof;
  }
}

export function getWorldRecipeCategoryLabel(cat: string, lang: UiLang): string {
  switch (cat) {
    case "Smelting": return t(lang, "recipeCatSmelting");
    case "Alchemy": return t(lang, "recipeCatAlchemy");
    case "Catalyst": return t(lang, "recipeCatCatalyst");
    default: return cat;
  }
}

const DAMAGE_TYPE_NAMES: Record<string, Record<UiLang, string>> = {
  Physical: { en: "Physical", vi: "Vật lý" },
  Fire: { en: "Fire", vi: "Lửa" },
  Cold: { en: "Cold", vi: "Băng" },
  Lightning: { en: "Lightning", vi: "Sét" },
  Chaos: { en: "Chaos", vi: "Hỗn mang" },
  Acid: { en: "Acid", vi: "Axit" },
};

const QUEST_STATUS_NAMES: Record<string, Record<UiLang, string>> = {
  Locked: { en: "Locked", vi: "Đã khóa" },
  Available: { en: "Available", vi: "Có thể nhận" },
  Active: { en: "In Progress", vi: "Đang thực hiện" },
  InProgress: { en: "In Progress", vi: "Đang thực hiện" },
  ReadyToTurnIn: { en: "Ready to Turn In", vi: "Sẵn sàng trả" },
  Completed: { en: "Completed", vi: "Hoàn thành" },
};

const AREA_FALLBACK_NAMES: Record<string, string> = {
  AR01: "Ashen Fields",
  AR02: "Sunken Crypt",
  AR03: "Warlord's Keep",
  AR04: "Hearthfall Sanctuary",
  AR05: "The Glass March",
  AR06: "Cinderwatch Bastion",
  AR07: "Drowned Ossuary",
  AR08: "Pass of Spears",
  AR09: "Ashglass Caldera",
  AR10: "Stillmere",
  AR11: "Roarcliff",
  AR12: "Weeping Fen",
  AR13: "Deepmouth",
  AR14: "The Sundered Mile",
  AR15: "Ironwatch Camp",
  AR16: "Frosthollow Haven",
};

const SCREEN_NAMES: Record<string, Record<UiLang, string>> = {
  Inventory: { en: "Satchel & Crafting", vi: "Túi đồ & Chế tạo" },
  Map: { en: "World Atlas", vi: "Bản đồ Thế giới" },
  Market: { en: "Player Market", vi: "Chợ Người chơi" },
  Stash: { en: "Shared Vault", vi: "Kho chung" },
  Character: { en: "Character Sheet", vi: "Bảng Nhân vật" },
  Lore: { en: "Journal & Quests", vi: "Nhật ký & Nhiệm vụ" },
};

export function getArchetypeLabel(archetype: string, lang: UiLang): string {
  return ARCHETYPE_NAMES[(archetype ?? "").toUpperCase()]?.[lang] ?? archetype.replace(/_/g, " ");
}

export function getSlotLabel(slot: string, lang: UiLang): string {
  return SLOT_NAMES[slot]?.[lang] ?? slot;
}

export function getRarityLabel(rarity: string, lang: UiLang): string {
  return RARITY_NAMES[rarity]?.[lang] ?? rarity;
}

export function getItemClassLabel(itemClass: string, lang: UiLang): string {
  return ITEM_CLASS_NAMES[itemClass]?.[lang] ?? itemClass;
}

export function getLootCategoryLabel(category: string, lang: UiLang): string {
  switch (category) {
    case "Equipment": return t(lang, "catEquipment");
    case "Currency": return t(lang, "catCurrency");
    case "FlameCrystal": return t(lang, "catFlameCrystal");
    case "Component": return t(lang, "catComponent");
    case "AshmarkedRelic": return t(lang, "catAshmarkedRelic");
    case "Unique": return t(lang, "catUnique");
    default: return category;
  }
}

export function getAffixSlotLabel(slot: string, lang: UiLang): string {
  switch (slot) {
    case "Prefix": return t(lang, "affixSlotPrefix");
    case "Suffix": return t(lang, "affixSlotSuffix");
    case "Implicit": return t(lang, "affixSlotImplicit");
    case "Unique": return t(lang, "affixSlotUnique");
    case "Relic": return t(lang, "affixSlotRelic");
    case "Component": return t(lang, "affixSlotComponent");
    default: return slot;
  }
}

export function getAffixScopeLabel(scope: string, lang: UiLang): string {
  if (scope === "Local") return t(lang, "scopeLocal");
  if (scope === "Global") return t(lang, "scopeGlobal");
  return scope;
}

export function getDamageTypeLabel(damageType: string, lang: UiLang): string {
  return DAMAGE_TYPE_NAMES[damageType]?.[lang] ?? damageType;
}

export function getQuestStatusLabel(status: string, lang: UiLang): string {
  return QUEST_STATUS_NAMES[status]?.[lang] ?? status;
}

export function getScreenLabel(screen: string, lang: UiLang): string {
  return SCREEN_NAMES[screen]?.[lang] ?? screen;
}

export function getAreaDisplayName(
  areaId: string,
  catalog?: CatalogResponse | null,
  lang: UiLang = "en",
  areaNameKey?: string | null,
  fallbackName?: string
): string {
  const def = catalog?.maps.find((m) => m.id === areaId);
  const key = areaNameKey ?? def?.nameKey ?? (areaId ? `loc.map.${areaId.toLowerCase()}.name` : "");
  const enFallback = fallbackName ?? def?.name ?? AREA_FALLBACK_NAMES[areaId] ?? areaId;
  return key ? tServer(lang, key, enFallback) : enFallback;
}

export function getMapModifierDisplayName(
  modKey: string | null | undefined,
  lang: UiLang,
  fallback?: string
): string {
  if (modKey) return tServer(lang, modKey, fallback ?? modKey);
  return fallback ?? "";
}

export function getMonsterDisplayName(
  monster: { templateId: string; name: string; nameKey?: string | null },
  lang: UiLang
): string {
  const key = monster.nameKey ?? (monster.templateId ? `loc.mon.${monster.templateId.toLowerCase()}.name` : "");
  return key ? tServer(lang, key, monster.name) : monster.name;
}

export function getMonsterAffixDisplayName(
  affixKey: string | null | undefined,
  lang: UiLang,
  fallback?: string
): string {
  if (affixKey) return tServer(lang, affixKey, fallback ?? affixKey);
  return fallback ?? "";
}

export function getStatusDisplayName(
  status: { statusId: string; name: string; nameKey?: string | null },
  lang: UiLang
): string {
  const key = status.nameKey ?? (status.statusId ? `loc.ste.${status.statusId.toLowerCase()}.name` : "");
  return key ? tServer(lang, key, status.name) : status.name;
}

export function formatItemDisplayName(
  lang: UiLang,
  nameParts: ItemNamePartsDto | ItemNamePartsLike | null | undefined,
  fallbackDisplayName: string
): string {
  return composeItemNameFromParts(lang, nameParts, fallbackDisplayName);
}

export function getItemFlavorText(
  nameParts: ItemNamePartsDto | ItemNamePartsLike | null | undefined,
  lang: UiLang,
  fallback: string
): string {
  const key = nameParts?.uniqueFlavorKey ?? nameParts?.miFlavorKey;
  return key ? tServer(lang, key, fallback) : fallback;
}

// Per-frame canvas label caches (zero string building on hit; O(1) invalidation on lang/locale change).
let itemCanvasCacheLang: UiLang | null = null;
let itemCanvasCacheRev = -1;
const itemCanvasNameCache = new Map<string, string>();
const MAX_CANVAS_LABEL_CACHE = 512;

export function getCachedItemDisplayName(
  itemInstanceId: string,
  lang: UiLang,
  nameParts: ItemNamePartsDto | ItemNamePartsLike | null | undefined,
  fallbackDisplayName: string
): string {
  const rev = getServerLocaleRevision();
  if (itemCanvasCacheLang !== lang || itemCanvasCacheRev !== rev) {
    itemCanvasNameCache.clear();
    itemCanvasCacheLang = lang;
    itemCanvasCacheRev = rev;
  }
  const hit = itemCanvasNameCache.get(itemInstanceId);
  if (hit !== undefined) return hit;
  if (itemCanvasNameCache.size >= MAX_CANVAS_LABEL_CACHE) {
    itemCanvasNameCache.clear();
  }
  const composed = composeItemNameFromParts(lang, nameParts, fallbackDisplayName);
  itemCanvasNameCache.set(itemInstanceId, composed);
  return composed;
}

let monsterCanvasCacheLang: UiLang | null = null;
let monsterCanvasCacheRev = -1;
const monsterCanvasLabelCache = new Map<string, { phase: number; label: string }>();

export function getCachedMonsterCanvasLabel(
  monster: { id: string; templateId: string; name: string; nameKey?: string | null; bossPhase: number },
  isBoss: boolean,
  lang: UiLang
): string {
  const rev = getServerLocaleRevision();
  if (monsterCanvasCacheLang !== lang || monsterCanvasCacheRev !== rev) {
    monsterCanvasLabelCache.clear();
    monsterCanvasCacheLang = lang;
    monsterCanvasCacheRev = rev;
  }
  const phase = isBoss ? monster.bossPhase : -1;
  const hit = monsterCanvasLabelCache.get(monster.id);
  if (hit !== undefined && hit.phase === phase) return hit.label;
  if (monsterCanvasLabelCache.size >= MAX_CANVAS_LABEL_CACHE) {
    monsterCanvasLabelCache.clear();
  }
  const baseName = getMonsterDisplayName(monster, lang);
  const label = isBoss ? `${baseName} (P${monster.bossPhase})` : baseName;
  monsterCanvasLabelCache.set(monster.id, { phase, label });
  return label;
}

export function clearCanvasDisplayNameCaches(): void {
  itemCanvasNameCache.clear();
  monsterCanvasLabelCache.clear();
  npcCanvasLabelCache.clear();
  interactiveCanvasLabelCache.clear();
  floatingCanvasLabelCache.clear();
  itemCanvasCacheLang = null;
  monsterCanvasCacheLang = null;
  npcCanvasCacheLang = null;
  interactiveCanvasCacheLang = null;
  floatingCanvasCacheLang = null;
  itemCanvasCacheRev = -1;
  monsterCanvasCacheRev = -1;
  npcCanvasCacheRev = -1;
  interactiveCanvasCacheRev = -1;
  floatingCanvasCacheRev = -1;
}

export function getNpcDisplayName(
  npc: Pick<NpcDto, "id" | "name" | "nameKey">,
  lang: UiLang
): string {
  const key = npc.nameKey ?? (npc.id ? `loc.npc.${npc.id.toLowerCase()}.name` : "");
  return key ? tServer(lang, key, npc.name) : npc.name;
}

export function getNpcShortName(
  npc: Pick<NpcDto, "id" | "name" | "nameKey">,
  lang: UiLang
): string {
  const full = getNpcDisplayName(npc, lang);
  const parts = full.trim().split(/\s+/);
  return parts.length > 0 ? parts[parts.length - 1] : full;
}

export function getNpcTitle(
  npc: Pick<NpcDto, "id" | "title" | "titleKey">,
  lang: UiLang
): string {
  const key = npc.titleKey ?? (npc.id ? `loc.npc.${npc.id.toLowerCase()}.title` : "");
  return key ? tServer(lang, key, npc.title) : npc.title;
}

export function getNpcFaction(
  npc: Pick<NpcDto, "faction" | "factionKey">,
  lang: UiLang
): string {
  if (npc.factionKey) return tServer(lang, npc.factionKey, npc.faction);
  return npc.faction;
}

export function getNpcLineText(
  npcId: string,
  line: Pick<NpcDialogueLineDto, "id" | "text" | "textKey">,
  lang: UiLang
): string {
  const key = line.textKey ?? (npcId && line.id ? `loc.npc.${npcId.toLowerCase()}.line.${line.id.toLowerCase()}` : "");
  return key ? tServer(lang, key, line.text) : line.text;
}

export function getNpcRoleLabel(role: string, lang: UiLang): string {
  const key = role ? `loc.npc_role.${role.toLowerCase()}` : "";
  return key ? tServer(lang, key, role) : role;
}

let npcCanvasCacheLang: UiLang | null = null;
let npcCanvasCacheRev = -1;
const npcCanvasLabelCache = new Map<string, string>();

export function getCachedNpcCanvasLabel(
  npc: Pick<NpcDto, "id" | "name" | "nameKey" | "quickActionScreen">,
  lang: UiLang
): string {
  const rev = getServerLocaleRevision();
  if (npcCanvasCacheLang !== lang || npcCanvasCacheRev !== rev) {
    npcCanvasLabelCache.clear();
    npcCanvasCacheLang = lang;
    npcCanvasCacheRev = rev;
  }
  const cacheKey = `${npc.id}:${npc.quickActionScreen ?? ""}`;
  const hit = npcCanvasLabelCache.get(cacheKey);
  if (hit !== undefined) return hit;
  if (npcCanvasLabelCache.size >= MAX_CANVAS_LABEL_CACHE) npcCanvasLabelCache.clear();
  const displayName = getNpcDisplayName(npc, lang);
  const label = npc.quickActionScreen
    ? `${displayName} [${getScreenLabel(npc.quickActionScreen, lang)}]`
    : displayName;
  npcCanvasLabelCache.set(cacheKey, label);
  return label;
}

export function getInteractiveDisplayName(
  obj: Pick<MapInteractiveDto, "kind" | "displayName" | "displayNameKey" | "displayNameArgs">,
  lang: UiLang
): string {
  if (obj.displayNameKey) {
    return formatStatusToast(
      lang,
      { messageKey: obj.displayNameKey, args: obj.displayNameArgs ?? null },
      obj.displayName
    );
  }
  return obj.displayName;
}

let interactiveCanvasCacheLang: UiLang | null = null;
let interactiveCanvasCacheRev = -1;
const interactiveCanvasLabelCache = new Map<string, string>();

export function getCachedInteractiveLabel(
  obj: Pick<MapInteractiveDto, "id" | "kind" | "displayName" | "displayNameKey" | "displayNameArgs" | "isActivated" | "guardingWaveSpawned">,
  lang: UiLang
): string {
  const rev = getServerLocaleRevision();
  if (interactiveCanvasCacheLang !== lang || interactiveCanvasCacheRev !== rev) {
    interactiveCanvasLabelCache.clear();
    interactiveCanvasCacheLang = lang;
    interactiveCanvasCacheRev = rev;
  }
  const cacheKey = `${obj.id}:${obj.displayNameKey ?? obj.displayName}:${obj.isActivated ? 1 : 0}:${obj.guardingWaveSpawned ? 1 : 0}`;
  const hit = interactiveCanvasLabelCache.get(cacheKey);
  if (hit !== undefined) return hit;
  if (interactiveCanvasLabelCache.size >= MAX_CANVAS_LABEL_CACHE) interactiveCanvasLabelCache.clear();
  const label = getInteractiveDisplayName(obj, lang);
  interactiveCanvasLabelCache.set(cacheKey, label);
  return label;
}

export function getHazardDisplayName(
  hazard: Pick<ActiveHazardDto, "hazardId" | "name" | "nameKey">,
  lang: UiLang
): string {
  const key = hazard.nameKey ?? (hazard.hazardId ? `loc.hz.${hazard.hazardId.toLowerCase()}.name` : "");
  return key ? tServer(lang, key, hazard.name) : hazard.name;
}

export function getBreakableDisplayName(
  breakable: Pick<MapBreakableDto, "breakableType">,
  lang: UiLang
): string {
  const key = breakable.breakableType ? `loc.world.breakable_${breakable.breakableType.toLowerCase()}` : "";
  return key ? tServer(lang, key, breakable.breakableType) : breakable.breakableType;
}

let floatingCanvasCacheLang: UiLang | null = null;
let floatingCanvasCacheRev = -1;
const floatingCanvasLabelCache = new Map<string, string>();

export function getCachedFloatingNumberText(
  fn: Pick<FloatingNumberDto, "text" | "messageKey" | "args">,
  lang: UiLang
): string {
  if (!fn.messageKey) return fn.text;
  const rev = getServerLocaleRevision();
  if (floatingCanvasCacheLang !== lang || floatingCanvasCacheRev !== rev) {
    floatingCanvasLabelCache.clear();
    floatingCanvasCacheLang = lang;
    floatingCanvasCacheRev = rev;
  }
  const argsKey = fn.args?.map((a) => `${a.key ?? ""}=${a.value}`).join("|") ?? "";
  const cacheKey = `${fn.messageKey}|${argsKey}`;
  const hit = floatingCanvasLabelCache.get(cacheKey);
  if (hit !== undefined) return hit;
  if (floatingCanvasLabelCache.size >= MAX_CANVAS_LABEL_CACHE) floatingCanvasLabelCache.clear();
  const formatted = formatStatusToast(
    lang,
    { messageKey: fn.messageKey, args: fn.args ?? null },
    fn.text
  );
  floatingCanvasLabelCache.set(cacheKey, formatted);
  return formatted;
}

export function getPassiveNodeName(
  node: { id: string; name: string; nameKey?: string | null },
  lang: UiLang
): string {
  const key = node.nameKey ?? (node.id ? `loc.passive.${node.id.toLowerCase()}.name` : "");
  return key ? tServer(lang, key, node.name) : node.name;
}

export function getPassiveNodeDescription(
  node: { id: string; description: string; descriptionKey?: string | null },
  lang: UiLang
): string {
  const key = node.descriptionKey ?? (node.id ? `loc.passive.${node.id.toLowerCase()}.desc` : "");
  return key ? tServer(lang, key, node.description) : node.description;
}

export function getFishboneNodeName(
  node: { id: string; name: string; nameKey?: string | null },
  lang: UiLang
): string {
  const key = node.nameKey ?? (node.id ? `loc.fb.${node.id.toLowerCase()}.name` : "");
  return key ? tServer(lang, key, node.name) : node.name;
}

export function getFishboneNodeDescription(
  node: { id: string; description: string; descriptionKey?: string | null },
  lang: UiLang
): string {
  const key = node.descriptionKey ?? (node.id ? `loc.fb.${node.id.toLowerCase()}.desc` : "");
  return key ? tServer(lang, key, node.description) : node.description;
}

export function getComponentDescription(
  componentId: string,
  catalog?: CatalogResponse | null,
  lang: UiLang = "en"
): string {
  const def = catalog?.components.find((c) => c.id === componentId);
  const key = def?.descriptionKey ?? (componentId ? `loc.cmp.${componentId.toLowerCase()}.desc` : "");
  const enFallback = def?.description ?? "";
  return key ? tServer(lang, key, enFallback) : enFallback;
}

export function getMonsterKindLabel(kind: string, lang: UiLang): string {
  switch ((kind ?? "").toLowerCase()) {
    case "boss": return t(lang, "monsterKindBoss");
    case "miniboss":
    case "mini_boss":
    case "mini-boss": return t(lang, "monsterKindMiniBoss");
    case "elite":
    case "elitemonster":
    case "rare":
    case "raremonster":
    case "champion":
    case "magic": return t(lang, "monsterKindElite");
    default: return t(lang, "monsterKindTrash");
  }
}

export function getIntelLevelLabel(intel: string, lang: UiLang): string {
  switch (intel) {
    case "WeaknessRevealed": return t(lang, "intelWeakness");
    case "TacticsRevealed": return t(lang, "intelTactics");
    case "Mastered": return t(lang, "intelMastered");
    default: return t(lang, "intelNone");
  }
}

export function getIntelBonusLabel(intel: string, lang: UiLang): string {
  switch (intel) {
    case "WeaknessRevealed": return t(lang, "intelBonusWeakness");
    case "TacticsRevealed": return t(lang, "intelBonusTactics");
    case "Mastered": return t(lang, "intelBonusMastered");
    default: return t(lang, "noBonusYet");
  }
}

export function getLoreKindLabel(kind: string, lang: UiLang): string {
  switch ((kind ?? "").toLowerCase()) {
    case "all": return t(lang, "loreFilterAll");
    case "area": return t(lang, "loreFilterArea");
    case "location": return t(lang, "loreFilterLocation");
    case "boss": return t(lang, "loreFilterBoss");
    case "monster": return t(lang, "loreFilterMonster");
    case "item": return t(lang, "loreFilterItem");
    case "skill": return t(lang, "loreFilterSkill");
    case "npc": return t(lang, "loreFilterNpc");
    case "faction": return t(lang, "loreFilterFaction");
    case "lorefragment":
    case "lore_fragment":
    case "fragment": return t(lang, "loreFilterFragment");
    case "tip": return t(lang, "loreFilterTip");
    default: return kind;
  }
}

export function getLoreUnlockHint(
  unlockEvent: string,
  unlockRefId: string,
  catalog: CatalogResponse | null | undefined,
  lang: UiLang
): string {
  const resolveRef = (): string => {
    if (!unlockRefId) return "";
    if (unlockRefId.startsWith("AR")) {
      return getAreaDisplayName(unlockRefId, catalog, lang);
    }
    if (unlockRefId.startsWith("MON")) {
      const m = catalog?.monsters?.find((x) => x.id === unlockRefId);
      return getMonsterDisplayName(
        { templateId: unlockRefId, name: m?.name ?? unlockRefId, nameKey: m?.nameKey },
        lang
      );
    }
    if (unlockRefId.startsWith("NPC")) {
      const n = catalog?.npcs?.find((x) => x.id === unlockRefId);
      return n ? getNpcDisplayName(n, lang) : tServer(lang, `loc.npc.${unlockRefId.toLowerCase()}.name`, unlockRefId);
    }
    if (unlockRefId.startsWith("QST")) {
      const q = catalog?.quests?.find((x) => x.id === unlockRefId);
      const key = q?.titleKey ?? `loc.quest.${unlockRefId.toLowerCase()}.title`;
      return tServer(lang, key, q?.title ?? unlockRefId);
    }
    if (unlockRefId.startsWith("SKL")) {
      return getSkillDisplayName(unlockRefId, catalog, lang);
    }
    if (unlockRefId.startsWith("UNQ")) {
      return tServer(lang, `loc.unique.${unlockRefId.toLowerCase()}.name`, unlockRefId);
    }
    if (unlockRefId.startsWith("CMP")) {
      return getComponentDisplayName(unlockRefId, catalog, lang);
    }
    if (unlockRefId.startsWith("ACT")) {
      return tServer(lang, `loc.act.${unlockRefId.toLowerCase()}.title`, unlockRefId);
    }
    return tServer(lang, `loc.faction.${unlockRefId.toLowerCase()}`, unlockRefId);
  };

  const refName = resolveRef();
  switch ((unlockEvent ?? "").toLowerCase()) {
    case "enter_area":
    case "enterarea":
    case "areaentered":
    case "area":
      return refName ? formatTemplate(t(lang, "loreUnlockEnterArea"), refName) : t(lang, "loreUnlockGeneric");
    case "kill_monster":
    case "killmonster":
    case "monsterkilled":
    case "boss_kill":
    case "bosskill":
    case "kill_boss":
      return refName ? formatTemplate(t(lang, "loreUnlockKillMonster"), refName) : t(lang, "loreUnlockGeneric");
    case "bossaggro":
    case "boss_aggro":
      return refName ? formatTemplate(t(lang, "loreUnlockBossAggro"), refName) : t(lang, "loreUnlockGeneric");
    case "talk_npc":
    case "talknpc":
      return refName ? formatTemplate(t(lang, "loreUnlockTalkNpc"), refName) : t(lang, "loreUnlockGeneric");
    case "complete_quest":
    case "completequest":
      return refName ? formatTemplate(t(lang, "loreUnlockCompleteQuest"), refName) : t(lang, "loreUnlockGeneric");
    case "unlock_skill":
    case "unlockskill":
      return refName ? formatTemplate(t(lang, "loreUnlockUnlockSkill"), refName) : t(lang, "loreUnlockGeneric");
    case "acquire_item":
    case "acquireitem":
    case "loot_unique":
      return refName ? formatTemplate(t(lang, "loreUnlockAcquireItem"), refName) : t(lang, "loreUnlockGeneric");
    case "reach_level":
    case "reachlevel":
      return refName ? formatTemplate(t(lang, "loreUnlockReachLevel"), refName) : t(lang, "loreUnlockGeneric");
    case "manual":
      return refName || t(lang, "loreUnlockManual");
    default:
      return refName || t(lang, "loreUnlockGeneric");
  }
}

export function getAchievementCategoryLabel(category: string, lang: UiLang): string {
  switch ((category ?? "").toLowerCase()) {
    case "campaign": return t(lang, "achCatCampaign");
    case "combat": return t(lang, "achCatCombat");
    case "crafting": return t(lang, "achCatCrafting");
    case "endgame": return t(lang, "achCatEndgame");
    case "exploration": return t(lang, "achCatExploration");
    case "loot": return t(lang, "achCatLoot");
    case "progression": return t(lang, "achCatProgression");
    case "secrets": return t(lang, "achCatSecrets");
    default: return category;
  }
}

export function getBossChoreographyLabel(state: string, lang: UiLang): string {
  switch (state) {
    case "Telegraphing": return t(lang, "bossStateTelegraphing");
    case "TransitionChannel": return t(lang, "bossStateTransition");
    case "Vulnerable": return t(lang, "bossVulnerable");
    case "Enraged": return t(lang, "bossEnraged");
    case "Defeated": return t(lang, "bossStateDefeated");
    case "Combat": return t(lang, "bossStateCombat");
    default: return state;
  }
}

export function getCrucibleOutcomeLabel(outcome: string, lang: UiLang): string {
  switch (outcome) {
    case "BlueprintDiscovered": return t(lang, "crucibleOutcomeDiscovered");
    case "PartialClue": return t(lang, "crucibleOutcomePartial");
    case "ByproductSalvaged": return t(lang, "crucibleOutcomeByproduct");
    case "Forged": return t(lang, "crucibleOutcomeForged");
    default: return t(lang, "crucibleOutcomeFailed");
  }
}

export function getBiomeLabel(biome: string, lang: UiLang): string {
  switch ((biome ?? "").toLowerCase()) {
    case "fields":
    case "ashwastes":
    case "ash_wastes":
    case "ashen": return t(lang, "biomeAshWastes");
    case "crypt":
    case "sunkencrypt":
    case "sunken_crypt": return t(lang, "biomeCrypt");
    case "fortress":
    case "keep":
    case "citadel": return t(lang, "biomeFortress");
    case "sanctuary":
    case "town":
    case "hub": return t(lang, "biomeSanctuary");
    case "glasslands":
    case "glass_march":
    case "glassmarch":
    case "fallglass":
    case "glass": return t(lang, "biomeGlasslands");
    case "ossuary":
    case "drowned": return t(lang, "biomeOssuary");
    case "highlands":
    case "spear_pass":
    case "spearpass":
    case "pass":
    case "cliffs": return t(lang, "biomeHighlands");
    case "caldera":
    case "volcanic": return t(lang, "biomeCaldera");
    case "swamp":
    case "fen":
    case "mire": return t(lang, "biomeSwamp");
    case "cavern":
    case "chasm":
    case "deep": return t(lang, "biomeCavern");
    case "spire": return t(lang, "biomeSpire");
    case "frosthaven":
    case "frost":
    case "snow": return t(lang, "biomeFrosthaven");
    default: return biome;
  }
}

export function getLayoutLabel(layout: string, lang: UiLang): string {
  switch ((layout ?? "").toLowerCase()) {
    case "linear": return t(lang, "layoutLinear");
    case "rooms": return t(lang, "layoutRooms");
    case "hub": return t(lang, "layoutHub");
    case "arenasingle":
    case "arena_single": return t(lang, "layoutArenaSingle");
    case "crossroads": return t(lang, "layoutCrossroads");
    case "courtyardgrid":
    case "courtyard_grid": return t(lang, "layoutCourtyardGrid");
    case "canyonsplit":
    case "canyon_split": return t(lang, "layoutCanyonSplit");
    case "spiraldescent":
    case "spiral_descent": return t(lang, "layoutSpiralDescent");
    default: return layout;
  }
}

export function getResourceTypeLabel(resourceType: string, lang: UiLang): string {
  const normalized = (resourceType || "Mana").toLowerCase();
  if (normalized === "energy") return t(lang, "resourceEnergy");
  if (normalized === "life") return t(lang, "resourceLife");
  return t(lang, "resourceMana");
}

export function getSkillDisplayName(
  skillId: string,
  catalog?: CatalogResponse | null,
  lang: UiLang = "en",
  fallback?: string
): string {
  const def = catalog?.skills.find((s) => s.id === skillId);
  const key = def?.nameKey ?? (skillId ? `loc.skill.${skillId.toLowerCase()}.name` : "");
  const englishFallback = def?.name ?? fallback ?? skillId;
  return key ? tServer(lang, key, englishFallback) : englishFallback;
}

export function getSkillDescription(
  skillId: string,
  catalog?: CatalogResponse | null,
  lang: UiLang = "en",
  fallback?: string
): string {
  const def = catalog?.skills.find((s) => s.id === skillId);
  const key = def?.descriptionKey ?? (skillId ? `loc.skill.${skillId.toLowerCase()}.desc` : "");
  const englishFallback = def?.description ?? fallback ?? "";
  return key ? tServer(lang, key, englishFallback) : englishFallback;
}

export function getSkillSlotDisplayName(
  slot: { skillId: string; skillName: string; skillNameKey?: string | null },
  lang: UiLang,
  catalog?: CatalogResponse | null
): string {
  if (slot.skillNameKey) {
    return tServer(lang, slot.skillNameKey, slot.skillName);
  }
  return getSkillDisplayName(slot.skillId, catalog, lang, slot.skillName);
}

export function getSupportDisplayName(
  supportId: string,
  catalog?: CatalogResponse | null,
  lang: UiLang = "en",
  fallback?: string
): string {
  const def = catalog?.supports.find((s) => s.id === supportId);
  const key = def?.nameKey ?? (supportId ? `loc.support.${supportId.toLowerCase()}.name` : "");
  const englishFallback = def?.name ?? fallback ?? supportId;
  return key ? tServer(lang, key, englishFallback) : englishFallback;
}

export function getSupportDescription(
  supportId: string,
  catalog?: CatalogResponse | null,
  lang: UiLang = "en",
  fallback?: string
): string {
  const def = catalog?.supports.find((s) => s.id === supportId);
  const key = def?.descriptionKey ?? (supportId ? `loc.support.${supportId.toLowerCase()}.desc` : "");
  const englishFallback = fallback ?? "";
  return key ? tServer(lang, key, englishFallback) : englishFallback;
}

export function getComponentDisplayName(
  componentId: string,
  catalog?: CatalogResponse | null,
  lang: UiLang = "en"
): string {
  const def = catalog?.components.find((c) => c.id === componentId);
  const key = def?.nameKey ?? (componentId ? `loc.cmp.${componentId.toLowerCase()}.name` : "");
  const enFallback = def?.name ?? componentId;
  return key ? tServer(lang, key, enFallback) : enFallback;
}

export function getMaterialDisplayName(materialId: string, lang: UiLang = "en"): string {
  const key = materialId ? `loc.mat.${materialId.toLowerCase()}.name` : "";
  const fallback = MATERIAL_FALLBACK_NAMES[materialId]?.[lang] ?? materialId;
  return key ? tServer(lang, key, fallback) : fallback;
}

export function formatReadableId(rawId: string): string {
  return rawId
    .replace(/^(LORE|ACH|BOSS|NPC|CMP|SKL|SUP|CUR)_/i, "")
    .replace(/_/g, " ")
    .toLowerCase()
    .replace(/\b\w/g, (c) => c.toUpperCase());
}

const SKILL_TAG_NAMES: Record<string, Record<UiLang, string>> = {
  all: { en: "All", vi: "Tất cả" },
  area: { en: "Area", vi: "Diện rộng" },
  attack: { en: "Attack", vi: "Đòn đánh" },
  dot: { en: "DoT", vi: "Sát thương theo thời gian" },
  melee: { en: "Melee", vi: "Cận chiến" },
  projectile: { en: "Projectile", vi: "Đạn phép" },
  "single target": { en: "Single Target", vi: "Đơn mục tiêu" },
  spell: { en: "Spell", vi: "Phép thuật" },
  summon: { en: "Summon", vi: "Triệu hồi" },
  physical: { en: "Physical", vi: "Vật lý" },
  fire: { en: "Fire", vi: "Lửa" },
  cold: { en: "Cold", vi: "Băng" },
  lightning: { en: "Lightning", vi: "Sét" },
  acid: { en: "Acid", vi: "Axit" },
  chaos: { en: "Chaos", vi: "Hỗn mang" },
};

export function getSkillTagLabel(tag: string, lang: UiLang): string {
  return SKILL_TAG_NAMES[(tag ?? "").trim().toLowerCase()]?.[lang] ?? tag;
}

export function isSupportCompatibleWithSkill(
  skill: { tags: string[] } | undefined,
  support: { requiredTags: string[]; excludedTags: string[] },
  lang: UiLang = "en"
): { compatible: boolean; reason?: string } {
  if (!skill) return { compatible: false, reason: t(lang, "supportSelectSkillFirst") };
  const skillTags = new Set(skill.tags.map((tag) => tag.toLowerCase()));
  for (const excluded of support.excludedTags ?? []) {
    if (skillTags.has(excluded.toLowerCase())) {
      return { compatible: false, reason: formatTemplate(t(lang, "supportIncompatibleTag"), getSkillTagLabel(excluded, lang)) };
    }
  }
  const req = support.requiredTags ?? [];
  if (req.length > 0 && !req.some((tag) => skillTags.has(tag.toLowerCase()))) {
    return { compatible: false, reason: formatTemplate(t(lang, "supportRequiresTag"), req.map((tag) => getSkillTagLabel(tag, lang)).join(" / ")) };
  }
  return { compatible: true };
}

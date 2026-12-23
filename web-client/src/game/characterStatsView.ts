import type { DerivedStatsDto, InventoryAndBuildSnapshot, PlayerTickDto } from "../api/types";

export const PLAYER_RESISTANCE_CAP = 50;
export const CANONICAL_DAMAGE_ORDER = ["Physical", "Fire", "Cold", "Lightning", "Acid", "Chaos"] as const;

export type DamageToneClass = "dmg-physical" | "dmg-fire" | "dmg-cold" | "dmg-lightning" | "dmg-acid" | "dmg-chaos";

export interface AttributeContributions {
  str: { bonusHp: number; bonusPhysPct: number };
  dex: { bonusAcc: number; bonusEva: number; bonusCritPct: number };
  int: { bonusMana: number; bonusEs: number; bonusElemPct: number };
}

export function computeAttributeContributions(d: DerivedStatsDto): AttributeContributions {
  return {
    str: { bonusHp: d.strength * 2, bonusPhysPct: Math.floor(d.strength / 10) * 0.5 },
    dex: {
      bonusAcc: d.dexterity,
      bonusEva: d.dexterity,
      bonusCritPct: Math.min(20, Math.round(Math.floor(d.dexterity / 10) * 0.2 * 10) / 10),
    },
    int: { bonusMana: d.intelligence * 2, bonusEs: Math.floor(d.intelligence / 2), bonusElemPct: Math.floor(d.intelligence / 10) * 0.5 },
  };
}

export function computeAttributeShares(d: DerivedStatsDto): { strPct: number; dexPct: number; intPct: number } {
  const total = d.strength + d.dexterity + d.intelligence;
  if (total <= 0) return { strPct: 33, dexPct: 33, intPct: 34 };
  const strPct = Math.round((d.strength / total) * 100);
  const dexPct = Math.round((d.dexterity / total) * 100);
  return { strPct, dexPct, intPct: 100 - strPct - dexPct };
}

export interface ResistanceEntry { key: string; value: number; fillRatio: number; isNegative: boolean; isCapped: boolean }
export interface CombatSummary {
  effectiveHp: number;
  primarySkill: { skillName: string; estimatedDps: number } | null;
  orderedResistances: ResistanceEntry[];
  cappedResistCount: number;
  negativeResistCount: number;
  avgResistance: number;
  questCounts: { total: number; active: number; ready: number; completed: number };
}

export function computeCombatSummary(build: InventoryAndBuildSnapshot): CombatSummary {
  const d = build.derivedStats;
  const canonicalIndexes = new Map<string, number>(CANONICAL_DAMAGE_ORDER.map((key, index) => [key, index]));
  const orderedResistances = Object.entries(d.resistances)
    .sort(([a], [b]) => {
      const ai = canonicalIndexes.get(a);
      const bi = canonicalIndexes.get(b);
      if (ai !== undefined || bi !== undefined) return (ai ?? Number.MAX_SAFE_INTEGER) - (bi ?? Number.MAX_SAFE_INTEGER);
      return a.localeCompare(b);
    })
    .map(([key, value]) => ({ key, value, fillRatio: Math.max(0, Math.min(1, Math.abs(value) / PLAYER_RESISTANCE_CAP)), isNegative: value < 0, isCapped: value >= PLAYER_RESISTANCE_CAP }));
  const skills = [...build.skillBar].sort((a, b) => b.estimatedDps - a.estimatedDps);
  const quests = build.quests ?? [];
  const ready = quests.filter((quest) => quest.status === "ReadyToTurnIn").length;
  return {
    effectiveHp: Math.round(d.maxHealth + d.maxEnergyShield),
    primarySkill: skills.length ? { skillName: skills[0].skillName, estimatedDps: skills[0].estimatedDps } : null,
    orderedResistances,
    cappedResistCount: orderedResistances.filter((entry) => entry.isCapped).length,
    negativeResistCount: orderedResistances.filter((entry) => entry.isNegative).length,
    avgResistance: orderedResistances.length ? Math.round(orderedResistances.reduce((sum, entry) => sum + entry.value, 0) / orderedResistances.length) : 0,
    questCounts: {
      total: quests.length,
      active: quests.filter((quest) => quest.status === "Active" || quest.status === "InProgress" || quest.status === "ReadyToTurnIn").length,
      ready,
      completed: quests.filter((quest) => quest.status === "Completed").length,
    },
  };
}

export interface XpProgress { current: number; required: number; ratio: number; percent: number }
export function computeXpProgress(livePlayer?: PlayerTickDto | null): XpProgress | null {
  if (!livePlayer || livePlayer.nextLevelXp <= livePlayer.currentLevelFloorXp) return null;
  const required = livePlayer.nextLevelXp - livePlayer.currentLevelFloorXp;
  const current = Math.max(0, livePlayer.experienceTotal - livePlayer.currentLevelFloorXp);
  const ratio = Math.max(0, Math.min(1, current / required));
  return { current, required, ratio, percent: Math.round(ratio * 100) };
}

export function getDamageToneClass(damageType: string): DamageToneClass {
  switch (damageType.toLowerCase()) {
    case "fire": return "dmg-fire";
    case "cold": return "dmg-cold";
    case "lightning": return "dmg-lightning";
    case "acid": return "dmg-acid";
    case "chaos": return "dmg-chaos";
    default: return "dmg-physical";
  }
}

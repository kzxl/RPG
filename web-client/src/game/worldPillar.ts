export type WorldPillar = "Frontline" | "WorldEconomy";

export interface AreaPillarMeta {
  pillar: WorldPillar;
  supportsRenew: boolean;
  isTradeTown: boolean;
  hasRareGuardian: boolean;
}

const TRADE_TOWNS = new Set(["AR04", "AR15", "AR16"]);
const OUTSKIRT_ECONOMY = new Set(["AR01", "AR05", "AR08"]);
const DUNGEON_GUARDIANS = new Set(["AR02", "AR07"]);

export function classifyAreaPillar(areaId: string, kind?: string, isTown?: boolean): AreaPillarMeta {
  const id = (areaId ?? "").toUpperCase();
  if (isTown || TRADE_TOWNS.has(id)) {
    return { pillar: "WorldEconomy", supportsRenew: false, isTradeTown: true, hasRareGuardian: false };
  }
  if (OUTSKIRT_ECONOMY.has(id)) {
    return { pillar: "WorldEconomy", supportsRenew: true, isTradeTown: false, hasRareGuardian: true };
  }
  return {
    pillar: "Frontline",
    supportsRenew: true,
    isTradeTown: false,
    hasRareGuardian: kind === "EndgameMap" || DUNGEON_GUARDIANS.has(id),
  };
}

export interface WorldRecipeUiMeta {
  recipeId: string;
  name: string;
  category: "Smelting" | "Alchemy" | "Catalyst";
  outputId: string;
  dustCost: number;
  inputs: Record<string, number>;
}

export const WORLD_RECIPES: readonly WorldRecipeUiMeta[] = [
  { recipeId: "RCP_SMELT_ASH_INGOT", name: "Smelt Ash Iron Ingot", category: "Smelting", outputId: "MAT_ASH_INGOT", dustCost: 15, inputs: { MAT_ASH_ORE: 2 } },
  { recipeId: "RCP_SMELT_FROST_VIAL", name: "Blow Frost Glass Vial", category: "Smelting", outputId: "MAT_FROST_VIAL", dustCost: 15, inputs: { MAT_FROST_CRYSTAL: 2 } },
  { recipeId: "RCP_BREW_IRONSKIN", name: "Ironskin Elixir", category: "Alchemy", outputId: "ELX_IRONSKIN", dustCost: 20, inputs: { MAT_EMBER_HERB: 2, MAT_FROST_VIAL: 1 } },
  { recipeId: "RCP_BREW_EMBER_FURY", name: "Ember Fury Elixir", category: "Alchemy", outputId: "ELX_EMBER_FURY", dustCost: 25, inputs: { MAT_EMBER_HERB: 2, MAT_ASH_ORE: 1 } },
  { recipeId: "RCP_BREW_WARD_BREAKER", name: "Wardbreaker Elixir", category: "Alchemy", outputId: "ELX_WARD_BREAKER", dustCost: 40, inputs: { MAT_RARE_HEARTSTONE: 1, MAT_FROST_VIAL: 1 } },
  { recipeId: "RCP_BREW_HUNTER_DRAUGHT", name: "Hunter's Draught", category: "Alchemy", outputId: "ELX_HUNTER_DRAUGHT", dustCost: 20, inputs: { MAT_EMBER_HERB: 2, MAT_FALLGLASSDUST: 1 } },
  { recipeId: "RCP_FORGE_AFFINITY_SEAL", name: "Affinity Seal Catalyst", category: "Catalyst", outputId: "CAT_AFFINITY_SEAL", dustCost: 50, inputs: { MAT_ASH_INGOT: 1, MAT_RARE_HEARTSTONE: 1, MAT_VOIDESSENCE: 1 } },
];

export const ELIXIR_UI_META: ReadonlyArray<{ id: string; name: string; summaryEn: string; summaryVi: string }> = [
  { id: "ELX_IRONSKIN", name: "Ironskin Elixir", summaryEn: "+15% All Res, +15% Evasion (5m)", summaryVi: "+15% Kháng, +15% Né (5p)" },
  { id: "ELX_EMBER_FURY", name: "Ember Fury Elixir", summaryEn: "+12% DMG, +5% Crit (5m)", summaryVi: "+12% ST, +5% Chí mạng (5p)" },
  { id: "ELX_WARD_BREAKER", name: "Wardbreaker Elixir", summaryEn: "+15% DMG, +10% Pen (5m)", summaryVi: "+15% ST, +10% Xuyên kháng (5p)" },
  { id: "ELX_HUNTER_DRAUGHT", name: "Hunter's Draught", summaryEn: "+20% Loot Rarity, +20% Gather (5m)", summaryVi: "+20% Hiếm đồ, +20% Thu thập (5p)" },
];

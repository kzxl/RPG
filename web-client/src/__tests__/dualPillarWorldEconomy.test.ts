import { describe, expect, it } from "vitest";
import { resolveInteractivePropId } from "../game/render/terrainLayer";
import { classifyAreaPillar, ELIXIR_UI_META, WORLD_RECIPES } from "../game/worldPillar";

describe("Dual-Pillar World Economy helpers", () => {
  it("classifies towns, outskirt economy maps, and frontline maps cleanly", () => {
    expect(classifyAreaPillar("AR04")).toMatchObject({ pillar: "WorldEconomy", isTradeTown: true, supportsRenew: false });
    expect(classifyAreaPillar("AR15")).toMatchObject({ pillar: "WorldEconomy", isTradeTown: true });
    expect(classifyAreaPillar("AR05")).toMatchObject({ pillar: "WorldEconomy", supportsRenew: true, hasRareGuardian: true });
    expect(classifyAreaPillar("AR09", "EndgameMap")).toMatchObject({ pillar: "Frontline", supportsRenew: true, hasRareGuardian: true });
  });

  it("maps ResourceNode and RareResourceVein to valid world props", () => {
    expect(resolveInteractivePropId("AR05_RES_1", "ResourceNode", "Ash Iron Vein (T1)")).toBe("PROP_FLAME_VEIN");
    expect(resolveInteractivePropId("AR05_RES_2", "ResourceNode", "Ember Herb Cluster (T1)")).toBe("PROP_SHRINE");
    expect(resolveInteractivePropId("AR05_RES_3", "ResourceNode", "Fallglass Relic Seam (T1)")).toBe("PROP_RESONANCE_DIAL");
    expect(resolveInteractivePropId("AR05_RARE_VEIN", "RareResourceVein", "Sovereign Heartstone Vein (T1)")).toBe("PROP_FLAME_VEIN");
  });

  it("ships smelting, alchemy, catalyst recipes and elixir definitions", () => {
    expect(WORLD_RECIPES.some((r) => r.category === "Smelting")).toBe(true);
    expect(WORLD_RECIPES.some((r) => r.category === "Alchemy")).toBe(true);
    expect(WORLD_RECIPES.some((r) => r.recipeId === "RCP_FORGE_AFFINITY_SEAL")).toBe(true);
    expect(ELIXIR_UI_META.length).toBeGreaterThanOrEqual(4);
  });
});

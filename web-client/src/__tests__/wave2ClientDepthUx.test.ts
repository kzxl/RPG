import { describe, expect, it } from "vitest";
import {
  buildTelegraphPolygon,
  computeTelegraphProgress,
  normalizeTelegraphShape,
  resolveDamageElementColor,
  resolveFloatingNumberColor,
} from "../game/render/entityLayer";
import { MAX_TERRAIN_CHUNKS, listSecondaryExitPortals } from "../game/render/terrainLayer";
import { chevronPoints, collectCompassTargets, computeCompassChevron } from "../game/minimapRenderer";
import { buildFishboneConnectors, fishboneNodePosition, FISHBONE_SVG } from "../components/SkillTreeGraph";
import { deriveQuestPinAreaIds, questPinPath } from "../components/WorldAtlasGraph";
import { summarizeAreaLore } from "../components/MapDrawer";
import { buildDiscoveryClues, deriveCrucibleMaterials, deriveMasteryFamilies, humanizeMaterialId } from "../components/CrucibleDrawer";
import worldAtlasSrc from "../components/WorldAtlasGraph.tsx?raw";
import type { MapTerrainSnapshot } from "../api/types";

const THEME = {
  flameCrystal: "tok-fire",
  resEs: "tok-cold",
  damageLightning: "tok-lightning",
  damageAcid: "tok-acid",
  dotViolet: "tok-chaos",
  textPrimary: "tok-physical",
  textGold: "tok-crit",
} as unknown as Parameters<typeof resolveDamageElementColor>[0];

describe("element damage-number tint", () => {
  it("maps every damage element to a distinct theme token", () => {
    const cases: Array<[string, string]> = [
      ["Fire", "tok-fire"],
      ["Cold", "tok-cold"],
      ["Lightning", "tok-lightning"],
      ["Acid", "tok-acid"],
      ["Chaos", "tok-chaos"],
      ["Physical", "tok-physical"],
    ];
    for (const [element, token] of cases) expect(resolveDamageElementColor(THEME, element)).toBe(token);
    expect(new Set(cases.map(([e]) => resolveDamageElementColor(THEME, e))).size).toBe(6);
    expect(resolveDamageElementColor(THEME, "fire")).toBe("tok-fire");
    expect(resolveDamageElementColor(THEME, undefined)).toBe("tok-physical");
    expect(resolveDamageElementColor(THEME, "Unknown")).toBe("tok-physical");
  });

  it("keeps immune/crit/DoT semantics ahead of the element tint", () => {
    const base = { isImmune: false, isCritical: false, isDot: false, damageType: "Fire" };
    expect(resolveFloatingNumberColor(THEME, base)).toBe("tok-fire");
    expect(resolveFloatingNumberColor(THEME, { ...base, isCritical: true })).toBe("tok-crit");
    expect(resolveFloatingNumberColor(THEME, { ...base, isDot: true })).toBe("tok-chaos");
    expect(resolveFloatingNumberColor(THEME, { ...base, isImmune: true, isCritical: true })).toBe("tok-cold");
    expect(resolveFloatingNumberColor(THEME, { ...base, damageType: null })).toBe("tok-physical");
  });
});

describe("telegraph geometry and progress", () => {
  it("uses server totalSeconds so late entry does not skew the fill", () => {
    // Joined with 0.3s left of a 1.2s windup: 75% filled, not 0% as a max-observed total would imply.
    expect(computeTelegraphProgress(0.3, 1.2)).toBeCloseTo(0.75, 5);
    expect(computeTelegraphProgress(1.2, 1.2)).toBe(0);
    expect(computeTelegraphProgress(0, 1.2)).toBe(1);
    expect(computeTelegraphProgress(5, 1.2)).toBe(0);
    expect(computeTelegraphProgress(0.3, 0)).toBeNull();
    expect(computeTelegraphProgress(0.3, undefined)).toBeNull();
    expect(computeTelegraphProgress(undefined, 1)).toBeNull();
  });

  it("normalizes shape names", () => {
    expect(normalizeTelegraphShape("Cone")).toBe("Cone");
    expect(normalizeTelegraphShape("line")).toBe("Line");
    expect(normalizeTelegraphShape(null)).toBe("Circle");
    expect(normalizeTelegraphShape("Ring")).toBe("Circle");
  });

  it("builds a Circle ring at the requested radius", () => {
    const pts = buildTelegraphPolygon("Circle", { x: 2, y: 3 }, null, 4, 0);
    expect(pts.length).toBeGreaterThanOrEqual(8);
    for (const p of pts) expect(Math.hypot(p.x - 2, p.y - 3)).toBeCloseTo(4, 5);
  });

  it("builds a Cone fan from the origin whose arc matches width degrees", () => {
    const pts = buildTelegraphPolygon("Cone", { x: 0, y: 0 }, { x: 2, y: 0 }, 6.5, 60);
    expect(pts[0]).toEqual({ x: 0, y: 0 });
    const arc = pts.slice(1);
    for (const p of arc) expect(Math.hypot(p.x, p.y)).toBeCloseTo(6.5, 5);
    const angles = arc.map((p) => (Math.atan2(p.y, p.x) * 180) / Math.PI);
    expect(Math.min(...angles)).toBeCloseTo(-30, 4);
    expect(Math.max(...angles)).toBeCloseTo(30, 4);
  });

  it("builds a Line lane of width meters extending radius along the direction", () => {
    const pts = buildTelegraphPolygon("Line", { x: 1, y: 1 }, { x: 0, y: 5 }, 8, 1.6);
    expect(pts).toHaveLength(4);
    const xs = pts.map((p) => p.x);
    const ys = pts.map((p) => p.y);
    expect(Math.max(...xs) - Math.min(...xs)).toBeCloseTo(1.6, 5);
    expect(Math.min(...ys)).toBeCloseTo(1, 5);
    expect(Math.max(...ys)).toBeCloseTo(9, 5);
  });

  it("falls back to +x when direction is missing or zero", () => {
    const pts = buildTelegraphPolygon("Line", { x: 0, y: 0 }, { x: 0, y: 0 }, 5, 2);
    expect(Math.max(...pts.map((p) => p.x))).toBeCloseTo(5, 5);
  });
});

describe("minimap compass chevrons", () => {
  const bounds = { width: 200, height: 120 };

  it("returns null for targets inside the sight ring", () => {
    expect(computeCompassChevron({ x: 100, y: 60 }, { x: 110, y: 60 }, 30, bounds)).toBeNull();
    expect(computeCompassChevron({ x: 100, y: 60 }, { x: 100, y: 60 }, 0, bounds)).toBeNull();
  });

  it("places the chevron on the sight ring pointing at the target", () => {
    const c = computeCompassChevron({ x: 100, y: 60 }, { x: 190, y: 60 }, 30, bounds)!;
    expect(c.x).toBeCloseTo(130, 5);
    expect(c.y).toBeCloseTo(60, 5);
    expect(c.angle).toBeCloseTo(0, 5);
    expect(c.distance).toBeCloseTo(90, 5);
  });

  it("clamps the chevron vector inside the minimap bounds", () => {
    const c = computeCompassChevron({ x: 190, y: 5 }, { x: 400, y: -300 }, 40, bounds, 6)!;
    expect(c.x).toBeLessThanOrEqual(194);
    expect(c.x).toBeGreaterThanOrEqual(6);
    expect(c.y).toBeGreaterThanOrEqual(6);
    expect(c.y).toBeLessThanOrEqual(114);
    expect(c.angle).toBeLessThan(0);
  });

  it("rotates the arrowhead so its tip leads toward the target", () => {
    const c = { x: 50, y: 50, angle: Math.PI / 2, distance: 100 };
    const [tip] = chevronPoints(c, 4);
    expect(tip.x).toBeCloseTo(50, 5);
    expect(tip.y).toBeCloseTo(54, 5);
  });

  it("collects discovered multi-exit portals and always includes the tracked quest exit", () => {
    const terrain = {
      exitPortalPosition: { x: 1, y: 1 },
      nextExitAreaId: "AR01",
      exitPortalPositions: { AR02: { x: 10, y: 0 }, AR07: { x: -10, y: 0 }, AR08: { x: 0, y: 30 } },
    } as unknown as MapTerrainSnapshot;
    const discovered = (wx: number) => wx > 0;
    const targets = collectCompassTargets(terrain, discovered, true, "AR08");
    expect(targets).toHaveLength(2);
    expect(targets.find((t) => t.isQuest)).toMatchObject({ x: 0, y: 30 });
    expect(targets.some((t) => t.x === -10)).toBe(false);

    const single = { exitPortalPosition: { x: 5, y: 5 }, nextExitAreaId: "AR03" } as unknown as MapTerrainSnapshot;
    expect(collectCompassTargets(single, () => false, false, "AR03")).toEqual([{ x: 5, y: 5, isQuest: true, isUnlocked: false }]);
    expect(collectCompassTargets(single, () => false, false, null)).toEqual([]);
  });
});

describe("terrain chunk cache and multi-exit portals", () => {
  it("holds enough chunks for a 180x96 Large map", () => {
    expect(MAX_TERRAIN_CHUNKS).toBe(64);
    expect(MAX_TERRAIN_CHUNKS).toBeGreaterThanOrEqual(Math.ceil(180 / 16) * Math.ceil(96 / 16) - 8);
  });

  it("lists secondary portals sorted and without the primary exit", () => {
    const portals = listSecondaryExitPortals({
      exitPortalPosition: { x: 0, y: 0 },
      exitPortalPositions: { AR09: { x: 5, y: 5 }, AR02: { x: 0.2, y: 0.1 }, AR03: { x: -4, y: 2 } },
    });
    expect(portals.map((p) => p.areaId)).toEqual(["AR03", "AR09"]);
    expect(listSecondaryExitPortals({ exitPortalPosition: null })).toEqual([]);
  });
});

describe("Fishbone SVG connectors", () => {
  const nodes = [
    { id: "T1", lane: "CenterTrunk", columnIndex: 0, parentNodeId: "", exclusiveWithNodeId: "" },
    { id: "U1", lane: "UpperBranch", columnIndex: 1, parentNodeId: "T1", exclusiveWithNodeId: "L1" },
    { id: "L1", lane: "LowerBranch", columnIndex: 1, parentNodeId: "T1", exclusiveWithNodeId: "U1" },
    { id: "T2", lane: "CenterTrunk", columnIndex: 2, parentNodeId: "T1", exclusiveWithNodeId: "OFFCORE" },
  ];

  it("positions nodes by column and lane", () => {
    expect(fishboneNodePosition(nodes[0])).toEqual({ x: FISHBONE_SVG.padX, y: FISHBONE_SVG.padY + FISHBONE_SVG.laneStep });
    expect(fishboneNodePosition(nodes[1]).y).toBeLessThan(fishboneNodePosition(nodes[0]).y);
    expect(fishboneNodePosition(nodes[2]).y).toBeGreaterThan(fishboneNodePosition(nodes[0]).y);
  });

  it("emits parent links and one dashed exclusion link per pair", () => {
    const links = buildFishboneConnectors(nodes, { T1: 1, U1: 2 });
    const parents = links.filter((l) => l.kind === "parent");
    const exclusive = links.filter((l) => l.kind === "exclusive");
    expect(parents.map((l) => `${l.fromId}>${l.toId}`).sort()).toEqual(["T1>L1", "T1>T2", "T1>U1"]);
    expect(exclusive).toHaveLength(1);
    expect(parents.find((l) => l.toId === "U1")!.active).toBe(true);
    expect(parents.find((l) => l.toId === "L1")!.active).toBe(false);
    expect(exclusive[0].active).toBe(true);
    const from = fishboneNodePosition(nodes[0]);
    const u1 = parents.find((l) => l.toId === "U1")!;
    expect([u1.x1, u1.y1]).toEqual([from.x, from.y]);
  });
});

describe("atlas quest pins and inspector", () => {
  it("derives pins from active quests and the tracked target without duplicates", () => {
    const quests = [
      { status: "Active", targetAreaId: "AR06" },
      { status: "ReadyToTurnIn", targetAreaId: "AR04" },
      { status: "Completed", targetAreaId: "AR02" },
      { status: "Available", targetAreaId: "AR03" },
      { status: "Active", targetAreaId: "AR06" },
      { status: "Active", targetAreaId: null },
    ];
    expect(deriveQuestPinAreaIds(quests, "AR09")).toEqual(["AR09", "AR06", "AR04"]);
    expect(deriveQuestPinAreaIds(undefined)).toEqual([]);
    expect(questPinPath(10, 20)).toMatch(/^M 10 20 /);
  });

  it("no longer duplicates the town class check", () => {
    expect(worldAtlasSrc.match(/\? "town"/g) ?? []).toHaveLength(1);
    expect(worldAtlasSrc).not.toMatch(/#[0-9a-fA-F]{3,8}\b/);
  });

  it("summarizes per-area lore completion via area and boss refs", () => {
    const lore = [
      { id: "L1", unlockRefId: "AR06" },
      { id: "L2", unlockRefId: "B02" },
      { id: "L3", unlockRefId: "AR06" },
      { id: "L4", unlockRefId: "AR07" },
    ];
    expect(summarizeAreaLore({ id: "AR06", bossId: "B02" }, lore, ["L2", "L4"])).toEqual({ unlocked: 1, total: 3, ratio: 1 / 3 });
    expect(summarizeAreaLore({ id: "AR99", bossId: null }, lore, [])).toEqual({ unlocked: 0, total: 0, ratio: 0 });
  });
});

describe("crucible dynamic materials and discovery clues", () => {
  const recipes = [
    { blueprintId: "BP_A", resultComponentId: "CMP001", requiredMaterials: ["MAT_IRONSHARD", "MAT_FALLGLASSDUST"], requiredMasteryRank: 0, primaryFamily: "IronShard" },
    { blueprintId: "BP_B", resultComponentId: "CMP009", requiredMaterials: ["MAT_STORM_GLASS", "MAT_VOIDESSENCE"], requiredMasteryRank: 2, primaryFamily: "StormGlass" },
  ];

  it("derives materials from recipes and stash, canonical first", () => {
    const mats = deriveCrucibleMaterials(recipes, { MAT_ASH_SLAG: 3, MAT_ASHHIDE: 0, CMP001: 4 });
    expect(mats.slice(0, 3)).toEqual(["MAT_IRONSHARD", "MAT_FALLGLASSDUST", "MAT_VOIDESSENCE"]);
    expect(mats).toContain("MAT_STORM_GLASS");
    expect(mats).toContain("MAT_ASH_SLAG");
    expect(mats).not.toContain("CMP001");
    expect(mats).not.toContain("MAT_ASHHIDE");
    expect(deriveCrucibleMaterials([], {})).toHaveLength(4);
    expect(deriveMasteryFamilies(recipes, [{ family: "Ember" }])).toEqual(["IronShard", "AshHide", "FallglassDust", "VoidEssence", "Ember", "StormGlass"]);
    expect(humanizeMaterialId("MAT_STORM_GLASS")).toBe("Storm Glass");
  });

  it("reveals the leading material only when mastery meets the rank requirement", () => {
    const locked = buildDiscoveryClues(recipes[1], 1, "en");
    expect(locked.map((c) => c.kind)).toEqual(["family", "count", "rank"]);
    expect(locked[1].text).toBe("2 materials");
    const revealed = buildDiscoveryClues(recipes[1], 2, "en");
    expect(revealed.map((c) => c.kind)).toEqual(["family", "count", "material"]);
    expect(revealed[2].text).toBe("Contains: Storm Glass");
    expect(buildDiscoveryClues(recipes[0], 0, "en")[0].text).toBe("Iron Shard");
  });
});

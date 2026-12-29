import { afterEach, describe, expect, it, vi } from "vitest";
import type { MapTerrainSnapshot, MonsterTickDto, WorldTickSnapshot } from "../api/types";
import { clearAssetLoaderCacheForTests } from "../game/assetLoader";
import { DEFAULT_GAME_SETTINGS } from "../game/gameSettings";
import { createRenderState, worldToScreen } from "../game/isoRenderer";
import { ALL_BIOME_PROFILES } from "../game/render/biomeVisuals";
import {
  TELEGRAPH_IMPACT_FLASH_SECONDS,
  TELEGRAPH_SPRITE_SIZE,
  TELEGRAPH_TINT_CAP_ALPHA,
  evaluateTelegraphOverlapAlpha,
  getActiveTelegraphImpactFlashCount,
  renderEntityLayer,
  resetTelegraphEffectsForTests,
} from "../game/render/entityLayer";
import { projectGroundRadius } from "../game/render/isoMath";
import {
  PROP_LIGHTS,
  TOWN_ADDITIVE_CAP_ALPHA,
  TOWN_FLOOR_SHADE_EXTRA_ALPHA,
  evaluateGlowFalloff,
  evaluateTownFloorShadedRgb,
  evaluateTownSpriteLitRatio,
  renderLightingLayer,
  renderTownFloorPreShade,
} from "../game/render/lightingLayer";
import {
  BREAKABLE_BASE_SIZE,
  BREAKABLE_SCALE_BY_TYPE,
  drawBreakable,
  getBreakableDrawSize,
} from "../game/render/propLayer";
import {
  GROUND_PATCH_CELL_TILES,
  GROUND_PATCH_VARIANT_COUNT,
  OVERLAY_MASK_PAD_TILES,
  SOFT_PATCH_SPRITE_PX,
  collectMergedFloorRects,
  computeTileOverlayCoverageMask,
  hashCell,
  hashFloat,
  normalizeAreaSeed,
  renderTerrainLayer,
  sampleCoverageMaskBilinear,
  valueNoise2d,
  type Palette,
} from "../game/render/terrainLayer";
import { BIOME_ATMOSPHERE_TOKENS, LIGHT_COLORS } from "../game/render/themeTokens";

afterEach(() => {
  vi.unstubAllGlobals();
  resetTelegraphEffectsForTests();
  clearAssetLoaderCacheForTests();
});

function parseRgb(rgb: string): [number, number, number] {
  const m = rgb.match(/\d+/g)!.map(Number);
  return [m[0], m[1], m[2]];
}

function luma(rgb: readonly [number, number, number]): number {
  return 0.2126 * rgb[0] + 0.7152 * rgb[1] + 0.0722 * rgb[2];
}

function makeCanvasSpy() {
  const draws: Array<{ op: string; alpha: number; dx: number; dy: number; dw: number; dh: number; src: unknown }> = [];
  let alpha = 1;
  let op = "source-over";
  let fillStyle: unknown = "";
  const gradCalls = { radial: 0 };
  const grad = { addColorStop: vi.fn() };
  const ctx = {
    save: vi.fn(),
    restore: vi.fn(() => { alpha = 1; op = "source-over"; }),
    translate: vi.fn(),
    scale: vi.fn(),
    rotate: vi.fn(),
    transform: vi.fn(),
    setTransform: vi.fn(),
    beginPath: vi.fn(),
    closePath: vi.fn(),
    moveTo: vi.fn(),
    lineTo: vi.fn(),
    clip: vi.fn(),
    rect: vi.fn(),
    clearRect: vi.fn(),
    fillRect: vi.fn(),
    strokeRect: vi.fn(),
    drawImage: vi.fn((...args: unknown[]) => {
      if (args.length >= 9) {
        draws.push({ src: args[0], op, alpha, dx: Number(args[5]), dy: Number(args[6]), dw: Number(args[7]), dh: Number(args[8]) });
      } else {
        draws.push({ src: args[0], op, alpha, dx: Number(args[1]), dy: Number(args[2]), dw: Number(args[3]), dh: Number(args[4]) });
      }
    }),
    fillText: vi.fn(),
    setLineDash: vi.fn(),
    measureText: vi.fn((t: string) => ({ width: t.length * 7 })),
    createRadialGradient: vi.fn(() => { gradCalls.radial++; return grad; }),
    createLinearGradient: vi.fn(() => grad),
    createPattern: vi.fn(() => ({ setTransform: vi.fn() })),
    createImageData: vi.fn((w: number, h: number) => ({ data: new Uint8ClampedArray(w * h * 4), width: w, height: h })),
    putImageData: vi.fn(),
    ellipse: vi.fn(),
    arc: vi.fn(),
    fill: vi.fn(),
    stroke: vi.fn(),
    get globalAlpha() { return alpha; },
    set globalAlpha(v: number) { alpha = v; },
    get globalCompositeOperation() { return op; },
    set globalCompositeOperation(v: string) { op = v; },
    get fillStyle() { return fillStyle; },
    set fillStyle(v: unknown) { fillStyle = v; },
    strokeStyle: "",
    lineWidth: 1,
    lineCap: "butt",
    font: "",
    textAlign: "left",
    imageSmoothingEnabled: true,
  } as unknown as CanvasRenderingContext2D;
  return { ctx, draws, gradCalls };
}

function stubOffscreenDocument() {
  const created: Array<{ width: number; height: number; spy: ReturnType<typeof makeCanvasSpy> }> = [];
  vi.stubGlobal("document", {
    createElement: vi.fn((tag: string) => {
      if (tag !== "canvas") return {};
      const spy = makeCanvasSpy();
      const el = { width: 0, height: 0, getContext: vi.fn(() => spy.ctx) };
      created.push({ get width() { return el.width; }, get height() { return el.height; }, spy });
      return el;
    }),
  });
  return created;
}

describe("Brief 35: town lighting, ground tiling, breakables, and telegraphs", () => {
  it("1. town lighting keeps floor between pools at 62-70% of pool centre, lights sprites >= 75%, stays cool (non-olive), and pre-shades floor before entities", () => {
    const hubAmbient = parseRgb(BIOME_ATMOSPHERE_TOKENS.hub.ambientLight);
    const lanternRgb = parseRgb(LIGHT_COLORS.sanctuaryLantern);
    const hubFloor: [number, number, number] = [84, 66, 47];

    // Cool twilight shade: B > G > R.
    expect(hubAmbient[2]).toBeGreaterThan(hubAmbient[1]);
    expect(hubAmbient[1]).toBeGreaterThan(hubAmbient[0]);

    // Sprites in town (merchants, chests, forge) are lit >= 75% even in deepest open shade.
    const spriteShade = evaluateTownSpriteLitRatio(hubAmbient);
    expect(spriteShade).toBeGreaterThanOrEqual(0.75);

    const poolCenterRgb = evaluateTownFloorShadedRgb(
      hubFloor,
      hubAmbient,
      [{ rgb: lanternRgb, falloff: 1, poolAlpha: 0.72 }],
      TOWN_ADDITIVE_CAP_ALPHA,
      TOWN_FLOOR_SHADE_EXTRA_ALPHA
    );
    const deepShadeRgb = evaluateTownFloorShadedRgb(
      hubFloor,
      hubAmbient,
      [],
      TOWN_ADDITIVE_CAP_ALPHA,
      TOWN_FLOOR_SHADE_EXTRA_ALPHA
    );
    const lanternDrawnR = PROP_LIGHTS.PROP_SANCTUARY_LANTERN.radius * 1.08;
    const midFalloff = evaluateGlowFalloff(3.25 / lanternDrawnR);
    const midwayRgb = evaluateTownFloorShadedRgb(
      hubFloor,
      hubAmbient,
      [
        { rgb: lanternRgb, falloff: midFalloff, poolAlpha: 0.72 },
        { rgb: lanternRgb, falloff: midFalloff, poolAlpha: 0.72 },
      ],
      TOWN_ADDITIVE_CAP_ALPHA,
      TOWN_FLOOR_SHADE_EXTRA_ALPHA
    );

    const deepRatio = luma(deepShadeRgb) / luma(poolCenterRgb);
    const midwayRatio = luma(midwayRgb) / luma(poolCenterRgb);
    expect(deepRatio).toBeGreaterThanOrEqual(0.62);
    expect(deepRatio).toBeLessThanOrEqual(0.7);
    expect(midwayRatio).toBeGreaterThanOrEqual(0.62);
    expect(midwayRatio).toBeLessThanOrEqual(0.7);
    // Sprites are lit more than the shaded floor.
    expect(spriteShade).toBeGreaterThan(midwayRatio);

    // Non-olive hue check.
    const isOlive = (rgb: readonly [number, number, number]) => rgb[1] > rgb[0] * 1.03 && rgb[1] > rgb[2] * 1.15;
    expect(isOlive(deepShadeRgb)).toBe(false);
    expect(isOlive(midwayRgb)).toBe(false);
    expect(isOlive(poolCenterRgb)).toBe(false);

    // Verify floor pre-shade runs multiply at TOWN_FLOOR_SHADE_EXTRA_ALPHA and renderLightingLayer reuses the prepared lightmap.
    stubOffscreenDocument();
    const main = makeCanvasSpy();
    const state = createRenderState();
    state.smoothPlayer = { x: 5, y: 5 };
    const terrain = {
      areaId: "AR04",
      areaSeed: 404,
      tileset: "hub",
      isTown: true,
      originX: 0,
      originY: 0,
      width: 16,
      height: 16,
      activeCheckpoint: { x: 5, y: 5 },
      props: [],
    } as unknown as MapTerrainSnapshot;
    const tick = {
      player: { position: { x: 5, y: 5 } },
      interactives: [{ id: "FORGE_1", kind: "Crucible", displayName: "Hearthfall Forge", position: { x: 8, y: 5 }, isActivated: false }],
      groundLoot: [],
      otherPlayers: [],
      monsters: [],
      visualPings: [],
      floatingNumbers: [],
    } as unknown as WorldTickSnapshot;
    const w2s = (pt: { x: number; y: number }, c: { x: number; y: number }) => worldToScreen(pt, c, 800, 600, 1, 0.5);
    const settings = { ...DEFAULT_GAME_SETTINGS, vfxLevel: "high" as const };

    renderTownFloorPreShade(main.ctx, 800, 600, 1.5, terrain, tick, state, settings, { x: 5, y: 5 }, 1, 32, 16, w2s);
    expect(main.draws).toHaveLength(1);
    expect(main.draws[0].op).toBe("multiply");
    expect(main.draws[0].alpha).toBeCloseTo(TOWN_FLOOR_SHADE_EXTRA_ALPHA, 4);

    renderLightingLayer(main.ctx, 800, 600, 1.5, terrain, tick, state, settings, { x: 5, y: 5 }, 1, 32, 16, w2s);
    expect(main.draws.some((d) => d.op === "multiply" && d.alpha === 1)).toBe(true);
  });

  it("2. merges floor clip regions cleanly (zero interior 4-way tile vertices) and uses aperiodic ground patches across all 10 biomes", () => {
    expect(GROUND_PATCH_VARIANT_COUNT).toBeGreaterThanOrEqual(8);
    expect(GROUND_PATCH_CELL_TILES).toBeGreaterThan(1);

    // Full 16x16 floor chunk collapses to 1 single merged rectangle instead of 256 touching diamonds.
    const full = new Uint8Array(16 * 16).fill(1);
    const fullRects = collectMergedFloorRects(full, 16, 0, 0, 16, 16);
    expect(fullRects).toEqual([{ gx0: 0, gy0: 0, gx1: 16, gy1: 16 }]);

    // Irregular room with walls (2) and void (0) is decomposed into disjoint rectangles covering exact walkable tiles.
    const w = 8;
    const h = 8;
    const tiles = new Uint8Array(w * h);
    let expectedWalkable = 0;
    for (let y = 0; y < h; y++) {
      for (let x = 0; x < w; x++) {
        const walkable = x >= 1 && x <= 6 && y >= 1 && y <= 6 && !(x >= 4 && y >= 4);
        tiles[y * w + x] = walkable ? (y === 3 ? 7 : 1) : 2;
        if (walkable) expectedWalkable++;
      }
    }
    const rects = collectMergedFloorRects(tiles, w, 0, 0, w, h);
    expect(rects.length).toBeLessThan(expectedWalkable);
    const covered = new Set<string>();
    for (const r of rects) {
      for (let y = r.gy0; y < r.gy1; y++) {
        for (let x = r.gx0; x < r.gx1; x++) {
          const key = `${x},${y}`;
          expect(covered.has(key)).toBe(false);
          covered.add(key);
          expect(tiles[y * w + x] === 1 || tiles[y * w + x] === 7).toBe(true);
        }
      }
    }
    expect(covered.size).toBe(expectedWalkable);

    // Smoke-render all 10 biomes through chunk baking with offscreen DOM stub.
    stubOffscreenDocument();
    vi.stubGlobal(
      "Image",
      class {
        src = "";
        complete = true;
        naturalWidth = 256;
        naturalHeight = 256;
        width = 256;
        height = 256;
        onload: (() => void) | null = null;
        onerror: (() => void) | null = null;
        constructor() {
          queueMicrotask(() => this.onload?.());
        }
      }
    );
    const main = makeCanvasSpy();
    const state = createRenderState();
    state.decodedTiles = tiles;
    const tick = { isBossDoorLocked: false, isExitUnlocked: false, player: { position: { x: 3, y: 3 } }, interactives: [] } as unknown as WorldTickSnapshot;
    const w2s = (pt: { x: number; y: number }, c: { x: number; y: number }) => worldToScreen(pt, c, 640, 360, 1, 0.5);
    const pal = { bg: "#000", floor: "#222", floorAlt: "#111", wall: "#333", accent: "#f00", mote: "#444" } as Palette;
    for (let bi = 0; bi < ALL_BIOME_PROFILES.length; bi++) {
      const biome = ALL_BIOME_PROFILES[bi];
      const terrain = {
        areaId: "AR01",
        areaSeed: 900 + bi,
        tileset: biome,
        originX: 0,
        originY: 0,
        width: w,
        height: h,
        activeCheckpoint: { x: 2, y: 2 },
        props: [],
        scenes: [],
      } as unknown as MapTerrainSnapshot;
      expect(() =>
        renderTerrainLayer(main.ctx, 640, 360, 1, terrain, tick, state, DEFAULT_GAME_SETTINGS, { x: 3, y: 3 }, 32, 16, pal, biome, [], w2s)
      ).not.toThrow();
    }
  });

  it("3. shrinks BREAK_URN by 35% and BREAK_CRATE by 25% visually while preserving other breakables", () => {
    expect(BREAKABLE_SCALE_BY_TYPE.BREAK_URN).toBeCloseTo(0.65, 5);
    expect(BREAKABLE_SCALE_BY_TYPE.BREAK_CRATE).toBeCloseTo(0.75, 5);
    expect(getBreakableDrawSize("BREAK_URN", 1)).toBeCloseTo(BREAKABLE_BASE_SIZE * 0.65, 5);
    expect(getBreakableDrawSize("BREAK_CRATE", 1)).toBeCloseTo(BREAKABLE_BASE_SIZE * 0.75, 5);
    expect(getBreakableDrawSize("BREAK_BONE_CAIRN", 1)).toBeCloseTo(BREAKABLE_BASE_SIZE, 5);

    const imgs: Array<{ onload: (() => void) | null }> = [];
    vi.stubGlobal(
      "Image",
      class {
        src = "";
        complete = true;
        naturalWidth = 256;
        naturalHeight = 256;
        onload: (() => void) | null = null;
        onerror: (() => void) | null = null;
        constructor() {
          imgs.push(this);
        }
      }
    );
    const spy = makeCanvasSpy();
    const urn = { id: "u1", breakableType: "BREAK_URN", position: { x: 2, y: 2 }, isBroken: false };
    const crate = { id: "c1", breakableType: "BREAK_CRATE", position: { x: 4, y: 2 }, isBroken: false };
    drawBreakable(spy.ctx, urn, { x: 100, y: 100 }, { ...DEFAULT_GAME_SETTINGS, showShadows: false }, 1.5);
    drawBreakable(spy.ctx, crate, { x: 200, y: 100 }, { ...DEFAULT_GAME_SETTINGS, showShadows: false }, 1.5);
    for (const img of imgs) img.onload?.();
    spy.draws.length = 0;

    drawBreakable(spy.ctx, urn, { x: 100, y: 100 }, { ...DEFAULT_GAME_SETTINGS, showShadows: false }, 1.5);
    drawBreakable(spy.ctx, crate, { x: 200, y: 100 }, { ...DEFAULT_GAME_SETTINGS, showShadows: false }, 1.5);

    expect(spy.draws).toHaveLength(2);
    expect(spy.draws[0].dw).toBeCloseTo(44 * 0.65 * 1.5, 4);
    expect(spy.draws[0].dh).toBeCloseTo(44 * 0.65 * 1.5, 4);
    expect(spy.draws[1].dw).toBeCloseTo(44 * 0.75 * 1.5, 4);
    expect(spy.draws[1].dh).toBeCloseTo(44 * 0.75 * 1.5, 4);
  });

  it("4. enemy attack warnings use cached sprites (zero per-frame gradients), exact area/timing, impact rim flash, and cap overlapping tint alpha", () => {
    expect(TELEGRAPH_SPRITE_SIZE).toBeGreaterThanOrEqual(64);
    expect(TELEGRAPH_IMPACT_FLASH_SECONDS).toBeGreaterThan(0.05);
    expect(TELEGRAPH_IMPACT_FLASH_SECONDS).toBeLessThanOrEqual(0.25);

    // Overlapping tint cap: even 8 overlapping telegraphs never exceed TELEGRAPH_TINT_CAP_ALPHA (never solid red).
    const single = evaluateTelegraphOverlapAlpha(1);
    const eight = evaluateTelegraphOverlapAlpha(8);
    expect(single).toBeGreaterThan(0.2);
    expect(eight).toBeLessThanOrEqual(TELEGRAPH_TINT_CAP_ALPHA);
    expect(eight).toBeLessThan(0.5);

    stubOffscreenDocument();
    vi.stubGlobal("Image", class { src = ""; onload = null; onerror = null; });
    const main = makeCanvasSpy();
    const state = createRenderState();
    state.smoothPlayer = { x: 10, y: 10 };
    const terrain = { areaId: "AR01", areaSeed: 701, tileset: "fields", width: 20, height: 20, originX: 0, originY: 0, props: [] } as unknown as MapTerrainSnapshot;
    const makeMob = (id: string, x: number, rem: number, total: number): MonsterTickDto => ({
      id,
      templateId: "MON001",
      name: id,
      kind: "NormalMonster",
      rarity: "Normal",
      level: 1,
      position: { x, y: 10 },
      health: 50,
      maxHealth: 50,
      isImmuneToDamage: false,
      dotCount: 0,
      bossPhase: 0,
      aiState: "Windup",
      telegraphSkillName: "Slam",
      telegraphRadiusMeters: 2.8,
      telegraphRemainingSeconds: rem,
      telegraphTotalSeconds: total,
    });
    const baseTick = (monsters: MonsterTickDto[]): WorldTickSnapshot =>
      ({
        player: { id: "hero", name: "Hero", archetype: "VANGUARD", level: 1, position: { x: 10, y: 10 }, health: 100, maxHealth: 100, isAlive: true },
        monsters,
        otherPlayers: [],
        visualPings: [],
        floatingNumbers: [],
        interactives: [],
      }) as unknown as WorldTickSnapshot;
    const settings = { ...DEFAULT_GAME_SETTINGS, showShadows: false, vfxLevel: "high" as const };
    const w2s = (pt: { x: number; y: number }, c: { x: number; y: number }) => worldToScreen(pt, c, 800, 600, 1, 0.5);
    const pal = { bg: "#000", floor: "#111", wall: "#222", mote: "#333" } as Palette;

    // Frame 1: 3 overlapping enemy attack warnings at 50% progress -> builds cached sprites once, composites clamped tint once.
    const mobsHalf = [makeMob("m1", 10, 0.5, 1.0), makeMob("m2", 10.4, 0.5, 1.0), makeMob("m3", 9.6, 0.5, 1.0)];
    renderEntityLayer(main.ctx, 800, 600, 0.016, 1.0, baseTick(mobsHalf), state, settings, { x: 10, y: 10 }, 32, 16, pal, [], undefined, w2s, terrain);
    // Main canvas never creates per-frame gradients for telegraphs.
    expect(main.gradCalls.radial).toBe(0);
    // Clamped tint buffer composited once onto main canvas at TELEGRAPH_TINT_CAP_ALPHA (full screen 800x600).
    const tintPass = main.draws.filter((d) => d.dw === 800 && d.dh === 600 && Math.abs(d.alpha - TELEGRAPH_TINT_CAP_ALPHA) < 1e-4);
    expect(tintPass).toHaveLength(1);
    // Exact projected area and 50% expanding front size match projectGroundRadius(2.8, 32, 16).
    const { rx, ry } = projectGroundRadius(2.8, 32, 16);
    expect(main.draws.some((d) => Math.abs(d.dw - rx * 2) < 0.1 && Math.abs(d.dh - ry * 2) < 0.1)).toBe(true);
    expect(main.draws.some((d) => Math.abs(d.dw - rx * 2 * 0.5) < 0.1 && Math.abs(d.dh - ry * 2 * 0.5) < 0.1)).toBe(true);

    // Frame 2: advance to 95% (just before impact) -> zero new gradients, expanding front at 95%.
    main.draws.length = 0;
    const mobsNear = [makeMob("m1", 10, 0.05, 1.0)];
    renderEntityLayer(main.ctx, 800, 600, 0.016, 1.45, baseTick(mobsNear), state, settings, { x: 10, y: 10 }, 32, 16, pal, [], undefined, w2s, terrain);
    expect(main.gradCalls.radial).toBe(0);
    expect(main.draws.some((d) => Math.abs(d.dw - rx * 2 * 0.95) < 0.1)).toBe(true);

    // Frame 3: telegraph finishes (impact!) -> triggers brief impact rim flash, then decays after TELEGRAPH_IMPACT_FLASH_SECONDS.
    renderEntityLayer(main.ctx, 800, 600, 0.016, 1.52, baseTick([]), state, settings, { x: 10, y: 10 }, 32, 16, pal, [], undefined, w2s, terrain);
    expect(getActiveTelegraphImpactFlashCount()).toBeGreaterThanOrEqual(1);
    renderEntityLayer(main.ctx, 800, 600, TELEGRAPH_IMPACT_FLASH_SECONDS + 0.05, 1.75, baseTick([]), state, settings, { x: 10, y: 10 }, 32, 16, pal, [], undefined, w2s, terrain);
    expect(getActiveTelegraphImpactFlashCount()).toBe(0);
  });

  it("5. folds 64-bit areaSeeds to uint32 and keeps hashFloat, hashCell, and valueNoise2d well-distributed across +n offsets and negative coordinates", () => {
    const rawSeeds = [7, 5388245672845549564, 18446744073709500000];
    const seedOffsets = [5, 13, 17, 29, 41, 51, 53, 101, 107, 109, 113, 127, 131, 137, 139, 211, 307, 503, 509, 521, 523, 541, 701, 1307];

    // High-bit folding distinguishes doubles above 2^53 whose low 32 bits are zero.
    expect(normalizeAreaSeed(2 ** 60)).not.toBe(normalizeAreaSeed(2 ** 61));
    expect(normalizeAreaSeed(Number.NaN)).toBe(0);

    for (const rawSeed of rawSeeds) {
      const s = normalizeAreaSeed(rawSeed);
      expect(Number.isInteger(s)).toBe(true);
      expect(s).toBeGreaterThanOrEqual(0);
      expect(s).toBeLessThanOrEqual(0xffffffff);

      // 40x40 positive grid and 40x40 negative-coordinate grid.
      for (const [startX, startY] of [[0, 0], [-20, -20]] as const) {
        let sum = 0;
        let below14 = 0;
        const distinct = new Set<number>();
        const cellBuckets = new Set<number>();
        for (let y = startY; y < startY + 40; y++) {
          for (let x = startX; x < startX + 40; x++) {
            const v = hashFloat(x, y, s);
            expect(v).toBeGreaterThanOrEqual(0);
            expect(v).toBeLessThan(1);
            sum += v;
            if (v < 0.14) below14++;
            distinct.add(v);

            const c = hashCell(x, y, s);
            expect(c).toBeGreaterThanOrEqual(0);
            expect(c).toBeLessThan(100);
            cellBuckets.add(c);
          }
        }
        const mean = sum / 1600;
        const shareBelow14 = below14 / 1600;
        expect(mean).toBeGreaterThanOrEqual(0.45);
        expect(mean).toBeLessThanOrEqual(0.55);
        expect(distinct.size).toBeGreaterThan(1000);
        expect(shareBelow14).toBeGreaterThanOrEqual(0.1);
        expect(shareBelow14).toBeLessThanOrEqual(0.18);
        expect(cellBuckets.size).toBeGreaterThanOrEqual(80);
      }

      // Even passing the raw 64-bit seed directly to hashFloat does not collapse thanks to Math.imul.
      let rawSum = 0;
      let rawBelow14 = 0;
      const rawDistinct = new Set<number>();
      for (let y = 0; y < 40; y++) {
        for (let x = 0; x < 40; x++) {
          const v = hashFloat(x, y, rawSeed);
          rawSum += v;
          if (v < 0.14) rawBelow14++;
          rawDistinct.add(v);
        }
      }
      expect(rawSum / 1600).toBeGreaterThanOrEqual(0.45);
      expect(rawSum / 1600).toBeLessThanOrEqual(0.55);
      expect(rawDistinct.size).toBeGreaterThan(1000);
      expect(rawBelow14 / 1600).toBeGreaterThanOrEqual(0.1);
      expect(rawBelow14 / 1600).toBeLessThanOrEqual(0.18);

      // Seeds differing by every +n offset used in terrainLayer produce distinct sequences.
      const baseSig = Array.from({ length: 16 }, (_, i) => hashFloat(i - 8, i * 3 - 20, s)).join(",");
      const seenSigs = new Set<string>([baseSig]);
      for (const off of seedOffsets) {
        const sig = Array.from({ length: 16 }, (_, i) => hashFloat(i - 8, i * 3 - 20, s + off)).join(",");
        expect(seenSigs.has(sig)).toBe(false);
        seenSigs.add(sig);
      }
      expect(hashCell(3, -5, s)).not.toBe(hashCell(3, -5, s + 113));

      // valueNoise2d varies smoothly across both positive and negative coordinates and is continuous across 0.
      let minN = 1;
      let maxN = 0;
      for (let wy = -24; wy <= 24; wy += 3) {
        for (let wx = -24; wx <= 24; wx += 3) {
          const n = valueNoise2d(wx, wy, 8.5, s + 1307);
          expect(n).toBeGreaterThanOrEqual(0);
          expect(n).toBeLessThan(1);
          if (n < minN) minN = n;
          if (n > maxN) maxN = n;
        }
      }
      expect(maxN - minN).toBeGreaterThan(0.3);
      expect(Math.abs(valueNoise2d(-0.001, -0.001, 8.5, s + 1307) - valueNoise2d(0.001, 0.001, 8.5, s + 1307))).toBeLessThan(0.01);
    }

    // Smoke-render with real 64-bit areaSeed through both chunk cache (checking soft macro alpha) and fallback tile loop.
    const created = stubOffscreenDocument();
    const tiles = new Uint8Array(16 * 16).fill(1);
    const main = makeCanvasSpy();
    const state = createRenderState();
    state.decodedTiles = tiles;
    const terrain = {
      areaId: "AR01",
      areaSeed: 5388245672845549564,
      tileset: "fields",
      originX: -8,
      originY: -8,
      width: 16,
      height: 16,
      activeCheckpoint: { x: 0, y: 0 },
      props: [],
      scenes: [],
    } as unknown as MapTerrainSnapshot;
    const tick = { isBossDoorLocked: false, isExitUnlocked: false, player: { position: { x: 0, y: 0 } }, interactives: [] } as unknown as WorldTickSnapshot;
    const w2s = (pt: { x: number; y: number }, c: { x: number; y: number }) => worldToScreen(pt, c, 640, 360, 1, 0.5);
    const pal = { bg: "#000", floor: "#222", floorAlt: "#111", wall: "#333", accent: "#f00", mote: "#444" } as Palette;

    renderTerrainLayer(main.ctx, 640, 360, 1, terrain, tick, state, DEFAULT_GAME_SETTINGS, { x: 0, y: 0 }, 32, 16, pal, "fields", [], w2s);
    const macroDraw = created.flatMap((c) => c.spy.draws).find((d) => d.dx === -0.5 && d.dy === -0.5 && d.dw === 17 && d.dh === 17);
    expect(macroDraw).toBeDefined();
    const macroCtx = (macroDraw!.src as HTMLCanvasElement).getContext("2d");
    const putCalls = (macroCtx!.putImageData as ReturnType<typeof vi.fn>).mock.calls;
    const macroPut = putCalls[putCalls.length - 1]?.[0] as { data: Uint8ClampedArray } | undefined;
    expect(macroPut).toBeDefined();
    let maxBrightAlpha = 0;
    let maxDarkAlpha = 0;
    const distinctMacroAlphas = new Set<number>();
    for (let i = 0; i < macroPut!.data.length; i += 4) {
      const a = macroPut!.data[i + 3];
      distinctMacroAlphas.add(a);
      if (macroPut!.data[i] > 128 && a > maxBrightAlpha) maxBrightAlpha = a;
      if (macroPut!.data[i] < 128 && a > maxDarkAlpha) maxDarkAlpha = a;
    }
    expect(distinctMacroAlphas.size).toBeGreaterThan(5);
    expect(maxBrightAlpha).toBeLessThanOrEqual(Math.round(0.06 * 255) + 1);
    expect(maxDarkAlpha).toBeLessThanOrEqual(Math.round(0.15 * 255) + 1);

    // Fallback single-tile path (no document) with large seed also succeeds without throwing.
    vi.stubGlobal("document", undefined);
    expect(() =>
      renderTerrainLayer(main.ctx, 640, 360, 1, { ...terrain, areaSeed: 18446744073709500000 }, tick, state, DEFAULT_GAME_SETTINGS, { x: 0, y: 0 }, 32, 16, pal, "fields", [], w2s)
    ).not.toThrow();
  });

  it("6. Brief 38: renders road/sanctum/shallow-water as one smooth padded coverage mask (<5% centre-vs-border diff on 10x4 strip) and stamps cached soft sprites with zero chunk gradients", () => {
    expect(OVERLAY_MASK_PAD_TILES).toBeGreaterThanOrEqual(2);

    // Build a 32x16 map (2 chunks wide) with a 10x4 road strip straddling the chunk boundary (gx=11..20, gy=6..9),
    // a 1-tile road (gx=2..9, gy=2), a 2-tile road (gx=2..9, gy=12..13), sanctum (8), shallow water (9),
    // deep water (3), and walls (2) bordering void (0) so every soft-patch path runs.
    const w = 32;
    const h = 16;
    const tiles = new Uint8Array(w * h).fill(1);
    for (let x = 0; x < w; x++) {
      tiles[0 * w + x] = 0; // void edge
      tiles[1 * w + x] = 2; // wall facing void
    }
    // 10x4 road strip straddling chunk 0 (gx=11..15) and chunk 1 (gx=16..20)
    for (let gy = 6; gy <= 9; gy++) {
      for (let gx = 11; gx <= 20; gx++) {
        tiles[gy * w + gx] = 7;
      }
    }
    // 1-tile-wide road and 2-tile-wide road in chunk 0
    for (let gx = 2; gx <= 9; gx++) {
      tiles[2 * w + gx] = 7;
      tiles[12 * w + gx] = 7;
      tiles[13 * w + gx] = 7;
    }
    // SanctumFloor (8), ShallowWater (9), DeepWater (3)
    for (let gy = 3; gy <= 5; gy++) {
      for (let gx = 23; gx <= 26; gx++) tiles[gy * w + gx] = 8;
      for (let gx = 27; gx <= 29; gx++) tiles[gy * w + gx] = 9;
    }
    tiles[11 * w + 25] = 3;

    // 1) Pure mask evaluation on a dedicated 10x4 road strip inside a 16x16 chunk:
    //    tile centres vs tile borders differ by < 5%, and interior strength matches ~1.0.
    const singleStrip = new Uint8Array(16 * 16).fill(1);
    for (let gy = 6; gy <= 9; gy++) {
      for (let gx = 3; gx <= 12; gx++) singleStrip[gy * 16 + gx] = 7;
    }
    const stripMask = computeTileOverlayCoverageMask(singleStrip, 16, 16, 0, 0, 16, 16, 7, OVERLAY_MASK_PAD_TILES);
    expect(stripMask).not.toBeNull();
    const centerSamples: number[] = [];
    const borderSamples: number[] = [];
    for (let gy = 6; gy <= 9; gy++) {
      for (let gx = 4; gx <= 11; gx++) {
        const cVal = sampleCoverageMaskBilinear(stripMask!, 16, 16, OVERLAY_MASK_PAD_TILES, gx + 0.5, gy + 0.5);
        centerSamples.push(cVal);
        if (gx < 11) {
          const hBorder = sampleCoverageMaskBilinear(stripMask!, 16, 16, OVERLAY_MASK_PAD_TILES, gx + 1.0, gy + 0.5);
          borderSamples.push(hBorder);
          expect(Math.abs(cVal - hBorder) / cVal).toBeLessThan(0.05);
        }
        if (gy < 9) {
          const vBorder = sampleCoverageMaskBilinear(stripMask!, 16, 16, OVERLAY_MASK_PAD_TILES, gx + 0.5, gy + 1.0);
          borderSamples.push(vBorder);
          expect(Math.abs(cVal - vBorder) / Math.max(cVal, vBorder)).toBeLessThan(0.05);
        }
      }
    }
    const meanCenter = centerSamples.reduce((a, b) => a + b, 0) / centerSamples.length;
    const meanBorder = borderSamples.reduce((a, b) => a + b, 0) / borderSamples.length;
    expect(Math.abs(meanCenter - meanBorder) / meanCenter).toBeLessThan(0.05);
    expect(meanCenter).toBeGreaterThan(0.95);
    // Soft feathered drop-off outside the 10x4 strip (never a hard step, reaches 0 two tiles away).
    const outsideEdge = sampleCoverageMaskBilinear(stripMask!, 16, 16, OVERLAY_MASK_PAD_TILES, 7.5, 5.5);
    const outsideFar = sampleCoverageMaskBilinear(stripMask!, 16, 16, OVERLAY_MASK_PAD_TILES, 7.5, 4.0);
    expect(outsideEdge).toBeGreaterThan(0.05);
    expect(outsideEdge).toBeLessThan(0.4);
    expect(outsideFar).toBe(0);

    // 2) Render the 32x16 two-chunk map through renderTerrainLayer and inspect actual chunk draws & ImageData.
    const created = stubOffscreenDocument();
    const main = makeCanvasSpy();
    const state = createRenderState();
    state.decodedTiles = tiles;
    const terrain = {
      areaId: "AR01",
      areaSeed: 3801,
      tileset: "fields",
      originX: 0,
      originY: 0,
      width: w,
      height: h,
      activeCheckpoint: { x: 16, y: 8 },
      props: [],
      scenes: [],
    } as unknown as MapTerrainSnapshot;
    const tick = { isBossDoorLocked: false, isExitUnlocked: false, player: { position: { x: 16, y: 8 } }, interactives: [] } as unknown as WorldTickSnapshot;
    const w2s = (pt: { x: number; y: number }, c: { x: number; y: number }) => worldToScreen(pt, c, 1280, 720, 1, 0.5);
    const pal = { bg: "#000", floor: "#222", floorAlt: "#111", wall: "#333", accent: "#f00", mote: "#444" } as Palette;

    renderTerrainLayer(main.ctx, 1280, 720, 1, terrain, tick, state, DEFAULT_GAME_SETTINGS, { x: 16, y: 8 }, 32, 16, pal, "fields", [], w2s);

    // Identify the two baked chunk canvases (chunks draw the macro noise canvas at (-0.5, -0.5, 17, 17)).
    const chunkCanvases = created.filter((c) =>
      c.spy.draws.some((d) => d.dx === -0.5 && d.dy === -0.5 && d.dw === 17 && d.dh === 17)
    );
    expect(chunkCanvases).toHaveLength(2);

    // Zero browser-dithered createRadialGradient calls on either chunk canvas!
    for (const chunk of chunkCanvases) {
      expect(chunk.spy.gradCalls.radial).toBe(0);
    }

    // Colour-temperature patches & void mist are stamped via cached SOFT_PATCH_SPRITE_PX sprites.
    const spriteStamps = chunkCanvases.flatMap((c) =>
      c.spy.draws.filter((d) => {
        const src = d.src as { width?: number; height?: number } | undefined;
        return src?.width === SOFT_PATCH_SPRITE_PX && src?.height === SOFT_PATCH_SPRITE_PX;
      })
    );
    expect(spriteStamps.length).toBeGreaterThanOrEqual(4);

    // Chunk 0 has Road (7) only -> 1 smooth overlay draw at (-2, -2, 20, 20).
    // Chunk 1 has Road (7), Sanctum (8), ShallowWater (9) -> 3 smooth overlay draws at (-2, -2, 20, 20).
    const pad = OVERLAY_MASK_PAD_TILES;
    const overlayDrawsByChunk = chunkCanvases.map((c) =>
      c.spy.draws.filter((d) => d.dx === -pad && d.dy === -pad && d.dw === 16 + pad * 2 && d.dh === 16 + pad * 2)
    );
    expect(overlayDrawsByChunk[0]).toHaveLength(1);
    expect(overlayDrawsByChunk[1]).toHaveLength(3);

    // Inspect the actual putImageData buffers written for Road (7) in both chunks:
    // overlayMaskCanvas is shared; the last 4 putImageData calls are [chunk0:road, chunk1:road, chunk1:sanctum, chunk1:shallowWater].
    const maskCanvasEl = overlayDrawsByChunk[0][0].src as HTMLCanvasElement;
    const maskCtx = maskCanvasEl.getContext("2d")!;
    const putCalls = (maskCtx.putImageData as ReturnType<typeof vi.fn>).mock.calls;
    const roadPutChunk0 = putCalls[putCalls.length - 4][0] as { data: Uint8ClampedArray };
    const roadPutChunk1 = putCalls[putCalls.length - 3][0] as { data: Uint8ClampedArray };
    const roadAlpha = overlayDrawsByChunk[0][0].alpha;
    expect(roadAlpha).toBeCloseTo(0.46, 3);

    // Verify rendered Road ImageData across the 10x4 strip: < 5% difference between tile centres and borders,
    // AND bit-identical coverage across the chunk seam (x = 16.0, localX = 16 in chunk 0 vs localX = 0 in chunk 1).
    for (let gy = 6; gy <= 9; gy++) {
      const seamChunk0 = sampleCoverageMaskBilinear(roadPutChunk0.data, 16, 16, pad, 16.0, gy + 0.5, 4, 3, 1 / 255);
      const seamChunk1 = sampleCoverageMaskBilinear(roadPutChunk1.data, 16, 16, pad, 0.0, gy + 0.5, 4, 3, 1 / 255);
      expect(Math.abs(seamChunk0 - seamChunk1)).toBeLessThan(1e-6);
      expect(seamChunk0 * roadAlpha).toBeGreaterThan(0.42);
    }

    // Verify 1-tile-wide road (gy=2) and 2-tile-wide road (gy=12..13) in chunk 0 have 0% ripple along their interior length.
    for (let gx = 3; gx <= 7; gx++) {
      const c1 = sampleCoverageMaskBilinear(roadPutChunk0.data, 16, 16, pad, gx + 0.5, 2.5, 4, 3, 1 / 255);
      const b1 = sampleCoverageMaskBilinear(roadPutChunk0.data, 16, 16, pad, gx + 1.0, 2.5, 4, 3, 1 / 255);
      expect(Math.abs(c1 - b1)).toBeLessThan(1e-6);
      expect(c1).toBeGreaterThan(0.75);

      const c2 = sampleCoverageMaskBilinear(roadPutChunk0.data, 16, 16, pad, gx + 0.5, 12.5, 4, 3, 1 / 255);
      const b2 = sampleCoverageMaskBilinear(roadPutChunk0.data, 16, 16, pad, gx + 0.5, 13.0, 4, 3, 1 / 255);
      const h2 = sampleCoverageMaskBilinear(roadPutChunk0.data, 16, 16, pad, gx + 1.0, 12.5, 4, 3, 1 / 255);
      expect(Math.abs(c2 - b2)).toBeLessThan(1e-6);
      expect(Math.abs(c2 - h2)).toBeLessThan(1e-6);
      expect(c2).toBeGreaterThan(0.95);
    }
  });
});

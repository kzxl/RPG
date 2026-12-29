import { afterEach, describe, expect, it, vi } from "vitest";
import type { MapTerrainSnapshot, NpcDto, WorldTickSnapshot } from "../api/types";
import { clearAssetLoaderCacheForTests } from "../game/assetLoader";
import { DEFAULT_GAME_SETTINGS } from "../game/gameSettings";
import { createRenderState, worldToScreen } from "../game/isoRenderer";
import { FOG_LAYER_SPECS, FOG_TILE_SIZE, getFogNoiseValues } from "../game/render/atmosphereLayer";
import { flushWorldUiOverlay, renderEntityLayer } from "../game/render/entityLayer";
import {
  PROP_LIGHTS,
  TOWN_ADDITIVE_CAP_ALPHA,
  TOWN_FLOOR_SHADE_EXTRA_ALPHA,
  evaluateClampedPoolRgb,
  evaluateGlowFalloff,
  evaluateTownFloorShadedRgb,
  evaluateTownSpriteLitRatio,
} from "../game/render/lightingLayer";
import {
  FOOTSTEP_FADE_POWER,
  HERO_FOOTSTEP_ALPHA,
  MotionFx,
  SKID_FADE_POWER,
  SKID_PUFF_ALPHA,
} from "../game/render/motionFx";
import { PORTAL_LOOP_FPS, pixelFx } from "../game/render/pixelFx";
import { FLAME_PROP_SPECS, drawSingleProp } from "../game/render/propLayer";
import { PORTAL_ARROW_GLYPH, formatPortalLabel, renderTerrainLayer, type Palette } from "../game/render/terrainLayer";
import { BIOME_ATMOSPHERE_TOKENS, LIGHT_COLORS } from "../game/render/themeTokens";
import {
  WORLD_LABEL_FADE_END_METERS,
  WORLD_LABEL_FADE_START_METERS,
  worldLabelAlpha,
} from "../game/render/worldLabels";

afterEach(() => {
  vi.unstubAllGlobals();
  pixelFx.reset();
  clearAssetLoaderCacheForTests();
});

function parseRgb(rgb: string): [number, number, number] {
  const m = rgb.match(/\d+/g)!.map(Number);
  return [m[0], m[1], m[2]];
}

function luma(rgb: readonly [number, number, number]): number {
  return 0.2126 * rgb[0] + 0.7152 * rgb[1] + 0.0722 * rgb[2];
}

function makeMockCtx() {
  const texts: Array<{ text: string; alpha: number; fillStyle: string }> = [];
  const rects: Array<{ x: number; y: number; w: number; h: number }> = [];
  const draws: Array<{ op: string; alpha: number; dx: number; dy: number; dw: number; dh: number }> = [];
  let alpha = 1;
  let fillStyle = "";
  let op = "source-over";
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
    fillRect: vi.fn((x: number, y: number, w: number, h: number) => rects.push({ x, y, w, h })),
    strokeRect: vi.fn(),
    drawImage: vi.fn((...args: unknown[]) => {
      if (args.length >= 9) {
        draws.push({
          op,
          alpha,
          dx: Number(args[5]),
          dy: Number(args[6]),
          dw: Number(args[7]),
          dh: Number(args[8]),
        });
      } else {
        draws.push({
          op,
          alpha,
          dx: Number(args[1]),
          dy: Number(args[2]),
          dw: Number(args[3]),
          dh: Number(args[4]),
        });
      }
    }),
    fillText: vi.fn((text: string) => texts.push({ text, alpha, fillStyle })),
    setLineDash: vi.fn(),
    measureText: vi.fn((t: string) => ({ width: t.length * 7 })),
    createRadialGradient: vi.fn(() => grad),
    createLinearGradient: vi.fn(() => grad),
    ellipse: vi.fn(),
    arc: vi.fn(),
    fill: vi.fn(),
    stroke: vi.fn(),
    get globalAlpha() { return alpha; },
    set globalAlpha(v: number) { alpha = v; },
    get fillStyle() { return fillStyle; },
    set fillStyle(v: string) { fillStyle = v; },
    get globalCompositeOperation() { return op; },
    set globalCompositeOperation(v: string) { op = v; },
    strokeStyle: "",
    lineWidth: 1,
    font: "",
    textAlign: "left",
    shadowColor: "transparent",
    shadowBlur: 0,
    shadowOffsetX: 0,
    shadowOffsetY: 0,
    imageSmoothingEnabled: true,
  } as unknown as CanvasRenderingContext2D;
  return { ctx, texts, rects, draws };
}

describe("Brief 32: world look fixes", () => {
  it("1. hub/town keeps cool blue-grey shade between pools (62-70% of pool centre), lights sprites >= 75%, clamps additive lift, and avoids olive", () => {
    const hubAmbient = parseRgb(BIOME_ATMOSPHERE_TOKENS.hub.ambientLight);
    const lanternRgb = parseRgb(LIGHT_COLORS.sanctuaryLantern);
    // Mean ground_hub.png RGB [83.7, 66.3, 46.5]
    const hubFloor: [number, number, number] = [84, 66, 47];

    // Cool blue-grey ambient: B > G > R (cool slate, never yellow/olive).
    expect(hubAmbient[2]).toBeGreaterThan(hubAmbient[1]);
    expect(hubAmbient[1]).toBeGreaterThan(hubAmbient[0]);

    // Sprites of people/objects in town stay lit >= 75% everywhere, even in deep shade.
    expect(evaluateTownSpriteLitRatio(hubAmbient)).toBeGreaterThanOrEqual(0.75);

    // Pool centre (0m from sanctuary lantern)
    const poolCenterRgb = evaluateTownFloorShadedRgb(
      hubFloor,
      hubAmbient,
      [{ rgb: lanternRgb, falloff: 1, poolAlpha: 0.72 }],
      TOWN_ADDITIVE_CAP_ALPHA,
      TOWN_FLOOR_SHADE_EXTRA_ALPHA
    );

    // Midway between two lanterns spaced 6.5 m apart (3.25 m from each, radius * 1.08 = 3.672 m)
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

    const ratio = luma(midwayRgb) / luma(poolCenterRgb);
    expect(ratio).toBeGreaterThanOrEqual(0.62);
    expect(ratio).toBeLessThanOrEqual(0.7);

    // Hue check: not olive (G must not dominate over both R and B; on stone floor R >= G > B or cool B >= G).
    const isOlive = (rgb: readonly [number, number, number]) => rgb[1] > rgb[0] * 1.03 && rgb[1] > rgb[2] * 1.15;
    expect(isOlive(midwayRgb)).toBe(false);
    expect(isOlive(poolCenterRgb)).toBe(false);

    // Clamping: 6 overlapping lantern pools must not add brighter than 1 pool at centre.
    const sixOverlapping = evaluateClampedPoolRgb(
      hubFloor,
      hubAmbient,
      Array.from({ length: 6 }, () => ({ rgb: lanternRgb, falloff: 1, poolAlpha: 0.72 })),
      TOWN_ADDITIVE_CAP_ALPHA
    );
    expect(luma(sixOverlapping)).toBeCloseTo(luma(poolCenterRgb), 2);
  });

  it("2. fog uses >= 512 domain-warped tile with two layers of distinct scale and rotation (>1920px period)", () => {
    expect(FOG_TILE_SIZE).toBeGreaterThanOrEqual(512);
    const noise = getFogNoiseValues();
    expect(noise.length).toBe(FOG_TILE_SIZE * FOG_TILE_SIZE);
    let min = 1;
    let max = 0;
    for (let i = 0; i < noise.length; i += 31) {
      if (noise[i] < min) min = noise[i];
      if (noise[i] > max) max = noise[i];
    }
    expect(max - min).toBeGreaterThan(0.5);

    const [far, near] = FOG_LAYER_SPECS;
    expect(far.tileW).not.toBe(near.tileW);
    expect(far.rotationRad).not.toBe(near.rotationRad);
    expect(Math.abs(far.rotationRad - near.rotationRad)).toBeGreaterThan(0.4);
    // At quarter-res (0.25x), effective screen width of far layer exceeds 1920px so no period repeats across 1080p.
    expect(far.tileW * 4).toBeGreaterThan(1920);
  });

  it("3. footstep dust has ~45% less alpha, fewer puffs, fast thinning; hard-stop skid stays strong", () => {
    expect(HERO_FOOTSTEP_ALPHA).toBeLessThanOrEqual(0.32);
    expect(HERO_FOOTSTEP_ALPHA).toBeGreaterThanOrEqual(0.26);
    expect(SKID_PUFF_ALPHA).toBeGreaterThanOrEqual(0.58);
    expect(FOOTSTEP_FADE_POWER).toBeGreaterThan(SKID_FADE_POWER);

    const fx = new MotionFx();
    fx.footstep({ x: 0, y: 0 }, 1, 1, "196,178,152", true);
    expect(fx.activePuffCount).toBeGreaterThanOrEqual(2);
    expect(fx.activePuffCount).toBeLessThanOrEqual(3);

    // Footstep puffs thin out quickly (gone by 0.55s)
    fx.update(0.55);
    expect(fx.activePuffCount).toBe(0);

    // Hard-stop skid burst remains strong with 8 puffs
    fx.skid({ x: 0, y: 0 }, 1, 0, 1, "196,178,152");
    expect(fx.activePuffCount).toBe(8);
  });

  it("4. portal uses painted 4x2 cross-faded FX_PORTAL loop at 10fps when loaded, falls back when missing, and crit pixelFx is removed", () => {
    expect(PORTAL_LOOP_FPS).toBe(10);
    // Crit pixel burst is a no-op: overlay draw emits nothing.
    const overlaySpy = makeMockCtx();
    pixelFx.crit({ x: 5, y: 5 }, true);
    pixelFx.update(0.05);
    pixelFx.draw(overlaySpy.ctx, (p) => ({ x: p.x * 10, y: p.y * 10 }), 1, "overlay");
    expect(overlaySpy.draws.length).toBe(0);

    // Painted FX_PORTAL loaded -> draws two cross-faded additive frames.
    vi.stubGlobal(
      "Image",
      class {
        src = "";
        complete = true;
        naturalWidth = 1344;
        naturalHeight = 756;
        onload: (() => void) | null = null;
        onerror: (() => void) | null = null;
        constructor() {
          queueMicrotask(() => this.onload?.());
        }
      }
    );
    // Prime cache synchronously via onload invocation
    const loadedImgs: Array<{ onload: (() => void) | null }> = [];
    vi.stubGlobal(
      "Image",
      class {
        src = "";
        complete = true;
        naturalWidth = 1344;
        naturalHeight = 756;
        onload: (() => void) | null = null;
        onerror: (() => void) | null = null;
        constructor() {
          loadedImgs.push(this);
        }
      }
    );
    const spy = makeMockCtx();
    pixelFx.loop("portal", { x: 10, y: 10 });
    // First draw initiates load (falls back harmlessly when document/ImageData unavailable)
    pixelFx.draw(spy.ctx, (p) => ({ x: p.x * 10, y: p.y * 10 }), 1, "ground");
    // Trigger image load
    for (const img of loadedImgs) img.onload?.();
    spy.draws.length = 0;
    pixelFx.update(0.15); // 1.5 frames at 10fps -> cross-fade between frame 1 and frame 2
    pixelFx.draw(spy.ctx, (p) => ({ x: p.x * 10, y: p.y * 10 }), 1, "ground");
    expect(spy.draws.length).toBe(2);
    expect(spy.draws[0].op).toBe("lighter");
    expect(spy.draws[1].op).toBe("lighter");
    expect(spy.draws[0].alpha).toBeCloseTo(spy.draws[1].alpha, 2);
  });

  it("5. world labels have no black boxes, use arrow glyph for portals, fade beyond 9m, show fully on hover, and keep quest markers", () => {
    expect(formatPortalLabel("Cánh Đồng Tro", true, "vi")).toBe(`${PORTAL_ARROW_GLYPH} Cánh Đồng Tro`);
    expect(formatPortalLabel("Ashen Fields", true, "en")).toBe(`${PORTAL_ARROW_GLYPH} Ashen Fields`);
    expect(formatPortalLabel("Ashen Fields", false, "en")).toBe(`${PORTAL_ARROW_GLYPH} Ashen Fields [LOCKED]`);
    expect(formatPortalLabel("Cánh Đồng Tro", false, "vi")).toBe(`${PORTAL_ARROW_GLYPH} Cánh Đồng Tro [KHÓA]`);

    expect(worldLabelAlpha(WORLD_LABEL_FADE_START_METERS, false)).toBe(1);
    expect(worldLabelAlpha(11.5, false)).toBeGreaterThan(0);
    expect(worldLabelAlpha(11.5, false)).toBeLessThan(1);
    expect(worldLabelAlpha(WORLD_LABEL_FADE_END_METERS, false)).toBe(0);
    expect(worldLabelAlpha(25, true)).toBe(1);

    vi.stubGlobal("Image", class { src = ""; onload = null; onerror = null; });
    const spy = makeMockCtx();
    const state = createRenderState();
    state.smoothPlayer = { x: 10, y: 10 };
    const terrain = {
      areaId: "AR04",
      areaName: "Hearthfall",
      areaSeed: 404,
      tileset: "hub",
      isTown: true,
      originX: 0,
      originY: 0,
      width: 0,
      height: 0,
      tilesBase64: "",
      activeCheckpoint: { x: 10, y: 10 },
      exitPortalPosition: { x: 14, y: 10 },
      nextExitAreaId: "AR01",
      props: [],
      interactives: [],
    } as unknown as MapTerrainSnapshot;
    const npcs: NpcDto[] = [
      { id: "NPC_NEAR", name: "Near Smith", role: "Merchant", title: "Smith", areaId: "AR04", worldX: 12, worldY: 10, faction: "Hearthfall", spriteId: "NPC_NEAR", lines: [] },
      { id: "NPC_FAR", name: "Far Sage", role: "Lore", title: "Sage", areaId: "AR04", worldX: 30, worldY: 10, faction: "Hearthfall", spriteId: "NPC_FAR", lines: [] },
    ];
    const tick = {
      isBossDoorLocked: false,
      isExitUnlocked: true,
      player: { id: "hero", name: "AshHero", archetype: "VANGUARD", level: 5, position: { x: 10, y: 10 }, health: 100, maxHealth: 100, isAlive: true },
      monsters: [],
      otherPlayers: [],
      visualPings: [],
      floatingNumbers: [],
      interactives: [{ id: "CHEST_1", kind: "Stash", displayName: "Caravan Stash", position: { x: 11, y: 10 }, isActivated: false }],
    } as unknown as WorldTickSnapshot;
    const w2s = (pt: { x: number; y: number }, c: { x: number; y: number }) => worldToScreen(pt, c, 800, 600, 1, 0.5);
    const settings = { ...DEFAULT_GAME_SETTINGS, showShadows: false, vfxLevel: "low" as const };
    const pal = { bg: "#000", floor: "#111", wall: "#222", mote: "#333" } as Palette;

    renderTerrainLayer(spy.ctx, 800, 600, 1, terrain, tick, state, settings, { x: 10, y: 10 }, 32, 16, pal, "hub", npcs, w2s, "vi");
    renderEntityLayer(spy.ctx, 800, 600, 0.016, 1, tick, state, settings, { x: 10, y: 10 }, 32, 16, pal, npcs, { NPC_NEAR: "TurnIn" }, w2s, terrain, true, "vi");
    spy.rects.length = 0;
    flushWorldUiOverlay(spy.ctx, 800, 600, tick, state, settings, { x: 10, y: 10 }, w2s);

    // Zero black background boxes drawn for NPC, chest, own name, or portal labels!
    expect(spy.rects.length).toBe(0);
    // Quest marker '?' unchanged
    expect(spy.texts.some((t) => t.text === "?")).toBe(true);
    // Near NPC & chest & own name & arrow portal label rendered; far unhovered NPC (20m away) faded out.
    expect(spy.texts.some((t) => t.text.includes("Near Smith"))).toBe(true);
    expect(spy.texts.some((t) => t.text.includes("Caravan Stash"))).toBe(true);
    expect(spy.texts.some((t) => t.text.includes("AshHero"))).toBe(true);
    expect(spy.texts.some((t) => t.text.startsWith(PORTAL_ARROW_GLYPH))).toBe(true);
    expect(spy.texts.some((t) => t.text.includes("Far Sage"))).toBe(false);
  });

  it("6. braziers and lantern define live flame flicker specs and flame-height lighting anchors matching imported sprites", () => {
    for (const id of ["PROP_EMBER_BRAZIER", "PROP_IRON_BRAZIER", "PROP_FROST_BRAZIER", "PROP_SANCTUARY_LANTERN"]) {
      expect(FLAME_PROP_SPECS[id]).toBeDefined();
      expect(FLAME_PROP_SPECS[id].heightAboveFoot).toBeGreaterThan(0.3);
      expect(PROP_LIGHTS[id].flameHeight).toBeCloseTo(FLAME_PROP_SPECS[id].heightAboveFoot, 3);
      expect(PROP_LIGHTS[id].flameOffsetX).toBeCloseTo(FLAME_PROP_SPECS[id].offsetX, 3);
    }
    // Lantern hangs off-center left from its iron post (measured dx ~ -0.10).
    expect(FLAME_PROP_SPECS.PROP_SANCTUARY_LANTERN.offsetX).toBeLessThan(0);
    const spy = makeMockCtx();
    expect(() =>
      drawSingleProp(
        spy.ctx,
        { id: "b1", propType: "PROP_SANCTUARY_LANTERN", position: { x: 4, y: 4 }, scale: 1, blocksMovement: true, collisionRadius: 0.4 },
        { x: 200, y: 200 },
        1.25,
        DEFAULT_GAME_SETTINGS,
        1.5,
        1,
        "hub"
      )
    ).not.toThrow();
  });
});

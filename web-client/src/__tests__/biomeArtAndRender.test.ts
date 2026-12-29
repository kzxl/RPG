import { describe, expect, it, vi } from "vitest";
import type { MapTerrainSnapshot, WorldTickSnapshot } from "../api/types";
import { getImageUrlForAsset, getMipmappedSprite } from "../game/assetLoader";
import { DEFAULT_GAME_SETTINGS } from "../game/gameSettings";
import { createRenderState } from "../game/isoRenderer";
import { renderAtmosphereLayer } from "../game/render/atmosphereLayer";
import {
  ALL_BIOME_PROFILES,
  BIOME_VISUAL_PROFILES,
  drawDirectionalShadow,
  drawGroundSkirt,
  resolveBiomeProfile,
} from "../game/render/biomeVisuals";
import { renderClientDecor } from "../game/render/clientDecor";
import { drawBreakable, drawSingleProp, renderPropLayer } from "../game/render/propLayer";
import { PALETTES, renderTerrainLayer } from "../game/render/terrainLayer";
import { BIOME_ATMOSPHERE_TOKENS } from "../game/render/themeTokens";

function makeMockCtx() {
  const grad = { addColorStop: vi.fn() };
  return {
    save: vi.fn(),
    restore: vi.fn(),
    translate: vi.fn(),
    scale: vi.fn(),
    transform: vi.fn(),
    createRadialGradient: vi.fn(() => grad),
    createPattern: vi.fn(() => ({ setTransform: vi.fn() })),
    beginPath: vi.fn(),
    closePath: vi.fn(),
    moveTo: vi.fn(),
    lineTo: vi.fn(),
    arc: vi.fn(),
    ellipse: vi.fn(),
    rect: vi.fn(),
    fill: vi.fn(),
    fillRect: vi.fn(),
    stroke: vi.fn(),
    strokeRect: vi.fn(),
    clip: vi.fn(),
    drawImage: vi.fn(),
    fillText: vi.fn(),
    measureText: vi.fn(() => ({ width: 12 })),
    setLineDash: vi.fn(),
    globalAlpha: 1,
    fillStyle: "",
    strokeStyle: "",
    lineWidth: 1,
    font: "",
    textAlign: "left",
  } as unknown as CanvasRenderingContext2D;
}

describe("Package C — 10 Biome Art & Landmark pipeline", () => {
  it("keeps ambient light readable, interiors darker than fields, and hub dark blue-grey between pools", () => {
    const luminance: Record<string, number> = {};
    for (const [biome, tokens] of Object.entries(BIOME_ATMOSPHERE_TOKENS)) {
      const [r, g, b] = tokens.ambientLight.match(/\d+/g)!.map(Number);
      luminance[biome] = 0.2126 * r + 0.7152 * g + 0.0722 * b;
      expect(luminance[biome], biome).toBeGreaterThanOrEqual(105);
    }
    expect(luminance.crypt).toBeLessThan(luminance.fields);
    expect(luminance.chasm).toBeLessThan(luminance.fields);
    const [hr, hg, hb] = BIOME_ATMOSPHERE_TOKENS.hub.ambientLight.match(/\d+/g)!.map(Number);
    expect(hb).toBeGreaterThan(hg);
    expect(hg).toBeGreaterThan(hr);
    expect(luminance.hub / 255).toBeGreaterThanOrEqual(0.75);
  });

  it("maps all 16 canonical areas to the 10 biome visual profiles", () => {
    const expected: Record<string, string> = {
      AR01: "fields",
      AR02: "crypt",
      AR03: "keep",
      AR04: "hub",
      AR05: "glass_march",
      AR06: "caldera",
      AR07: "crypt",
      AR08: "spear_pass",
      AR09: "fields",
      AR10: "frost",
      AR11: "spear_pass",
      AR12: "fen",
      AR13: "chasm",
      AR14: "glass_march",
      AR15: "hub",
      AR16: "hub",
    };
    for (const [areaId, biome] of Object.entries(expected)) {
      expect(resolveBiomeProfile(areaId)).toBe(biome);
    }
    expect(resolveBiomeProfile(undefined, "caldera")).toBe("caldera");
    expect(resolveBiomeProfile(undefined, "unknown")).toBe("fields");
  });

  it("defines complete visual profiles, atmosphere tokens, and asset URLs for every biome", () => {
    expect(ALL_BIOME_PROFILES).toHaveLength(10);
    for (const biome of ALL_BIOME_PROFILES) {
      const profile = BIOME_VISUAL_PROFILES[biome];
      expect(profile).toBeDefined();
      expect(BIOME_ATMOSPHERE_TOKENS[biome]).toBeDefined();
      expect(Math.hypot(profile.sunDx, profile.sunDy)).toBeGreaterThan(0.5);
      expect(profile.shadowLengthMult).toBeGreaterThan(0.5);
      expect(getImageUrlForAsset("biomeGround", biome)).toBe(`/assets/biomes/ground_${biome}.png`);
      expect(getImageUrlForAsset("biomeCliff", `${biome}_0`)).toBe(`/assets/biomes/cliff_${biome}_0.png`);
    }
    expect(getImageUrlForAsset("landmark", "ChasmAltar")).toBe("/assets/landmarks/LANDMARK_ChasmAltar.png");
    expect(getImageUrlForAsset("decor", "pebble_0")).toBe("/assets/decors/DECOR_pebble_0.png");
    expect(PALETTES.AR15).toBeDefined();
    expect(PALETTES.AR16).toBeDefined();
  });

  it("renders shadows, skirts, props, client decor, terrain landmarks, and atmosphere across all 10 biomes", () => {
    vi.stubGlobal("Image", class { src = ""; onload: (() => void) | null = null; onerror: (() => void) | null = null; });
    try {
      const ctx = makeMockCtx();
      const state = createRenderState();
      const tiles = new Uint8Array(100);
      for (let y = 0; y < 10; y++) {
        for (let x = 0; x < 10; x++) {
          tiles[y * 10 + x] = x === 0 || y === 0 ? 2 : x === 9 ? 0 : y === 5 ? 7 : 1;
        }
      }
      state.decodedTiles = tiles;
      const terrain = {
        areaId: "AR13",
        areaSeed: 777,
        tileset: "chasm",
        width: 10,
        height: 10,
        originX: 0,
        originY: 0,
        activeCheckpoint: { x: 2, y: 2 },
        exitPortalPosition: { x: 7, y: 7 },
        nextExitAreaId: "AR14",
        props: [{ id: "p1", propType: "PROP_OBSIDIAN_SPIRE", position: { x: 4, y: 4 }, scale: 1.1, blocksMovement: true, collisionRadius: 0.6 }],
        scenes: [{ id: "s1", sceneKind: "ChasmAltar", center: { x: 5, y: 5 }, radiusMeters: 4 }],
      } as unknown as MapTerrainSnapshot;
      const tick = {
        isBossDoorLocked: false,
        isExitUnlocked: true,
        player: { position: { x: 2, y: 2 }, moveTarget: null },
        interactives: [],
        monsters: [],
        otherPlayers: [],
        groundLoot: [],
      } as unknown as WorldTickSnapshot;
      const w2s = (pt: { x: number; y: number }) => ({ x: pt.x * 32, y: pt.y * 16 });

      for (const biome of ALL_BIOME_PROFILES) {
        expect(() => drawDirectionalShadow(ctx, 100, 100, 16, 8, 32, biome, 1)).not.toThrow();
        expect(() => drawGroundSkirt(ctx, 100, 100, 28, 14, biome)).not.toThrow();
        expect(() => drawSingleProp(ctx, terrain.props![0], { x: 100, y: 100 }, 1.2, DEFAULT_GAME_SETTINGS, 1, 1, biome)).not.toThrow();
        expect(() => drawBreakable(ctx, { id: "b1", breakableType: "BREAK_URN", position: { x: 3, y: 3 }, isBroken: false }, { x: 96, y: 48 }, DEFAULT_GAME_SETTINGS, 1, biome)).not.toThrow();
        for (const vfxLevel of ["low", "medium", "high"] as const) {
          expect(() =>
            renderAtmosphereLayer(ctx, 640, 360, 2.5, { ...terrain, tileset: biome, areaId: biome === "frost" ? "AR10" : "AR01" }, { ...DEFAULT_GAME_SETTINGS, vfxLevel })
          ).not.toThrow();
        }
      }

      expect(() =>
        renderTerrainLayer(ctx, 640, 360, 1.5, terrain, tick, state, DEFAULT_GAME_SETTINGS, { x: 5, y: 5 }, 32, 16, PALETTES.AR13, "chasm", [], w2s)
      ).not.toThrow();
      expect(() => renderPropLayer(ctx, 640, 360, 1.5, terrain, DEFAULT_GAME_SETTINGS, { x: 5, y: 5 }, 1, w2s)).not.toThrow();
      expect(() => renderClientDecor(ctx, 640, 360, 1.5, terrain, tiles, { x: 5, y: 5 }, 1, w2s)).not.toThrow();
    } finally {
      vi.unstubAllGlobals();
    }
  });

  it("renders terrain at small, standard, and large zoom values without throwing", () => {
    vi.stubGlobal("Image", class { src = ""; onload: (() => void) | null = null; onerror: (() => void) | null = null; });
    try {
      const ctx = makeMockCtx();
      const terrain = { areaId: "AR01", areaSeed: 12, tileset: "fields", width: 4, height: 4, originX: 0, originY: 0, activeCheckpoint: { x: 2, y: 2 }, exitPortalPosition: { x: 3, y: 3 } } as MapTerrainSnapshot;
      const tick = { isBossDoorLocked: false, isExitUnlocked: false, player: { position: { x: 2, y: 2 } }, interactives: [] } as unknown as WorldTickSnapshot;
      const state = createRenderState();
      state.decodedTiles = new Uint8Array(16).fill(1);
      const w2s = (pt: { x: number; y: number }) => ({ x: pt.x * 32, y: pt.y * 16 });
      for (const zoom of [0.7, 1.4, 2.0]) {
        state.smoothZoom = zoom;
        expect(() => renderTerrainLayer(ctx, 640, 360, 0, terrain, tick, state, DEFAULT_GAME_SETTINGS, { x: 2, y: 2 }, 32, 16, PALETTES.AR01, "fields", [], w2s)).not.toThrow();
      }
    } finally {
      vi.unstubAllGlobals();
    }
  });

  it("keeps shadow rendering compatible with minimal contexts", () => {
    const ctx = { save: vi.fn(), restore: vi.fn(), beginPath: vi.fn(), ellipse: vi.fn(), fill: vi.fn() } as unknown as CanvasRenderingContext2D;
    expect(() => drawDirectionalShadow(ctx, 0, 0, 8, 4, 16, "fields", 1)).not.toThrow();
  });

  it("returns the original sprite when mipmaps cannot be baked", () => {
    const image = { complete: true, naturalWidth: 512, naturalHeight: 512 } as HTMLImageElement;
    expect(getMipmappedSprite(image, 64)).toBe(image);
  });
});

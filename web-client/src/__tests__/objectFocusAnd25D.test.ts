import { describe, expect, it, vi } from "vitest";
import type { MapTerrainSnapshot, NpcDto, WorldTickSnapshot } from "../api/types";
import { DEFAULT_GAME_SETTINGS } from "../game/gameSettings";
import {
  createRenderState,
  pickAt,
  renderArena,
  screenToWorld,
  worldToScreen,
} from "../game/isoRenderer";
import { recordPickBox } from "../game/render/isoMath";
import { flushWorldUiOverlay, renderEntityLayer } from "../game/render/entityLayer";
import { renderTerrainLayer, type Palette } from "../game/render/terrainLayer";
import { getCanvasTheme } from "../game/render/themeTokens";

function createMockCtx() {
  const ellipses: Array<{ x: number; y: number; rx: number; ry: number }> = [];
  const arcs: Array<{ x: number; y: number; r: number }> = [];
  const fills: string[] = [];
  const strokes: string[] = [];
  const grad = { addColorStop: vi.fn() };
  let fillStyle = "";
  let strokeStyle = "";

  const ctx = {
    save: vi.fn(),
    restore: vi.fn(),
    translate: vi.fn(),
    scale: vi.fn(),
    rotate: vi.fn(),
    beginPath: vi.fn(),
    closePath: vi.fn(),
    moveTo: vi.fn(),
    lineTo: vi.fn(),
    clip: vi.fn(),
    rect: vi.fn(),
    clearRect: vi.fn(),
    fillRect: vi.fn(),
    strokeRect: vi.fn(),
    drawImage: vi.fn(),
    fillText: vi.fn(),
    setLineDash: vi.fn(),
    measureText: vi.fn((text: string) => ({ width: text.length * 6.5 })),
    createRadialGradient: vi.fn(() => grad),
    createLinearGradient: vi.fn(() => grad),
    ellipse: vi.fn((x: number, y: number, rx: number, ry: number) => {
      ellipses.push({ x, y, rx, ry });
    }),
    arc: vi.fn((x: number, y: number, r: number) => {
      arcs.push({ x, y, r });
    }),
    fill: vi.fn(() => {
      fills.push(fillStyle);
    }),
    stroke: vi.fn(() => {
      strokes.push(strokeStyle);
    }),
    get fillStyle() {
      return fillStyle;
    },
    set fillStyle(v: string) {
      fillStyle = v;
    },
    get strokeStyle() {
      return strokeStyle;
    },
    set strokeStyle(v: string) {
      strokeStyle = v;
    },
    globalAlpha: 1,
    lineWidth: 1,
    font: "",
    textAlign: "left",
  } as unknown as CanvasRenderingContext2D;

  return { ctx, ellipses, arcs, fills, strokes };
}

function makeNpc(id: string, worldX: number, worldY: number): NpcDto {
  return {
    id,
    name: id,
    role: "Merchant",
    title: "Merchant",
    areaId: "AR04",
    worldX,
    worldY,
    faction: "Hearthfall",
    spriteId: id,
    lines: [],
  };
}

describe("2.5D object focus & ground projection", () => {
  it("does not draw the flat square/diamond hover tile reticle on terrain", () => {
    const { ctx, fills, strokes, ellipses } = createMockCtx();
    vi.stubGlobal("Image", class { src = ""; onload: (() => void) | null = null; onerror: (() => void) | null = null; });
    try {
      const state = createRenderState();
      state.hoverWorld = { x: 4.4, y: 5.2 };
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
        activeCheckpoint: { x: 5, y: 5 },
        exitPortalPosition: { x: 8, y: 5 },
        nextExitAreaId: "AR01",
        props: [],
        interactives: [],
      } as unknown as MapTerrainSnapshot;
      const tick = {
        player: {
          id: "hero",
          position: { x: 5, y: 5 },
          moveTarget: { x: 6, y: 5 },
          isAlive: true,
        },
        isBossDoorLocked: false,
        isExitUnlocked: true,
        interactives: [],
      } as unknown as WorldTickSnapshot;
      const pal = { bg: "#000000", floor: "#111111", wall: "#222222", mote: "#333333" } as Palette;
      const settings = { ...DEFAULT_GAME_SETTINGS, isoPitch: 0.5, cameraZoom: 1 };
      const w2s = (pt: { x: number; y: number }, c: { x: number; y: number }) =>
        worldToScreen(pt, c, 800, 600, 1, settings.isoPitch);

      renderTerrainLayer(ctx, 800, 600, 0.5, terrain, tick, state, settings, { x: 5, y: 5 }, 32, 16, pal, "hub", [], w2s);

      expect(fills).not.toContain("rgba(200,162,79,0.12)");
      expect(strokes).not.toContain("rgba(232,195,106,0.6)");
      // Move target, waypoint, and exit portal must all use 2.5D ellipses (ry === rx * pitch < rx).
      expect(ellipses.length).toBeGreaterThanOrEqual(4);
      for (const e of ellipses) {
        expect(e.ry).toBeCloseTo(e.rx * settings.isoPitch, 4);
        expect(e.ry).toBeLessThan(e.rx);
      }
    } finally {
      vi.unstubAllGlobals();
    }
  });

  it("renders player, NPC, and interactive ground rings as 2.5D ellipses and draws labels in overlay", () => {
    const { ctx, ellipses } = createMockCtx();
    vi.stubGlobal("Image", class { src = ""; onload: (() => void) | null = null; onerror: (() => void) | null = null; });
    try {
      const state = createRenderState();
      state.smoothPlayer = { x: 5, y: 5 };
      const settings = { ...DEFAULT_GAME_SETTINGS, isoPitch: 0.5, cameraZoom: 1, showShadows: false };
      const w2s = (pt: { x: number; y: number }) => ({ x: 100 + pt.x * 20, y: 100 + pt.y * 20 });
      const npcs = [makeNpc("NPC_HALV", 8, 5)];
      const tick = {
        player: {
          id: "hero",
          name: "Hero",
          archetype: "ASSASSIN",
          level: 5,
          position: { x: 5, y: 5 },
          health: 100,
          maxHealth: 100,
          isAlive: true,
          respawnGraceRemainingSeconds: 10,
        },
        monsters: [],
        otherPlayers: [],
        visualPings: [],
        floatingNumbers: [],
        interactives: [
          {
            id: "STASH_1",
            kind: "Stash",
            displayName: "Caravan Stash",
            position: { x: 3, y: 5 },
            isActivated: false,
          },
        ],
      } as unknown as WorldTickSnapshot;
      const stashScreen = w2s({ x: 3, y: 5 });
      state.pointerScreen = { x: stashScreen.x, y: stashScreen.y };
      const pal = { mote: getCanvasTheme().textMuted } as Palette;

      renderEntityLayer(ctx, 800, 600, 0.016, 1, tick, state, settings, { x: 5, y: 5 }, 32, 16, pal, npcs, undefined, w2s, undefined, true);
      expect(state.hoveredPick?.kind).toBe("interactive");
      expect(state.hoveredPick?.id).toBe("STASH_1");

      // Player, grace ring, NPC, and interactive rings all use isoPitch ellipses.
      expect(ellipses.length).toBeGreaterThanOrEqual(4);
      for (const e of ellipses) {
        expect(e.ry).toBeCloseTo(e.rx * settings.isoPitch, 4);
      }

      const fillText = ctx.fillText as unknown as ReturnType<typeof vi.fn>;
      expect(fillText.mock.calls.some((c) => c[0] === "Caravan Stash")).toBe(false);
      flushWorldUiOverlay(ctx, 800, 600, tick, state, settings, { x: 5, y: 5 }, w2s);
      expect(fillText.mock.calls.some((c) => c[0] === "Caravan Stash")).toBe(true);
    } finally {
      vi.unstubAllGlobals();
    }
  });

  it("pickAt enforces loot-label priority, body before interactive label, and breaks overlapping ties", () => {
    const state = createRenderState();
    recordPickBox(state, { kind: "monster", id: "MOB_1" }, { x: 0, y: 0, w: 30, h: 30 });
    recordPickBox(state, { kind: "portal", id: "exit" }, { x: 200, y: 120, w: 64, h: 68 });
    recordPickBox(state, { kind: "npc", id: "NPC_HALV" }, { x: 120, y: 100, w: 40, h: 56 });
    recordPickBox(state, { kind: "interactive", id: "STASH_FAR" }, { x: 150, y: 100, w: 48, h: 46 });
    recordPickBox(state, { kind: "interactive", id: "STASH_FAR", label: true }, { x: 140, y: 60, w: 80, h: 17 });
    recordPickBox(state, { kind: "interactive", id: "VAULT_NEAR" }, { x: 170, y: 100, w: 48, h: 46 });
    recordPickBox(state, { kind: "loot", id: "LOOT_1", label: true }, { x: 100, y: 100, w: 60, h: 20 });

    // Loot label wins over overlapping bodies.
    expect(pickAt(state, 125, 110)).toMatchObject({ kind: "loot", id: "LOOT_1" });

    // Hovering NPC outside loot label picks NPC.
    expect(pickAt(state, 140, 130)).toMatchObject({ kind: "npc", id: "NPC_HALV" });

    // Hovering right on chest (outside NPC screen hitbox) focuses the chest, NOT the nearby NPC.
    expect(pickAt(state, 165, 123)).toMatchObject({ kind: "interactive", id: "STASH_FAR" });

    // Hovering floating title label focuses the interactive object.
    expect(pickAt(state, 160, 68)).toMatchObject({ kind: "interactive", id: "STASH_FAR" });

    // Body beats interactive label when both overlap.
    recordPickBox(state, { kind: "interactive", id: "VAULT_NEAR", label: true }, { x: 150, y: 100, w: 48, h: 46 });
    expect(pickAt(state, 165, 123)).toMatchObject({ kind: "interactive", id: "STASH_FAR" });

    // Overlapping interactive bodies pick closest normalized center distance.
    expect(pickAt(state, 188, 123)).toMatchObject({ kind: "interactive", id: "VAULT_NEAR" });
    expect(pickAt(state, 176, 123)).toMatchObject({ kind: "interactive", id: "STASH_FAR" });

    // Portal and monster work when nothing else overlaps; empty space returns null.
    expect(pickAt(state, 230, 150)).toMatchObject({ kind: "portal", id: "exit" });
    expect(pickAt(state, 15, 15)).toMatchObject({ kind: "monster", id: "MOB_1" });
    expect(pickAt(state, 400, 400)).toBeNull();
  });

  it("refreshes hoverWorld from pointerScreen during renderArena when the camera moves", () => {
    const { ctx } = createMockCtx();
    vi.stubGlobal("Image", class { src = ""; onload: (() => void) | null = null; onerror: (() => void) | null = null; });
    try {
      const state = createRenderState();
      const terrain = {
        areaId: "AR04",
        areaName: "Hearthfall",
        areaSeed: 909,
        tileset: "hub",
        isTown: true,
        originX: 0,
        originY: 0,
        width: 0,
        height: 0,
        tilesBase64: "",
        activeCheckpoint: { x: 10, y: 10 },
        exitPortalPosition: null,
        props: [],
        interactives: [],
      } as unknown as MapTerrainSnapshot;
      const tick = {
        player: {
          id: "hero",
          name: "Hero",
          archetype: "ASSASSIN",
          level: 1,
          position: { x: 10, y: 10 },
          health: 100,
          maxHealth: 100,
          isAlive: true,
        },
        monsters: [],
        otherPlayers: [],
        groundLoot: [],
        visualPings: [],
        floatingNumbers: [],
        interactives: [],
        isBossDoorLocked: false,
        isExitUnlocked: false,
      } as unknown as WorldTickSnapshot;
      const settings = { ...DEFAULT_GAME_SETTINGS, isoPitch: 0.5, cameraZoom: 1, cursorLookAhead: 0, vfxLevel: "low" as const };
      state.pointerScreen = { x: 464, y: 270 };
      state.hoverWorld = { x: 0, y: 0 };

      renderArena(ctx, 800, 600, 0.016, 1, terrain, tick, state, settings, [], undefined);

      const expected = screenToWorld(464, 270, { x: 10, y: 10 }, 800, 600, 1, 0.5);
      expect(state.hoverWorld?.x).toBeCloseTo(expected.x, 3);
      expect(state.hoverWorld?.y).toBeCloseTo(expected.y, 3);
    } finally {
      vi.unstubAllGlobals();
    }
  });

  it("grounds DevotionShrine with its 2.5D foot ellipse without drawing an unclipped TILE_SHRINE rectangle", () => {
    const { ctx, ellipses } = createMockCtx();
    vi.stubGlobal("Image", class {
      src = "";
      complete = true;
      naturalWidth = 64;
      naturalHeight = 64;
      onload: (() => void) | null = null;
      onerror: (() => void) | null = null;
    });
    try {
      const state = createRenderState();
      state.smoothPlayer = { x: 5, y: 5 };
      const settings = { ...DEFAULT_GAME_SETTINGS, isoPitch: 0.5, cameraZoom: 1, showShadows: false };
      const w2s = (pt: { x: number; y: number }) => ({ x: 100 + pt.x * 20, y: 100 + pt.y * 20 });
      const tick = {
        player: {
          id: "hero",
          name: "Hero",
          archetype: "ASSASSIN",
          level: 5,
          position: { x: 5, y: 5 },
          health: 100,
          maxHealth: 100,
          isAlive: true,
        },
        monsters: [],
        otherPlayers: [],
        visualPings: [],
        floatingNumbers: [],
        interactives: [
          {
            id: "SHRINE_1",
            kind: "DevotionShrine",
            displayName: "Devotion Shrine",
            position: { x: 4, y: 5 },
            isActivated: false,
            isCorruptedShrine: true,
          },
        ],
      } as unknown as WorldTickSnapshot;
      const pal = { mote: getCanvasTheme().textMuted } as Palette;

      renderEntityLayer(ctx, 800, 600, 0.016, 1, tick, state, settings, { x: 5, y: 5 }, 32, 16, pal, [], undefined, w2s, undefined, true);

      const drawImage = ctx.drawImage as unknown as ReturnType<typeof vi.fn>;
      const drawnSrcs = drawImage.mock.calls.map((c) => String((c[0] as { src?: string } | undefined)?.src ?? ""));
      expect(drawnSrcs.some((src) => src.includes("TILE_SHRINE"))).toBe(false);
      expect(ellipses.length).toBeGreaterThanOrEqual(2);
    } finally {
      vi.unstubAllGlobals();
    }
  });
});

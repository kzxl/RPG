import { afterEach, describe, expect, it, vi } from "vitest";
import type { MapTerrainSnapshot, MonsterTickDto, VisualPingDto, WorldTickSnapshot } from "../api/types";
import { createRenderState, screenToWorld, worldToScreen } from "../game/isoRenderer";
import { flushWorldUiOverlay, renderEntityLayer } from "../game/render/entityLayer";
import { renderLightingLayer } from "../game/render/lightingLayer";
import { drawBreakable, renderPropLayer } from "../game/render/propLayer";
import type { Palette } from "../game/render/terrainLayer";
import { VFX_ACCENTS, VFX_ARCANE_PALETTE, VFX_PALETTES, getCanvasTheme } from "../game/render/themeTokens";
import { getClientDecor } from "../game/render/clientDecor";
import { renderMinimap } from "../game/minimapRenderer";
import { renderAtmosphereLayer } from "../game/render/atmosphereLayer";
import { drawPosedSprite, neutralPose } from "../game/render/entityAnimator";
import { DEFAULT_GAME_SETTINGS } from "../game/gameSettings";
import { Canvas2DWorldRenderer, shouldUseWebglBackend } from "../game/render/worldRenderer";
import { SkillVfxSystem } from "../game/skillVfx";
import {
  getSoundSettings,
  playSfx,
  resolveCue,
  setAmbienceVolume,
  setMusicVolume,
  setSoundMuted,
  setSoundVolume,
} from "../game/soundEngine";
import { EMPTY_PERF_SNAPSHOT, PerfTelemetryCollector, renderPerfGraph } from "../game/perfTelemetry";

describe("performance telemetry", () => {
  it("reports empty state and wraps its fixed ring buffer oldest-to-newest", () => {
    const collector = new PerfTelemetryCollector();
    expect(collector.getSnapshot()).toBe(EMPTY_PERF_SNAPSHOT);
    for (let i = 1; i <= 150; i++) collector.push(10, i, i + 1, i + 2, i);
    expect(collector.getSeriesCount()).toBe(120);
    expect(collector.getSampleAt(0).renderMs).toBe(31);
    expect(collector.getSampleAt(119).renderMs).toBe(150);
    const snapshot = collector.getSnapshot();
    expect(snapshot.fps).toBe(100);
    expect(snapshot.frameMs).toBe(10);
    expect(snapshot.p95FrameMs).toBe(10);
    expect(snapshot.entityCount).toBe(150);
    collector.reset();
    expect(collector.getSnapshot()).toBe(EMPTY_PERF_SNAPSHOT);
  });

  it("renders empty and populated graphs without throwing", () => {
    const ctx = {
      clearRect: vi.fn(), fillRect: vi.fn(), beginPath: vi.fn(), setLineDash: vi.fn(),
      moveTo: vi.fn(), lineTo: vi.fn(), stroke: vi.fn(),
    } as unknown as CanvasRenderingContext2D;
    const collector = new PerfTelemetryCollector();
    expect(() => renderPerfGraph(ctx, 240, 80, collector)).not.toThrow();
    collector.push(16.7, 4, 3, 33.3, 12);
    collector.push(28, 7, 5, 17, 14);
    expect(() => renderPerfGraph(ctx, 240, 80, collector)).not.toThrow();
    expect(ctx.stroke).toHaveBeenCalled();
  });
});

describe("isoMath coordinate transforms", () => {
  it.each([0.7, 1.4, 2.0])("round-trips world -> screen -> world accurately at zoom %s", (zoom) => {
    const cam = { x: 14.5, y: 22.25 };
    const world = { x: 19.75, y: 17.5 };
    const screen = worldToScreen(world, cam, 1280, 720, zoom, 0.5);
    const back = screenToWorld(screen.x, screen.y, cam, 1280, 720, zoom, 0.5);
    expect(back.x).toBeCloseTo(world.x, 5);
    expect(back.y).toBeCloseTo(world.y, 5);
  });
});

describe("prop rendering and map DTO additions", () => {
  it("draws pose tints without assigning CanvasRenderingContext2D.filter", () => {
    const assignments: unknown[] = [];
    const ctx = new Proxy({ globalAlpha: 1 } as CanvasRenderingContext2D, {
      set(target, key, value) {
        if (key === "filter") assignments.push(value);
        return Reflect.set(target, key, value);
      },
      get(target, key) {
        if (key === "save" || key === "restore" || key === "drawImage" || key === "translate" || key === "rotate" || key === "scale") return vi.fn();
        return Reflect.get(target, key);
      },
    });
    const pose = { ...neutralPose(), flashWhite: 1, tintRed: 1, gray: 1 };
    expect(() => drawPosedSprite(ctx, { img: {} as CanvasImageSource }, 0, 0, 10, 10, 1, pose)).not.toThrow();
    expect(assignments).toEqual([]);
  });
  it("initializes breakable shatter tracking and debris state", () => {
    const state=createRenderState();
    expect(state.brokenBreakableIds.size).toBe(0);
    expect(state.seenUnbrokenBreakableIds.size).toBe(0);
    expect(state.debrisParticles).toEqual([]);
  });
  it("generates deterministic client decor on populated maps", () => {
    const terrain={areaSeed:33,areaId:"AR10",width:16,height:16,originX:0,originY:0} as MapTerrainSnapshot;
    const tiles=new Uint8Array(256).fill(1);
    const a=getClientDecor(terrain,tiles), b=getClientDecor(terrain,tiles);
    expect(a).toEqual(b); expect(a.length).toBeGreaterThanOrEqual(60); expect(a.length).toBeLessThanOrEqual(95);
  });
  it("keeps client decor off roads, bridges, sanctum floors, and points of interest", () => {
    const terrain = { areaSeed: 3401, areaId: "AR10", width: 40, height: 40, originX: 0, originY: 0,
      activeCheckpoint: { x: 2, y: 2 }, exitPortalPosition: { x: 4, y: 4 }, props: [{ position: { x: 6, y: 6 } }] } as MapTerrainSnapshot;
    const tiles = new Uint8Array(1600);
    for (let y = 0; y < 40; y++) for (let x = 0; x < 40; x++) tiles[y * 40 + x] = x % 4 === 0 ? 4 : x % 4 === 1 ? 7 : x % 4 === 2 ? 8 : 1;
    const decor = getClientDecor(terrain, tiles);
    expect(decor.length).toBeGreaterThanOrEqual(60);
    expect(decor.length).toBeLessThanOrEqual(95);
    for (const item of decor) expect(tiles[Math.floor(item.y) * 40 + Math.floor(item.x)]).toBe(1);
    expect(decor.every((d) => Math.hypot(d.x - 2, d.y - 2) >= 2 && Math.hypot(d.x - 4, d.y - 4) >= 2 && Math.hypot(d.x - 6, d.y - 6) >= .9)).toBe(true);
  });
  it("gates minimap markers by explored cells and sight", () => {
    const explored = new Uint8Array(200);
    for (const [x, y] of [[2, 2], [5, 2], [25, 25], [10, 10], [11, 10]]) { const i = y * 40 + x; explored[i >> 3] |= 1 << (i & 7); }
    const terrain = { areaId: "AR10", areaSeed: 881, width: 40, height: 40, originX: 0, originY: 0,
      tilesBase64: btoa(String.fromCharCode(...new Uint8Array(1600).fill(1))), activeCheckpoint: { x: 2, y: 2 },
      exitPortalPosition: { x: 11, y: 10 } } as MapTerrainSnapshot;
    const monster = (id: string, kind: string, x: number, y: number) => ({ id, kind, position: { x, y }, rarity: "Normal", level: 1, health: 10, maxHealth: 10, isImmuneToDamage: false, dotCount: 0, bossPhase: 0 });
    const makeTick = (exploredBase64: string | null, monsters: unknown[], interactives: unknown[] = []) => ({
      exploredBase64, isBossDoorLocked: false, isExitUnlocked: true,
      player: { position: { x: 2, y: 2 } }, otherPlayers: [], monsters, interactives, groundLoot: [],
    }) as unknown as WorldTickSnapshot;
    const draws = (tick: WorldTickSnapshot, areaSeed: number) => {
      const rects: number[][] = [];
      const ctx = { fillRect: (...args: number[]) => rects.push(args), beginPath: vi.fn(), arc: vi.fn(), fill: vi.fn(), stroke: vi.fn(), save: vi.fn(), restore: vi.fn() } as unknown as CanvasRenderingContext2D;
      renderMinimap(ctx, 400, 400, { ...terrain, areaSeed }, tick);
      return rects;
    };
    const encoded = btoa(String.fromCharCode(...explored));
    const tick = makeTick(encoded, [monster("unexplored", "Monster", 12, 12), monster("far", "Monster", 25, 25), monster("near", "Monster", 5, 2), monster("boss", "Boss", 25, 25), monster("hidden-boss", "Boss", 28, 28)],
      [{ id: "hidden", kind: "Station", position: { x: 10, y: 11 }, isActivated: false }, { id: "shown", kind: "Station", position: { x: 10, y: 10 }, isActivated: false }]);
    const rects = draws(tick, 881);
    expect(rects).not.toContainEqual([118.75, 118.75, 2.5, 2.5]);
    expect(rects).not.toContainEqual([248.75, 248.75, 2.5, 2.5]);
    expect(rects).toContainEqual([48.75, 18.75, 2.5, 2.5]);
    expect(rects).toContainEqual([247.5, 247.5, 5, 5]);
    expect(rects).not.toContainEqual([277.5, 277.5, 5, 5]);
    expect(rects).not.toContainEqual([98.2, 108.2, 3.6, 3.6]);
    expect(rects).toContainEqual([98.2, 98.2, 3.6, 3.6]);
    expect(rects).toContainEqual([107.5, 97.5, 5, 5]);
    expect(draws(makeTick(null, [monster("late", "Monster", 20, 20)]), 882)).not.toContainEqual([198.75, 198.75, 2.5, 2.5]);
  });
  it("safely renders atmosphere and breakables for representative areas",()=>{
    const grad={addColorStop:vi.fn()};
    const ctx={save:vi.fn(),restore:vi.fn(),createRadialGradient:vi.fn(()=>grad),fillRect:vi.fn(),beginPath:vi.fn(),ellipse:vi.fn(),arc:vi.fn(),fill:vi.fn(),moveTo:vi.fn(),lineTo:vi.fn(),closePath:vi.fn(),stroke:vi.fn(),rect:vi.fn(),fillText:vi.fn(),measureText:vi.fn(()=>({width:10})),setLineDash:vi.fn()} as unknown as CanvasRenderingContext2D;
    for(const areaId of ["AR01","AR02","AR03","AR04","AR10","AR11"]){expect(()=>renderAtmosphereLayer(ctx,200,100,1,{areaId} as MapTerrainSnapshot,DEFAULT_GAME_SETTINGS)).not.toThrow();}
    expect(()=>renderAtmosphereLayer(ctx,200,100,1,{areaId:"AR10"} as MapTerrainSnapshot,DEFAULT_GAME_SETTINGS,{x:15,y:-8})).not.toThrow();
    vi.stubGlobal("Image", class { src = ""; onload: (() => void) | null = null; onerror: (() => void) | null = null; });
    try { expect(()=>drawBreakable(ctx,{id:"box",breakableType:"BREAK_CRATE",position:{x:0,y:0},isBroken:false},{x:20,y:20},DEFAULT_GAME_SETTINGS,1)).not.toThrow(); }
    finally { vi.unstubAllGlobals(); }
  });
  it("safely renders empty and populated props with typed terrain and monster rarity", () => {
    const monster: MonsterTickDto = {
      id: "rare-1", templateId: "MONSTER_TEST", name: "Rare Beast", kind: "Monster", rarity: "Rare",
      level: 1, position: { x: 1, y: 1 }, health: 10, maxHealth: 10, isImmuneToDamage: false,
      dotCount: 0, bossPhase: 0,
    };
    const terrain = {
      props: [{ id: "rock-1", propType: "PROP_BOULDER", position: { x: 1, y: 1 }, scale: 1,
        blocksMovement: true, collisionRadius: 0.5 }],
    } as MapTerrainSnapshot;
    expect(terrain.props?.[0].propType).toBe("PROP_BOULDER");
    expect(monster.rarity).toBe("Rare");

    const ctx = {
      save: vi.fn(), restore: vi.fn(), beginPath: vi.fn(), ellipse: vi.fn(), fill: vi.fn(),
      moveTo: vi.fn(), lineTo: vi.fn(), closePath: vi.fn(), stroke: vi.fn(),
    } as unknown as CanvasRenderingContext2D;
    vi.stubGlobal("Image", class { src = ""; onload: (() => void) | null = null; onerror: (() => void) | null = null; });
    const w2s = (pt: { x: number; y: number }) => pt;
    expect(() => renderPropLayer(ctx, 100, 100, 0, { ...terrain, props: [] }, DEFAULT_GAME_SETTINGS,
      { x: 0, y: 0 }, 1, w2s)).not.toThrow();
    expect(() => renderPropLayer(ctx, 100, 100, 0, terrain, DEFAULT_GAME_SETTINGS,
      { x: 0, y: 0 }, 1, w2s)).not.toThrow();
    expect(ctx.beginPath).toHaveBeenCalled();
    vi.unstubAllGlobals();
  });

  it("unified Y-sorts props/entities, fades occluding props, and emits shatter debris", () => {
    const grad = { addColorStop: vi.fn() };
    const callOrder: string[] = [];
    const alphas: number[] = [];
    let currentAlpha = 1;
    const ctx = {
      save: vi.fn(),
      restore: vi.fn(() => { currentAlpha = 1; }),
      translate: vi.fn(),
      scale: vi.fn(),
      createRadialGradient: vi.fn(() => grad),
      beginPath: vi.fn(),
      ellipse: vi.fn((x: number, y: number) => callOrder.push(`ellipse:${x.toFixed(0)},${y.toFixed(0)}`)),
      arc: vi.fn((x: number, y: number) => callOrder.push(`arc:${x.toFixed(0)},${y.toFixed(0)}`)),
      moveTo: vi.fn(),
      lineTo: vi.fn(),
      closePath: vi.fn(),
      fill: vi.fn(() => alphas.push(currentAlpha)),
      stroke: vi.fn(),
      strokeRect: vi.fn(),
      rect: vi.fn(),
      fillRect: vi.fn(),
      fillText: vi.fn(),
      drawImage: vi.fn(),
      measureText: vi.fn(() => ({ width: 20 })),
      setLineDash: vi.fn(),
      get globalAlpha() { return currentAlpha; },
      set globalAlpha(v: number) { currentAlpha = v; },
    } as unknown as CanvasRenderingContext2D;

    vi.stubGlobal("Image", class { src = ""; onload: (() => void) | null = null; onerror: (() => void) | null = null; });
    try {
      const state = createRenderState();
      state.smoothPlayer = { x: 5, y: 5 }; // depth 10
      const terrain = {
        props: [{
          id: "prop-front", propType: "PROP_BOULDER",
          position: { x: 5.1, y: 5.1 }, // depth 10.2 > playerDepth 10, overlaps player screen point
          scale: 1, blocksMovement: true, collisionRadius: 0.5,
        }],
      } as MapTerrainSnapshot;
      const baseTick = {
        player: { id: "hero", name: "Hero", archetype: "VANGUARD", level: 1, position: { x: 5, y: 5 }, health: 100, maxHealth: 100, isAlive: true },
        monsters: [{
          id: "mob-back", templateId: "MONSTER_TEST", name: "Back Mob", kind: "Monster", rarity: "Normal",
          level: 1, position: { x: 1, y: 1 }, health: 10, maxHealth: 10, isImmuneToDamage: false, dotCount: 0, bossPhase: 0,
        }],
        visualPings: [],
        floatingNumbers: [],
        breakables: [{ id: "crate-1", breakableType: "BREAK_CRATE", position: { x: 3, y: 3 }, isBroken: false }],
      } as unknown as WorldTickSnapshot;
      const npcs = [{ id: "npc-1", name: "Smith", worldX: 4, worldY: 4, spriteId: "NPC_SMITH", faction: "Hearthfall" }];
      const pal = { mote: getCanvasTheme().textMuted } as Palette;
      // Map world coords to deterministic screen coords so order checks are unambiguous.
      const w2s = (pt: { x: number; y: number }) => ({ x: pt.x * 10, y: pt.y * 10 });

      renderEntityLayer(ctx, 400, 300, 0.016, 1, baseTick, state, DEFAULT_GAME_SETTINGS, { x: 0, y: 0 }, 32, 16, pal, npcs as never, undefined, w2s, terrain);

      expect(state.seenUnbrokenBreakableIds.has("crate-1")).toBe(true);
      expect(state.brokenBreakableIds.size).toBe(0);
      expect(state.debrisParticles.length).toBe(0);

      // Lower-depth monster (x=1,y=1 -> foot y=10+5*z, r=19*z) must draw before higher-depth player (x=5,y=5 -> foot y=50+5*z, r=12*z).
      const z = DEFAULT_GAME_SETTINGS.cameraZoom;
      const mobIdx = callOrder.findIndex((c) => c === `arc:10,${(10 + (5 - 19) * z).toFixed(0)}`);
      const heroIdx = callOrder.findIndex((c) => c === `arc:50,${(50 + (5 - 12) * z).toFixed(0)}`);
      expect(mobIdx).toBeGreaterThanOrEqual(0);
      expect(heroIdx).toBeGreaterThan(mobIdx);

      // Prop at (5.1, 5.1) overlaps player at (5, 5) with depth > playerDepth -> rendered with alpha 0.45.
      expect(alphas).toContain(0.45);

      // Frame 2: crate shatters (isBroken: false -> true) -> emits 6-8 debris particles and updates tracking sets.
      const shatteredTick = {
        ...baseTick,
        breakables: [{ id: "crate-1", breakableType: "BREAK_CRATE", position: { x: 3, y: 3 }, isBroken: true }],
      } as unknown as WorldTickSnapshot;
      renderEntityLayer(ctx, 400, 300, 0.016, 1.1, shatteredTick, state, DEFAULT_GAME_SETTINGS, { x: 0, y: 0 }, 32, 16, pal, npcs as never, undefined, w2s, terrain);

      expect(state.seenUnbrokenBreakableIds.has("crate-1")).toBe(false);
      expect(state.brokenBreakableIds.has("crate-1")).toBe(true);
      expect(state.debrisParticles.length).toBeGreaterThanOrEqual(6);
      expect(state.debrisParticles.length).toBeLessThanOrEqual(8);
    } finally {
      vi.unstubAllGlobals();
    }
  });

  it("renders monster HP bars in the World-UI overlay pass after every sprite and fallback body", () => {
    const grad = { addColorStop: vi.fn() };
    const callOrder: string[] = [];
    const ctx = {
      save: vi.fn(), restore: vi.fn(), translate: vi.fn(), scale: vi.fn(),
      createRadialGradient: vi.fn(() => grad), beginPath: vi.fn(), ellipse: vi.fn(),
      arc: vi.fn((x: number, y: number) => callOrder.push(`arc:${x.toFixed(0)},${y.toFixed(0)}`)),
      moveTo: vi.fn(), lineTo: vi.fn(), closePath: vi.fn(), fill: vi.fn(), stroke: vi.fn(),
      strokeRect: vi.fn(), rect: vi.fn(),
      fillRect: vi.fn((_x: number, _y: number, _w: number, h: number) => callOrder.push(`fillRect:h${h}`)),
      fillText: vi.fn(), drawImage: vi.fn(), measureText: vi.fn(() => ({ width: 20 })), setLineDash: vi.fn(),
      globalAlpha: 1,
    } as unknown as CanvasRenderingContext2D;

    vi.stubGlobal("Image", class { src = ""; onload: (() => void) | null = null; onerror: (() => void) | null = null; });
    try {
      const state = createRenderState();
      state.smoothPlayer = { x: 5, y: 5 };
      const monster = (id: string, x: number, y: number) => ({
        id, templateId: "MONSTER_TEST", name: id, kind: "Monster", rarity: "Normal",
        level: 1, position: { x, y }, health: 4, maxHealth: 10, isImmuneToDamage: false, dotCount: 0, bossPhase: 0,
      });
      const tick = {
        player: { id: "hero", name: "Hero", archetype: "VANGUARD", level: 1, position: { x: 5, y: 5 }, health: 100, maxHealth: 100, isAlive: true },
        // One monster behind the player (depth 2) and one in front (depth 16).
        monsters: [monster("mob-back", 1, 1), monster("mob-front", 8, 8)],
        visualPings: [],
        floatingNumbers: [],
      } as unknown as WorldTickSnapshot;
      const pal = { mote: getCanvasTheme().textMuted } as Palette;
      const w2s = (pt: { x: number; y: number }) => ({ x: pt.x * 10, y: pt.y * 10 });
      const settings = { ...DEFAULT_GAME_SETTINGS, healthBars: "always" as const };

      renderEntityLayer(ctx, 400, 300, 0.016, 1, tick, state, settings, { x: 0, y: 0 }, 32, 16, pal, [], undefined, w2s);

      const z = settings.cameraZoom;
      const bodyIdx = [
        `arc:10,${(10 + (5 - 19) * z).toFixed(0)}`,
        `arc:50,${(50 + (5 - 12) * z).toFixed(0)}`,
        `arc:80,${(80 + (5 - 19) * z).toFixed(0)}`,
      ].map((key) => callOrder.lastIndexOf(key));
      for (const idx of bodyIdx) expect(idx).toBeGreaterThanOrEqual(0);
      const hpBarIdx = callOrder.map((c, i) => (c === "fillRect:h6" ? i : -1)).filter((i) => i >= 0);
      expect(hpBarIdx.length).toBe(4); // background + fill for each of the two monsters
      expect(Math.min(...hpBarIdx)).toBeGreaterThan(Math.max(...bodyIdx));
    } finally {
      vi.unstubAllGlobals();
    }
  });

  it("depth-sorts a foreground wall after the player and draws the X-Ray rim", () => {
    const calls: string[] = [];
    const ctx = {
      save: vi.fn(), restore: vi.fn(), translate: vi.fn(), scale: vi.fn(), rotate: vi.fn(),
      createRadialGradient: vi.fn(() => ({ addColorStop: vi.fn() })), beginPath: vi.fn(),
      ellipse: vi.fn(), arc: vi.fn((_x: number, _y: number) => calls.push("player")),
      moveTo: vi.fn(), lineTo: vi.fn(), closePath: vi.fn(), fill: vi.fn(() => calls.push("fill")),
      stroke: vi.fn(() => calls.push("stroke")), strokeRect: vi.fn(), rect: vi.fn(), fillRect: vi.fn(),
      fillText: vi.fn(), drawImage: vi.fn(), measureText: vi.fn(() => ({ width: 20 })), setLineDash: vi.fn(),
      globalAlpha: 1,
    } as unknown as CanvasRenderingContext2D;
    const tiles = new Uint8Array(12 * 12).fill(1);
    tiles[5 * 12 + 6] = 2;
    const terrain = { areaId: "AR01", tileset: "fields", originX: 0, originY: 0, width: 12, height: 12, props: [] } as unknown as MapTerrainSnapshot;
    const tick = {
      player: { id: "hero", name: "Hero", archetype: "VANGUARD", level: 1, position: { x: 5, y: 5 }, health: 100, maxHealth: 100, isAlive: true },
      monsters: [], otherPlayers: [], visualPings: [], floatingNumbers: [],
    } as unknown as WorldTickSnapshot;
    const state = createRenderState();
    state.smoothPlayer = { x: 5, y: 5 };
    state.decodedTiles = tiles;
    vi.stubGlobal("Image", class { src = ""; onload: (() => void) | null = null; onerror: (() => void) | null = null; });
    try {
      renderEntityLayer(ctx, 400, 300, 0.016, 1, tick, state, DEFAULT_GAME_SETTINGS, { x: 0, y: 0 }, 32, 16,
        { wall: getCanvasTheme().textMuted, mote: getCanvasTheme().textMuted } as Palette, [], undefined,
        (pt) => ({ x: pt.x * 10, y: pt.y * 10 }), terrain);
      expect(calls.indexOf("player")).toBeGreaterThanOrEqual(0);
      expect(calls.indexOf("fill", calls.indexOf("player"))).toBeGreaterThan(calls.indexOf("player"));
      expect(calls.lastIndexOf("stroke")).toBeGreaterThan(calls.lastIndexOf("fill"));
    } finally {
      vi.unstubAllGlobals();
    }
  });

  it("defers World-UI until flushWorldUiOverlay so HP bars draw strictly after world entities and post passes", () => {
    const grad = { addColorStop: vi.fn() };
    const callOrder: string[] = [];
    const ctx = {
      save: vi.fn(), restore: vi.fn(), translate: vi.fn(), scale: vi.fn(), rotate: vi.fn(),
      createRadialGradient: vi.fn(() => grad), beginPath: vi.fn(), ellipse: vi.fn(),
      arc: vi.fn((x: number, y: number) => callOrder.push(`arc:${x.toFixed(0)},${y.toFixed(0)}`)),
      moveTo: vi.fn(), lineTo: vi.fn(), closePath: vi.fn(), fill: vi.fn(), stroke: vi.fn(),
      strokeRect: vi.fn(), rect: vi.fn(),
      fillRect: vi.fn((_x: number, _y: number, _w: number, h: number) => callOrder.push(`fillRect:h${h}`)),
      fillText: vi.fn(), drawImage: vi.fn(), measureText: vi.fn(() => ({ width: 20 })), setLineDash: vi.fn(),
      globalAlpha: 1,
    } as unknown as CanvasRenderingContext2D;

    vi.stubGlobal("Image", class { src = ""; onload: (() => void) | null = null; onerror: (() => void) | null = null; });
    try {
      const state = createRenderState();
      state.smoothPlayer = { x: 5, y: 5 };
      const monster = (id: string, x: number, y: number) => ({
        id, templateId: "MONSTER_TEST", name: id, kind: "Monster", rarity: "Normal",
        level: 1, position: { x, y }, health: 4, maxHealth: 10, isImmuneToDamage: false, dotCount: 0, bossPhase: 0,
      });
      const tick = {
        player: { id: "hero", name: "Hero", archetype: "VANGUARD", level: 1, position: { x: 5, y: 5 }, health: 100, maxHealth: 100, isAlive: true },
        monsters: [monster("mob-back", 1, 1), monster("mob-front", 8, 8)],
        visualPings: [],
        floatingNumbers: [{ text: "42", position: { x: 8, y: 8 }, isCritical: false, isDot: false, isImmune: false, remainingSeconds: 0.5, totalSeconds: 0.8 }],
      } as unknown as WorldTickSnapshot;
      const pal = { mote: getCanvasTheme().textMuted } as Palette;
      const w2s = (pt: { x: number; y: number }) => ({ x: pt.x * 10, y: pt.y * 10 });
      const settings = { ...DEFAULT_GAME_SETTINGS, healthBars: "always" as const, damageNumbers: "all" as const };
      const fillText = ctx.fillText as unknown as ReturnType<typeof vi.fn>;

      renderEntityLayer(ctx, 400, 300, 0.016, 1, tick, state, settings, { x: 0, y: 0 }, 32, 16, pal, [], undefined, w2s, undefined, true);
      expect(callOrder.filter((c) => c === "fillRect:h6")).toHaveLength(0);
      expect(fillText.mock.calls.some((c) => c[0] === "42")).toBe(false);

      callOrder.push("post-pass"); // stands in for overlay pixelFx / lighting / atmosphere
      flushWorldUiOverlay(ctx, 400, 300, tick, state, settings, { x: 0, y: 0 }, w2s);

      const z = settings.cameraZoom;
      const bodyIdx = [
        `arc:10,${(10 + (5 - 19) * z).toFixed(0)}`,
        `arc:50,${(50 + (5 - 12) * z).toFixed(0)}`,
        `arc:80,${(80 + (5 - 19) * z).toFixed(0)}`,
      ].map((key) => callOrder.lastIndexOf(key));
      for (const idx of bodyIdx) expect(idx).toBeGreaterThanOrEqual(0);
      const postIdx = callOrder.indexOf("post-pass");
      expect(postIdx).toBeGreaterThan(Math.max(...bodyIdx));
      const hpBarIdx = callOrder.map((c, i) => (c === "fillRect:h6" ? i : -1)).filter((i) => i >= 0);
      expect(hpBarIdx.length).toBe(4);
      expect(Math.min(...hpBarIdx)).toBeGreaterThan(postIdx);
      expect(fillText.mock.calls.some((c) => c[0] === "42")).toBe(true);

      // Flush is idempotent per frame: a second call draws nothing new.
      const before = callOrder.length;
      flushWorldUiOverlay(ctx, 400, 300, tick, state, settings, { x: 0, y: 0 }, w2s);
      expect(callOrder.length).toBe(before);
    } finally {
      vi.unstubAllGlobals();
    }
  });

  it("renderLightingLayer no-ops safely in headless and low-VFX modes", () => {
    const ctx = {
      save: vi.fn(), restore: vi.fn(), drawImage: vi.fn(), fillRect: vi.fn(),
      globalAlpha: 1, globalCompositeOperation: "source-over",
    } as unknown as CanvasRenderingContext2D;
    const terrain = {
      areaId: "AR02", tileset: "crypt", areaSeed: 1, originX: 0, originY: 0, width: 4, height: 4,
      activeCheckpoint: { x: 1, y: 1 }, exitPortalPosition: { x: 2, y: 2 }, isExitUnlocked: true, interactives: [],
    } as unknown as MapTerrainSnapshot;
    const tick = {
      player: { position: { x: 1, y: 1 } }, isExitUnlocked: true, interactives: [], groundLoot: [],
      exploredBase64: "AAAA", otherPlayers: [], visualPings: [], floatingNumbers: [], monsters: [],
    } as unknown as WorldTickSnapshot;
    const state = createRenderState();
    const w2s = (pt: { x: number; y: number }) => ({ x: pt.x * 10, y: pt.y * 10 });
    const run = (vfxLevel: "low" | "medium" | "high") =>
      renderLightingLayer(ctx, 400, 300, 1, terrain, tick, state, { ...DEFAULT_GAME_SETTINGS, vfxLevel }, { x: 0, y: 0 }, 1, 32, 16, w2s);

    // Headless (no document): every preset is a no-op.
    expect(typeof document).toBe("undefined");
    expect(() => run("high")).not.toThrow();
    expect(() => run("medium")).not.toThrow();

    // Low VFX: no-op even when a DOM exists (offscreen canvas would otherwise be created).
    const createElement = vi.fn(() => ({ width: 0, height: 0, getContext: () => null }));
    vi.stubGlobal("document", { createElement });
    try {
      expect(() => run("low")).not.toThrow();
      expect(createElement).not.toHaveBeenCalled();
      // DOM present but 2d context unavailable: graceful no-op without touching the main canvas.
      expect(() => run("high")).not.toThrow();
    } finally {
      vi.unstubAllGlobals();
    }
    expect(ctx.drawImage).not.toHaveBeenCalled();
    expect(ctx.fillRect).not.toHaveBeenCalled();
    expect(ctx.save).not.toHaveBeenCalled();
  });
});

describe("soundEngine caching and pooling", () => {
  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it("caches settings in memory without re-reading storage and persists each channel", () => {
    const storage = new Map<string, string>();
    const getItem = vi.fn((k: string) => storage.get(k) ?? null);
    const setItem = vi.fn((k: string, v: string) => {
      storage.set(k, v);
    });
    vi.stubGlobal("localStorage", { getItem, setItem });

    setSoundMuted(false);
    setSoundVolume(0.6);
    setMusicVolume(0.2);
    setAmbienceVolume(1.7);
    expect(getSoundSettings()).toEqual({ volume: 0.6, muted: false, music: 0.2, ambience: 1 });
    const readsAfterInit = getItem.mock.calls.length;
    expect(getSoundSettings().volume).toBe(0.6);
    expect(getItem.mock.calls.length).toBe(readsAfterInit);
    expect(storage.get("ashwalker_music_volume")).toBe("0.2");
  });

  it("resolves cues: server hit/kill keys are replaced by impact-timed client cues, unknown SFX fall back to wav", () => {
    expect(resolveCue("SFX_HIT_PHYS")).toBeNull();
    expect(resolveCue("SFX_LOOT_DROP")).toBeNull();
    expect(resolveCue("SFX_BOSS_PHASE")?.files).toEqual(["sfx/phase_change.ogg"]);
    expect(resolveCue("STEP_GRASS")?.files).toHaveLength(4);
    expect(resolveCue("SFX_NEW_THING")?.files).toEqual(["SFX_NEW_THING.wav"]);
    expect(resolveCue("NOT_A_CUE")).toBeNull();
  });

  it("never throws when Web Audio is unavailable", () => {
    expect(() => playSfx("IMPACT")).not.toThrow();
  });
});

describe("SkillVfxSystem & VFX theme tokens", () => {
  it("handles sequenced pings, deduplicates ingest, and decays hitFlash after impact", () => {
    const vfx = new SkillVfxSystem();
    const basePing: VisualPingDto = {
      center: { x: 4, y: 2 },
      radiusMeters: 2,
      damageType: "Fire",
      isBeneficial: true,
      remainingSeconds: 0.75,
      totalSeconds: 0.75,
      skillId: "UNKNOWN_SKILL",
      origin: { x: 0, y: 0 },
      impactDelaySeconds: 0,
      hitTargetIds: ["mob-1"],
      hitPositions: [{ x: 4, y: 2 }],
      anyCritical: false,
      sequence: 0,
    };

    expect(vfx.handles(basePing)).toBe(false);
    expect(vfx.handles({ ...basePing, sequence: undefined })).toBe(false);

    const sequenced: VisualPingDto = { ...basePing, sequence: 7 };
    expect(vfx.handles(sequenced)).toBe(true);

    vfx.ingest([sequenced, sequenced]);
    vfx.update(0.016);
    const flashOnImpact = vfx.hitFlash("mob-1");
    expect(flashOnImpact).toBeGreaterThan(0);

    // Re-ingesting the same sequence must not retrigger flash.
    vfx.update(0.2);
    expect(vfx.hitFlash("mob-1")).toBe(0);
    vfx.ingest([sequenced]);
    vfx.update(0.016);
    expect(vfx.hitFlash("mob-1")).toBe(0);
  });

  it("exposes unified hitstop timeScale and clamps addTrauma to [0, 1]", () => {
    const vfx = new SkillVfxSystem();
    expect(vfx.timeScale).toBe(1);
    vfx.ingest([{
      center: { x: 4, y: 2 }, radiusMeters: 2, damageType: "Fire", isBeneficial: false,
      remainingSeconds: 0.75, totalSeconds: 0.75, skillId: "UNKNOWN_SKILL", origin: { x: 0, y: 0 },
      impactDelaySeconds: 0, hitTargetIds: ["mob-1"], hitPositions: [{ x: 4, y: 2 }], anyCritical: false, sequence: 11,
    }]);
    vfx.update(0.016);
    expect(vfx.timeScale).toBe(0.05);
    vfx.update(0.2);
    expect(vfx.timeScale).toBe(1);

    const trauma = () => (vfx as unknown as { trauma: number }).trauma;
    vfx.update(5); // fully decay trauma accumulated by the impact
    expect(trauma()).toBe(0);
    vfx.addTrauma(-3);
    expect(trauma()).toBe(0);
    vfx.addTrauma(0.32);
    expect(trauma()).toBeCloseTo(0.32, 5);
    vfx.addTrauma(5);
    expect(trauma()).toBe(1);
  });

  it("collectLightSources emits world-space lights for active skill effects and clears after expiry", () => {
    const vfx = new SkillVfxSystem();
    const out: Array<{ x: number; y: number; radiusMeters: number; color: string; intensity: number }> = [];
    vfx.collectLightSources(out);
    expect(out).toHaveLength(0);

    vfx.ingest([{
      center: { x: 6, y: 3 }, radiusMeters: 2.5, damageType: "Cold", isBeneficial: false,
      remainingSeconds: 1, totalSeconds: 1, skillId: "SKL002", origin: { x: 0, y: 0 },
      impactDelaySeconds: 0, hitTargetIds: [], hitPositions: [], anyCritical: false, sequence: 21,
    }, {
      center: { x: 10, y: 0 }, radiusMeters: 1.5, damageType: "Fire", isBeneficial: false,
      remainingSeconds: 1, totalSeconds: 1, skillId: "SKL001", origin: { x: 0, y: 0 },
      impactDelaySeconds: 0.5, hitTargetIds: [], hitPositions: [], anyCritical: false, sequence: 22,
    }]);
    vfx.update(0.1);
    vfx.collectLightSources(out);
    expect(out.length).toBeGreaterThanOrEqual(2);
    for (const l of out) {
      expect(l.intensity).toBeGreaterThan(0);
      expect(l.radiusMeters).toBeGreaterThan(0);
      expect(l.color).toMatch(/^rgb\(\d+,\d+,\d+\)$/);
    }
    // Nova light sits on the cast center (world meters); the projectile travels between origin and target.
    expect(out.some((l) => l.x === 6 && l.y === 3)).toBe(true);
    expect(out.some((l) => l.x > 0 && l.x < 10 && l.y === 0)).toBe(true);

    // maxLights caps appended entries; pooled objects are reused (zero allocation after warm-up).
    const first = out[0];
    out.length = 0;
    vfx.collectLightSources(out, 1);
    expect(out).toHaveLength(1);
    expect(out[0]).toBe(first);

    for (let i = 0; i < 20; i++) vfx.update(0.25);
    out.length = 0;
    vfx.collectLightSources(out);
    expect(out).toHaveLength(0);
  });

  it("keeps all centralized VFX palettes in valid #rrggbb format", () => {
    const hex6 = /^#[0-9a-fA-F]{6}$/;
    for (const pal of [...Object.values(VFX_PALETTES), VFX_ARCANE_PALETTE]) {
      expect(pal.core).toMatch(hex6);
      expect(pal.mid).toMatch(hex6);
      expect(pal.dark).toMatch(hex6);
    }
    for (const color of Object.values(VFX_ACCENTS)) {
      expect(color).toMatch(hex6);
    }
    const theme=getCanvasTheme(); for(const key of ["tileRoad","tileSanctum","tileShallowWater","frostGlow","acidGlow","chasmGlow","ambushBeacon"] as const) expect(theme[key]).toMatch(hex6);
  });

  it("keeps both Pixi world sprite bounds aligned through shrinking, growing, and DPR changes", async () => {
    const { Application, CanvasSource, Sprite, Texture } = await import("pixi.js");
    const { createPixiWorldRenderer } = await import("../game/render/pixiWorldRenderer");
    type PixiApplication = InstanceType<typeof Application>;
    class TestCanvas {
      width = 0;
      height = 0;
      style = {};
      getContext = vi.fn(() => null);
      setAttribute = vi.fn();
      addEventListener = vi.fn();
      removeEventListener = vi.fn();
      remove = vi.fn();
    }
    const stagingCanvas = new TestCanvas();
    const hostCanvas = new TestCanvas();
    const glCanvas = new TestCanvas();
    const createCanvas = vi.fn()
      .mockReturnValueOnce({ ...stagingCanvas, getContext: () => ({}) })
      .mockImplementation(() => new TestCanvas());
    vi.stubGlobal("HTMLCanvasElement", TestCanvas);
    vi.stubGlobal("document", { createElement: createCanvas });
    const init = vi.spyOn(Application.prototype, "init").mockImplementation(async function (this: PixiApplication) {
      this.renderer = { canvas: glCanvas, resolution: 1, resize: vi.fn(), destroy: vi.fn() } as unknown as PixiApplication["renderer"];
    });
    const destroy = vi.spyOn(Application.prototype, "destroy").mockImplementation(function (this: PixiApplication) {
      this.stage.destroy({ children: true });
    });
    let renderer: Awaited<ReturnType<typeof createPixiWorldRenderer>> | undefined;
    try {
      renderer = await createPixiWorldRenderer(hostCanvas as unknown as HTMLCanvasElement, 1920, 1080, 1, vi.fn());
      const app = init.mock.instances[0] as PixiApplication;
      const sprites = app.stage.children.flatMap((child) => child.children).filter((child) => child instanceof Sprite);
      expect(sprites).toHaveLength(2);
      expect(sprites[0].texture).toBeInstanceOf(Texture);
      expect(sprites[0].texture.source).toBeInstanceOf(CanvasSource);
      expect(sprites[1].texture).toBe(sprites[0].texture);
      const checkBounds = (width: number, height: number) => {
        for (const sprite of sprites) {
          expect(sprite.bounds.width).toBe(width);
          expect(sprite.bounds.height).toBe(height);
          expect(sprite.scale.x).toBe(1);
          expect(sprite.scale.y).toBe(1);
        }
      };
      // Prime the real Pixi bounds cache, just as a rendered frame does.
      checkBounds(1920, 1080);
      for (const [width, height, dpr] of [[1366, 768, 1], [1920, 1080, 1], [1920, 1080, 2], [1366, 768, 2], [1920, 1080, 1]]) {
        // A null host context exits after the production resize path, avoiding GPU rendering.
        renderer.render({ width, height, dpr, dt: 0, elapsed: 0, terrain: null, tick: null,
          state: createRenderState(), settings: DEFAULT_GAME_SETTINGS, npcs: [] });
        checkBounds(width, height);
        expect(sprites[0].texture.source.pixelWidth).toBe(width * dpr);
        expect(sprites[0].texture.source.pixelHeight).toBe(height * dpr);
        expect(hostCanvas.width).toBe(width * dpr);
        expect(hostCanvas.height).toBe(height * dpr);
      }
    } finally {
      renderer?.dispose();
      init.mockRestore();
      destroy.mockRestore();
      vi.unstubAllGlobals();
    }
  });

  it("selects WebGL2 or Canvas2D renderer backend cleanly based on preset and capability", () => {
    expect(shouldUseWebglBackend({ ...DEFAULT_GAME_SETTINGS, qualityPreset: "high", rendererBackend: "auto" }, true)).toBe(true);
    expect(shouldUseWebglBackend({ ...DEFAULT_GAME_SETTINGS, qualityPreset: "low", rendererBackend: "auto" }, true)).toBe(false);
    expect(shouldUseWebglBackend({ ...DEFAULT_GAME_SETTINGS, qualityPreset: "high", rendererBackend: "canvas2d" }, true)).toBe(false);
    expect(shouldUseWebglBackend({ ...DEFAULT_GAME_SETTINGS, qualityPreset: "low", rendererBackend: "webgl" }, true)).toBe(true);
    expect(shouldUseWebglBackend({ ...DEFAULT_GAME_SETTINGS, qualityPreset: "high", rendererBackend: "webgl" }, false)).toBe(false);

    const ctx = {
      setTransform: vi.fn(),
      fillRect: vi.fn(),
      fillText: vi.fn(),
    } as unknown as CanvasRenderingContext2D;
    const fakeCanvas = { width: 0, height: 0, getContext: vi.fn(() => ctx) } as unknown as HTMLCanvasElement;
    const renderer = new Canvas2DWorldRenderer(fakeCanvas);
    expect(renderer.backend).toBe("canvas2d");
    expect(() =>
      renderer.render({
        width: 320,
        height: 180,
        dpr: 2,
        dt: 0.016,
        elapsed: 0.5,
        terrain: null,
        tick: null,
        state: createRenderState(),
        settings: DEFAULT_GAME_SETTINGS,
        npcs: [],
      })
    ).not.toThrow();
    expect(fakeCanvas.width).toBe(640);
    expect(fakeCanvas.height).toBe(360);
    expect(ctx.setTransform).toHaveBeenCalledWith(2, 0, 0, 2, 0, 0);
    renderer.dispose();
  });
});

import { afterEach, describe, expect, it, vi } from "vitest";
import type { MapTerrainSnapshot, MonsterTickDto, WorldTickSnapshot } from "../api/types";
import { DEFAULT_GAME_SETTINGS } from "../game/gameSettings";
import {
  createRenderState,
  getCameraCenter,
  pickAt,
  renderArena,
  screenToWorld,
  worldToScreen,
} from "../game/isoRenderer";
import {
  CAMERA_LOOK_AHEAD_METERS,
  addCameraKick,
  stepCameraKick,
  stepCameraLookAhead,
} from "../game/render/isoMath";
import {
  renderEntityLayer,
  shouldDrawOwnNamePlate,
  shouldShowMonsterHealthBar,
} from "../game/render/entityLayer";
import { EntityAnimator, sheetPose } from "../game/render/entityAnimator";
import { MotionFx } from "../game/render/motionFx";
import { MOVE_MARKER_DURATION, renderTerrainLayer, type Palette } from "../game/render/terrainLayer";
import {
  HERO_WARM_LIFT_ALPHA,
  PLAYER_LANTERN_RADIUS,
  evaluateLitGroundLuminance,
} from "../game/render/lightingLayer";
import { BIOME_ATMOSPHERE_TOKENS, LIGHT_COLORS } from "../game/render/themeTokens";

afterEach(() => vi.unstubAllGlobals());

function makeMockCtx() {
  const ellipses: Array<{ x: number; y: number; rx: number; ry: number }> = [];
  const strokes: Array<{ lineWidth: number; alpha: number; strokeStyle: string }> = [];
  const texts: string[] = [];
  const rects: Array<{ x: number; y: number; w: number; h: number }> = [];
  let alpha = 1;
  let lineWidth = 1;
  let strokeStyle = "";
  const grad = { addColorStop: vi.fn() };
  const ctx = {
    save: vi.fn(),
    restore: vi.fn(() => { alpha = 1; lineWidth = 1; strokeStyle = ""; }),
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
    drawImage: vi.fn(),
    fillText: vi.fn((t: string) => texts.push(t)),
    setLineDash: vi.fn(),
    measureText: vi.fn((t: string) => ({ width: t.length * 7 })),
    createRadialGradient: vi.fn(() => grad),
    createLinearGradient: vi.fn(() => grad),
    createPattern: vi.fn(() => ({ setTransform: vi.fn() })),
    ellipse: vi.fn((x: number, y: number, rx: number, ry: number) => {
      ellipses.push({ x, y, rx, ry });
    }),
    arc: vi.fn(),
    fill: vi.fn(),
    stroke: vi.fn(() => {
      strokes.push({ lineWidth, alpha, strokeStyle });
    }),
    get globalAlpha() { return alpha; },
    set globalAlpha(v: number) { alpha = v; },
    get lineWidth() { return lineWidth; },
    set lineWidth(v: number) { lineWidth = v; },
    get strokeStyle() { return strokeStyle; },
    set strokeStyle(v: string) { strokeStyle = v; },
    fillStyle: "",
    font: "",
    textAlign: "left",
    globalCompositeOperation: "source-over",
    imageSmoothingEnabled: true,
  } as unknown as CanvasRenderingContext2D;
  return { ctx, ellipses, strokes, texts, rects };
}

function makeTerrain(overrides: Partial<MapTerrainSnapshot> = {}): MapTerrainSnapshot {
  return {
    areaId: "AR01",
    areaName: "Ashen Fields",
    areaSeed: 101,
    tileset: "fields",
    isTown: false,
    originX: 0,
    originY: 0,
    width: 0,
    height: 0,
    tilesBase64: "",
    activeCheckpoint: { x: 2, y: 2 },
    exitPortalPosition: null,
    props: [],
    interactives: [],
    ...overrides,
  } as unknown as MapTerrainSnapshot;
}

function makeTick(overrides: Partial<WorldTickSnapshot> = {}): WorldTickSnapshot {
  return {
    areaId: "AR01",
    areaSeed: 101,
    isBossDoorLocked: false,
    isExitUnlocked: false,
    player: {
      id: "hero",
      name: "AshHero",
      archetype: "VANGUARD",
      level: 10,
      position: { x: 10, y: 10 },
      moveTarget: null,
      moveSpeedMeters: 4,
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
    ...overrides,
  } as unknown as WorldTickSnapshot;
}

describe("camera look-ahead spring and picking consistency", () => {
  it("approaches ~0.9m without overshooting, returns cleanly to zero at rest, and disables on instant/reduced motion", () => {
    const state = createRenderState();
    let maxX = 0;
    for (let i = 0; i < 120; i++) {
      stepCameraLookAhead(state, CAMERA_LOOK_AHEAD_METERS, 0, 1 / 60, 6.5, false);
      maxX = Math.max(maxX, state.lookAhead.x);
      expect(state.lookAhead.x).toBeLessThanOrEqual(CAMERA_LOOK_AHEAD_METERS + 1e-6);
    }
    expect(maxX).toBeGreaterThan(0.88);
    expect(state.lookAhead.x).toBeCloseTo(CAMERA_LOOK_AHEAD_METERS, 3);

    // Return to rest -> monotonically decays to exact 0 without crossing negative.
    for (let i = 0; i < 180; i++) {
      stepCameraLookAhead(state, 0, 0, 1 / 60, 6.5, false);
      expect(state.lookAhead.x).toBeGreaterThanOrEqual(0);
    }
    expect(state.lookAhead).toEqual({ x: 0, y: 0 });
    expect(state.lookAheadVel).toEqual({ x: 0, y: 0 });

    // Disabled mode immediately zeroes look-ahead (cameraSmoothing === "instant" or reduced motion).
    stepCameraLookAhead(state, 0.9, 0.4, 0.1, 6.5, false);
    expect(state.lookAhead.x).toBeGreaterThan(0);
    stepCameraLookAhead(state, 0.9, 0.4, 0.016, 6.5, true);
    expect(state.lookAhead).toEqual({ x: 0, y: 0 });
  });

  it("keeps pickAt and screenToWorld exact while camera look-ahead is active", () => {
    vi.stubGlobal("Image", class { src = ""; onload = null; onerror = null; });
    const { ctx } = makeMockCtx();
    const state = createRenderState();
    const terrain = makeTerrain();
    const monsterPos = { x: 14, y: 11 };
    const monster: MonsterTickDto = {
      id: "mob-pick",
      templateId: "MON001",
      name: "Ash Hound",
      kind: "NormalMonster",
      rarity: "Normal",
      level: 1,
      position: monsterPos,
      health: 50,
      maxHealth: 50,
      isImmuneToDamage: false,
      dotCount: 0,
      bossPhase: 0,
      aiState: "Idle",
    };
    const settings = {
      ...DEFAULT_GAME_SETTINGS,
      cameraSmoothing: "balanced" as const,
      cursorLookAhead: 0,
      cameraZoom: 1.65,
      isoPitch: 0.5,
      screenShake: 0,
      vfxLevel: "low" as const,
    };

    // Run for 30 frames toward (+x) so look-ahead is actively displaced ahead of the hero.
    for (let i = 0; i < 30; i++) {
      const tick = makeTick({
        player: {
          ...makeTick().player,
          position: { x: 10 + i * 0.06, y: 10 },
          moveTarget: { x: 25, y: 10 },
        },
        monsters: [monster],
      });
      renderArena(ctx, 1366, 768, 1 / 60, i / 60, terrain, tick, state, settings);
    }

    expect(state.lookAhead.x).toBeGreaterThan(0.5);
    const cam = getCameraCenter(state, null);
    expect(cam.x).toBeGreaterThan(state.smoothPlayer!.x + 0.35);

    // Clicking the monster's rendered screen position must pick the monster and round-trip back to monsterPos.
    const monScreen = worldToScreen(monsterPos, cam, 1366, 768, settings.cameraZoom, settings.isoPitch);
    const picked = pickAt(state, monScreen.x, monScreen.y - 12);
    expect(picked).toMatchObject({ kind: "monster", id: "mob-pick" });

    const unprojected = screenToWorld(monScreen.x, monScreen.y, cam, 1366, 768, settings.cameraZoom, settings.isoPitch);
    expect(unprojected.x).toBeCloseTo(monsterPos.x, 4);
    expect(unprojected.y).toBeCloseTo(monsterPos.y, 4);
  });

  it("suppresses look-ahead under cameraSmoothing 'instant' and prefers-reduced-motion", () => {
    vi.stubGlobal("Image", class { src = ""; onload = null; onerror = null; });
    const { ctx } = makeMockCtx();
    const terrain = makeTerrain();
    const tick = makeTick({
      player: { ...makeTick().player, position: { x: 10, y: 10 }, moveTarget: { x: 20, y: 10 } },
    });

    const instantState = createRenderState();
    for (let i = 0; i < 15; i++) {
      renderArena(ctx, 800, 600, 1 / 60, i / 60, terrain, tick, instantState, {
        ...DEFAULT_GAME_SETTINGS,
        cameraSmoothing: "instant",
        cursorLookAhead: 0.2,
        vfxLevel: "low",
      });
    }
    expect(instantState.lookAhead).toEqual({ x: 0, y: 0 });

    vi.stubGlobal("window", { matchMedia: () => ({ matches: true }) });
    const reducedState = createRenderState();
    for (let i = 0; i < 15; i++) {
      renderArena(ctx, 800, 600, 1 / 60, i / 60, terrain, tick, reducedState, {
        ...DEFAULT_GAME_SETTINGS,
        cameraSmoothing: "balanced",
        cursorLookAhead: 0.2,
        vfxLevel: "low",
      });
    }
    expect(reducedState.lookAhead).toEqual({ x: 0, y: 0 });
  });
});

describe("monster health bar and hero focus rules", () => {
  it("shows monster health bars under default settings only when hurt, hovered, targeted, elite, or boss", () => {
    expect(DEFAULT_GAME_SETTINGS.healthBars).toBe("damaged");
    const normal = { health: 100, maxHealth: 100, kind: "NormalMonster", rarity: "Normal" };
    const magic = { health: 100, maxHealth: 100, kind: "NormalMonster", rarity: "Magic" };
    const hurt = { health: 80, maxHealth: 100, kind: "NormalMonster", rarity: "Normal" };
    const elite = { health: 100, maxHealth: 100, kind: "EliteMonster", rarity: "Rare" };
    const boss = { health: 100, maxHealth: 100, kind: "Boss", rarity: "Boss" };

    expect(shouldShowMonsterHealthBar(normal, "damaged", false, false)).toBe(false);
    expect(shouldShowMonsterHealthBar(magic, "damaged", false, false)).toBe(false);
    expect(shouldShowMonsterHealthBar(hurt, "damaged", false, false)).toBe(true);
    expect(shouldShowMonsterHealthBar(normal, "damaged", true, false)).toBe(true);
    expect(shouldShowMonsterHealthBar(normal, "damaged", false, true)).toBe(true);
    expect(shouldShowMonsterHealthBar(elite, "damaged", false, false)).toBe(true);
    expect(shouldShowMonsterHealthBar(boss, "damaged", false, false)).toBe(true);

    // Explicit "always" and "boss" overrides still behave as configured.
    expect(shouldShowMonsterHealthBar(normal, "always", false, false)).toBe(true);
    expect(shouldShowMonsterHealthBar(hurt, "boss", false, false)).toBe(false);
    expect(shouldShowMonsterHealthBar(boss, "boss", false, false)).toBe(true);
  });

  it("hides own name plate outside towns when no other player is near, and keeps own foot ring subtle until low HP", () => {
    vi.stubGlobal("Image", class { src = ""; onload = null; onerror = null; });
    const fields = makeTerrain({ areaId: "AR01", isTown: false });
    const town = makeTerrain({ areaId: "AR04", isTown: true });

    expect(shouldDrawOwnNamePlate(fields, { x: 10, y: 10 }, [])).toBe(false);
    expect(shouldDrawOwnNamePlate(fields, { x: 10, y: 10 }, [{ position: { x: 45, y: 10 } }])).toBe(false);
    expect(shouldDrawOwnNamePlate(fields, { x: 10, y: 10 }, [{ position: { x: 16, y: 12 } }])).toBe(true);
    expect(shouldDrawOwnNamePlate(town, { x: 10, y: 10 }, [])).toBe(true);

    // Verify rendered foot ring is thin (1px) and faint at full HP, stronger at low HP, and nameplate is omitted solo in fields.
    const fullSpy = makeMockCtx();
    const stateFull = createRenderState();
    stateFull.smoothPlayer = { x: 10, y: 10 };
    const tickFull = makeTick({ player: { ...makeTick().player, health: 100, maxHealth: 100 } });
    renderEntityLayer(fullSpy.ctx, 800, 600, 0.016, 1, tickFull, stateFull, { ...DEFAULT_GAME_SETTINGS, showShadows: false }, { x: 10, y: 10 }, 32, 16, {} as Palette, [], undefined, p => ({ x: p.x * 10, y: p.y * 10 }), fields);
    expect(fullSpy.texts.some((t) => t.includes("AshHero"))).toBe(false);
    expect(fullSpy.strokes[0].lineWidth).toBe(1);
    expect(fullSpy.strokes[0].alpha).toBeLessThan(0.35);

    const lowSpy = makeMockCtx();
    const stateLow = createRenderState();
    stateLow.smoothPlayer = { x: 10, y: 10 };
    const tickLow = makeTick({ player: { ...makeTick().player, health: 15, maxHealth: 100 } });
    renderEntityLayer(lowSpy.ctx, 800, 600, 0.016, 1, tickLow, stateLow, { ...DEFAULT_GAME_SETTINGS, showShadows: false }, { x: 10, y: 10 }, 32, 16, {} as Palette, [], undefined, p => ({ x: p.x * 10, y: p.y * 10 }), fields);
    expect(lowSpy.strokes[0].lineWidth).toBeGreaterThan(1.3);
    expect(lowSpy.strokes[0].alpha).toBeGreaterThan(0.45);
  });
});

describe("movement feel, click-to-move marker, directional kick, and lighting contrast", () => {
  it("leans hero up to ~0.09 rad, triggers start squash, stop settle, and skid puff on hard stop / sharp turn", () => {
    const animator = new EntityAnimator();
    const skidDir = { x: 0, y: 0 };
    let x = 0;
    animator.beginFrame(0.016);
    animator.observe("hero", { x, y: 0 }, 100, 0.016);

    // Accelerate right
    let anim = animator.observe("hero", { x, y: 0 }, 100, 0.016);
    for (let i = 0; i < 25; i++) {
      x += 0.07; // ~4.2 m/s
      animator.beginFrame(1 / 60);
      anim = animator.observe("hero", { x, y: 0 }, 100, 1 / 60);
    }
    const poseRun = sheetPose(anim, 1, 1, true, true);
    expect(Math.abs(poseRun.rot)).toBeGreaterThan(0.05);
    expect(Math.abs(poseRun.rot)).toBeLessThanOrEqual(0.091);

    // Hard stop triggers skid and settle squash
    animator.beginFrame(1 / 60);
    anim = animator.observe("hero", { x, y: 0 }, 100, 1 / 60);
    expect(animator.takeSkid(anim, skidDir)).toBe(true);
    expect(anim.stopSettleT).toBeGreaterThan(0.5);

    const fx = new MotionFx();
    fx.skid({ x, y: 0 }, skidDir.x, skidDir.y, 1, "224,202,168");
    expect(fx.activePuffCount).toBeGreaterThanOrEqual(7);
  });

  it("draws the collapsing double click-to-move ring once per order and stops after finishing", () => {
    vi.stubGlobal("Image", class { src = ""; onload = null; onerror = null; });
    const terrain = makeTerrain();
    const state = createRenderState();
    const tick = makeTick({ player: { ...makeTick().player, moveTarget: { x: 14, y: 10 } } });
    const pal = { bg: "#000", floor: "#111", wall: "#222", mote: "#333" } as Palette;
    const w2s = (pt: { x: number; y: number }, c: { x: number; y: number }) => worldToScreen(pt, c, 800, 600, 1, 0.5);

    const frame0 = makeMockCtx();
    renderTerrainLayer(frame0.ctx, 800, 600, 1.0, terrain, tick, state, DEFAULT_GAME_SETTINGS, { x: 10, y: 10 }, 32, 16, pal, "fields", [], w2s);
    // 2 collapsing rings + 1 checkpoint beacon = 3 ellipses
    expect(frame0.ellipses.length).toBe(3);
    expect(frame0.ellipses[0].rx).toBeGreaterThan(frame0.ellipses[1].rx);

    // Advance past MOVE_MARKER_DURATION on the same order -> marker no longer drawn (only 1 checkpoint ellipse).
    for (let t = 1.05; t <= 1.0 + MOVE_MARKER_DURATION + 0.15; t += 0.05) {
      renderTerrainLayer(makeMockCtx().ctx, 800, 600, t, terrain, tick, state, DEFAULT_GAME_SETTINGS, { x: 10, y: 10 }, 32, 16, pal, "fields", [], w2s);
    }
    const afterDone = makeMockCtx();
    renderTerrainLayer(afterDone.ctx, 800, 600, 2.0, terrain, tick, state, DEFAULT_GAME_SETTINGS, { x: 10, y: 10 }, 32, 16, pal, "fields", [], w2s);
    expect(afterDone.ellipses.length).toBe(1);

    // Issuing a new move order restarts the collapsing double ring once.
    const nextOrder = makeMockCtx();
    const tick2 = makeTick({ player: { ...makeTick().player, moveTarget: { x: 18, y: 12 } } });
    renderTerrainLayer(nextOrder.ctx, 800, 600, 2.05, terrain, tick2, state, DEFAULT_GAME_SETTINGS, { x: 10, y: 10 }, 32, 16, pal, "fields", [], w2s);
    expect(nextOrder.ellipses.length).toBe(3);
  });

  it("kicks the camera along the hit direction on crits and returns cleanly while keeping addTrauma usable", () => {
    vi.stubGlobal("Image", class { src = ""; onload = null; onerror = null; });
    const state = createRenderState();
    addCameraKick(state, 10, 0, 9.5);
    expect(state.kickX).toBeCloseTo(9.5, 4);
    expect(state.kickY).toBeCloseTo(0, 4);
    for (let i = 0; i < 40; i++) stepCameraKick(state, 1 / 60);
    expect(Math.hypot(state.kickX, state.kickY)).toBeLessThan(0.1);

    // End-to-end crit floating number triggers directional pickOffset along the hit direction, scaled by screenShake.
    const critState = createRenderState();
    const terrain = makeTerrain();
    const baseTick = makeTick();
    const settings = { ...DEFAULT_GAME_SETTINGS, screenShake: 0.8, vfxLevel: "low" as const };
    renderArena(makeMockCtx().ctx, 800, 600, 1 / 60, 0.1, terrain, baseTick, critState, settings);
    const critTick = makeTick({
      floatingNumbers: [{
        text: "420!",
        position: { x: 14, y: 10 }, // +x from player (10,10) -> screen (+x, +y)
        isCritical: true,
        isDot: false,
        isImmune: false,
        remainingSeconds: 0.8,
        totalSeconds: 0.8,
      }],
    });
    renderArena(makeMockCtx().ctx, 800, 600, 1 / 60, 0.12, terrain, critTick, critState, settings);
    expect(critState.pickOffset.x).toBeGreaterThan(3);
    expect(critState.pickOffset.y).toBeGreaterThan(1);

    // screenShake: 0 scales the kick offset to exact 0.
    renderArena(makeMockCtx().ctx, 800, 600, 1 / 60, 0.14, terrain, critTick, critState, { ...settings, screenShake: 0 });
    expect(critState.pickOffset).toEqual({ x: 0, y: 0 });

    // state.vfx.addTrauma remains usable independently.
    state.vfx.addTrauma(0.5);
    state.vfx.update(0.016);
    expect(Math.hypot(state.vfx.shake.x, state.vfx.shake.y)).toBeGreaterThan(0);
  });

  it("lowers fields ambient ~25% cooler while keeping lit ground near hero brighter than before", () => {
    const parse = (rgb: string): [number, number, number] => {
      const m = rgb.match(/\d+/g)!.map(Number);
      return [m[0], m[1], m[2]];
    };
    const fieldsGround: [number, number, number] = [68, 56, 48];
    const oldAmbient: [number, number, number] = [190, 182, 174];
    const oldHeroLight: [number, number, number] = [255, 196, 128];
    const newAmbient = parse(BIOME_ATMOSPHERE_TOKENS.fields.ambientLight);
    const newHeroLight = parse(LIGHT_COLORS.playerLantern);

    // Ambient is ~25% darker and cooler (B > R).
    const oldAmbLum = 0.2126 * oldAmbient[0] + 0.7152 * oldAmbient[1] + 0.0722 * oldAmbient[2];
    const newAmbLum = 0.2126 * newAmbient[0] + 0.7152 * newAmbient[1] + 0.0722 * newAmbient[2];
    expect(newAmbLum / oldAmbLum).toBeCloseTo(0.75, 1);
    expect(newAmbient[2]).toBeGreaterThan(newAmbient[0]);

    // Ground right near hero (falloff 0.82..1.0 within ~3m of 6.5m warm light) is at least as bright as before.
    expect(PLAYER_LANTERN_RADIUS).toBeCloseTo(6.5, 1);
    const beforeNearHero = evaluateLitGroundLuminance(fieldsGround, oldAmbient, oldHeroLight, 1.0, 0);
    const afterNearHero = evaluateLitGroundLuminance(fieldsGround, newAmbient, newHeroLight, 1.0, HERO_WARM_LIFT_ALPHA);
    const beforeMidNear = evaluateLitGroundLuminance(fieldsGround, oldAmbient, oldHeroLight, 0.65, 0);
    const afterMidNear = evaluateLitGroundLuminance(fieldsGround, newAmbient, newHeroLight, 0.82, HERO_WARM_LIFT_ALPHA);
    expect(afterNearHero).toBeGreaterThanOrEqual(beforeNearHero);
    expect(afterMidNear).toBeGreaterThanOrEqual(beforeMidNear);
  });
});

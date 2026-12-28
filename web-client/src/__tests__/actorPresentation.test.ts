import { afterEach, expect, it, vi } from "vitest";
import { getAnimationFrame } from "../game/assetLoader";
import { DEFAULT_GAME_SETTINGS } from "../game/gameSettings";
import { createRenderState } from "../game/isoRenderer";
import { EntityAnimator, computePose, sheetPose } from "../game/render/entityAnimator";
import { FOOT_ELLIPSE_RY_RATIO, namePlateTopY, renderEntityLayer } from "../game/render/entityLayer";
import { FOOT_OFFSET } from "../game/render/actorFrames";
import type { Palette } from "../game/render/terrainLayer";
import type { NpcDto, WorldTickSnapshot } from "../api/types";
import { stackWorldLabels } from "../game/render/worldLabels";

afterEach(() => vi.unstubAllGlobals());

it("caps world labels at three displaced lines, preserves hovered/fixed/uncapped entries", () => {
  const labels = Array.from({ length: 12 }, (_, i) => ({ id: `${i}`, distance: i, x: 0, y: 100, w: 100, h: 18, hovered: i === 11 }));
  const placed = stackWorldLabels(labels);
  expect(placed.length).toBe(4);
  expect(placed.some(l => l.id === "11")).toBe(true);
  expect(placed.every(l => l.y >= 100 - 3 * 21)).toBe(true);
  expect(placed.some(l => l.id === "10")).toBe(false);

  const withFixed = stackWorldLabels([
    { id: "bar:a", distance: 0, fixed: true, x: 0, y: 100, w: 50, h: 6 },
    { id: "bar:b", distance: 1, fixed: true, x: 0, y: 100, w: 50, h: 6 },
    { id: "name:a", distance: 0, x: 0, y: 100, w: 80, h: 18 },
  ]);
  expect(withFixed.filter(l => l.fixed).every(l => l.y === 100)).toBe(true);
  expect(withFixed.find(l => l.id === "name:a")!.y).toBeLessThan(100);

  const loot = Array.from({ length: 6 }, (_, i) => ({ id: `loot:${i}`, uncapped: true, distance: i, x: 0, y: 200, w: 96, h: 20 }));
  expect(stackWorldLabels(loot)).toHaveLength(6);
});

it("requests missing animation sheets once and caches mip canvases without per-frame allocation", () => {
  const createdImgs: Array<{ src: string; onload: (() => void) | null; onerror: (() => void) | null }> = [];
  vi.stubGlobal("Image", class {
    src = "";
    onload: (() => void) | null = null;
    onerror: (() => void) | null = null;
    constructor() { createdImgs.push(this); }
  });
  const createCanvas = vi.fn(() => ({ width: 0, height: 0, getContext: () => ({ imageSmoothingEnabled: false, imageSmoothingQuality: "", drawImage: vi.fn() }) }));
  vi.stubGlobal("document", { createElement: createCanvas });

  expect(getAnimationFrame("MISSING_TEST_MON", false, 80, 0, 0)).toBeNull();
  createdImgs[0].onerror?.();
  expect(getAnimationFrame("MISSING_TEST_MON", false, 80, 0, 0)).toBeNull();
  expect(createdImgs).toHaveLength(1);

  expect(getAnimationFrame("LOADED_TEST_MON", false, 80, 0, 0)).toBeNull();
  createdImgs[1].onload?.();
  createCanvas.mockClear();
  const f1 = getAnimationFrame("LOADED_TEST_MON", false, 80, 0, 0);
  const f2 = getAnimationFrame("LOADED_TEST_MON", false, 80, 1, 2);
  expect(f1).not.toBeNull();
  expect(f2?.src).toEqual([192, 96, 96, 96]);
  expect(createCanvas).toHaveBeenCalledTimes(1);
});

it("keeps full procedural pose for stills, restrains sheet pose, and fades sheet corpses at 2.5s", () => {
  const animator = new EntityAnimator();
  animator.beginFrame(0.016);
  const anim = animator.observe("m1", { x: 0, y: 0 }, 100, 0.016);
  animator.beginFrame(0.1);
  animator.observe("m1", { x: 0.4, y: 0 }, 80, 0.1);
  anim.lean = 0.2;
  anim.turnT = 0.6;
  anim.walkPhase = 0.5;
  anim.attackT = 0.5;
  anim.attackDir = { x: 1, y: 0 };

  const still = computePose(anim, 1, 1);
  const sheet = sheetPose(anim, 1, 1);
  expect(still.sy).not.toBe(1);
  expect(still.dy).toBeLessThan(0);
  expect(sheet.sx).toBe(1);
  expect(sheet.sy).toBe(1);
  expect(Math.abs(sheet.rot)).toBeLessThanOrEqual(0.04);

  anim.corpse = { sprite: { img: {} as CanvasImageSource }, w: 50, h: 50, sheetId: "MISSING_TEST_MON", sheetDpr: 1 };
  animator.beginFrame(0.016);
  animator.endFrame();

  const alphas: number[] = [];
  const rots: number[] = [];
  let alpha = 1;
  const ctx = {
    save: vi.fn(), restore: vi.fn(() => { alpha = 1; }), translate: vi.fn(),
    rotate: vi.fn((r: number) => rots.push(r)), scale: vi.fn(), drawImage: vi.fn(),
    beginPath: vi.fn(), ellipse: vi.fn(), stroke: vi.fn(),
    get globalAlpha() { return alpha; }, set globalAlpha(v: number) { alpha = v; alphas.push(v); },
  } as unknown as CanvasRenderingContext2D;

  animator.beginFrame(2.2);
  animator.drawCorpses(ctx, p => p, 1);
  expect(rots[0]).toBe(0);
  expect(alphas.some(a => a > 0 && a < 0.7)).toBe(true);

  const drawsBefore = (ctx.drawImage as ReturnType<typeof vi.fn>).mock.calls.length;
  animator.beginFrame(0.4);
  animator.drawCorpses(ctx, p => p, 1);
  expect((ctx.drawImage as ReturnType<typeof vi.fn>).mock.calls.length).toBe(drawsBefore);
});

it("places hero, other-player, and NPC name plates strictly below their foot-ring lower edge across zoom levels", () => {
  vi.stubGlobal("Image", class { src = ""; onload = null; onerror = null; });
  for (const zoom of [0.8, 1.0, 1.6]) {
    const rects: Array<{ x: number; y: number; w: number; h: number }> = [];
    const texts: Array<{ text: string; x: number; y: number }> = [];
    const ctx = new Proxy({
      fillRect: vi.fn((x: number, y: number, w: number, h: number) => rects.push({ x, y, w, h })),
      fillText: vi.fn((text: string, x: number, y: number) => texts.push({ text, x, y })),
      measureText: () => ({ width: 70 }),
    }, {
      get: (target, key) => Reflect.get(target, key) ?? vi.fn(),
    }) as unknown as CanvasRenderingContext2D;

    const state = createRenderState();
    state.smoothZoom = zoom;
    state.smoothPlayer = { x: 2, y: 2 };
    const tick = {
      player: { id: "hero", name: "AshHero", archetype: "VANGUARD", level: 24, position: { x: 2, y: 2 }, health: 100, maxHealth: 100, isAlive: true },
      otherPlayers: [{ characterId: "ally-1", name: "AllyOne", archetype: "ARCANIST", level: 12, position: { x: 20, y: 2 }, health: 80, maxHealth: 100, isAlive: true, inCombat: false }],
      monsters: [],
      visualPings: [],
      floatingNumbers: [],
    } as unknown as WorldTickSnapshot;
    const npcs: NpcDto[] = [{ id: "npc-1", name: "Forgemaster", title: "Smith", worldX: 40, worldY: 2, spriteId: "NPC_SMITH", faction: "Hearthfall", areaId: "AR04", role: "Vendor", lines: [] }];
    const w2s = (pt: { x: number; y: number }) => ({ x: pt.x * 10, y: pt.y * 10 });

    renderEntityLayer(ctx, 800, 600, 0.016, 1, tick, state, { ...DEFAULT_GAME_SETTINGS, cameraZoom: zoom }, { x: 0, y: 0 }, 32, 16, {} as Palette, npcs, undefined, w2s);

    const plateRects = rects.filter((r) => r.h === 17);
    expect(plateRects).toHaveLength(3);

    const heroFootY = 20 + FOOT_OFFSET * zoom;
    const heroRingBottom = heroFootY + 20 * zoom * FOOT_ELLIPSE_RY_RATIO;
    const heroPlate = plateRects.find((r) => Math.abs((r.x + r.w / 2) - 20) < 1)!;
    expect(heroPlate.y).toBeCloseTo(namePlateTopY(heroFootY, 20 * zoom, zoom), 4);
    expect(heroPlate.y).toBeGreaterThan(heroRingBottom);

    const allyFootY = 20 + FOOT_OFFSET * zoom;
    const allyRingBottom = allyFootY + 18 * zoom * FOOT_ELLIPSE_RY_RATIO;
    const allyPlate = plateRects.find((r) => Math.abs((r.x + r.w / 2) - 200) < 1)!;
    expect(allyPlate.y).toBeCloseTo(namePlateTopY(allyFootY, 18 * zoom, zoom), 4);
    expect(allyPlate.y).toBeGreaterThan(allyRingBottom);

    const npcFootY = 20 + FOOT_OFFSET * zoom;
    const npcRingBottom = npcFootY + 19 * zoom * FOOT_ELLIPSE_RY_RATIO;
    const npcPlate = plateRects.find((r) => Math.abs((r.x + r.w / 2) - 400) < 1)!;
    expect(npcPlate.y).toBeCloseTo(namePlateTopY(npcFootY, 19 * zoom, zoom), 4);
    expect(npcPlate.y).toBeGreaterThan(npcRingBottom);

    expect(texts.some((t) => t.text === "AshHero Lv.24")).toBe(true);
    expect(texts.some((t) => t.text === "AllyOne Lv.12")).toBe(true);
    expect(texts.some((t) => t.text === "Forgemaster")).toBe(true);
  }
});

import { afterEach, expect, it, vi } from "vitest";
import { createRenderState, pickAt, projectGroundRadius, recordPickBox, refreshHover, spritePickRect, worldToScreen } from "../game/render/isoMath";
import { stackWorldLabels } from "../game/render/worldLabels";
import { observeConnectionAttempt } from "../hooks/connectionAttempt";
import type { MapTerrainSnapshot, WorldTickSnapshot } from "../api/types";
import { renderEntityLayer } from "../game/render/entityLayer";
import { DEFAULT_GAME_SETTINGS } from "../game/gameSettings";
import type { Palette } from "../game/render/terrainLayer";

afterEach(() => vi.unstubAllGlobals());

it("picks upper bodies, misses beside sprites, and never picks absent fog-hidden boxes", () => {
  const state = createRenderState();
  state.pickBoxes.push({ kind: "monster", id: "m", x: 100, y: 50, w: 28, h: 60 });
  expect(pickAt(state, 114, 52)?.id).toBe("m");
  expect(pickAt(state, 145, 100)).toBeNull();
  state.pickBoxes.length = 0;
  expect(pickAt(state, 114, 52)).toBeNull();
});

it("prioritizes loot labels, normalized centre distance, last draw, and combat monsters", () => {
  const state = createRenderState();
  const box = { x: 0, y: 0, w: 40, h: 40 };
  state.pickBoxes.push({ ...box, kind: "monster", id: "m" }, { ...box, kind: "npc", id: "n" });
  expect(pickAt(state, 20, 20)?.id).toBe("n");
  state.pickBoxes[0].inCombat = true;
  expect(pickAt(state, 20, 20)?.id).toBe("m");
  state.pickBoxes.push({ ...box, kind: "loot", id: "l", label: true });
  expect(pickAt(state, 20, 20)?.id).toBe("l");
  state.pickBoxes = [{ ...box, kind: "npc", id: "near" }, { ...box, x: 15, kind: "loot", id: "far" }];
  expect(pickAt(state, 20, 20)?.id).toBe("near");
});

it("caches alpha bounds per image frame, mirrors them, and applies CSS padding/minimum", () => {
  const pixels = new Uint8ClampedArray(100 * 100 * 4);
  for (let y = 10; y < 90; y++) for (let x = 10; x < 40; x++) pixels[(y * 100 + x) * 4 + 3] = 25;
  const read = vi.fn(() => ({ data: pixels }));
  vi.stubGlobal("document", { createElement: () => ({ getContext: () => ({ drawImage() {}, getImageData: read }) }) });
  const img = { width: 100, height: 100 } as HTMLCanvasElement;
  expect(spritePickRect({ img }, { x: 0, y: 0, w: 100, h: 100 }, 1)).toEqual({ x: 6, y: 6, w: 38, h: 88 });
  expect(spritePickRect({ img }, { x: 0, y: 0, w: 100, h: 100 }, -1).x).toBeCloseTo(56);
  expect(read).toHaveBeenCalledTimes(1);
  expect(spritePickRect(null, { x: 10, y: 10, w: 2, h: 2 })).toEqual({ x: -3, y: -3, w: 28, h: 28 });
});

it("projects a metre radius onto every point of the isometric ellipse", () => {
  for (const zoom of [0.7, 1, 1.8]) for (const pitch of [0.4, 0.5, 0.7]) {
    const { rx, ry } = projectGroundRadius(3.6, 32 * zoom, 32 * zoom * pitch);
    const origin = worldToScreen({ x: 0, y: 0 }, { x: 0, y: 0 }, 1920, 1080, zoom, pitch);
    for (let a = 0; a < Math.PI * 2; a += 0.1) {
      const p = worldToScreen({ x: 3.6 * Math.cos(a), y: 3.6 * Math.sin(a) }, { x: 0, y: 0 }, 1920, 1080, zoom, pitch);
      expect(((p.x - origin.x) / rx) ** 2 + ((p.y - origin.y) / ry) ** 2).toBeCloseTo(1);
    }
  }
});

it("stacks labels nearest first with stable ties independent of collection order", () => {
  const labels = [2, 0, 1].map(n => ({ id: String(n), distance: n, x: 10, y: 100, w: 100, h: 20 }));
  const placed = stackWorldLabels(labels);
  expect(placed.find(l => l.id === "0")?.y).toBe(100);
  expect(placed.find(l => l.id === "1")?.y).toBe(77);
  expect(stackWorldLabels([...labels].reverse())).toEqual(placed);
  expect(stackWorldLabels(labels)).toEqual(placed);
  const ties = labels.map(l => ({ ...l, distance: 0 }));
  expect(stackWorldLabels(ties)).toEqual(stackWorldLabels([...ties].reverse()));
  const panned = stackWorldLabels(labels.map(l => ({ ...l, x: l.x + 15, y: l.y - 8 })));
  expect(panned.map(l => l.y + 8)).toEqual(placed.map(l => l.y));
});

it("tracks the opaque sprite rectangle when a loot icon rotates", () => {
  const rect = spritePickRect(null, { x: 0, y: 0, w: 100, h: 20 }, 1, Math.PI / 2);
  expect(rect.x).toBeCloseTo(36);
  expect(rect.y).toBeCloseTo(-44);
  expect(rect.w).toBeCloseTo(28);
  expect(rect.h).toBeCloseTo(108);
});

it("refreshes a stationary pointer as boxes move, notifying only on a target change", () => {
  const state = createRenderState();
  state.pointerScreen = { x: 50, y: 50 };
  state.pickOffset = { x: 10, y: -5 };
  state.onHoverChange = vi.fn();
  recordPickBox(state, { kind: "monster", id: "m" }, { x: 30, y: 45, w: 28, h: 28 });
  expect(state.pickBoxes[0]).toMatchObject({ x: 40, y: 40 });
  refreshHover(state);
  refreshHover(state);
  expect(state.hoveredTargetId).toBe("m");
  expect(state.onHoverChange).toHaveBeenCalledTimes(1);
  state.pickBoxes[0].x += 50;
  refreshHover(state);
  expect(state.hoveredTargetId).toBeNull();
  expect(state.onHoverChange).toHaveBeenCalledTimes(2);
});

it("uses full sprite bounds when pixel reads fail and caches failures per frame", () => {
  const read = vi.fn(() => { throw new Error("unreadable"); });
  vi.stubGlobal("document", { createElement: () => ({ getContext: () => ({ drawImage() {}, getImageData: read }) }) });
  const img = { width: 200, height: 100 } as HTMLCanvasElement;
  const rect = { x: 10, y: 20, w: 100, h: 100 };
  const sprite = { img, src: [0, 0, 100, 100] as [number, number, number, number] };
  expect(spritePickRect(sprite, rect)).toEqual({ x: 6, y: 16, w: 108, h: 108 });
  spritePickRect(sprite, rect);
  spritePickRect({ img, src: [100, 0, 100, 100] }, rect);
  expect(read).toHaveBeenCalledTimes(2);
});

it("omits the sprite, name, HP and picking for monsters in unexplored fog, revealing explored cells", () => {
  vi.stubGlobal("Image", class { src = ""; onload = null; onerror = null; });
  const fillText = vi.fn();
  const arc = vi.fn();
  const ctx = new Proxy({ fillText, arc, measureText: () => ({ width: 70 }) }, {
    get: (target, key) => Reflect.get(target, key) ?? vi.fn(),
  }) as unknown as CanvasRenderingContext2D;
  const state = createRenderState();
  const monster = (id: string, x: number, health = 10) => ({ id, templateId: "test", name: id, kind: "EliteMonster", rarity: "Rare", position: { x, y: 0 }, health, maxHealth: 10, dotCount: 0, aiState: "Idle" });
  const tick = {
    player: { id: "p", name: "Player", level: 1, position: { x: 0, y: 0 }, health: 10, maxHealth: 10, isAlive: true },
    monsters: [monster("near", 5), monster("hidden", 20), monster("dead", 2, 0)],
    visualPings: [], floatingNumbers: [],
  } as unknown as WorldTickSnapshot;
  const terrain = { areaId: "AR01", width: 64, height: 64, originX: 0, originY: 0 } as MapTerrainSnapshot;
  const render = () => renderEntityLayer(ctx, 500, 400, 0.016, 1, tick, state, DEFAULT_GAME_SETTINGS, { x: 0, y: 0 }, 32, 16, {} as Palette, [], undefined, pt => ({ x: 100 + pt.x * 10, y: 150 + pt.y * 10 }), terrain);
  render();
  expect(state.pickBoxes.map(b => b.id)).toEqual(["near"]);
  expect(fillText.mock.calls.some(c => c[0] === "hidden")).toBe(false);
  expect(arc.mock.calls.some(c => c[0] === 300)).toBe(false);
  const bits = new Uint8Array(512);
  bits[20 >> 3] |= 1 << (20 & 7);
  tick.exploredBase64 = btoa(String.fromCharCode(...bits));
  state.pickBoxes.length = 0;
  render();
  expect(state.pickBoxes.map(b => b.id)).toEqual(["near", "hidden"]);
  expect(fillText.mock.calls.some(c => c[0] === "hidden")).toBe(true);
});

it("suppresses self-aborted connection failures and still reports real failures", async () => {
  const report = vi.fn();
  let reject!: (reason: Error) => void;
  const pending = new Promise<void>((_, no) => { reject = no; });
  const attempt = observeConnectionAttempt(pending, report);
  attempt.abort();
  reject(new Error("connection was stopped during negotiation"));
  await attempt.settled;
  expect(report).not.toHaveBeenCalled();
  await observeConnectionAttempt(Promise.reject(new Error("offline")), report).settled;
  expect(report).toHaveBeenCalledTimes(1);
});

import type { MapTerrainSnapshot, Vec2Dto, WorldTickSnapshot } from "../../api/types";
import { SkillVfxSystem } from "../skillVfx";
import { EntityAnimator } from "./entityAnimator";
import { LootFx } from "./lootFx";
import { MotionFx } from "./motionFx";
import type { SpriteSource } from "./entityAnimator";
import type { WorldLabel } from "./worldLabels";

export const ISO_HALF_W = 32;
export const ISO_HALF_H = 16;
export const CAMERA_LOOK_AHEAD_METERS = 0.9;
const MAX_CAMERA_KICK_PX = 14;

export function isReducedMotionPreferred(): boolean {
  if (typeof window === "undefined" || typeof window.matchMedia !== "function") return false;
  try {
    return window.matchMedia("(prefers-reduced-motion: reduce)").matches;
  } catch {
    return false;
  }
}

export interface ScreenRect {
  x: number;
  y: number;
  w: number;
  h: number;
}

export interface PickBox extends ScreenRect {
  kind: "monster" | "npc" | "interactive" | "portal" | "loot";
  id: string;
  label?: boolean;
  inCombat?: boolean;
}

export function projectGroundRadius(radiusMeters: number, halfW = ISO_HALF_W, halfH = ISO_HALF_H) {
  return { rx: radiusMeters * Math.SQRT2 * halfW, ry: radiusMeters * Math.SQRT2 * halfH };
}

/** Longer than a snapshot gap so motion never stalls between ticks, short enough to hide a missed MoveTo. */
const MAX_PLAYER_LEAD_SECONDS = 0.15;

/**
 * Extrapolates the server position toward the authoritative move target at the server's move speed,
 * so changing direction never pulls the rendered hero backward or sideways.
 */
export function predictPlayerPosition(
  serverPos: Vec2Dto,
  moveTarget: Vec2Dto | null | undefined,
  moveSpeedMeters: number,
  secondsSinceTick: number
): Vec2Dto {
  if (!moveTarget) return serverPos;
  const dx = moveTarget.x - serverPos.x;
  const dy = moveTarget.y - serverPos.y;
  const dist = Math.hypot(dx, dy);
  if (dist < 1e-4) return serverPos;
  const lead = Math.min(dist, moveSpeedMeters * Math.min(MAX_PLAYER_LEAD_SECONDS, Math.max(0, secondsSinceTick)));
  return { x: serverPos.x + (dx / dist) * lead, y: serverPos.y + (dy / dist) * lead };
}

export interface RenderState {
  decodedTiles: Uint8Array | null;
  lastSeed: number;
  smoothPlayer: Vec2Dto | null;
  smoothCamera: Vec2Dto | null;
  lookAhead: Vec2Dto;
  lookAheadVel: Vec2Dto;
  kickX: number;
  kickY: number;
  kickVelX: number;
  kickVelY: number;
  kickActiveTimer: number;
  moveMarkerPos: Vec2Dto | null;
  moveMarkerAge: number;
  lastMoveTarget: Vec2Dto | null;
  lastMarkerElapsed: number | null;
  lastPlayerHealth: number | null;
  lastTickRef: object | null;
  lastTickTimeMs: number;
  smoothMonsters: Map<string, Vec2Dto>;
  smoothOthers: Map<string, Vec2Dto>;
  aliveMonsterIds: Set<string>;
  aliveOtherIds: Set<string>;
  smoothZoom: number | null;
  motes: Array<{ x: number; y: number }>;
  hoverWorld: Vec2Dto | null;
  pointerScreen: Vec2Dto | null;
  altHeld: boolean;
  hoveredRangeMeters: number | null;
  shakeTimer: number;
  lastCritCount: number;
  pickBoxes: PickBox[];
  pickOffset: Vec2Dto;
  hoveredPick: PickBox | null;
  onHoverChange?: (pick: PickBox | null) => void;
  worldLabels: WorldLabel[];
  hoveredTargetId: string | null;
  selectedTargetId: string | null;
  vfx: SkillVfxSystem;
  anim: EntityAnimator;
  motionFx: MotionFx;
  lootFx: LootFx;
  brokenBreakableIds: Set<string>;
  seenUnbrokenBreakableIds: Set<string>;
  debrisParticles: Array<{ x: number; y: number; vx: number; vy: number; life: number; maxLife: number; color: string; size: number }>;
}

export function createRenderState(): RenderState {
  const motes: Array<{ x: number; y: number }> = [];
  for (let i = 0; i < 48; i++) {
    motes.push({ x: Math.random() * 1920, y: Math.random() * 1080 });
  }
  return {
    decodedTiles: null,
    lastSeed: -1,
    smoothPlayer: null,
    smoothCamera: null,
    lookAhead: { x: 0, y: 0 },
    lookAheadVel: { x: 0, y: 0 },
    kickX: 0,
    kickY: 0,
    kickVelX: 0,
    kickVelY: 0,
    kickActiveTimer: 0,
    moveMarkerPos: null,
    moveMarkerAge: 1,
    lastMoveTarget: null,
    lastMarkerElapsed: null,
    lastPlayerHealth: null,
    lastTickRef: null,
    lastTickTimeMs: 0,
    smoothMonsters: new Map(),
    smoothOthers: new Map(),
    aliveMonsterIds: new Set(),
    aliveOtherIds: new Set(),
    smoothZoom: null,
    motes,
    hoverWorld: null,
    pointerScreen: null,
    altHeld: false,
    hoveredRangeMeters: null,
    shakeTimer: 0,
    lastCritCount: 0,
    pickBoxes: [],
    pickOffset: { x: 0, y: 0 },
    hoveredPick: null,
    worldLabels: [],
    hoveredTargetId: null,
    selectedTargetId: null,
    vfx: new SkillVfxSystem(),
    anim: new EntityAnimator(),
    motionFx: new MotionFx(),
    lootFx: new LootFx(),
    brokenBreakableIds: new Set(),
    seenUnbrokenBreakableIds: new Set(),
    debrisParticles: [],
  };
}

export function decodeBase64Bytes(b64: string): Uint8Array {
  if (!b64) return new Uint8Array(0);
  const bin = atob(b64);
  const out = new Uint8Array(bin.length);
  for (let i = 0; i < bin.length; i++) out[i] = bin.charCodeAt(i);
  return out;
}

export function getCameraCenter(state: RenderState, tick: WorldTickSnapshot | null): Vec2Dto {
  return state.smoothCamera ?? state.smoothPlayer ?? tick?.player.position ?? { x: 0, y: 0 };
}

/** Critically damped spring for camera run look-ahead: zero overshoot, cleanly returns to zero at rest. */
export function stepCameraLookAhead(
  state: Pick<RenderState, "lookAhead" | "lookAheadVel">,
  targetX: number,
  targetY: number,
  dt: number,
  omega = 6.5,
  disabled = false
): void {
  if (disabled) {
    state.lookAhead.x = 0;
    state.lookAhead.y = 0;
    state.lookAheadVel.x = 0;
    state.lookAheadVel.y = 0;
    return;
  }
  const h = Math.min(0.1, Math.max(0, dt));
  if (h <= 0) return;
  const exp = Math.exp(-omega * h);
  const dx = state.lookAhead.x - targetX;
  const tx = (state.lookAheadVel.x + omega * dx) * h;
  state.lookAhead.x = targetX + (dx + tx) * exp;
  state.lookAheadVel.x = (state.lookAheadVel.x - omega * tx) * exp;

  const dy = state.lookAhead.y - targetY;
  const ty = (state.lookAheadVel.y + omega * dy) * h;
  state.lookAhead.y = targetY + (dy + ty) * exp;
  state.lookAheadVel.y = (state.lookAheadVel.y - omega * ty) * exp;

  if (
    targetX === 0 &&
    targetY === 0 &&
    Math.hypot(state.lookAhead.x, state.lookAhead.y) < 1e-4 &&
    Math.hypot(state.lookAheadVel.x, state.lookAheadVel.y) < 1e-3
  ) {
    state.lookAhead.x = 0;
    state.lookAhead.y = 0;
    state.lookAheadVel.x = 0;
    state.lookAheadVel.y = 0;
  }
}

/** Applies a directional screen-space camera punch along (dirX, dirY), clamped to MAX_CAMERA_KICK_PX. */
export function addCameraKick(
  state: Pick<RenderState, "kickX" | "kickY" | "kickVelX" | "kickVelY" | "kickActiveTimer">,
  dirX: number,
  dirY: number,
  magnitudePx: number
): void {
  if (!(magnitudePx > 0)) return;
  const len = Math.hypot(dirX, dirY);
  const nx = len > 1e-4 ? dirX / len : 1;
  const ny = len > 1e-4 ? dirY / len : 0;
  state.kickX += nx * magnitudePx;
  state.kickY += ny * magnitudePx;
  const cur = Math.hypot(state.kickX, state.kickY);
  if (cur > MAX_CAMERA_KICK_PX) {
    const s = MAX_CAMERA_KICK_PX / cur;
    state.kickX *= s;
    state.kickY *= s;
  }
  state.kickVelX = nx * magnitudePx * 2.5;
  state.kickVelY = ny * magnitudePx * 2.5;
  state.kickActiveTimer = 0.24;
}

/** Critically damped settle for directional camera kick back to (0, 0). */
export function stepCameraKick(
  state: Pick<RenderState, "kickX" | "kickY" | "kickVelX" | "kickVelY" | "kickActiveTimer">,
  dt: number
): void {
  const h = Math.min(0.1, Math.max(0, dt));
  if (h <= 0) return;
  if (state.kickActiveTimer > 0) state.kickActiveTimer = Math.max(0, state.kickActiveTimer - h);
  if (state.kickX === 0 && state.kickY === 0 && state.kickVelX === 0 && state.kickVelY === 0) return;
  const omega = 22;
  const exp = Math.exp(-omega * h);
  const tx = (state.kickVelX + omega * state.kickX) * h;
  state.kickX = (state.kickX + tx) * exp;
  state.kickVelX = (state.kickVelX - omega * tx) * exp;
  const ty = (state.kickVelY + omega * state.kickY) * h;
  state.kickY = (state.kickY + ty) * exp;
  state.kickVelY = (state.kickVelY - omega * ty) * exp;
  if (Math.hypot(state.kickX, state.kickY) < 0.05 && Math.hypot(state.kickVelX, state.kickVelY) < 0.2) {
    state.kickX = 0;
    state.kickY = 0;
    state.kickVelX = 0;
    state.kickVelY = 0;
  }
}

export function worldToScreen(
  world: Vec2Dto,
  cam: Vec2Dto,
  width: number,
  height: number,
  zoom = 1.0,
  pitch = 0.5
): Vec2Dto {
  const halfW = ISO_HALF_W * zoom;
  const halfH = halfW * pitch;
  const dx = world.x - cam.x;
  const dy = world.y - cam.y;
  return {
    x: width * 0.5 + (dx - dy) * halfW,
    y: height * 0.48 + (dx + dy) * halfH,
  };
}

export function screenToWorld(
  sx: number,
  sy: number,
  cam: Vec2Dto,
  width: number,
  height: number,
  zoom = 1.0,
  pitch = 0.5
): Vec2Dto {
  const halfW = ISO_HALF_W * zoom;
  const halfH = halfW * pitch;
  const rx = (sx - width * 0.5) / halfW;
  const ry = (sy - height * 0.48) / halfH;
  return {
    x: cam.x + 0.5 * (rx + ry),
    y: cam.y + 0.5 * (ry - rx),
  };
}

export function tileAt(terrain: MapTerrainSnapshot, tiles: Uint8Array | null, wx: number, wy: number): number {
  if (!tiles || terrain.width <= 0 || terrain.height <= 0) return 1;
  const gx = Math.floor(wx) - terrain.originX;
  const gy = Math.floor(wy) - terrain.originY;
  if (gx < 0 || gy < 0 || gx >= terrain.width || gy >= terrain.height) return 0;
  return tiles[gy * terrain.width + gx];
}

export function drawDiamond(
  ctx: CanvasRenderingContext2D,
  p0: Vec2Dto,
  p1: Vec2Dto,
  p2: Vec2Dto,
  p3: Vec2Dto,
  fill: string,
  stroke?: string
): void {
  ctx.beginPath();
  ctx.moveTo(p0.x, p0.y);
  ctx.lineTo(p1.x, p1.y);
  ctx.lineTo(p2.x, p2.y);
  ctx.lineTo(p3.x, p3.y);
  ctx.closePath();
  ctx.fillStyle = fill;
  ctx.fill();
  if (stroke) {
    ctx.strokeStyle = stroke;
    ctx.lineWidth = 1;
    ctx.stroke();
  }
}

/** The only pointer hit test; boxes are in CSS screen coordinates, in draw order. */
export function pickAt(state: Pick<RenderState, "pickBoxes">, sx: number, sy: number): PickBox | null {
  let topLootLabel: PickBox | null = null;
  let topOtherLabel: PickBox | null = null;
  let combat = false;
  const pickBoxes = state.pickBoxes;
  for (let i = 0; i < pickBoxes.length; i++) {
    const b = pickBoxes[i];
    if (sx < b.x || sx > b.x + b.w || sy < b.y || sy > b.y + b.h) continue;
    if (b.label) {
      if (b.kind === "loot") topLootLabel = b;
      else topOtherLabel = b;
    }
    if (b.kind === "monster" && b.inCombat) combat = true;
  }
  if (topLootLabel) return topLootLabel;
  let best: PickBox | null = null;
  let score = Infinity;
  for (let i = 0; i < pickBoxes.length; i++) {
    const b = pickBoxes[i];
    if (b.label) continue;
    if (sx < b.x || sx > b.x + b.w || sy < b.y || sy > b.y + b.h) continue;
    if (combat && (b.kind === "npc" || b.kind === "interactive")) continue;
    const d = ((sx - b.x - b.w / 2) / b.w) ** 2 + ((sy - b.y - b.h / 2) / b.h) ** 2;
    if (d <= score) { score = d; best = b; }
  }
  if (best) return best;
  if (combat && topOtherLabel && (topOtherLabel.kind === "npc" || topOtherLabel.kind === "interactive")) return null;
  return topOtherLabel;
}

export function refreshHover(state: RenderState): void {
  const next = state.pointerScreen ? pickAt(state, state.pointerScreen.x, state.pointerScreen.y) : null;
  const changed = next?.kind !== state.hoveredPick?.kind || next?.id !== state.hoveredPick?.id;
  state.hoveredPick = next;
  state.hoveredTargetId = next?.kind === "monster" ? next.id : null;
  if (changed) state.onHoverChange?.(next);
}

export function paddedPickRect(rect: ScreenRect): ScreenRect {
  const w = Math.max(28, rect.w + 8);
  const h = Math.max(28, rect.h + 8);
  return { x: rect.x + (rect.w - w) / 2, y: rect.y + (rect.h - h) / 2, w, h };
}

const opaqueBounds = new WeakMap<object, Map<string, ScreenRect>>();

/** Normalized opaque bounds cached per image and source frame, including read failures. */
function imageBounds(sprite: SpriteSource): ScreenRect {
  let frames = opaqueBounds.get(sprite.img);
  if (!frames) { frames = new Map(); opaqueBounds.set(sprite.img, frames); }
  const img = sprite.img as HTMLImageElement;
  const [sx, sy, sw, sh] = sprite.src ?? [0, 0, img.naturalWidth || img.width, img.naturalHeight || img.height];
  const key = `${sx},${sy},${sw},${sh}`;
  const cached = frames.get(key);
  if (cached) return cached;
  let bounds = { x: 0, y: 0, w: 1, h: 1 };
  try {
    const canvas = document.createElement("canvas");
    canvas.width = sw; canvas.height = sh;
    const ctx = canvas.getContext("2d", { willReadFrequently: true });
    if (ctx && sw > 0 && sh > 0) {
      ctx.drawImage(sprite.img, sx, sy, sw, sh, 0, 0, sw, sh);
      const data = ctx.getImageData(0, 0, sw, sh).data;
      let left = sw, top = sh, right = -1, bottom = -1;
      for (let y = 0; y < sh; y++) for (let x = 0; x < sw; x++) {
        if (data[(y * sw + x) * 4 + 3] <= 24) continue;
        left = Math.min(left, x); right = Math.max(right, x);
        top = Math.min(top, y); bottom = Math.max(bottom, y);
      }
      if (right >= left) bounds = { x: left / sw, y: top / sh, w: (right - left + 1) / sw, h: (bottom - top + 1) / sh };
    }
  } catch { /* Cross-origin/unavailable pixels use the full drawn rectangle. */ }
  frames.set(key, bounds);
  return bounds;
}

export function spritePickRect(sprite: SpriteSource | null, rect: ScreenRect, facing = 1, rotation = 0): ScreenRect {
  const b = sprite ? imageBounds(sprite) : { x: 0, y: 0, w: 1, h: 1 };
  const tight = { x: rect.x + (facing < 0 ? 1 - b.x - b.w : b.x) * rect.w, y: rect.y + b.y * rect.h, w: b.w * rect.w, h: b.h * rect.h };
  if (!rotation) return paddedPickRect(tight);
  const cx = rect.x + rect.w / 2, cy = rect.y + rect.h / 2;
  const c = Math.cos(rotation), s = Math.sin(rotation);
  const corners = [[tight.x, tight.y], [tight.x + tight.w, tight.y], [tight.x, tight.y + tight.h], [tight.x + tight.w, tight.y + tight.h]];
  const xs = corners.map(([x, y]) => cx + (x - cx) * c - (y - cy) * s);
  const ys = corners.map(([x, y]) => cy + (x - cx) * s + (y - cy) * c);
  return paddedPickRect({ x: Math.min(...xs), y: Math.min(...ys), w: Math.max(...xs) - Math.min(...xs), h: Math.max(...ys) - Math.min(...ys) });
}

export function recordPickBox(state: RenderState, target: Omit<PickBox, keyof ScreenRect>, rect: ScreenRect): void {
  state.pickBoxes.push({ ...target, ...rect, x: rect.x + state.pickOffset.x, y: rect.y + state.pickOffset.y });
}

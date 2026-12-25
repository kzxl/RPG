import type { MapTerrainSnapshot, MonsterTickDto, NpcDto, Vec2Dto, WorldTickSnapshot } from "../../api/types";
import { SkillVfxSystem } from "../skillVfx";
import { EntityAnimator } from "./entityAnimator";
import { LootFx } from "./lootFx";
import { MotionFx } from "./motionFx";

export const ISO_HALF_W = 32;
export const ISO_HALF_H = 16;

export interface ScreenRect {
  x: number;
  y: number;
  w: number;
  h: number;
}

export interface LootHitbox extends ScreenRect {
  itemInstanceId: string;
}

export interface InteractiveHitbox extends ScreenRect {
  id: string;
  kind: string;
  displayName: string;
  cx: number;
  cy: number;
  labelRect?: ScreenRect;
}

export interface NpcHitbox extends ScreenRect {
  id: string;
  cx: number;
  cy: number;
}

export type PointerFocusKind = "loot" | "npc" | "interactive" | "portal" | "monster" | "none";

export interface PointerFocusResult {
  kind: PointerFocusKind;
  loot: LootHitbox | null;
  npc: NpcDto | null;
  interactive: InteractiveHitbox | null;
  monster: MonsterTickDto | null;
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
  lootHitboxes: LootHitbox[];
  npcHitboxes: NpcHitbox[];
  interactiveHitboxes: InteractiveHitbox[];
  exitPortalHitbox: ScreenRect | null;
  hoveredLootId: string | null;
  hoveredNpcId: string | null;
  hoveredInteractiveId: string | null;
  hoveredPortal: boolean;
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
    lootHitboxes: [],
    npcHitboxes: [],
    interactiveHitboxes: [],
    exitPortalHitbox: null,
    hoveredLootId: null,
    hoveredNpcId: null,
    hoveredInteractiveId: null,
    hoveredPortal: false,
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

export function findNpcAtWorld(world: Vec2Dto, npcs: readonly NpcDto[], radius = 1.65): NpcDto | null {
  let best: NpcDto | null = null;
  let bestDist = radius;
  for (const npc of npcs) {
    const dist = Math.hypot(world.x - npc.worldX, world.y - npc.worldY);
    if (dist <= bestDist) {
      bestDist = dist;
      best = npc;
    }
  }
  return best;
}

export function findMonsterAtWorld(
  world: Vec2Dto,
  monsters: readonly MonsterTickDto[],
  smoothMonsters?: Map<string, Vec2Dto>
): MonsterTickDto | null {
  let best: MonsterTickDto | null = null;
  let bestDist = Infinity;
  for (const m of monsters) {
    if (m.health <= 0) continue;
    const pos = smoothMonsters?.get(m.id) ?? m.position;
    const radius = m.kind === "Boss" ? 1.8 : m.kind === "EliteMonster" ? 1.35 : 1.05;
    const dist = Math.hypot(world.x - pos.x, world.y - pos.y);
    if (dist <= radius && dist < bestDist) {
      bestDist = dist;
      best = m;
    }
  }
  return best;
}

export function hitTestRect(pt: Vec2Dto | null, rect: ScreenRect | null): boolean {
  if (!pt || !rect) return false;
  return pt.x >= rect.x && pt.x <= rect.x + rect.w && pt.y >= rect.y && pt.y <= rect.y + rect.h;
}

export function findLootHitboxAtScreen(sx: number, sy: number, hitboxes: readonly LootHitbox[]): LootHitbox | null {
  for (let i = hitboxes.length - 1; i >= 0; i--) {
    const box = hitboxes[i];
    if (sx >= box.x && sx <= box.x + box.w && sy >= box.y && sy <= box.y + box.h) {
      return box;
    }
  }
  return null;
}

export function findInteractiveHitboxAtScreen(
  sx: number,
  sy: number,
  hitboxes: readonly InteractiveHitbox[]
): InteractiveHitbox | null {
  let best: InteractiveHitbox | null = null;
  let bestIsBody = false;
  let bestDistSq = Infinity;
  let bestIndex = -1;
  for (let i = hitboxes.length - 1; i >= 0; i--) {
    const box = hitboxes[i];
    const inBody = sx >= box.x && sx <= box.x + box.w && sy >= box.y && sy <= box.y + box.h;
    const lr = box.labelRect;
    const inLabel = lr ? sx >= lr.x && sx <= lr.x + lr.w && sy >= lr.y && sy <= lr.y + lr.h : false;
    if (!inBody && !inLabel) continue;

    const dx = sx - box.cx;
    const dy = sy - box.cy;
    const distSq = dx * dx + dy * dy;
    const better =
      !best ||
      (inBody && !bestIsBody) ||
      (inBody === bestIsBody && (distSq < bestDistSq - 1e-4 || (Math.abs(distSq - bestDistSq) <= 1e-4 && i > bestIndex)));
    if (better) {
      best = box;
      bestIsBody = inBody;
      bestDistSq = distSq;
      bestIndex = i;
    }
  }
  return best;
}

export function findNpcHitboxAtScreen(
  sx: number,
  sy: number,
  hitboxes: readonly NpcHitbox[]
): NpcHitbox | null {
  let best: NpcHitbox | null = null;
  let bestDistSq = Infinity;
  let bestIndex = -1;
  for (let i = hitboxes.length - 1; i >= 0; i--) {
    const box = hitboxes[i];
    if (sx < box.x || sx > box.x + box.w || sy < box.y || sy > box.y + box.h) continue;
    const dx = sx - box.cx;
    const dy = sy - box.cy;
    const distSq = dx * dx + dy * dy;
    if (!best || distSq < bestDistSq - 1e-4 || (Math.abs(distSq - bestDistSq) <= 1e-4 && i > bestIndex)) {
      best = box;
      bestDistSq = distSq;
      bestIndex = i;
    }
  }
  return best;
}

export function resolvePointerFocus(
  pointerScreen: Vec2Dto | null,
  hoverWorld: Vec2Dto | null,
  state: Pick<RenderState, "lootHitboxes" | "npcHitboxes" | "interactiveHitboxes" | "exitPortalHitbox" | "smoothMonsters">,
  npcs: readonly NpcDto[],
  monsters: readonly MonsterTickDto[]
): PointerFocusResult {
  if (pointerScreen) {
    const loot = findLootHitboxAtScreen(pointerScreen.x, pointerScreen.y, state.lootHitboxes);
    if (loot) {
      return { kind: "loot", loot, npc: null, interactive: null, monster: null };
    }

    if (state.npcHitboxes.length > 0) {
      const npcHit = findNpcHitboxAtScreen(pointerScreen.x, pointerScreen.y, state.npcHitboxes);
      if (npcHit) {
        const npc = npcs.find((n) => n.id === npcHit.id) ?? null;
        if (npc) {
          return { kind: "npc", loot: null, npc, interactive: null, monster: null };
        }
      }
    } else if (hoverWorld && npcs.length > 0) {
      const npc = findNpcAtWorld(hoverWorld, npcs, 1.05);
      if (npc) {
        return { kind: "npc", loot: null, npc, interactive: null, monster: null };
      }
    }

    const interactive = findInteractiveHitboxAtScreen(pointerScreen.x, pointerScreen.y, state.interactiveHitboxes);
    if (interactive) {
      return { kind: "interactive", loot: null, npc: null, interactive, monster: null };
    }

    if (hitTestRect(pointerScreen, state.exitPortalHitbox)) {
      return { kind: "portal", loot: null, npc: null, interactive: null, monster: null };
    }
  }

  if (hoverWorld) {
    const monster = findMonsterAtWorld(hoverWorld, monsters, state.smoothMonsters);
    if (monster) {
      return { kind: "monster", loot: null, npc: null, interactive: null, monster };
    }
  }

  return { kind: "none", loot: null, npc: null, interactive: null, monster: null };
}

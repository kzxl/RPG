import type { ActiveHazardDto, MapTerrainSnapshot, MonsterTickDto, NpcDto, TelegraphShapeKind, Vec2Dto, WorldTickSnapshot } from "../../api/types";
import {
  getCombatantImage,
  getEntitySheetImage,
  getHeroSheetImage,
  getHeroSpriteImage,
  getMipmappedSprite,
  getNpcSpriteImage,
  getPropImage,
  getTilesetImage,
} from "../assetLoader";
import { resolveSpriteFrame } from "./spriteAnimationController";
import { getSheetEntry } from "./spriteSheetRegistry";
import { playFootstep } from "../gameAudio";
import type { GameSettings } from "../gameSettings";
import { computePose, deathPose, drawPosedSprite, pendingImpacts, shadowScale, type Pose, type SpriteSource } from "./entityAnimator";
import { ISO_HALF_H, ISO_HALF_W, resolvePointerFocus, type RenderState } from "./isoMath";
import { drawForegroundWallTile, resolveInteractivePropId, type Palette } from "./terrainLayer";
import { drawDirectionalShadow, resolveBiomeProfile } from "./biomeVisuals";
import { CANVAS_FONTS, OCCLUSION_XRAY_TOKENS, getCanvasTheme } from "./themeTokens";
import { drawBreakable, drawSingleProp } from "./propLayer";

const MAX_FLOATING_NUMBERS = 30;
const PLAYER_ATTACK_SECONDS = 0.34;
const DUST_RGB = "196,182,158";

/** Renders diegetic world-space status overlays (Frozen, Stunned, Burn, Poison, Bleed, Shock, Boss Transition). */
function drawEntityStatusOverlays(
  ctx: CanvasRenderingContext2D,
  x: number,
  footY: number,
  size: number,
  elapsed: number,
  zoom: number,
  flags: {
    isFrozen?: boolean;
    isStunned?: boolean;
    activeStatuses?: readonly (string | { name?: string; statusId?: string; damageType?: string })[] | null;
    bossChoreographyState?: string | null;
  },
): void {
  const names = (flags.activeStatuses ?? []).map((s) =>
    typeof s === "string" ? s : `${s.name ?? ""} ${s.statusId ?? ""} ${s.damageType ?? ""}`,
  );
  const hasMatch = (re: RegExp) => names.some((s) => re.test(s));
  const frozen = Boolean(flags.isFrozen) || hasMatch(/freeze|frozen|chill|frost/i);
  const stunned = Boolean(flags.isStunned) || hasMatch(/stun/i);
  const burning = hasMatch(/burn|ignite/i);
  const poisoned = hasMatch(/poison|acid|venom/i);
  const bleeding = hasMatch(/bleed/i);
  const shocked = hasMatch(/shock|lightning/i);
  const transitioning = flags.bossChoreographyState === "TransitionChannel";

  if (!frozen && !stunned && !burning && !poisoned && !bleeding && !shocked && !transitioning) return;

  ctx.save();
  const bodyY = footY - size * 0.45;
  const rx = size * 0.36;

  if (transitioning) {
    const pulse = 1 + Math.sin(elapsed * 9) * 0.08;
    ctx.strokeStyle = "#d9a9ff";
    ctx.lineWidth = Math.max(1.5, 2.5 * zoom);
    ctx.globalAlpha = 0.72 + Math.sin(elapsed * 12) * 0.2;
    ctx.beginPath();
    ctx.ellipse(x, footY - 2 * zoom, size * 0.62 * pulse, size * 0.3 * pulse, 0, 0, Math.PI * 2);
    ctx.stroke();
  }

  if (frozen) {
    ctx.fillStyle = "rgba(120, 224, 255, 0.26)";
    ctx.strokeStyle = "rgba(186, 242, 255, 0.9)";
    ctx.lineWidth = Math.max(1, 1.5 * zoom);
    ctx.globalAlpha = 0.85;
    ctx.beginPath();
    ctx.moveTo(x - rx * 0.95, footY);
    ctx.lineTo(x - rx * 1.15, bodyY + size * 0.08);
    ctx.lineTo(x - rx * 0.35, bodyY - size * 0.42);
    ctx.lineTo(x + rx * 0.45, bodyY - size * 0.38);
    ctx.lineTo(x + rx * 1.12, bodyY + size * 0.1);
    ctx.lineTo(x + rx * 0.9, footY);
    ctx.closePath();
    ctx.fill();
    ctx.stroke();
  }

  if (burning) {
    for (let i = 0; i < 4; i++) {
      const t = (elapsed * 1.9 + i * 0.27) % 1;
      const fx = x + Math.sin(elapsed * 6 + i * 2.1) * rx * 0.7;
      const fy = footY - size * (0.12 + t * 0.75);
      ctx.globalAlpha = (1 - t) * 0.9;
      ctx.fillStyle = i % 2 === 0 ? "#ff7b29" : "#ffd269";
      ctx.beginPath();
      ctx.arc(fx, fy, Math.max(1.5, (4.2 - t * 2.5) * zoom), 0, Math.PI * 2);
      ctx.fill();
    }
  }

  if (poisoned) {
    for (let i = 0; i < 3; i++) {
      const t = (elapsed * 1.1 + i * 0.33) % 1;
      const px = x + Math.cos(elapsed * 2.4 + i * 2.2) * rx * 0.65;
      const py = footY - size * (0.15 + t * 0.65);
      ctx.globalAlpha = (1 - t) * 0.8;
      ctx.strokeStyle = "#4ade80";
      ctx.lineWidth = Math.max(1, 1.3 * zoom);
      ctx.beginPath();
      ctx.arc(px, py, Math.max(1.6, (3.2 + t * 1.8) * zoom), 0, Math.PI * 2);
      ctx.stroke();
    }
  }

  if (bleeding) {
    ctx.fillStyle = "#dc2626";
    for (let i = 0; i < 3; i++) {
      const t = (elapsed * 2.3 + i * 0.34) % 1;
      const bx = x + (i - 1) * rx * 0.55;
      const by = bodyY + t * size * 0.48;
      ctx.globalAlpha = (1 - t) * 0.92;
      ctx.beginPath();
      ctx.ellipse(bx, by, Math.max(1.2, 2.2 * zoom), Math.max(1.8, 3.6 * zoom), 0, 0, Math.PI * 2);
      ctx.fill();
    }
  }

  if (shocked) {
    ctx.strokeStyle = "#7dd3fc";
    ctx.lineWidth = Math.max(1, 1.6 * zoom);
    ctx.globalAlpha = 0.7 + Math.sin(elapsed * 32) * 0.25;
    for (let i = 0; i < 2; i++) {
      const ang = elapsed * 9 + i * Math.PI;
      const sx = x + Math.cos(ang) * rx * 0.85;
      const sy = bodyY + Math.sin(ang) * size * 0.22;
      ctx.beginPath();
      ctx.moveTo(sx - 4 * zoom, sy - 5 * zoom);
      ctx.lineTo(sx + 2 * zoom, sy);
      ctx.lineTo(sx - 2 * zoom, sy + 5 * zoom);
      ctx.stroke();
    }
  }

  if (stunned) {
    const orbitY = footY - size * 0.95;
    ctx.fillStyle = "#f2c464";
    ctx.globalAlpha = 0.95;
    for (let i = 0; i < 3; i++) {
      const a = elapsed * 5.2 + (i * Math.PI * 2) / 3;
      const ox = x + Math.cos(a) * rx * 0.68;
      const oy = orbitY + Math.sin(a) * 4.5 * zoom;
      const sr = Math.max(1.8, 3.2 * zoom);
      ctx.beginPath();
      ctx.moveTo(ox, oy - sr);
      ctx.lineTo(ox + sr * 0.45, oy - sr * 0.35);
      ctx.lineTo(ox + sr, oy);
      ctx.lineTo(ox + sr * 0.45, oy + sr * 0.35);
      ctx.lineTo(ox, oy + sr);
      ctx.lineTo(ox - sr * 0.45, oy + sr * 0.35);
      ctx.lineTo(ox - sr, oy);
      ctx.lineTo(ox - sr * 0.45, oy - sr * 0.35);
      ctx.closePath();
      ctx.fill();
    }
  }

  ctx.restore();
}

type DrawKind = "wall" | "prop" | "breakable" | "interactive" | "monster" | "other" | "npc" | "player";

interface DrawSlot {
  kind: DrawKind;
  depth: number;
  index: number;
  screenX: number;
  screenY: number;
}

const drawSlotPool: DrawSlot[] = [];
const activeDrawQueue: DrawSlot[] = [];
const scratchScreen: Vec2Dto = { x: 0, y: 0 };
const floatingNumberFonts = new Map<string, string>();

type OverlayKind = "interactive" | "monster" | "other" | "npc" | "player";

/** In-world UI (HP bars, names, cast bars, markers) deferred until after sprites + VFX so nothing occludes it. */
interface OverlaySlot {
  kind: OverlayKind;
  index: number;
  x: number;
  y: number;
  r: number;
  flag: boolean;
}

const overlayPool: OverlaySlot[] = [];
let overlayCount = 0;

/** Per-frame context captured by renderEntityLayer for the (possibly deferred) World-UI flush. */
const deferredUi = {
  npcs: [] as readonly NpcDto[],
  npcQuestMarkers: undefined as Readonly<Record<string, string>> | undefined,
  zoom: 1,
  elapsed: 0,
  pending: false,
};

/** Player occlusion x-ray: set when a foreground prop or adjacent south/east wall hides the hero. */
const xray = {
  occluded: false,
  hasSprite: false,
  sprite: null as SpriteSource | null,
  footX: 0,
  footY: 0,
  w: 0,
  h: 0,
  facing: 1,
  pose: null as Pose | null,
  x: 0,
  y: 0,
};

const silhouetteCache = new Map<string, HTMLCanvasElement>();
const silhouetteImageIds = new WeakMap<object, number>();
let nextSilhouetteImageId = 1;
const SILHOUETTE_CACHE_LIMIT = 64;

function getSilhouette(sprite: SpriteSource): HTMLCanvasElement | null {
  if (typeof document === "undefined") return null;
  const img = sprite.img as unknown as object;
  let id = silhouetteImageIds.get(img);
  if (id === undefined) { id = nextSilhouetteImageId++; silhouetteImageIds.set(img, id); }
  const [sx, sy, sw, sh] = sprite.src ?? [
    0,
    0,
    (sprite.img as HTMLImageElement).naturalWidth || (sprite.img as HTMLCanvasElement).width,
    (sprite.img as HTMLImageElement).naturalHeight || (sprite.img as HTMLCanvasElement).height,
  ];
  if (!(sw > 0 && sh > 0)) return null;
  const key = `${id}:${sx},${sy},${sw},${sh}`;
  const cached = silhouetteCache.get(key);
  if (cached) return cached;
  const canvas = document.createElement("canvas");
  canvas.width = Math.ceil(sw);
  canvas.height = Math.ceil(sh);
  const sctx = canvas.getContext("2d");
  if (!sctx) return null;
  try { sctx.drawImage(sprite.img, sx, sy, sw, sh, 0, 0, canvas.width, canvas.height); } catch { return null; }
  sctx.globalCompositeOperation = "source-atop";
  sctx.fillStyle = OCCLUSION_XRAY_TOKENS.silhouette;
  sctx.fillRect(0, 0, canvas.width, canvas.height);
  silhouetteCache.set(key, canvas);
  if (silhouetteCache.size > SILHOUETTE_CACHE_LIMIT) silhouetteCache.delete(silhouetteCache.keys().next().value!);
  return canvas;
}

function isWallTile(tiles: Uint8Array, terrain: MapTerrainSnapshot, gx: number, gy: number): boolean {
  if (gx < 0 || gy < 0 || gx >= terrain.width || gy >= terrain.height) return false;
  const t = tiles[gy * terrain.width + gx];
  return t === 2 || t === 6;
}

function isWalkableFloor(tile: number): boolean {
  return tile === 1 || tile === 4 || tile === 7 || tile === 8 || tile === 9;
}

/** True when a south/east wall tile stands directly in front of (screen-below) the player tile. */
function wallOccludesPlayer(state: RenderState, terrain: MapTerrainSnapshot | undefined, pos: Vec2Dto): boolean {
  const tiles = state.decodedTiles;
  if (!terrain || !tiles || !(terrain.width > 0) || !(terrain.height > 0)) return false;
  const px = Math.floor(pos.x) - terrain.originX;
  const py = Math.floor(pos.y) - terrain.originY;
  return isWallTile(tiles, terrain, px + 1, py) || isWallTile(tiles, terrain, px, py + 1) || isWallTile(tiles, terrain, px + 1, py + 1);
}

function enqueueOverlay(kind: OverlayKind, index: number, x: number, y: number, r = 0, flag = false): void {
  let slot = overlayPool[overlayCount];
  if (!slot) {
    slot = { kind, index, x, y, r, flag };
    overlayPool[overlayCount] = slot;
  } else {
    slot.kind = kind;
    slot.index = index;
    slot.x = x;
    slot.y = y;
    slot.r = r;
    slot.flag = flag;
  }
  overlayCount++;
}

/** Largest phase-remaining value observed per telegraphing hazard; approximates the phase total. */
const hazardPhaseTotals = new Map<string, number>();
const liveHazardIds = new Set<string>();

/** Fill ratio (0..1) of a telegraph from server remaining/total seconds; null when no usable total exists. */
export function computeTelegraphProgress(remaining: number | undefined, total: number | undefined): number | null {
  if (remaining === undefined || !Number.isFinite(remaining) || remaining < 0) return null;
  if (total === undefined || !Number.isFinite(total) || !(total > 0.05)) return null;
  return Math.max(0, Math.min(1, 1 - remaining / total));
}

function hazardTelegraphProgress(hz: ActiveHazardDto, elapsed: number): number {
  const remaining = hz.phaseRemainingSeconds;
  // Server-supplied total wins: a late joiner never sees an inflated "max observed" fill skew.
  const server = computeTelegraphProgress(remaining, hz.totalSeconds);
  if (server !== null) {
    hazardPhaseTotals.delete(hz.hazardId);
    return server;
  }
  if (Number.isFinite(remaining) && remaining >= 0) {
    const seen = Math.max(hazardPhaseTotals.get(hz.hazardId) ?? 0, remaining);
    hazardPhaseTotals.set(hz.hazardId, seen);
    const observed = computeTelegraphProgress(remaining, seen);
    if (observed !== null) return observed;
  }
  return (elapsed * 1.4) % 1;
}

export function normalizeTelegraphShape(shape: string | null | undefined): TelegraphShapeKind {
  if (!shape) return "Circle";
  const s = shape.toLowerCase();
  return s === "cone" ? "Cone" : s === "line" ? "Line" : "Circle";
}

const TELEGRAPH_ARC_SEGMENTS = 14;

/**
 * World-space outline of a ground telegraph. Circle: ring around origin with `radius`.
 * Cone: fan from origin, `width` = full arc in degrees, `radius` = reach. Line: lane of `width` meters
 * starting at origin and extending `radius` meters along `direction`. Missing direction falls back to +x.
 */
export function buildTelegraphPolygon(
  shape: TelegraphShapeKind,
  origin: Vec2Dto,
  direction: Vec2Dto | null | undefined,
  radius: number,
  width: number,
  segments = TELEGRAPH_ARC_SEGMENTS
): Vec2Dto[] {
  const r = Math.max(0, radius);
  const len = direction ? Math.hypot(direction.x, direction.y) : 0;
  const dx = len > 1e-6 ? direction!.x / len : 1;
  const dy = len > 1e-6 ? direction!.y / len : 0;
  if (shape === "Line") {
    const half = Math.max(0.1, width) * 0.5;
    const px = -dy * half;
    const py = dx * half;
    return [
      { x: origin.x + px, y: origin.y + py },
      { x: origin.x + dx * r + px, y: origin.y + dy * r + py },
      { x: origin.x + dx * r - px, y: origin.y + dy * r - py },
      { x: origin.x - px, y: origin.y - py },
    ];
  }
  if (shape === "Cone") {
    const halfArc = (Math.max(1, Math.min(359, width > 0 ? width : 60)) * Math.PI) / 360;
    const base = Math.atan2(dy, dx);
    const pts: Vec2Dto[] = [{ x: origin.x, y: origin.y }];
    for (let i = 0; i <= segments; i++) {
      const a = base - halfArc + (2 * halfArc * i) / segments;
      pts.push({ x: origin.x + Math.cos(a) * r, y: origin.y + Math.sin(a) * r });
    }
    return pts;
  }
  const pts: Vec2Dto[] = [];
  const n = Math.max(8, segments * 2);
  for (let i = 0; i < n; i++) {
    const a = (Math.PI * 2 * i) / n;
    pts.push({ x: origin.x + Math.cos(a) * r, y: origin.y + Math.sin(a) * r });
  }
  return pts;
}

function traceWorldPolygon(ctx: CanvasRenderingContext2D, pts: readonly Vec2Dto[], w2s: (pt: Vec2Dto, c: Vec2Dto) => Vec2Dto, cam: Vec2Dto): void {
  ctx.beginPath();
  for (let i = 0; i < pts.length; i++) {
    const sp = w2s(pts[i], cam);
    if (i === 0) ctx.moveTo(sp.x, sp.y);
    else ctx.lineTo(sp.x, sp.y);
  }
  ctx.closePath();
}

/** Draws a committed Cone/Line telegraph (outline + dashed rim + server-timed fill sweep). */
function drawShapedTelegraph(
  ctx: CanvasRenderingContext2D,
  shape: TelegraphShapeKind,
  origin: Vec2Dto,
  direction: Vec2Dto | null | undefined,
  radius: number,
  width: number,
  sweep: number,
  color: string,
  pulse: number,
  w2s: (pt: Vec2Dto, c: Vec2Dto) => Vec2Dto,
  cam: Vec2Dto
): void {
  ctx.save();
  traceWorldPolygon(ctx, buildTelegraphPolygon(shape, origin, direction, radius, width), w2s, cam);
  ctx.globalAlpha = 0.12 * pulse;
  ctx.fillStyle = color;
  ctx.fill();
  ctx.globalAlpha = 0.85;
  ctx.setLineDash([7, 5]);
  ctx.strokeStyle = color;
  ctx.lineWidth = 2;
  ctx.stroke();
  ctx.setLineDash([]);
  if (sweep > 0.01) {
    traceWorldPolygon(ctx, buildTelegraphPolygon(shape, origin, direction, radius * sweep, width), w2s, cam);
    ctx.globalAlpha = 0.18 + 0.22 * sweep;
    ctx.fill();
  }
  ctx.restore();
}

type CanvasTheme = ReturnType<typeof getCanvasTheme>;

/** Theme-token tint for each damage element; unknown/Physical fall back to the primary text ink. */
export function resolveDamageElementColor(theme: CanvasTheme, damageType: string | null | undefined): string {
  switch ((damageType ?? "").toLowerCase()) {
    case "fire": return theme.flameCrystal;
    case "cold": return theme.resEs;
    case "lightning": return theme.damageLightning;
    case "acid": return theme.damageAcid;
    case "chaos": return theme.dotViolet;
    case "physical":
    default: return theme.textPrimary;
  }
}

/** Floating number color: immune > crit > DoT keep their semantic inks; normal hits tint by element. */
export function resolveFloatingNumberColor(
  theme: CanvasTheme,
  fn: { isImmune: boolean; isCritical: boolean; isDot: boolean; damageType?: string | null }
): string {
  if (fn.isImmune) return theme.resEs;
  if (fn.isCritical) return theme.textGold;
  if (fn.isDot) return theme.dotViolet;
  return resolveDamageElementColor(theme, fn.damageType);
}

type MonsterTier = 0 | 1 | 2 | 3; // normal | magic | rare | boss

function monsterTier(m: MonsterTickDto): MonsterTier {
  if (m.kind === "Boss") return 3;
  const rarity = m.rarity ?? (m.kind === "EliteMonster" ? "Rare" : "Normal");
  if (rarity === "Rare" || m.kind === "EliteMonster") return 2;
  return rarity === "Magic" ? 1 : 0;
}

function monsterRadius(tier: MonsterTier, zoom: number): number {
  return (tier === 3 ? 25 : tier === 2 ? 16.5 : tier === 1 ? 13.8 : 12) * zoom;
}

/** Grounded isometric foot ellipse (lies on the floor plane under the actor). */
function footEllipse(ctx: CanvasRenderingContext2D, x: number, footY: number, rx: number, pitch = 0.46): void {
  ctx.beginPath();
  ctx.ellipse(x, footY, rx, rx * pitch, 0, 0, Math.PI * 2);
}

function hashFloatingNumber(text: string, x: number, y: number): number {
  let h = 2166136261;
  for (let i = 0; i < text.length; i++) h = Math.imul(h ^ text.charCodeAt(i), 16777619);
  h = Math.imul(h ^ Math.round(x * 100), 16777619);
  h = Math.imul(h ^ Math.round(y * 100), 16777619);
  return (h >>> 0) / 4294967296;
}

const FLOAT_LANE_STEP = 15;
const FLOAT_OVERLAP_X = 30;
const placedFloatX: number[] = [];
const placedFloatY: number[] = [];

function recordXraySprite(sprite: SpriteSource, footX: number, footY: number, w: number, h: number, facing: number, pose: Pose): void {
  xray.hasSprite = true;
  xray.sprite = sprite;
  xray.footX = footX;
  xray.footY = footY;
  xray.w = w;
  xray.h = h;
  xray.facing = facing;
  xray.pose = pose;
}

function enqueueDrawSlot(kind: DrawKind, depth: number, index: number, screenX = 0, screenY = 0): void {
  const slotIdx = activeDrawQueue.length;
  let slot = drawSlotPool[slotIdx];
  if (!slot) {
    slot = { kind, depth, index, screenX, screenY };
    drawSlotPool[slotIdx] = slot;
  } else {
    slot.kind = kind;
    slot.depth = depth;
    slot.index = index;
    slot.screenX = screenX;
    slot.screenY = screenY;
  }
  activeDrawQueue.push(slot);
}

export function renderEntityLayer(
  ctx: CanvasRenderingContext2D,
  width: number,
  height: number,
  dt: number,
  elapsed: number,
  tick: WorldTickSnapshot,
  state: RenderState,
  settings: GameSettings,
  cam: Vec2Dto,
  halfW: number,
  halfH: number,
  _pal: Palette,
  npcs: readonly NpcDto[],
  npcQuestMarkers: Readonly<Record<string, string>> | undefined,
  w2s: (pt: Vec2Dto, c: Vec2Dto) => Vec2Dto,
  terrain?: MapTerrainSnapshot,
  deferWorldUi = false
): void {
  const theme = getCanvasTheme();
  const zoom = state.smoothZoom ?? settings.cameraZoom;
  const pitch = settings.isoPitch;
  const shrineTileImg = getTilesetImage("TILE_SHRINE");
  deferredUi.npcs = npcs;
  deferredUi.npcQuestMarkers = npcQuestMarkers;
  deferredUi.zoom = zoom;
  deferredUi.elapsed = elapsed;
  deferredUi.pending = false;
  xray.occluded = false;
  xray.hasSprite = false;
  xray.sprite = null;
  xray.pose = null;
  const particles = settings.vfxLevel !== "low";
  const biomeProfile = resolveBiomeProfile(terrain?.areaId, terrain?.tileset);
  state.anim.beginFrame(dt);
  const damageColors: Record<string, string> = {
    Fire: theme.telegraphDanger,
    Cold: theme.resEs,
    Lightning: theme.damageLightning,
    Chaos: theme.dotViolet,
    Acid: theme.damageAcid,
  };

  activeDrawQueue.length = 0;
  overlayCount = 0;
  const props = terrain?.props;
  const breakables = tick.breakables;
  const otherPlayers = tick.otherPlayers;
  const playerPos = state.smoothPlayer ?? tick.player.position;
  const playerDepth = playerPos.x + playerPos.y;
  const pScreen = w2s(playerPos, cam);
  if (breakables) {
    for (let i = 0; i < breakables.length; i++) {
      const b = breakables[i];
      if (!b.isBroken) { state.seenUnbrokenBreakableIds.add(b.id); continue; }
      if (state.seenUnbrokenBreakableIds.has(b.id) && !state.brokenBreakableIds.has(b.id)) {
        state.brokenBreakableIds.add(b.id);
        state.seenUnbrokenBreakableIds.delete(b.id);
        const count = 6 + Math.floor(Math.random() * 3);
        for (let j = 0; j < count; j++) {
          const angle = (Math.PI * 2 * j) / count + Math.random() * 0.25;
          const speed = 1.2 + Math.random() * 2.2;
          state.debrisParticles.push({ x: b.position.x, y: b.position.y, vx: Math.cos(angle) * speed, vy: Math.sin(angle) * speed, life: 0.45 + Math.random() * 0.25, maxLife: 0.7, color: [theme.borderSubtle, theme.interactableGold, theme.flameCrystal][j % 3], size: 2 + Math.random() * 2 });
        }
      }
    }
  }
  if (props) {
    const margin = 128 * zoom;
    for (let i = 0; i < props.length; i++) {
      const prop = props[i];
      const sp = w2s(prop.position, cam);
      if (sp.x < -margin || sp.x > width + margin || sp.y < -margin || sp.y > height + margin) continue;
      enqueueDrawSlot("prop", prop.position.x + prop.position.y, i, sp.x, sp.y);
    }
  }
  if (breakables) {
    for (let i = 0; i < breakables.length; i++) {
      const b = breakables[i];
      if (b.isBroken) continue;
      const sp = w2s(b.position, cam);
      const margin = 160 * zoom;
      if (sp.x < -margin || sp.x > width + margin || sp.y < -margin || sp.y > height + margin) continue;
      enqueueDrawSlot("breakable", b.position.x + b.position.y, i, sp.x, sp.y);
    }
  }
  const interactives = tick.interactives ?? [];
  for (let i = 0; i < interactives.length; i++) {
    const obj = interactives[i];
    if (obj.isActivated) continue;
    const sp = w2s(obj.position, cam);
    const margin = 160 * zoom;
    if (sp.x < -margin || sp.x > width + margin || sp.y < -margin || sp.y > height + margin) continue;
    enqueueDrawSlot("interactive", obj.position.x + obj.position.y, i, sp.x, sp.y);
  }

  // Active ground hazards (telegraph warning vs live pulsing zone)
  const hazards = tick.activeHazards;
  liveHazardIds.clear();
  if (hazards) for (let i = 0; i < hazards.length; i++) liveHazardIds.add(hazards[i].hazardId);
  for (const id of hazardPhaseTotals.keys()) if (!liveHazardIds.has(id)) hazardPhaseTotals.delete(id);
  for (const hz of hazards ?? []) {
    const pt = w2s(hz.center, cam);
    const rx = Math.max(12, hz.radiusMeters * halfW);
    const ry = Math.max(6, hz.radiusMeters * halfH);
    const col = damageColors[hz.damageType] ?? theme.telegraphDanger;
    const pulse = 0.72 + Math.sin(elapsed * (hz.isActive ? 11 : 6)) * 0.28;
    const hzShape = normalizeTelegraphShape(hz.shape);
    if (hzShape !== "Circle" && (hz.isTelegraphing || hz.isActive)) {
      const sweep = hz.isActive ? 1 : hazardTelegraphProgress(hz, elapsed);
      drawShapedTelegraph(ctx, hzShape, hz.center, hz.direction, hz.radiusMeters, hz.width ?? 0, sweep, col, pulse, w2s, cam);
      continue;
    }
    ctx.save();
    if (hz.isTelegraphing && !hz.isActive) {
      ctx.beginPath();
      ctx.ellipse(pt.x, pt.y, rx, ry, 0, 0, Math.PI * 2);
      ctx.globalAlpha = 0.12 * pulse;
      ctx.fillStyle = col;
      ctx.fill();
      // Fill-sweep: inner ellipse grows from center to the rim as detonation approaches.
      const sweep = hazardTelegraphProgress(hz, elapsed);
      if (sweep > 0.01) {
        ctx.beginPath();
        ctx.ellipse(pt.x, pt.y, rx * sweep, ry * sweep, 0, 0, Math.PI * 2);
        ctx.globalAlpha = 0.18 + 0.22 * sweep;
        ctx.fill();
        ctx.globalAlpha = 0.55 + 0.35 * sweep;
        ctx.strokeStyle = col;
        ctx.lineWidth = 1.5;
        ctx.stroke();
        ctx.beginPath();
        ctx.ellipse(pt.x, pt.y, rx, ry, 0, 0, Math.PI * 2);
      }
      ctx.globalAlpha = 0.85;
      ctx.setLineDash([7, 5]);
      ctx.strokeStyle = col;
      ctx.lineWidth = 2;
      ctx.stroke();
    } else if (hz.isActive) {
      ctx.beginPath();
      ctx.ellipse(pt.x, pt.y, rx, ry, 0, 0, Math.PI * 2);
      ctx.globalAlpha = 0.34 * pulse;
      ctx.fillStyle = col;
      ctx.fill();
      ctx.globalAlpha = 0.92;
      ctx.strokeStyle = col;
      ctx.lineWidth = 2.6;
      ctx.stroke();
    }
    ctx.restore();
  }

  // Skill visual pings
  if (settings.vfxLevel !== "low") {
    const alphaScale = settings.vfxLevel === "medium" ? 0.6 : 1.0;
    for (const vp of tick.visualPings) {
      if (state.vfx.handles(vp)) continue;
      const fade = Math.max(0, Math.min(1, vp.remainingSeconds / Math.max(0.01, vp.totalSeconds)));
      const pt = w2s(vp.center, cam);
      const col = damageColors[vp.damageType] ?? theme.beneficialTeal;
      ctx.save();
      ctx.globalAlpha = 0.25 * fade * alphaScale;
      ctx.beginPath();
      ctx.ellipse(pt.x, pt.y, vp.radiusMeters * halfW * 0.9, vp.radiusMeters * halfH * 0.9, 0, 0, Math.PI * 2);
      ctx.fillStyle = col;
      ctx.fill();
      ctx.globalAlpha = 0.8 * fade * alphaScale;
      ctx.strokeStyle = col;
      ctx.lineWidth = 2;
      ctx.stroke();
      ctx.restore();
    }
  }

  // Optional skill range indicator ring around player
  const ringMeters = state.hoveredRangeMeters ?? (settings.showSkillRangeRing === "always" ? 11.5 : null);
  if (settings.showSkillRangeRing !== "off" && ringMeters && ringMeters > 0 && state.smoothPlayer) {
    const pCenter = w2s(state.smoothPlayer, cam);
    ctx.save();
    ctx.beginPath();
    ctx.ellipse(pCenter.x, pCenter.y, ringMeters * halfW, ringMeters * halfH, 0, 0, Math.PI * 2);
    ctx.setLineDash([6, 5]);
    ctx.strokeStyle = "rgba(232,195,106,0.48)";
    ctx.lineWidth = 1.5;
    ctx.stroke();
    ctx.restore();
  }

  state.motionFx.update(dt);
  state.motionFx.drawGround(ctx, (pt) => w2s(pt, cam), zoom);
  state.anim.drawCorpses(ctx, (pt) => w2s(pt, cam), zoom);

  // Unified depth sorted entities (pooled slots, zero per-frame closures)
  for (let i = 0; i < tick.monsters.length; i++) {
    const m = tick.monsters[i];
    const mp = state.smoothMonsters.get(m.id) ?? m.position;
    const ms = w2s(mp, cam); const margin = 160 * zoom;
    if (ms.x < -margin || ms.x > width + margin || ms.y < -margin || ms.y > height + margin) continue;
    enqueueDrawSlot("monster", mp.x + mp.y, i);
  }
  if (otherPlayers) {
    for (let i = 0; i < otherPlayers.length; i++) {
      const o = otherPlayers[i];
      const op = state.smoothOthers.get(o.characterId) ?? o.position;
      const os = w2s(op, cam); const margin = 160 * zoom;
      if (os.x < -margin || os.x > width + margin || os.y < -margin || os.y > height + margin) continue;
      enqueueDrawSlot("other", op.x + op.y, i);
    }
  }
  for (let i = 0; i < npcs.length; i++) {
    const npc = npcs[i];
    const ns = w2s({ x: npc.worldX, y: npc.worldY }, cam); const margin = 160 * zoom;
    if (ns.x < -margin || ns.x > width + margin || ns.y < -margin || ns.y > height + margin) continue;
    enqueueDrawSlot("npc", npc.worldX + npc.worldY, i);
  }
  const smoothPlayer = state.smoothPlayer;
  if (smoothPlayer) {
    enqueueDrawSlot("player", smoothPlayer.x + smoothPlayer.y, 0);
  }

  if (terrain && state.decodedTiles && settings.showShadows && terrain.width > 0 && terrain.height > 0) {
    const tiles = state.decodedTiles;
    const actors: Vec2Dto[] = [playerPos];
    for (const other of otherPlayers ?? []) actors.push(state.smoothOthers.get(other.characterId) ?? other.position);
    for (const monster of tick.monsters) actors.push(state.smoothMonsters.get(monster.id) ?? monster.position);
    for (const npc of npcs) actors.push({ x: npc.worldX, y: npc.worldY });
    const queuedWalls = new Set<number>();
    const radius = 8;
    for (const actor of actors) {
      const actorScreen = w2s(actor, cam);
      const actorMargin = 160 * zoom;
      if (actorScreen.x < -actorMargin || actorScreen.x > width + actorMargin || actorScreen.y < -actorMargin || actorScreen.y > height + actorMargin) continue;
      const centerX = Math.floor(actor.x) - terrain.originX;
      const centerY = Math.floor(actor.y) - terrain.originY;
      for (let gy = Math.max(0, centerY - radius); gy <= Math.min(terrain.height - 1, centerY + radius); gy++) {
        for (let gx = Math.max(0, centerX - radius); gx <= Math.min(terrain.width - 1, centerX + radius); gx++) {
          const index = gy * terrain.width + gx;
          const tile = tiles[index];
          if ((tile !== 2 && tile !== 6) || queuedWalls.has(index)) continue;
          const north = gy > 0 ? tiles[index - terrain.width] : 0;
          const west = gx > 0 ? tiles[index - 1] : 0;
          if (!isWalkableFloor(north) && !isWalkableFloor(west)) continue;
          const u = terrain.originX + gx;
          const v = terrain.originY + gy;
          const screen = w2s({ x: u + 0.5, y: v + 0.5 }, cam);
          const margin = 120 * zoom;
          if (screen.x < -margin || screen.x > width + margin || screen.y < -margin || screen.y > height + margin) continue;
          queuedWalls.add(index);
          enqueueDrawSlot("wall", u + v + 1.05, index, u, v);
        }
      }
    }
  }

  activeDrawQueue.sort((a, b) => a.depth - b.depth);

  // Build NPC and interactive hitboxes in exact sorted draw order before resolving single-winner focus.
  state.npcHitboxes = [];
  state.interactiveHitboxes = [];
  ctx.font = OVERLAY_FONTS.interactiveLabelHover;
  for (let qi = 0; qi < activeDrawQueue.length; qi++) {
    const slot = activeDrawQueue[qi];
    if (slot.kind === "npc") {
      const npc = npcs[slot.index];
      const ns = w2s({ x: npc.worldX, y: npc.worldY }, cam);
      const w = 40 * zoom;
      const h = 48 * zoom + 17;
      state.npcHitboxes.push({
        id: npc.id,
        x: ns.x - w * 0.5,
        y: ns.y - 28 * zoom,
        w,
        h,
        cx: ns.x,
        cy: ns.y + 8 * zoom,
      });
    } else if (slot.kind === "interactive") {
      const obj = interactives[slot.index];
      const propId = resolveInteractivePropId(obj.id, obj.kind, obj.displayName);
      const hasSprite = Boolean(getPropImage(propId));
      const labelW = Math.max(48, Math.ceil(ctx.measureText(obj.displayName).width) + 12);
      const labelY = slot.screenY - (hasSprite ? 31 : 19) * zoom;
      state.interactiveHitboxes.push({
        id: obj.id,
        kind: obj.kind,
        displayName: obj.displayName,
        x: slot.screenX - 24 * zoom,
        y: slot.screenY - 30 * zoom,
        w: 48 * zoom,
        h: 46 * zoom,
        cx: slot.screenX,
        cy: slot.screenY + 4 * zoom,
        labelRect: {
          x: slot.screenX - labelW * 0.5,
          y: labelY - 13,
          w: labelW,
          h: 17,
        },
      });
    }
  }

  const focus = resolvePointerFocus(state.pointerScreen, state.hoverWorld, state, npcs, tick.monsters);
  state.hoveredLootId = focus.loot?.itemInstanceId ?? null;
  state.hoveredNpcId = focus.npc?.id ?? null;
  state.hoveredInteractiveId = focus.interactive?.id ?? null;
  state.hoveredPortal = focus.kind === "portal";
  if (state.pointerScreen) {
    state.hoveredTargetId = focus.monster?.id ?? null;
  }

  try {
    for (let qi = 0; qi < activeDrawQueue.length; qi++) {
      const slot = activeDrawQueue[qi];
      switch (slot.kind) {
        case "wall": {
          const gx = slot.index % terrain!.width;
          const gy = Math.floor(slot.index / terrain!.width);
          const u = terrain!.originX + gx;
          const v = terrain!.originY + gy;
          const corners = [w2s({ x: u, y: v }, cam), w2s({ x: u + 1, y: v }, cam), w2s({ x: u + 1, y: v + 1 }, cam), w2s({ x: u, y: v + 1 }, cam)];
          const cap = 20 * zoom;
          const left = Math.min(...corners.map((p) => p.x));
          const right = Math.max(...corners.map((p) => p.x));
          const top = Math.min(...corners.map((p) => p.y)) - cap;
          const bottom = Math.max(...corners.map((p) => p.y));
          const overlapsPlayer = smoothPlayer !== null && slot.depth > playerDepth && pScreen.x >= left - 14 && pScreen.x <= right + 14 && pScreen.y >= top - 14 && pScreen.y <= bottom + 14;
          if (overlapsPlayer) xray.occluded = true;
          drawForegroundWallTile(ctx, state.decodedTiles![slot.index], slot.screenX, slot.screenY, cam, halfW, halfH, zoom, settings.showShadows, _pal, terrain!.tileset, w2s);
          break;
        }
        case "prop": {
          const prop = props![slot.index];
          scratchScreen.x = slot.screenX;
          scratchScreen.y = slot.screenY;
          const size = 56 * prop.scale * zoom;
          const x = scratchScreen.x - size * 0.5;
          const y = scratchScreen.y - size * 0.82;
          const w = size;
          const h = size * 0.88;
          const overlaps =
            smoothPlayer !== null &&
            slot.depth > playerDepth &&
            pScreen.x >= x - 14 &&
            pScreen.x <= x + w + 14 &&
            pScreen.y >= y - 14 &&
            pScreen.y <= y + h + 14;
          if (overlaps) xray.occluded = true;
          drawSingleProp(ctx, prop, scratchScreen, elapsed, settings, zoom, overlaps ? 0.45 : 1, biomeProfile);
          break;
        }
        case "breakable": {
          const b = breakables![slot.index];
          scratchScreen.x = slot.screenX;
          scratchScreen.y = slot.screenY;
          drawBreakable(ctx, b, scratchScreen, settings, zoom, biomeProfile);
          break;
        }
        case "interactive": {
          const obj = interactives[slot.index];
          const posX = slot.screenX;
          const posY = slot.screenY;
          const propId = resolveInteractivePropId(obj.id, obj.kind, obj.displayName);
          const isRareVein = obj.kind === "RareResourceVein" || Boolean(obj.isRareNode);
          const isResNode = obj.kind === "ResourceNode";
          const col = isRareVein ? (obj.guardianActive ? theme.telegraphDanger : theme.rarityUnique)
            : isResNode ? (obj.resourceCategory === "Herbalism" ? theme.beneficialTeal : obj.resourceCategory === "Relic" ? theme.allyCyan : theme.flameCrystal)
              : /ambush|beacon/i.test(`${obj.id} ${obj.kind}`) ? theme.ambushBeacon : obj.isCorruptedShrine ? theme.dotViolet
                : propId === "PROP_FLAME_VEIN" ? theme.flameCrystal
                  : propId === "PROP_WELLSPRING" ? theme.beneficialTeal
                    : theme.interactableGold;
          const isHovered = state.hoveredInteractiveId === obj.id;
          const footY = posY + 8 * zoom;

          if (shrineTileImg && (obj.kind === "DevotionShrine" || obj.isCorruptedShrine)) {
            ctx.save();
            ctx.globalAlpha = 0.72;
            ctx.drawImage(shrineTileImg, posX - 28 * zoom, posY - 16 * zoom, 56 * zoom, 32 * zoom);
            ctx.restore();
          }

          if (settings.showShadows) {
            drawDirectionalShadow(ctx, posX, footY, 16 * zoom, 16 * zoom * pitch, 28 * zoom, biomeProfile, zoom, 0.92);
          }

          // Grounded 2.5D isometric base ring (subtle at rest, crisp glowing ring on hover)
          ctx.save();
          if (isHovered && typeof ctx.createRadialGradient === "function") {
            const glowR = 28 * zoom;
            ctx.save();
            ctx.translate(posX, footY);
            ctx.scale(1, pitch);
            const rg = ctx.createRadialGradient(0, 0, glowR * 0.1, 0, 0, glowR);
            rg.addColorStop(0, col);
            rg.addColorStop(1, "rgba(0,0,0,0)");
            ctx.globalAlpha = 0.28;
            ctx.fillStyle = rg;
            ctx.beginPath();
            ctx.arc(0, 0, glowR, 0, Math.PI * 2);
            ctx.fill();
            ctx.restore();
          }
          footEllipse(ctx, posX, footY, (isHovered ? 19 : 17) * zoom, pitch);
          ctx.fillStyle = isHovered ? "rgba(243,223,150,0.22)" : "rgba(23,20,17,0.24)";
          ctx.fill();
          ctx.strokeStyle = isHovered ? theme.textHighlight : col;
          ctx.globalAlpha = isHovered ? 0.95 : 0.55;
          ctx.lineWidth = isHovered ? 2.1 : 1.3;
          ctx.stroke();
          if (isHovered) {
            footEllipse(ctx, posX, footY, 23 * zoom, pitch);
            ctx.strokeStyle = col;
            ctx.globalAlpha = 0.85;
            ctx.lineWidth = 1.6;
            ctx.stroke();
          }
          ctx.restore();

          const objImg = getPropImage(propId);
          if (objImg) {
            const size = 44 * zoom * (isHovered ? 1.04 : 1);
            ctx.drawImage(objImg, posX - size * 0.5, posY - size * 0.72, size, size);
          } else {
            ctx.save();
            footEllipse(ctx, posX, footY, 13 * zoom, pitch);
            ctx.fillStyle = "rgba(23,20,17,0.82)";
            ctx.fill();
            ctx.strokeStyle = isHovered ? theme.textHighlight : col;
            ctx.lineWidth = isHovered ? 2.2 : 1.6;
            ctx.stroke();
            ctx.beginPath();
            ctx.moveTo(posX, posY - 14 * zoom);
            ctx.lineTo(posX + 7 * zoom, posY - 3 * zoom);
            ctx.lineTo(posX, posY + 5 * zoom);
            ctx.lineTo(posX - 7 * zoom, posY - 3 * zoom);
            ctx.closePath();
            ctx.fillStyle = isHovered ? theme.textHighlight : col;
            ctx.fill();
            ctx.restore();
          }

          enqueueOverlay("interactive", slot.index, posX, posY, objImg ? 1 : 0, isHovered);
          break;
        }
        case "monster": {
          const m = tick.monsters[slot.index];
          const mp = state.smoothMonsters.get(m.id) ?? m.position;
          const pos = w2s(mp, cam);
          const tier = monsterTier(m);
          const isBoss = tier === 3;
          const isElite = m.kind === "EliteMonster";
          const isRare = tier === 2;
          const isMagic = tier === 1;
          const isTargeted = m.id === state.hoveredTargetId || m.id === state.selectedTargetId;
          const isReturning = m.aiState === "Returning";
          const r = monsterRadius(tier, zoom);
          const footY = pos.y + r * 0.56;

          const anim = state.anim.observe(m.id, mp, m.health, dt, { aiState: m.aiState, focus: smoothPlayer });
          const pose = computePose(anim, elapsed, zoom, isBoss ? 1.4 : isElite ? 1.15 : 1);
          if (state.anim.takeFootfall(anim)) {
            if (particles) state.motionFx.footstep(mp, anim.facing, isBoss ? 2.2 : isElite ? 1.4 : 0.85, DUST_RGB);
            if (isBoss) playFootstep(true);
            if (isBoss && settings.screenShake > 0) state.vfx.addTrauma(0.14);
          }

          if (settings.showShadows) {
            const sh = shadowScale(pose, zoom);
            drawDirectionalShadow(ctx, pos.x + pose.dx * 0.5, pos.y + r * 0.58, r * 0.9 * sh, r * 0.36 * sh, r * (isBoss ? 2.4 : 1.9), biomeProfile, zoom, 1.0);
          }

          // Grounded isometric foot rings (under the sprite): telegraph sweep, status, rarity, target.
          const mShape = normalizeTelegraphShape(m.telegraphShape);
          const telegraphLive = (m.telegraphRemainingSeconds ?? 0) > 0 && (!!m.telegraphSkillName || mShape !== "Circle");
          if (telegraphLive && mShape !== "Circle" && (m.telegraphRadius ?? 0) > 0) {
            // Committed Cone/Line: aimed at the locked target direction from the cast origin (dodgeable sideways).
            const frac = computeTelegraphProgress(m.telegraphRemainingSeconds, m.telegraphTotalSeconds) ?? 0;
            drawShapedTelegraph(ctx, mShape, m.telegraphOrigin ?? mp, m.telegraphDirection, m.telegraphRadius ?? 0, m.telegraphWidth ?? 0,
              frac, theme.telegraphDanger, 0.72 + Math.sin(elapsed * 6) * 0.28, w2s, cam);
          }
          ctx.save();
          if (m.telegraphSkillName && (m.telegraphRemainingSeconds ?? 0) > 0 && mShape === "Circle") {
            const frac = computeTelegraphProgress(m.telegraphRemainingSeconds, m.telegraphTotalSeconds)
              ?? Math.max(0, Math.min(1, 1 - (m.telegraphRemainingSeconds ?? 0) / Math.max(0.05, m.telegraphTotalSeconds ?? 1)));
            const outerRx = r * (isBoss ? 1.9 : 1.6);
            footEllipse(ctx, pos.x, footY, outerRx, pitch);
            ctx.globalAlpha = 0.12;
            ctx.fillStyle = theme.telegraphDanger;
            ctx.fill();
            ctx.globalAlpha = 0.8;
            ctx.strokeStyle = theme.telegraphDanger;
            ctx.lineWidth = 1.6;
            ctx.stroke();
            if (frac > 0.01) {
              footEllipse(ctx, pos.x, footY, outerRx * frac, pitch);
              ctx.globalAlpha = 0.2 + 0.25 * frac;
              ctx.fill();
            }
            ctx.globalAlpha = 1;
          }
          if (isBoss && (m.bossIsVulnerable || m.bossIsEnraged)) {
            footEllipse(ctx, pos.x, footY, r * 1.5 + Math.sin(elapsed * 8) * 2 * zoom, pitch);
            ctx.strokeStyle = m.bossIsVulnerable ? theme.bossVulnerable : theme.bossEnraged;
            ctx.lineWidth = 3;
            ctx.stroke();
          }
          if (m.isImmuneToDamage && !isReturning) {
            footEllipse(ctx, pos.x, footY, r * 1.4, pitch);
            ctx.strokeStyle = theme.resEs;
            ctx.lineWidth = 2.5;
            ctx.stroke();
          }
          // G1: Rare Affix Pack aura ring
          if (m.rarePackColorHex && /^#[0-9a-fA-F]{6}$/.test(m.rarePackColorHex)) {
            footEllipse(ctx, pos.x, footY, r * 1.32, pitch);
            ctx.setLineDash([6, 4]);
            ctx.strokeStyle = m.rarePackColorHex;
            ctx.lineWidth = 2.4;
            ctx.stroke();
            ctx.setLineDash([]);
          }
          if (isRare || isMagic) {
            footEllipse(ctx, pos.x, footY, r * 1.2, pitch);
            ctx.strokeStyle = isRare ? theme.rarityRare : theme.rarityMagic;
            ctx.lineWidth = 2.2;
            ctx.stroke();
          }
          footEllipse(ctx, pos.x, footY, r * 1.02, pitch);
          ctx.strokeStyle = isBoss ? theme.borderGold : isRare ? theme.rarityRare : isMagic ? theme.rarityMagic : isTargeted ? theme.textHighlight : theme.borderSubtle;
          ctx.lineWidth = isTargeted ? 2.4 : 1.8;
          ctx.stroke();
          if (isTargeted) {
            footEllipse(ctx, pos.x, footY, r * 1.15, pitch);
            ctx.strokeStyle = isBoss ? theme.textGold : theme.telegraphDanger;
            ctx.lineWidth = 2.2;
            ctx.stroke();
          }
          ctx.restore();

          const mSheetEntry = getSheetEntry(m.templateId);
          const mSheetImg = mSheetEntry ? getEntitySheetImage(m.templateId) : null;
          const spr = mSheetImg ? null : getCombatantImage(m.templateId);
          const flash = state.vfx.hitFlash(m.id);
          if (isReturning) {
            ctx.save();
            ctx.globalAlpha = 0.62;
          }
          const mTeleProgress = m.telegraphRemainingSeconds && m.telegraphRemainingSeconds > 0
            ? computeTelegraphProgress(m.telegraphRemainingSeconds, m.telegraphTotalSeconds)
            : null;
          if (mSheetImg && mSheetEntry) {
            const rf = resolveSpriteFrame(mSheetEntry, {
              isAlive: true,
              isFrozen: m.isFrozen,
              windup: m.aiState === "Windup",
              telegraphProgress: mTeleProgress,
              attackT: anim.attackT,
              speed: anim.speed,
              walkPhase: anim.walkPhase,
              elapsed,
            });
            const mPose = computePose(anim, elapsed, zoom, (isBoss ? 1.4 : isElite ? 1.15 : 1) * rf.bobAttenuation);
            pose.dx = mPose.dx;
            pose.dy = mPose.dy;
            pose.rot = mPose.rot;
            pose.sx = mPose.sx;
            pose.sy = mPose.sy;
            pose.flashWhite = Math.max(pose.flashWhite, 0.85 * flash);
            const sprite: SpriteSource = { img: mSheetImg, src: rf.src };
            anim.corpse = { sprite, w: r * 2, h: r * 2, footDy: r, heavy: isBoss };
            drawPosedSprite(ctx, sprite, pos.x, pos.y + r, r * 2, r * 2, anim.facing, pose);
          } else if (spr) {
            const dpr = typeof window !== "undefined" ? Math.min(2, window.devicePixelRatio || 1) : 1;
            const sprite: SpriteSource = { img: getMipmappedSprite(spr, r * 2 * dpr) };
            pose.flashWhite = Math.max(pose.flashWhite, 0.85 * flash);
            anim.corpse = { sprite, w: r * 2, h: r * 2, footDy: r, heavy: isBoss };
            drawPosedSprite(ctx, sprite, pos.x, pos.y + r, r * 2, r * 2, anim.facing, pose);
          } else {
            ctx.beginPath();
            ctx.arc(pos.x, pos.y, r, 0, Math.PI * 2);
            ctx.fillStyle = isBoss ? theme.telegraphDanger : isElite ? theme.rarityRare : theme.resHealth;
            ctx.fill();
            if (flash > 0) {
              ctx.save();
              ctx.globalAlpha = 0.85 * flash;
              ctx.fillStyle = theme.hitFlash;
              ctx.fill();
              ctx.restore();
            }
          }
          if (isReturning) {
            ctx.restore();
          }
          drawEntityStatusOverlays(ctx, pos.x, pos.y + r, r * 2, elapsed, zoom, {
            isFrozen: m.isFrozen,
            isStunned: m.isStunned,
            activeStatuses: m.activeStatuses,
            bossChoreographyState: m.bossChoreographyState,
          });
          enqueueOverlay("monster", slot.index, pos.x, pos.y, r, isTargeted);
          break;
        }
        case "other": {
          const o = otherPlayers![slot.index];
          const op = state.smoothOthers.get(o.characterId) ?? o.position;
          const oScreen = w2s(op, cam);
          const auraFill = !o.isAlive
            ? "rgba(140,130,120,0.22)"
            : o.inCombat
              ? "rgba(232,195,106,0.22)"
              : "rgba(92,196,232,0.24)";
          const auraStroke = !o.isAlive ? theme.deadMuted : o.inCombat ? theme.textGold : theme.allyCyan;
          const oFootR = 18 * zoom;
          footEllipse(ctx, oScreen.x, oScreen.y + oFootR * 0.56, oFootR, pitch);
          ctx.fillStyle = auraFill;
          ctx.fill();
          ctx.strokeStyle = auraStroke;
          ctx.lineWidth = 2;
          ctx.stroke();

          const oAnim = state.anim.observe(o.characterId, op, o.health, dt, { isAlive: o.isAlive });
          const oPose = o.isAlive ? computePose(oAnim, elapsed, zoom, 0.7) : deathPose(oAnim.deadSeconds, oAnim.facing, zoom);
          if (particles && o.isAlive && state.anim.takeFootfall(oAnim)) state.motionFx.footstep(op, oAnim.facing, 0.8, DUST_RGB);
          const otherSheetEntry = getSheetEntry(o.archetype);
          const otherSheet = getHeroSheetImage(o.archetype);
          if (otherSheet && otherSheetEntry) {
            const otherFrame = resolveSpriteFrame(otherSheetEntry, {
              isAlive: o.isAlive,
              attackT: oAnim.attackT,
              isCasting: o.isAlive && o.inCombat && oAnim.speed <= 0.35 && Math.sin(elapsed * 2.1 + oAnim.seed) > 0.65,
              speed: oAnim.speed,
              walkPhase: oAnim.walkPhase,
              elapsed,
            });
            const otherPose = o.isAlive
              ? computePose(oAnim, elapsed, zoom, 0.7 * otherFrame.bobAttenuation)
              : deathPose(oAnim.deadSeconds, oAnim.facing, zoom);
            ctx.save();
            ctx.globalAlpha = 0.94;
            drawPosedSprite(ctx, { img: otherSheet, src: otherFrame.src }, oScreen.x, oScreen.y + 18 * zoom, 44 * zoom, 44 * zoom, oAnim.facing, otherPose);
            ctx.restore();
          } else {
            const otherImg = getHeroSpriteImage(o.archetype);
            if (otherImg) {
              ctx.save();
              ctx.globalAlpha = 0.94;
              drawPosedSprite(ctx, { img: otherImg }, oScreen.x, oScreen.y + 16 * zoom, 40 * zoom, 40 * zoom, oAnim.facing, oPose);
              ctx.restore();
            } else {
              ctx.beginPath();
              ctx.arc(oScreen.x, oScreen.y, 11 * zoom, 0, Math.PI * 2);
              ctx.fillStyle = theme.allyCyan;
              ctx.fill();
            }
          }

          enqueueOverlay("other", slot.index, oScreen.x, oScreen.y);
          break;
        }
        case "npc": {
          const npc = npcs[slot.index];
          const nScreen = w2s({ x: npc.worldX, y: npc.worldY }, cam);
          const isHovered = state.hoveredNpcId === npc.id;
          const isHostileFaction = npc.faction === "Ashen Choir";
          const ringColor = isHostileFaction ? theme.hostileRing : theme.textGold;
          const nFootY = nScreen.y + 13 * zoom;

          if (settings.showShadows) {
            drawDirectionalShadow(ctx, nScreen.x, nFootY, 15 * zoom, 15 * zoom * pitch, 32 * zoom, biomeProfile, zoom, 1.0);
          }
          ctx.save();
          footEllipse(ctx, nScreen.x, nFootY, (isHovered ? 21 : 16) * zoom, pitch);
          ctx.fillStyle = isHovered
            ? (isHostileFaction ? "rgba(224,109,83,0.28)" : "rgba(232,195,106,0.26)")
            : "rgba(232,195,106,0.12)";
          ctx.fill();
          ctx.strokeStyle = isHovered ? theme.textHighlight : ringColor;
          ctx.lineWidth = isHovered ? 2.1 : 1.3;
          ctx.stroke();
          if (isHovered) {
            footEllipse(ctx, nScreen.x, nFootY, 24.5 * zoom, pitch);
            ctx.strokeStyle = ringColor;
            ctx.globalAlpha = 0.72;
            ctx.lineWidth = 1.4;
            ctx.stroke();
          }
          ctx.restore();

          const npcImg = getNpcSpriteImage(npc.spriteId);
          if (npcImg) {
            const size = 46 * zoom;
            const dpr = typeof window !== "undefined" ? Math.min(2, window.devicePixelRatio || 1) : 1;
            const breath = Math.sin(elapsed * 2.2 + (slot.index * 1.37));
            const npcPose: Pose = {
              dx: 0,
              dy: 0,
              rot: Math.sin(elapsed * 1.1 + slot.index * 1.7) * 0.015,
              sx: 1 - breath * 0.01,
              sy: 1 + breath * 0.018,
              alpha: 1,
              tintRed: 0,
              flashWhite: 0,
              gray: 0,
            };
            drawPosedSprite(ctx, { img: getMipmappedSprite(npcImg, size * dpr) }, nScreen.x, nFootY, size, size, 1, npcPose);
          } else {
            ctx.beginPath();
            ctx.arc(nScreen.x, nScreen.y - 6 * zoom, 11 * zoom, 0, Math.PI * 2);
            ctx.fillStyle = isHostileFaction ? theme.hostileNpc : theme.borderGold;
            ctx.fill();
          }

          enqueueOverlay("npc", slot.index, nScreen.x, nScreen.y, 0, isHovered);
          break;
        }
        case "player": {
          if (!smoothPlayer) break;
          const alive = tick.player.isAlive;
          const pAnim = state.anim.observe(tick.player.id, smoothPlayer, tick.player.health, dt, { isAlive: alive });
          const castTarget = state.anim.takeNewCastsFrom(tick.visualPings, smoothPlayer);
          if (castTarget && alive) state.anim.startAttack(pAnim, smoothPlayer, castTarget, PLAYER_ATTACK_SECONDS);
          const pPose: Pose = alive ? computePose(pAnim, elapsed, zoom, 0.7) : deathPose(pAnim.deadSeconds, pAnim.facing, zoom);
          const pFacing = pAnim.facing;
          if (alive && state.anim.takeFootfall(pAnim)) {
            if (particles) state.motionFx.footstep(smoothPlayer, pAnim.facing, 1, DUST_RGB);
            playFootstep();
          }

          const pFootY = pScreen.y + 14 * zoom;
          if (settings.showShadows) {
            const sh = shadowScale(pPose, zoom);
            drawDirectionalShadow(ctx, pScreen.x, pFootY, 15 * zoom * sh, 15 * zoom * sh * pitch, 34 * zoom, biomeProfile, zoom, 1.0);
          }
          footEllipse(ctx, pScreen.x, pFootY, 18 * zoom, pitch);
          ctx.fillStyle = "rgba(46,176,138,0.2)";
          ctx.fill();
          ctx.strokeStyle = theme.beneficialTeal;
          ctx.lineWidth = 1.9;
          ctx.stroke();

          if (particles) state.motionFx.drawGhosts(ctx, (pt) => w2s(pt, cam));

          const heroSheetEntry = getSheetEntry(tick.player.archetype);
          const heroSheet = getHeroSheetImage(tick.player.archetype);
          if (heroSheet && heroSheetEntry) {
            const castProg = tick.player.activeCast
              ? Math.max(0, Math.min(1, tick.player.activeCast.elapsedSeconds / Math.max(0.05, tick.player.activeCast.totalSeconds)))
              : null;
            const rf = resolveSpriteFrame(heroSheetEntry, {
              isAlive: alive,
              isFrozen: tick.player.isFrozen,
              attackT: pAnim.attackT,
              isCasting: Boolean(tick.player.activeCast),
              castProgress: castProg,
              speed: pAnim.speed,
              walkPhase: pAnim.walkPhase,
              elapsed,
            });
            const sheetPose: Pose = alive ? computePose(pAnim, elapsed, zoom, 0.7 * rf.bobAttenuation) : pPose;
            const sprite: SpriteSource = { img: heroSheet, src: rf.src };
            if (particles && alive) {
              state.motionFx.trail(tick.player.id, dt, pAnim.speed, {
                pos: smoothPlayer, footDy: 18 * zoom, sprite, w: 48 * zoom, h: 48 * zoom, facing: pFacing, pose: sheetPose,
              });
            }
            drawPosedSprite(ctx, sprite, pScreen.x, pScreen.y + 18 * zoom, 48 * zoom, 48 * zoom, pFacing, sheetPose);
            recordXraySprite(sprite, pScreen.x, pScreen.y + 18 * zoom, 48 * zoom, 48 * zoom, pFacing, sheetPose);
          } else {
            const heroImg = getHeroSpriteImage(tick.player.archetype);
            if (heroImg) {
              const sprite: SpriteSource = { img: heroImg };
              drawPosedSprite(ctx, sprite, pScreen.x, pScreen.y + 18 * zoom, 44 * zoom, 44 * zoom, pFacing, pPose);
              recordXraySprite(sprite, pScreen.x, pScreen.y + 18 * zoom, 44 * zoom, 44 * zoom, pFacing, pPose);
            } else {
              ctx.beginPath();
              ctx.arc(pScreen.x, pScreen.y, 12 * zoom, 0, Math.PI * 2);
              ctx.fillStyle = theme.heroFallback;
              ctx.fill();
            }
          }
          if (alive) {
            drawEntityStatusOverlays(ctx, pScreen.x, pScreen.y + 18 * zoom, 48 * zoom, elapsed, zoom, {
              isFrozen: tick.player.isFrozen,
              isStunned: tick.player.isStunned,
              activeStatuses: tick.player.activeStatuses,
            });
          }

          const grace = tick.player.respawnGraceRemainingSeconds ?? 0;
          if (grace > 0) {
            ctx.save();
            footEllipse(ctx, pScreen.x, pFootY, (23 + Math.sin(elapsed * 6) * 1.5) * zoom, pitch);
            ctx.fillStyle = "rgba(232,195,106,0.14)";
            ctx.fill();
            ctx.setLineDash([5, 4]);
            ctx.strokeStyle = theme.textGold;
            ctx.lineWidth = 2;
            ctx.stroke();
            ctx.restore();
          }
          enqueueOverlay("player", 0, pScreen.x, pScreen.y);
          xray.x = pScreen.x;
          xray.y = pScreen.y;
          if (!xray.occluded && alive && wallOccludesPlayer(state, terrain, smoothPlayer)) xray.occluded = true;
          break;
        }
      }
    }
  } finally {
    activeDrawQueue.length = 0;
  }

  let debrisWrite = 0;
  const debris = state.debrisParticles;
  for (let i = 0; i < debris.length; i++) {
    const d = debris[i];
    d.life -= dt;
    d.x += d.vx * dt;
    d.y += d.vy * dt;
    if (d.life <= 0) continue;
    const sp = w2s({ x: d.x, y: d.y }, cam);
    if (debrisWrite === 0) ctx.save();
    ctx.globalAlpha = Math.max(0, d.life / d.maxLife);
    ctx.fillStyle = d.color;
    ctx.fillRect(sp.x, sp.y, d.size, d.size);
    debris[debrisWrite++] = d;
  }
  if (debrisWrite > 0) ctx.restore();
  debris.length = debrisWrite;
  state.anim.endFrame(pendingImpacts(tick.visualPings));

  // Skill VFX layer (iso pixel space anchored at world origin)
  ctx.save();
  ctx.translate(width * 0.5 - (cam.x - cam.y) * halfW, height * 0.48 - (cam.x + cam.y) * halfH);
  ctx.scale(halfW / ISO_HALF_W, halfH / ISO_HALF_H);
  state.vfx.draw(ctx);
  ctx.restore();

  // World-UI overlay pass: after sprites, debris and VFX so nothing occludes bars, names or cast bars.
  // When deferred, the caller flushes it after lighting/atmosphere so World-UI stays bright and crisp.
  deferredUi.pending = true;
  if (!deferWorldUi) flushWorldUiOverlay(ctx, width, height, tick, state, settings, cam, w2s);
}

/**
 * Draws the World-UI overlay queued by the last renderEntityLayer call: player occlusion x-ray, HP bars,
 * names, cast bars, markers and floating damage numbers. No-op when nothing is pending (idempotent per frame).
 */
export function flushWorldUiOverlay(
  ctx: CanvasRenderingContext2D,
  _width: number,
  _height: number,
  tick: WorldTickSnapshot,
  _state: RenderState,
  settings: GameSettings,
  cam: Vec2Dto,
  w2s: (pt: Vec2Dto, c: Vec2Dto) => Vec2Dto
): void {
  if (!deferredUi.pending) return;
  deferredUi.pending = false;
  const theme = getCanvasTheme();
  if (xray.occluded && tick.player.isAlive) drawOcclusionXray(ctx, deferredUi.zoom);
  drawWorldOverlays(ctx, theme, tick, settings, deferredUi.npcs, deferredUi.npcQuestMarkers, deferredUi.zoom, deferredUi.elapsed);
  drawFloatingNumbers(ctx, theme, tick, settings, cam, w2s);
}

/** Translucent aged-brass silhouette + cyan rim of the hero, drawn over occluding props/walls. */
function drawOcclusionXray(ctx: CanvasRenderingContext2D, zoom: number): void {
  ctx.save();
  const sil = xray.hasSprite && xray.sprite ? getSilhouette(xray.sprite) : null;
  if (sil && xray.pose) {
    const pose = xray.pose;
    const facing = (xray.facing >= 0 ? 1 : -1) * Math.max(0.15, Math.abs(xray.facing));
    ctx.save();
    ctx.translate(xray.footX + pose.dx, xray.footY + pose.dy);
    ctx.rotate(pose.rot);
    ctx.scale(facing * pose.sx, pose.sy);
    ctx.globalAlpha = 0.42;
    ctx.drawImage(sil, -xray.w / 2, -xray.h, xray.w, xray.h);
    ctx.restore();
  }
  // Geometric rim: body capsule + foot ring (also the fallback when no sprite is loaded).
  ctx.globalAlpha = 0.9;
  ctx.strokeStyle = OCCLUSION_XRAY_TOKENS.outline;
  ctx.lineWidth = 1.4;
  ctx.beginPath();
  ctx.ellipse(xray.x, xray.y - 4 * zoom, 9 * zoom, 19 * zoom, 0, 0, Math.PI * 2);
  ctx.stroke();
  ctx.strokeStyle = OCCLUSION_XRAY_TOKENS.footRing;
  ctx.beginPath();
  ctx.ellipse(xray.x, xray.y + 12 * zoom, 15 * zoom, 6.5 * zoom, 0, 0, Math.PI * 2);
  ctx.stroke();
  ctx.restore();
}

/** Floating damage numbers: hash scatter, anti-overlap lanes, ease-out rise, fade (capped at 30). */
function drawFloatingNumbers(
  ctx: CanvasRenderingContext2D,
  theme: ReturnType<typeof getCanvasTheme>,
  tick: WorldTickSnapshot,
  settings: GameSettings,
  cam: Vec2Dto,
  w2s: (pt: Vec2Dto, c: Vec2Dto) => Vec2Dto
): void {
  if (settings.damageNumbers !== "off") {
    placedFloatX.length = 0;
    placedFloatY.length = 0;
    let visibleStart = Math.max(0, tick.floatingNumbers.length - MAX_FLOATING_NUMBERS);
    for (let i = tick.floatingNumbers.length - 1, count = 0; i >= 0 && count < MAX_FLOATING_NUMBERS; i--) if ((tick.floatingNumbers[i].delaySeconds ?? 0) <= 0) count++; else visibleStart = Math.max(visibleStart, i + 1);
    for (let i = visibleStart; i < tick.floatingNumbers.length; i++) {
      const fn = tick.floatingNumbers[i];
      if ((fn.delaySeconds ?? 0) > 0) continue;
      if (settings.damageNumbers === "crits" && !fn.isCritical) continue;
      const total = Math.max(0.05, fn.totalSeconds || 0.8);
      const progress = Math.max(0, Math.min(1, 1 - fn.remainingSeconds / total));
      const floatY = (1 - Math.pow(1 - progress, 2)) * 30;
      const alpha = progress > 0.65 ? Math.max(0, 1 - (progress - 0.65) / 0.35) : 1;
      if (alpha <= 0) continue;
      const pt = w2s(fn.position, cam);
      const scatter = (hashFloatingNumber(fn.text, fn.position.x, fn.position.y) - 0.5) * 28;
      const x = pt.x + scatter;
      let y = pt.y - 30 - floatY;
      // Lane separation: push upward while another number already occupies this screen region.
      for (let guard = 0; guard < 6; guard++) {
        let bumped = false;
        for (let k = 0; k < placedFloatX.length; k++) {
          if (Math.abs(placedFloatX[k] - x) < FLOAT_OVERLAP_X && Math.abs(placedFloatY[k] - y) < FLOAT_LANE_STEP) {
            y = placedFloatY[k] - FLOAT_LANE_STEP;
            bumped = true;
          }
        }
        if (!bumped) break;
      }
      placedFloatX.push(x);
      placedFloatY.push(y);
      const col = resolveFloatingNumberColor(theme, fn);
      ctx.save();
      ctx.globalAlpha = alpha;
      const pop = 1 + 0.7 * Math.max(0, 1 - (fn.totalSeconds - fn.remainingSeconds) / 0.15);
      const fnSize = Math.round((fn.isCritical ? 19 : 13) * pop);
      const fontKey = `${fn.isCritical ? 1 : 0}:${fnSize}`;
      let font = floatingNumberFonts.get(fontKey);
      if (!font) { font = fn.isCritical ? CANVAS_FONTS.display(fnSize, 700) : CANVAS_FONTS.ui(fnSize, 600); floatingNumberFonts.set(fontKey, font); }
      ctx.font = font;
      ctx.textAlign = "center";
      ctx.fillStyle = theme.shadowInk;
      ctx.fillText(fn.text, x + 1, y + 1);
      ctx.fillStyle = col;
      ctx.fillText(fn.text, x, y);
      ctx.restore();
    }
  }
}

const OVERLAY_FONTS = {
  bossName: CANVAS_FONTS.display(12, 700),
  eliteName: CANVAS_FONTS.ui(11, 600),
  badge: CANVAS_FONTS.ui(10, 600),
  cast: CANVAS_FONTS.ui(10, 700),
  label: CANVAS_FONTS.ui(11, 600),
  questMarker: CANVAS_FONTS.display(17, 700),
  npcName: CANVAS_FONTS.display(11, 600),
  npcNameHover: CANVAS_FONTS.display(12, 700),
  interactiveLabel: CANVAS_FONTS.ui(11, 600),
  interactiveLabelHover: CANVAS_FONTS.ui(11, 700),
};

function drawWorldOverlays(
  ctx: CanvasRenderingContext2D,
  theme: ReturnType<typeof getCanvasTheme>,
  tick: WorldTickSnapshot,
  settings: GameSettings,
  npcs: readonly NpcDto[],
  npcQuestMarkers: Readonly<Record<string, string>> | undefined,
  zoom: number,
  elapsed: number
): void {
  const count = overlayCount;
  overlayCount = 0;
  if (count === 0) return;
  ctx.save();
  ctx.globalAlpha = 1;
  ctx.lineWidth = 1;
  for (let i = 0; i < count; i++) {
    const s = overlayPool[i];
    switch (s.kind) {
      case "interactive": {
        const obj = tick.interactives?.[s.index];
        if (!obj || obj.isActivated) break;
        const propId = resolveInteractivePropId(obj.id, obj.kind, obj.displayName);
        const isRareVein = obj.kind === "RareResourceVein" || Boolean(obj.isRareNode);
        const isResNode = obj.kind === "ResourceNode";
        const col = isRareVein ? (obj.guardianActive ? theme.telegraphDanger : theme.rarityUnique)
          : isResNode ? (obj.resourceCategory === "Herbalism" ? theme.beneficialTeal : obj.resourceCategory === "Relic" ? theme.allyCyan : theme.flameCrystal)
            : /ambush|beacon/i.test(`${obj.id} ${obj.kind}`) ? theme.ambushBeacon : obj.isCorruptedShrine ? theme.dotViolet
              : propId === "PROP_FLAME_VEIN" ? theme.flameCrystal
                : propId === "PROP_WELLSPRING" ? theme.beneficialTeal
                  : theme.interactableGold;
        const labelText = isRareVein && obj.guardianActive ? `${obj.displayName} [Guardian]` : obj.displayName;
        const isHovered = s.flag;
        const hasSprite = s.r > 0;
        const labelY = s.y - (hasSprite ? 31 : 19) * zoom;
        ctx.font = isHovered ? OVERLAY_FONTS.interactiveLabelHover : OVERLAY_FONTS.interactiveLabel;
        ctx.textAlign = "center";
        if (isHovered) {
          const boxW = Math.max(52, Math.ceil(ctx.measureText(labelText).width) + 12);
          ctx.fillStyle = "rgba(28,22,14,0.9)";
          ctx.fillRect(s.x - boxW / 2, labelY - 12, boxW, 17);
          ctx.strokeStyle = col;
          ctx.lineWidth = 1;
          ctx.strokeRect(s.x - boxW / 2, labelY - 12, boxW, 17);
        }
        ctx.fillStyle = theme.shadowInk;
        ctx.fillText(labelText, s.x + 1, labelY + 1);
        ctx.fillStyle = isHovered ? theme.textHighlight : col;
        ctx.fillText(labelText, s.x, labelY);
        break;
      }
      case "monster": {
        const m = tick.monsters[s.index];
        if (!m) break;
        const tier = monsterTier(m);
        const isBoss = tier === 3;
        const isRare = tier === 2;
        const isMagic = tier === 1;
        const isTargeted = s.flag;
        const r = s.r;
        const damaged = m.health < m.maxHealth - 0.5;
        const showHpBar =
          settings.healthBars === "always" ||
          (settings.healthBars === "damaged" && (damaged || isBoss || isRare || isMagic || isTargeted)) ||
          (settings.healthBars === "boss" && (isBoss || isTargeted));
        const barW = isBoss ? 92 : isRare ? 58 : isMagic ? 48 : 38;
        const barX = s.x - barW / 2;
        const barY = s.y - r - 14;
        if (showHpBar) {
          const hpPct = m.maxHealth > 0 ? Math.max(0, Math.min(1, m.health / m.maxHealth)) : 0;
          ctx.fillStyle = theme.bgCanvas;
          ctx.fillRect(barX, barY, barW, 6);
          ctx.fillStyle = theme.resHealth;
          ctx.fillRect(barX, barY, barW * hpPct, 6);
          ctx.strokeStyle = theme.borderSubtle;
          ctx.lineWidth = 1;
          ctx.strokeRect(barX, barY, barW, 6);
        }
        const hasLabel = isBoss || isRare || isMagic;
        const nameY = s.y - r - 20;
        if (hasLabel) {
          const label = isBoss ? `${m.name} (P${m.bossPhase})` : m.name;
          ctx.font = isBoss ? OVERLAY_FONTS.bossName : OVERLAY_FONTS.eliteName;
          ctx.textAlign = "center";
          ctx.fillStyle = isBoss ? theme.textGold : isRare ? theme.rarityRare : theme.rarityMagic;
          ctx.fillText(label, s.x, nameY);
        }
        if (m.dotCount > 0) {
          ctx.font = OVERLAY_FONTS.badge;
          ctx.textAlign = "left";
          ctx.fillStyle = theme.dotViolet;
          ctx.fillText(`DoT x${m.dotCount}`, s.x + barW / 2 + 5, s.y - r - 8);
        }
        if (m.telegraphSkillName && (m.telegraphRemainingSeconds ?? 0) > 0) {
          const total = Math.max(0.05, m.telegraphTotalSeconds ?? 1);
          const frac = Math.max(0, Math.min(1, 1 - (m.telegraphRemainingSeconds ?? 0) / total));
          const castW = Math.max(barW, 52);
          const castX = s.x - castW / 2;
          const castY = hasLabel ? nameY - 14 : s.y - r - 24;
          ctx.fillStyle = theme.bgCanvas;
          ctx.fillRect(castX, castY, castW, 5);
          ctx.fillStyle = theme.telegraphDanger;
          ctx.fillRect(castX, castY, castW * frac, 5);
          ctx.strokeStyle = theme.borderSubtle;
          ctx.lineWidth = 1;
          ctx.strokeRect(castX, castY, castW, 5);
          ctx.font = OVERLAY_FONTS.cast;
          ctx.textAlign = "center";
          ctx.fillStyle = theme.shadowInk;
          ctx.fillText(m.telegraphSkillName, s.x + 1, castY - 3);
          ctx.fillStyle = theme.telegraphDanger;
          ctx.fillText(m.telegraphSkillName, s.x, castY - 4);
        }
        break;
      }
      case "other": {
        const o = tick.otherPlayers?.[s.index];
        if (!o) break;
        const otherHp = o.maxHealth > 0 ? Math.max(0, Math.min(1, o.health / o.maxHealth)) : 0;
        const oBarW = 44 * zoom;
        ctx.fillStyle = theme.bgCanvas;
        ctx.fillRect(s.x - oBarW / 2, s.y - 26 * zoom, oBarW, 5);
        ctx.fillStyle = theme.allyCyan;
        ctx.fillRect(s.x - oBarW / 2, s.y - 26 * zoom, oBarW * otherHp, 5);
        ctx.strokeStyle = theme.borderSubtle;
        ctx.lineWidth = 1;
        ctx.strokeRect(s.x - oBarW / 2, s.y - 26 * zoom, oBarW, 5);

        const oName = `${o.name} Lv.${o.level}`;
        ctx.font = OVERLAY_FONTS.label;
        const oBoxW = Math.max(88, Math.ceil(ctx.measureText(oName).width) + 14);
        ctx.fillStyle = "rgba(14,12,11,0.82)";
        ctx.fillRect(s.x - oBoxW / 2, s.y + 18 * zoom, oBoxW, 17);
        ctx.fillStyle = theme.allyLabel;
        ctx.textAlign = "center";
        ctx.fillText(oName, s.x, s.y + 18 * zoom + 12);
        break;
      }
      case "npc": {
        const npc = npcs[s.index];
        if (!npc) break;
        const isHovered = s.flag;
        const ringColor = npc.faction === "Ashen Choir" ? theme.hostileRing : theme.textGold;
        const markerY = s.y - 35 * zoom + Math.sin(elapsed * 3.5 + npc.worldX) * 2;
        const qMarker = npcQuestMarkers?.[npc.id];
        if (qMarker === "TurnIn" || qMarker === "Available") {
          ctx.font = OVERLAY_FONTS.questMarker;
          ctx.textAlign = "center";
          ctx.fillStyle = theme.bgCanvas;
          ctx.fillText(qMarker === "TurnIn" ? "?" : "!", s.x + 1, markerY + 5);
          ctx.fillStyle = qMarker === "TurnIn" ? theme.questTurnIn : theme.questAvailable;
          ctx.fillText(qMarker === "TurnIn" ? "?" : "!", s.x, markerY + 4);
        } else {
          ctx.beginPath();
          ctx.moveTo(s.x, markerY - 5);
          ctx.lineTo(s.x + 4, markerY);
          ctx.lineTo(s.x, markerY + 5);
          ctx.lineTo(s.x - 4, markerY);
          ctx.closePath();
          ctx.fillStyle = isHovered ? theme.textHighlight : ringColor;
          ctx.fill();
        }

        ctx.font = isHovered ? OVERLAY_FONTS.npcNameHover : OVERLAY_FONTS.npcName;
        const tag = npc.quickActionScreen ? `${npc.name} [${npc.quickActionScreen}]` : npc.name;
        const boxW = Math.max(84, Math.ceil(ctx.measureText(tag).width) + 14);
        ctx.fillStyle = isHovered ? "rgba(28,22,14,0.95)" : "rgba(14,12,11,0.82)";
        ctx.fillRect(s.x - boxW / 2, s.y + 17 * zoom, boxW, 17);
        ctx.strokeStyle = isHovered ? ringColor : "rgba(232,195,106,0.35)";
        ctx.lineWidth = 1;
        ctx.strokeRect(s.x - boxW / 2, s.y + 17 * zoom, boxW, 17);
        ctx.fillStyle = isHovered ? theme.textHighlight : ringColor;
        ctx.textAlign = "center";
        ctx.fillText(tag, s.x, s.y + 17 * zoom + 12);
        break;
      }
      case "player": {
        const grace = tick.player.respawnGraceRemainingSeconds ?? 0;
        if (grace > 0) {
          const graceLabel = `Protected ${Math.ceil(grace)}s`;
          ctx.font = OVERLAY_FONTS.label;
          ctx.textAlign = "center";
          ctx.fillStyle = theme.shadowInk;
          ctx.fillText(graceLabel, s.x + 1, s.y - 30 + 1);
          ctx.fillStyle = theme.textGold;
          ctx.fillText(graceLabel, s.x, s.y - 30);
        }
        ctx.fillStyle = "rgba(14,12,11,0.82)";
        ctx.fillRect(s.x - 56, s.y + 18, 112, 17);
        ctx.fillStyle = theme.textPrimary;
        ctx.font = OVERLAY_FONTS.label;
        ctx.textAlign = "center";
        ctx.fillText(`${tick.player.name} Lv.${tick.player.level}`, s.x, s.y + 30);
        break;
      }
    }
  }
  ctx.restore();
}

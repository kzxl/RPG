import { chooseActorFrame, FOOT_OFFSET, LONG_ACTION_SHEETS, type ActorFrameInput } from "./actorFrames";
import type { ActiveHazardDto, MapTerrainSnapshot, MonsterTickDto, NpcDto, TelegraphShapeKind, Vec2Dto, WorldTickSnapshot } from "../../api/types";
import {
  getAnimationFrame,
  heroAnimationId,
  getCombatantImage,
  getEntitySheetImage,
  getHeroSheetImage,
  getHeroSpriteImage,
  getMipmappedSprite,
  getNpcSpriteImage,
  getPropImage,
} from "../assetLoader";
import { resolveSpriteFrame } from "./spriteAnimationController";
import { getSheetEntry } from "./spriteSheetRegistry";
import { playFootstep } from "../gameAudio";
import type { GameSettings } from "../gameSettings";
import { computePose, sheetPose, deathPose, drawPosedSprite, pendingImpacts, shadowScale, type ActorAnim, type Pose, type SpriteSource } from "./entityAnimator";
import { ISO_HALF_H, ISO_HALF_W, addCameraKick, isReducedMotionPreferred, projectGroundRadius, spritePickRect, recordPickBox, paddedPickRect, refreshHover, decodeBase64Bytes, type RenderState } from "./isoMath";
import { drawForegroundWallTile, resolveInteractivePropId, type Palette } from "./terrainLayer";
import { BIOME_VISUAL_PROFILES, drawDirectionalShadow, resolveBiomeProfile } from "./biomeVisuals";
import { CANVAS_FONTS, OCCLUSION_XRAY_TOKENS, getCanvasTheme } from "./themeTokens";
import { drawBreakable, drawSingleProp, getBreakableDrawSize } from "./propLayer";

import { isTownArea, isWorldExplored, isWithinSight, SIGHT_RADIUS } from "../minimapRenderer";
import {
  getCachedFloatingNumberText,
  getCachedInteractiveLabel,
  getCachedMonsterCanvasLabel,
  getCachedNpcCanvasLabel,
} from "../displayNames";
import { t, tServer, type UiLang } from "../../i18n/uiText";
import { drawShadowedWorldText, flushWorldLabels, labelDistance, worldLabelAlpha } from "./worldLabels";

const MAX_FLOATING_NUMBERS = 30;
const PLAYER_ATTACK_SECONDS = 0.34;
const HERO_FAST_RUN_SPEED = 3.1;
export const OWN_NAMEPLATE_NEAR_PLAYER_METERS = 20;
const skidDirScratch: Vec2Dto = { x: 0, y: 0 };

/** Own name plate is shown in towns or when another player is near; hidden solo outside towns. */
export function shouldDrawOwnNamePlate(
  terrain: MapTerrainSnapshot | undefined,
  playerPos: Vec2Dto,
  otherPlayers: readonly { position: Vec2Dto }[] | null | undefined
): boolean {
  if (terrain && isTownArea(terrain)) return true;
  if (!otherPlayers || otherPlayers.length === 0) return false;
  const maxSq = OWN_NAMEPLATE_NEAR_PLAYER_METERS * OWN_NAMEPLATE_NEAR_PLAYER_METERS;
  for (let i = 0; i < otherPlayers.length; i++) {
    const dx = otherPlayers[i].position.x - playerPos.x;
    const dy = otherPlayers[i].position.y - playerPos.y;
    if (dx * dx + dy * dy <= maxSq) return true;
  }
  return false;
}

/** Monster health bar visibility: under "damaged" (default), only hurt, hovered, targeted, elite, or boss. */
export function shouldShowMonsterHealthBar(
  m: Pick<MonsterTickDto, "health" | "maxHealth" | "kind" | "rarity">,
  mode: GameSettings["healthBars"],
  isHovered: boolean,
  isSelected: boolean
): boolean {
  if (mode === "always") return true;
  const tier = monsterTier(m as MonsterTickDto);
  const isBoss = tier === 3;
  const isElite = tier === 2 || m.kind === "EliteMonster";
  const isTargeted = isHovered || isSelected;
  if (mode === "boss") return isBoss || isTargeted;
  const damaged = m.health < m.maxHealth - 0.5;
  return damaged || isTargeted || isElite || isBoss;
}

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
  footY: number;
}

const overlayPool: OverlaySlot[] = [];
let overlayCount = 0;
const queuedWallsScratch = new Set<number>();
const wallActorsScratch: Vec2Dto[] = [];
const wallNpcPointScratch: Vec2Dto = { x: 0, y: 0 };
const actorFrameScratch: ActorFrameInput = {
  hero: false,
  alive: true,
  deathAge: 0,
  hitAge: 0,
  windup: false,
  attackAge: -1,
  attackSeconds: undefined,
  castProgress: null,
  basicCast: undefined,
  skillRelease: false,
  moving: false,
  distance: 0,
  size: 0,
  elapsed: 0,
  phase: 0,
  longAction: false,
};

/** Per-frame context captured by renderEntityLayer for the (possibly deferred) World-UI flush. */
const deferredUi = {
  npcs: [] as readonly NpcDto[],
  npcQuestMarkers: undefined as Readonly<Record<string, string>> | undefined,
  terrain: undefined as MapTerrainSnapshot | undefined,
  zoom: 1,
  elapsed: 0,
  lang: "en" as UiLang,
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

function enqueueOverlay(kind: OverlayKind, index: number, x: number, y: number, r = 0, flag = false, footY = 0): void {
  let slot = overlayPool[overlayCount];
  if (!slot) {
    slot = { kind, index, x, y, r, flag, footY };
    overlayPool[overlayCount] = slot;
  } else {
    slot.kind = kind;
    slot.index = index;
    slot.x = x;
    slot.y = y;
    slot.r = r;
    slot.flag = flag;
    slot.footY = footY;
  }
  overlayCount++;
}

/** Largest phase-remaining value observed per telegraphing hazard; fallback when phaseTotalSeconds is absent. */
const hazardPhaseTotals = new Map<string, number>();
const liveHazardKeys = new Set<string>();

export const TELEGRAPH_SPRITE_SIZE = 128;
export const TELEGRAPH_TINT_CAP_ALPHA = 0.36;
export const TELEGRAPH_IMPACT_FLASH_SECONDS = 0.16;
const TELEGRAPH_TINT_BUF_SCALE = 0.5;
const MAX_IMPACT_FLASHES = 24;

interface TelegraphSpriteSet {
  tint: HTMLCanvasElement;
  rim: HTMLCanvasElement;
  front: HTMLCanvasElement;
  flash: HTMLCanvasElement;
}

interface QueuedCircleTelegraph {
  key: string;
  worldX: number;
  worldY: number;
  radiusMeters: number;
  sx: number;
  sy: number;
  rx: number;
  ry: number;
  progress: number;
  color: string;
  tintStrength: number;
  rimAlpha: number;
  rimWidth: number;
  frontAlpha: number;
  spinSeed: number;
}

interface TrackedTelegraphState {
  worldX: number;
  worldY: number;
  radiusMeters: number;
  color: string;
  progress: number;
  rimAlpha: number;
}

interface ImpactRimFlash {
  worldX: number;
  worldY: number;
  radiusMeters: number;
  color: string;
  age: number;
  duration: number;
  peakAlpha: number;
}

const telegraphSpriteCache = new Map<string, TelegraphSpriteSet>();
let telegraphTintCanvas: HTMLCanvasElement | null = null;
let telegraphTintCtx: CanvasRenderingContext2D | null = null;
const queuedTelegraphPool: QueuedCircleTelegraph[] = [];
let queuedTelegraphCount = 0;
let prevTelegraphStates = new Map<string, TrackedTelegraphState>();
let currTelegraphStates = new Map<string, TrackedTelegraphState>();
const impactFlashes: ImpactRimFlash[] = [];
let lastTelegraphAreaSeed = -1;

/** Pure evaluator for overlapping ground tint alpha through the clamped tint buffer (never sums to solid red). */
export function evaluateTelegraphOverlapAlpha(
  overlapCount: number,
  perDiscAlpha = 0.85,
  capAlpha = TELEGRAPH_TINT_CAP_ALPHA
): number {
  const n = Math.max(0, Math.floor(overlapCount));
  if (n === 0) return 0;
  const a = Math.max(0, Math.min(1, perDiscAlpha));
  const bufAlpha = 1 - Math.pow(1 - a, n);
  return Math.min(capAlpha, bufAlpha * capAlpha);
}

function parseHexOrRgb(color: string): [number, number, number] {
  const hex = /^#([0-9a-fA-F]{6})$/.exec(color.trim());
  if (hex) {
    const n = parseInt(hex[1], 16);
    return [(n >> 16) & 255, (n >> 8) & 255, n & 255];
  }
  const rgb = /rgba?\((\d+)\s*,\s*(\d+)\s*,\s*(\d+)/.exec(color);
  if (rgb) return [Number(rgb[1]), Number(rgb[2]), Number(rgb[3])];
  return [217, 74, 42];
}

function makeOffscreen2d(w: number, h: number): [HTMLCanvasElement, CanvasRenderingContext2D] | null {
  if (typeof document === "undefined") return null;
  const c = document.createElement("canvas");
  c.width = w;
  c.height = h;
  let g: CanvasRenderingContext2D | null = null;
  try {
    g = c.getContext("2d");
  } catch {
    g = null;
  }
  return g ? [c, g] : null;
}

function ensureTelegraphTintBuffer(tw: number, th: number): CanvasRenderingContext2D | null {
  if (typeof document === "undefined") return null;
  if (!telegraphTintCanvas || !telegraphTintCtx) {
    const made = makeOffscreen2d(tw, th);
    if (!made) return null;
    telegraphTintCanvas = made[0];
    telegraphTintCtx = made[1];
  }
  if (telegraphTintCanvas.width !== tw || telegraphTintCanvas.height !== th) {
    telegraphTintCanvas.width = tw;
    telegraphTintCanvas.height = th;
  }
  return telegraphTintCtx;
}

/**
 * Lazily bakes and caches the 4 sprite layers for a telegraph color once (zero per-frame gradients):
 * 1) dark ground tint with soft inner gradient, 2) glowing uneven ember rim, 3) advancing bright front, 4) impact rim flash.
 */
function getTelegraphSprites(color: string): TelegraphSpriteSet | null {
  const hit = telegraphSpriteCache.get(color);
  if (hit) return hit;
  const sz = TELEGRAPH_SPRITE_SIZE;
  const half = sz * 0.5;
  const edgeR = half - 2;
  const [cr, cg, cb] = parseHexOrRgb(color);
  // Darkened crimson-shifted ground tint keeps characters/floor crisp while reading as unmistakable danger.
  const tr = Math.round(cr * 0.46 + 18);
  const tg = Math.round(cg * 0.18 + 4);
  const tb = Math.round(cb * 0.16 + 4);
  const emberR = Math.min(255, Math.round(cr * 1.12 + 30));
  const emberG = Math.min(255, Math.round(cg * 1.05 + 48));
  const emberB = Math.min(255, Math.round(cb * 0.72 + 18));
  const hotR = Math.min(255, Math.round(cr * 0.55 + 145));
  const hotG = Math.min(255, Math.round(cg * 0.55 + 140));
  const hotB = Math.min(255, Math.round(cb * 0.4 + 108));

  // 1. Dark red ground tint with soft inner gradient (lighter translucent core -> deeper rim)
  const tintMade = makeOffscreen2d(sz, sz);
  if (!tintMade || typeof tintMade[1].createRadialGradient !== "function") return null;
  const [tintCanvas, tctx] = tintMade;
  const tGrad = tctx.createRadialGradient(half, half, 0, half, half, edgeR);
  tGrad.addColorStop(0, `rgba(${tr},${tg},${tb},0.36)`);
  tGrad.addColorStop(0.58, `rgba(${tr},${tg},${tb},0.56)`);
  tGrad.addColorStop(0.88, `rgba(${tr},${tg},${tb},0.92)`);
  tGrad.addColorStop(0.97, `rgba(${tr},${tg},${tb},0.88)`);
  tGrad.addColorStop(1, `rgba(${tr},${tg},${tb},0)`);
  tctx.fillStyle = tGrad;
  tctx.fillRect(0, 0, sz, sz);

  // 2. Glowing uneven ember rim at exact danger perimeter (r = edgeR)
  const rimMade = makeOffscreen2d(sz, sz);
  if (!rimMade) return null;
  const [rimCanvas, rctx] = rimMade;
  const rimGlow = rctx.createRadialGradient(half, half, edgeR * 0.84, half, half, half);
  rimGlow.addColorStop(0, `rgba(${cr},${cg},${cb},0)`);
  rimGlow.addColorStop(0.55, `rgba(${cr},${cg},${cb},0.28)`);
  rimGlow.addColorStop(0.82, `rgba(${emberR},${emberG},${emberB},0.55)`);
  rimGlow.addColorStop(1, `rgba(${cr},${cg},${cb},0)`);
  rctx.fillStyle = rimGlow;
  rctx.fillRect(0, 0, sz, sz);

  const segs = 72;
  const step = (Math.PI * 2) / segs;
  rctx.lineCap = "round";
  for (let i = 0; i < segs; i++) {
    const a0 = i * step;
    const a1 = a0 + step * 1.15;
    const mid = (a0 + a1) * 0.5;
    const wave =
      0.5 +
      0.24 * Math.sin(mid * 3 + 0.4) +
      0.16 * Math.sin(mid * 7 - 1.1) +
      0.10 * Math.sin(mid * 13 + 2.3);
    const wNorm = Math.max(0.18, Math.min(1, wave));
    const rJit = edgeR - 0.8 + Math.sin(mid * 5 + 0.9) * 0.65;

    // Outer ember halo stroke
    rctx.strokeStyle = `rgba(${cr},${cg},${cb},${(0.32 + 0.46 * wNorm).toFixed(3)})`;
    rctx.lineWidth = 2.4 + 3.2 * wNorm;
    rctx.beginPath();
    rctx.arc(half, half, rJit, a0, a1);
    rctx.stroke();

    // Inner bright uneven ember core
    rctx.strokeStyle = `rgba(${emberR},${emberG},${emberB},${(0.45 + 0.52 * wNorm).toFixed(3)})`;
    rctx.lineWidth = 0.9 + 1.5 * wNorm;
    rctx.beginPath();
    rctx.arc(half, half, rJit, a0, a1);
    rctx.stroke();

    // Occasional bright ember hot-nodes along peaks
    if (wNorm > 0.78) {
      rctx.strokeStyle = `rgba(${hotR},${hotG},${hotB},${((wNorm - 0.78) * 3.8).toFixed(3)})`;
      rctx.lineWidth = 1.1;
      rctx.beginPath();
      rctx.arc(half, half, rJit, mid - step * 0.35, mid + step * 0.35);
      rctx.stroke();
    }
  }

  // 3. Expanding bright front: soft inner trail peaking at a crisp bright leading edge at r = edgeR
  const frontMade = makeOffscreen2d(sz, sz);
  if (!frontMade) return null;
  const [frontCanvas, fctx] = frontMade;
  const fGrad = fctx.createRadialGradient(half, half, edgeR * 0.55, half, half, edgeR);
  fGrad.addColorStop(0, `rgba(${cr},${cg},${cb},0)`);
  fGrad.addColorStop(0.55, `rgba(${cr},${cg},${cb},0.16)`);
  fGrad.addColorStop(0.84, `rgba(${emberR},${emberG},${emberB},0.48)`);
  fGrad.addColorStop(0.95, `rgba(${hotR},${hotG},${hotB},0.92)`);
  fGrad.addColorStop(1, `rgba(${hotR},${hotG},${hotB},0)`);
  fctx.fillStyle = fGrad;
  fctx.fillRect(0, 0, sz, sz);
  fctx.strokeStyle = `rgba(${hotR},${hotG},${hotB},0.95)`;
  fctx.lineWidth = 1.75;
  fctx.beginPath();
  fctx.arc(half, half, edgeR - 1.2, 0, Math.PI * 2);
  fctx.stroke();

  // 4. Brief impact rim flash sprite: luminous hot rim flare right at the perimeter
  const flashMade = makeOffscreen2d(sz, sz);
  if (!flashMade) return null;
  const [flashCanvas, flctx] = flashMade;
  const flGrad = flctx.createRadialGradient(half, half, edgeR * 0.76, half, half, half);
  flGrad.addColorStop(0, `rgba(${emberR},${emberG},${emberB},0)`);
  flGrad.addColorStop(0.52, `rgba(${emberR},${emberG},${emberB},0.45)`);
  flGrad.addColorStop(0.80, `rgba(${hotR},${hotG},${hotB},0.98)`);
  flGrad.addColorStop(0.92, `rgba(255,244,218,0.95)`);
  flGrad.addColorStop(1, `rgba(${emberR},${emberG},${emberB},0)`);
  flctx.fillStyle = flGrad;
  flctx.fillRect(0, 0, sz, sz);

  const set: TelegraphSpriteSet = { tint: tintCanvas, rim: rimCanvas, front: frontCanvas, flash: flashCanvas };
  telegraphSpriteCache.set(color, set);
  return set;
}

function enqueueCircleTelegraph(
  key: string,
  worldX: number,
  worldY: number,
  radiusMeters: number,
  sx: number,
  sy: number,
  rx: number,
  ry: number,
  progress: number,
  color: string,
  tintStrength: number,
  rimAlpha: number,
  rimWidth: number,
  frontAlpha: number,
  spinSeed: number
): void {
  let slot = queuedTelegraphPool[queuedTelegraphCount];
  if (!slot) {
    slot = { key, worldX, worldY, radiusMeters, sx, sy, rx, ry, progress, color, tintStrength, rimAlpha, rimWidth, frontAlpha, spinSeed };
    queuedTelegraphPool[queuedTelegraphCount] = slot;
  } else {
    slot.key = key;
    slot.worldX = worldX;
    slot.worldY = worldY;
    slot.radiusMeters = radiusMeters;
    slot.sx = sx;
    slot.sy = sy;
    slot.rx = rx;
    slot.ry = ry;
    slot.progress = progress;
    slot.color = color;
    slot.tintStrength = tintStrength;
    slot.rimAlpha = rimAlpha;
    slot.rimWidth = rimWidth;
    slot.frontAlpha = frontAlpha;
    slot.spinSeed = spinSeed;
  }
  queuedTelegraphCount++;
  currTelegraphStates.set(key, { worldX, worldY, radiusMeters, color, progress, rimAlpha });
}

function flushCircleTelegraphs(
  ctx: CanvasRenderingContext2D,
  width: number,
  height: number,
  dt: number,
  elapsed: number,
  cam: Vec2Dto,
  halfW: number,
  halfH: number,
  w2s: (pt: Vec2Dto, c: Vec2Dto) => Vec2Dto
): void {
  // Detect telegraphs that just completed (reached impact) and spawn a brief rim flash.
  for (const [key, prev] of prevTelegraphStates) {
    const curr = currTelegraphStates.get(key);
    const impacted = (!curr && prev.progress >= 0.65) || (curr !== undefined && prev.progress >= 0.72 && curr.progress < 0.2);
    if (impacted && impactFlashes.length < MAX_IMPACT_FLASHES) {
      impactFlashes.push({
        worldX: prev.worldX,
        worldY: prev.worldY,
        radiusMeters: prev.radiusMeters,
        color: prev.color,
        age: 0,
        duration: TELEGRAPH_IMPACT_FLASH_SECONDS,
        peakAlpha: Math.min(1, prev.rimAlpha + 0.25),
      });
    }
  }
  prevTelegraphStates.clear();
  const tmp = prevTelegraphStates;
  prevTelegraphStates = currTelegraphStates;
  currTelegraphStates = tmp;

  const count = queuedTelegraphCount;
  queuedTelegraphCount = 0;

  if (count > 0) {
    const canUseSprites = typeof ctx.drawImage === "function" && typeof document !== "undefined";
    let usedClampedBuffer = false;

    // Pass 1: Non-stacking dark red ground tint with soft inner gradient.
    if (canUseSprites && count >= 2 && width > 0 && height > 0) {
      const tw = Math.max(1, Math.ceil(width * TELEGRAPH_TINT_BUF_SCALE));
      const th = Math.max(1, Math.ceil(height * TELEGRAPH_TINT_BUF_SCALE));
      const tctx = ensureTelegraphTintBuffer(tw, th);
      if (tctx && telegraphTintCanvas) {
        tctx.setTransform(1, 0, 0, 1, 0, 0);
        tctx.globalCompositeOperation = "source-over";
        tctx.globalAlpha = 1;
        tctx.clearRect(0, 0, tw, th);
        let anyTint = false;
        for (let i = 0; i < count; i++) {
          const q = queuedTelegraphPool[i];
          const sprites = getTelegraphSprites(q.color);
          if (!sprites) continue;
          tctx.globalAlpha = Math.max(0, Math.min(1, q.tintStrength));
          tctx.drawImage(
            sprites.tint,
            (q.sx - q.rx) * TELEGRAPH_TINT_BUF_SCALE,
            (q.sy - q.ry) * TELEGRAPH_TINT_BUF_SCALE,
            q.rx * 2 * TELEGRAPH_TINT_BUF_SCALE,
            q.ry * 2 * TELEGRAPH_TINT_BUF_SCALE
          );
          anyTint = true;
        }
        tctx.globalAlpha = 1;
        if (anyTint) {
          ctx.save();
          ctx.globalCompositeOperation = "source-over";
          ctx.imageSmoothingEnabled = true;
          ctx.globalAlpha = TELEGRAPH_TINT_CAP_ALPHA;
          ctx.drawImage(telegraphTintCanvas, 0, 0, tw, th, 0, 0, width, height);
          ctx.restore();
          usedClampedBuffer = true;
        }
      }
    }

    // Pass 2: Single-disc tint (when count === 1) + glowing uneven ember rim + expanding bright front + pre-impact flash.
    for (let i = 0; i < count; i++) {
      const q = queuedTelegraphPool[i];
      const sprites = canUseSprites ? getTelegraphSprites(q.color) : null;
      ctx.save();
      if (sprites) {
        if (!usedClampedBuffer) {
          ctx.globalAlpha = TELEGRAPH_TINT_CAP_ALPHA * Math.max(0, Math.min(1, q.tintStrength));
          ctx.drawImage(sprites.tint, q.sx - q.rx, q.sy - q.ry, q.rx * 2, q.ry * 2);
        }

        // Expanding bright front from center to rim exactly matching progress 0..1.
        if (q.progress > 0.01) {
          const frx = q.rx * q.progress;
          const fry = q.ry * q.progress;
          ctx.globalCompositeOperation = "lighter";
          ctx.globalAlpha = Math.min(0.88, q.frontAlpha * (0.45 + 0.55 * q.progress));
          ctx.drawImage(sprites.front, q.sx - frx, q.sy - fry, frx * 2, fry * 2);
          ctx.globalCompositeOperation = "source-over";
        }

        // Glowing uneven ember rim at exact outer boundary (subtle organic flicker).
        const rimFlicker = 0.88 + 0.12 * Math.sin(elapsed * 7.5 + q.spinSeed);
        ctx.globalAlpha = Math.min(1, q.rimAlpha * rimFlicker);
        ctx.drawImage(sprites.rim, q.sx - q.rx, q.sy - q.ry, q.rx * 2, q.ry * 2);

        // Pre-impact rim flare in the final 6% before detonation so the flash bridges seamlessly into impact.
        if (q.progress >= 0.94) {
          const preFlash = (q.progress - 0.94) / 0.06;
          ctx.globalCompositeOperation = "lighter";
          ctx.globalAlpha = preFlash * 0.68;
          ctx.drawImage(sprites.flash, q.sx - q.rx, q.sy - q.ry, q.rx * 2, q.ry * 2);
          ctx.globalCompositeOperation = "source-over";
        }
      } else {
        // Minimal mock/headless fallback (no per-frame gradients).
        ctx.beginPath();
        ctx.ellipse(q.sx, q.sy, q.rx, q.ry, 0, 0, Math.PI * 2);
        ctx.globalAlpha = TELEGRAPH_TINT_CAP_ALPHA * Math.min(1, q.tintStrength) * 0.65;
        ctx.fillStyle = q.color;
        ctx.fill();
        if (q.progress > 0.01) {
          ctx.beginPath();
          ctx.ellipse(q.sx, q.sy, q.rx * q.progress, q.ry * q.progress, 0, 0, Math.PI * 2);
          ctx.globalAlpha = Math.min(0.9, q.frontAlpha);
          ctx.strokeStyle = q.color;
          ctx.lineWidth = Math.max(1.2, q.rimWidth);
          ctx.stroke();
        }
        ctx.beginPath();
        ctx.ellipse(q.sx, q.sy, q.rx, q.ry, 0, 0, Math.PI * 2);
        ctx.globalAlpha = q.rimAlpha;
        ctx.strokeStyle = q.color;
        ctx.lineWidth = q.rimWidth;
        ctx.stroke();
      }
      ctx.restore();
    }
  }

  // Pass 3: Brief post-impact rim flashes (cached flash sprite, decays over 0.16s).
  let writeIdx = 0;
  for (let i = 0; i < impactFlashes.length; i++) {
    const f = impactFlashes[i];
    f.age += dt;
    if (f.age >= f.duration) continue;
    const t = f.age / f.duration;
    const fade = (1 - t) * (1 - t);
    const pt = w2s({ x: f.worldX, y: f.worldY }, cam);
    const { rx, ry } = projectGroundRadius(f.radiusMeters, halfW, halfH);
    const expand = 1 + 0.04 * t;
    const frx = rx * expand;
    const fry = ry * expand;
    const sprites = typeof ctx.drawImage === "function" ? getTelegraphSprites(f.color) : null;
    ctx.save();
    if (sprites) {
      ctx.globalCompositeOperation = "lighter";
      ctx.globalAlpha = f.peakAlpha * fade;
      ctx.drawImage(sprites.flash, pt.x - frx, pt.y - fry, frx * 2, fry * 2);
    } else {
      ctx.beginPath();
      ctx.ellipse(pt.x, pt.y, frx, fry, 0, 0, Math.PI * 2);
      ctx.globalAlpha = f.peakAlpha * fade;
      ctx.strokeStyle = f.color;
      ctx.lineWidth = 2.5 * (1 - t * 0.5);
      ctx.stroke();
    }
    ctx.restore();
    impactFlashes[writeIdx++] = f;
  }
  impactFlashes.length = writeIdx;
}

/** Exposes active impact flash count for deterministic tests. */
export function getActiveTelegraphImpactFlashCount(): number {
  return impactFlashes.length;
}

/** Resets telegraph flash/tracking state between areas or unit tests. */
export function resetTelegraphEffectsForTests(): void {
  prevTelegraphStates.clear();
  currTelegraphStates.clear();
  impactFlashes.length = 0;
  queuedTelegraphCount = 0;
  lastTelegraphAreaSeed = -1;
}

export function hazardKey(hz: ActiveHazardDto, fallbackIndex = 0): string {
  return `${hz.hazardId}:${hz.zoneIndex ?? fallbackIndex}`;
}

/** Fill ratio (0..1) of a telegraph from server remaining/total seconds; null when no usable total exists. */
export function computeTelegraphProgress(remaining: number | undefined, total: number | undefined): number | null {
  if (remaining === undefined || !Number.isFinite(remaining) || remaining < 0) return null;
  if (total === undefined || !Number.isFinite(total) || !(total > 0.05)) return null;
  return Math.max(0, Math.min(1, 1 - remaining / total));
}

export function hazardTelegraphProgress(hz: ActiveHazardDto, elapsed: number, fallbackIndex = 0): number {
  const ext = hz as ActiveHazardDto & { remainingSeconds?: number };
  const remaining = ext.remainingSeconds ?? hz.phaseRemainingSeconds;
  const serverTotal = hz.totalSeconds ?? hz.phaseTotalSeconds;
  const key = hazardKey(hz, fallbackIndex);
  // Server-supplied total wins: a late joiner never sees an inflated "max observed" fill skew.
  const server = computeTelegraphProgress(remaining, serverTotal);
  if (server !== null) {
    hazardPhaseTotals.delete(key);
    return server;
  }
  if (Number.isFinite(remaining) && remaining >= 0) {
    const seen = Math.max(hazardPhaseTotals.get(key) ?? 0, remaining);
    hazardPhaseTotals.set(key, seen);
    const observed = computeTelegraphProgress(remaining, seen);
    if (observed !== null) return observed;
  }
  return (elapsed * 1.4) % 1;
}

/** Progress (0 -> 1) toward volatile death burst detonation so the warning intensifies until impact. */
export function volatileDeathProgress(remainingSeconds: number, totalSeconds: number): number {
  return Math.max(0, Math.min(1, 1 - remainingSeconds / Math.max(0.01, totalSeconds)));
}

export interface MonsterTelegraphSpec {
  kind: "none" | "circle" | "ranged";
  reachMeters: number;
  progress: number;
  inRange: boolean;
  rimWidth: number;
  rimAlpha: number;
  fillAlpha: number;
  sweepFillAlpha: number;
}

const RANGED_TELEGRAPH_THRESHOLD_METERS = 4.0;
const FALLBACK_MELEE_REACH_METERS = 2.4;

export function computeMonsterTelegraph(m: MonsterTickDto, targetPos: Vec2Dto | null): MonsterTelegraphSpec {
  if (!m.telegraphSkillName || !((m.telegraphRemainingSeconds ?? 0) > 0)) {
    return { kind: "none", reachMeters: 0, progress: 0, inRange: false, rimWidth: 0, rimAlpha: 0, fillAlpha: 0, sweepFillAlpha: 0 };
  }
  const total = Math.max(0.05, m.telegraphTotalSeconds ?? 1);
  const progress = Math.max(0, Math.min(1, 1 - (m.telegraphRemainingSeconds ?? 0) / total));
  const reachMeters = (m.telegraphRadiusMeters ?? 0) > 0
    ? m.telegraphRadiusMeters!
    : (m.telegraphRadius ?? 0) > 0
      ? m.telegraphRadius!
      : FALLBACK_MELEE_REACH_METERS;
  const kind = reachMeters >= RANGED_TELEGRAPH_THRESHOLD_METERS ? "ranged" : "circle";
  const dist = targetPos ? Math.hypot(targetPos.x - m.position.x, targetPos.y - m.position.y) : Infinity;
  const inRange = dist <= reachMeters;
  const tier = monsterTier(m);
  if (tier === 3) {
    return { kind, reachMeters, progress, inRange, rimWidth: 2.0, rimAlpha: 0.72 + 0.23 * progress, fillAlpha: 0.10, sweepFillAlpha: 0.12 + 0.18 * progress };
  }
  if (tier === 2) {
    return { kind, reachMeters, progress, inRange, rimWidth: 1.5, rimAlpha: 0.58 + 0.27 * progress, fillAlpha: 0.07, sweepFillAlpha: 0.09 + 0.14 * progress };
  }
  return { kind, reachMeters, progress, inRange, rimWidth: 1.1, rimAlpha: 0.42 + 0.26 * progress, fillAlpha: 0.045, sweepFillAlpha: 0.055 + 0.10 * progress };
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
  return (tier === 3 ? 40 : tier === 2 ? 26 : tier === 1 ? 21.5 : 19) * zoom;
}

function animatedSprite(
  id: string,
  hero: boolean,
  anim: ActorAnim,
  size: number,
  zoom: number,
  dpr: number,
  elapsed: number,
  alive = true,
  cast: WorldTickSnapshot["player"]["activeCast"] = null,
  telegraphProgress: number | null = null,
  isFrozen = false
): SpriteSource | null {
  actorFrameScratch.hero = hero;
  actorFrameScratch.alive = alive;
  actorFrameScratch.deathAge = anim.deadSeconds;
  actorFrameScratch.hitAge = (1 - anim.hitT) * 0.24;
  actorFrameScratch.windup = anim.windup;
  actorFrameScratch.attackAge = anim.attackT > 0 ? (1 - anim.attackT) * anim.attackSeconds : -1;
  actorFrameScratch.attackSeconds = anim.attackSeconds;
  actorFrameScratch.castProgress = cast ? cast.elapsedSeconds / Math.max(0.01, cast.totalSeconds) : null;
  actorFrameScratch.basicCast = cast?.skillId.startsWith("BASIC_");
  actorFrameScratch.skillRelease = anim.skillRelease;
  actorFrameScratch.moving = anim.speed > 0.35;
  actorFrameScratch.distance = anim.distance;
  actorFrameScratch.size = size;
  actorFrameScratch.elapsed = elapsed;
  actorFrameScratch.phase = anim.seed;
  actorFrameScratch.telegraphProgress = telegraphProgress;
  actorFrameScratch.isFrozen = isFrozen;
  actorFrameScratch.longAction = LONG_ACTION_SHEETS.has(id);
  const selected = chooseActorFrame(actorFrameScratch);
  return getAnimationFrame(id, hero, size * zoom / 0.72 * dpr, selected.row, selected.frame);
}

export const FOOT_ELLIPSE_RY_RATIO = 0.5;
export const NAME_PLATE_RING_GAP = 4;

/** Top Y of a ground-anchored name plate, placed just below the lower edge of the actor's foot ring. */
export function namePlateTopY(footY: number, ringRx: number, zoom: number): number {
  return footY + ringRx * FOOT_ELLIPSE_RY_RATIO + NAME_PLATE_RING_GAP * zoom;
}

/** Grounded isometric foot ellipse (lies on the floor plane under the actor). */
function footEllipse(ctx: CanvasRenderingContext2D, x: number, footY: number, rx: number, pitch = FOOT_ELLIPSE_RY_RATIO): void {
  ctx.beginPath();
  ctx.ellipse(x, footY, rx, rx * pitch, 0, 0, Math.PI * 2);
}

function damageTypeColor(theme: ReturnType<typeof getCanvasTheme>, damageType: string, fallback: string): string {
  switch (damageType) {
    case "Fire": return theme.telegraphDanger;
    case "Cold": return theme.resEs;
    case "Lightning": return theme.damageLightning;
    case "Chaos": return theme.dotViolet;
    case "Acid": return theme.damageAcid;
    default: return fallback;
  }
}

function resolveMonsterTargetPos(
  mp: Vec2Dto,
  playerPos: Vec2Dto,
  playerAlive: boolean,
  otherPlayers: WorldTickSnapshot["otherPlayers"],
  smoothOthers: Map<string, Vec2Dto>
): Vec2Dto {
  let best: Vec2Dto = playerPos;
  let bestSq = playerAlive ? (playerPos.x - mp.x) ** 2 + (playerPos.y - mp.y) ** 2 : Infinity;
  if (otherPlayers) {
    for (let i = 0; i < otherPlayers.length; i++) {
      const o = otherPlayers[i];
      if (!o.isAlive) continue;
      const op = smoothOthers.get(o.characterId) ?? o.position;
      const dSq = (op.x - mp.x) ** 2 + (op.y - mp.y) ** 2;
      if (dSq < bestSq) { bestSq = dSq; best = op; }
    }
  }
  return best;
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
  deferWorldUi = false,
  lang: UiLang = "en"
): void {
  const theme = getCanvasTheme();
  const zoom = state.smoothZoom ?? settings.cameraZoom;
  const pitch = settings.isoPitch;
  deferredUi.npcs = npcs;
  deferredUi.npcQuestMarkers = npcQuestMarkers;
  deferredUi.terrain = terrain;
  deferredUi.zoom = zoom;
  deferredUi.elapsed = elapsed;
  deferredUi.lang = lang;
  deferredUi.pending = false;
  xray.occluded = false;
  xray.hasSprite = false;
  xray.sprite = null;
  xray.pose = null;
  const particles = settings.vfxLevel !== "low";
  const reducedMotion = isReducedMotionPreferred();
  const spriteDpr = settings.dprScale === "0.75" ? 0.75 : settings.dprScale === "1.0" ? 1 : typeof window !== "undefined" ? Math.min(2, window.devicePixelRatio || 1) : 1;
  const biomeProfile = resolveBiomeProfile(terrain?.areaId, terrain?.tileset);
  const biomeDustRgb = (BIOME_VISUAL_PROFILES[biomeProfile] ?? BIOME_VISUAL_PROFILES.fields).tokens.dustRgb;
  state.anim.beginFrame(dt);
  if (terrain && terrain.areaSeed !== lastTelegraphAreaSeed) {
    prevTelegraphStates.clear();
    currTelegraphStates.clear();
    impactFlashes.length = 0;
    lastTelegraphAreaSeed = terrain.areaSeed;
  }
  queuedTelegraphCount = 0;
  currTelegraphStates.clear();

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
  liveHazardKeys.clear();
  if (hazards) for (let i = 0; i < hazards.length; i++) liveHazardKeys.add(hazardKey(hazards[i], i));
  for (const key of hazardPhaseTotals.keys()) if (!liveHazardKeys.has(key)) hazardPhaseTotals.delete(key);
  for (let hi = 0; hi < (hazards?.length ?? 0); hi++) {
    const hz = hazards![hi];
    const pt = w2s(hz.center, cam);
    const { rx, ry } = projectGroundRadius(hz.radiusMeters, halfW, halfH);
    const col = damageTypeColor(theme, hz.damageType, theme.telegraphDanger);
    const pulse = 0.72 + Math.sin(elapsed * (hz.isActive ? 11 : 6)) * 0.28;
    const hzShape = normalizeTelegraphShape(hz.shape);
    if (hzShape !== "Circle" && (hz.isTelegraphing || hz.isActive)) {
      const sweep = hz.isActive ? 1 : hazardTelegraphProgress(hz, elapsed, hi);
      drawShapedTelegraph(ctx, hzShape, hz.center, hz.direction, hz.radiusMeters, hz.width ?? 0, sweep, col, pulse, w2s, cam);
      continue;
    }
    if (hz.isTelegraphing && !hz.isActive) {
      const sweep = hazardTelegraphProgress(hz, elapsed, hi);
      enqueueCircleTelegraph(
        `hz:${hazardKey(hz, hi)}`,
        hz.center.x,
        hz.center.y,
        hz.radiusMeters,
        pt.x,
        pt.y,
        rx,
        ry,
        sweep,
        col,
        0.82,
        0.76 + 0.2 * sweep,
        2.0,
        0.72,
        hz.center.x * 1.7 + hz.center.y * 2.3
      );
    } else if (hz.isActive) {
      ctx.save();
      ctx.beginPath();
      ctx.ellipse(pt.x, pt.y, rx, ry, 0, 0, Math.PI * 2);
      ctx.globalAlpha = 0.28 * pulse;
      ctx.fillStyle = col;
      ctx.fill();
      ctx.globalAlpha = 0.88;
      ctx.strokeStyle = col;
      ctx.lineWidth = 2.4;
      ctx.stroke();
      ctx.restore();
    }
  }

  // Skill & hostile visual pings (never hide hostile danger shapes because of vfxLevel)
  for (const vp of tick.visualPings) {
    if (state.vfx.handles(vp)) continue;
    if (vp.isBeneficial && settings.vfxLevel === "low") continue;
    const alphaScale = !vp.isBeneficial ? 1.0 : settings.vfxLevel === "medium" ? 0.6 : 1.0;
    const pt = w2s(vp.center, cam);
    const col = damageTypeColor(theme, vp.damageType, vp.isBeneficial ? theme.beneficialTeal : theme.telegraphDanger);
    const { rx, ry } = projectGroundRadius(vp.radiusMeters, halfW, halfH);
    if (vp.skillId === "VOLATILE_DEATH") {
      const prog = volatileDeathProgress(vp.remainingSeconds, vp.totalSeconds);
      enqueueCircleTelegraph(
        `vd:${vp.center.x.toFixed(2)},${vp.center.y.toFixed(2)}:${vp.radiusMeters.toFixed(2)}`,
        vp.center.x,
        vp.center.y,
        vp.radiusMeters,
        pt.x,
        pt.y,
        rx,
        ry,
        prog,
        col,
        0.78 + 0.18 * prog,
        0.65 + 0.32 * prog,
        1.8,
        0.78,
        vp.center.x * 2.9 + vp.center.y * 1.3
      );
      continue;
    }
    ctx.save();
    if (vp.skillId === "VOLATILE_BURST") {
      const burstT = volatileDeathProgress(vp.remainingSeconds, vp.totalSeconds);
      const fade = 1 - burstT;
      ctx.beginPath();
      ctx.ellipse(pt.x, pt.y, rx, ry, 0, 0, Math.PI * 2);
      ctx.globalAlpha = 0.34 * fade;
      ctx.fillStyle = col;
      ctx.fill();
      const ringScale = 0.85 + 0.2 * burstT;
      ctx.beginPath();
      ctx.ellipse(pt.x, pt.y, rx * ringScale, ry * ringScale, 0, 0, Math.PI * 2);
      ctx.globalAlpha = 0.95 * fade;
      ctx.strokeStyle = col;
      ctx.lineWidth = Math.max(1.2, 3.8 - 2.4 * burstT);
      ctx.stroke();
    } else {
      const fade = Math.max(0, Math.min(1, vp.remainingSeconds / Math.max(0.01, vp.totalSeconds)));
      ctx.globalAlpha = 0.25 * fade * alphaScale;
      ctx.beginPath();
      ctx.ellipse(pt.x, pt.y, rx, ry, 0, 0, Math.PI * 2);
      ctx.fillStyle = col;
      ctx.fill();
      ctx.globalAlpha = 0.8 * fade * alphaScale;
      ctx.strokeStyle = col;
      ctx.lineWidth = 2;
      ctx.stroke();
    }
    ctx.restore();
  }

  // Monster wind-up telegraphs on the ground plane (always visible regardless of vfxLevel)
  for (let i = 0; i < tick.monsters.length; i++) {
    const m = tick.monsters[i];
    if (m.health <= 0 || !((m.telegraphRemainingSeconds ?? 0) > 0)) continue;
    const mShape = normalizeTelegraphShape(m.telegraphShape);
    if (!m.telegraphSkillName && mShape === "Circle") continue;
    const mp = state.smoothMonsters.get(m.id) ?? m.position;
    if (mShape !== "Circle" && (m.telegraphRadius ?? 0) > 0) {
      const frac = computeTelegraphProgress(m.telegraphRemainingSeconds, m.telegraphTotalSeconds) ?? 0;
      drawShapedTelegraph(ctx, mShape, m.telegraphOrigin ?? mp, m.telegraphDirection, m.telegraphRadius ?? 0, m.telegraphWidth ?? 0,
        frac, theme.telegraphDanger, 0.72 + Math.sin(elapsed * 6) * 0.28, w2s, cam);
      continue;
    }
    const targetPos = resolveMonsterTargetPos(mp, playerPos, tick.player.isAlive, otherPlayers, state.smoothOthers);
    const tele = computeMonsterTelegraph(m, targetPos);
    if (tele.kind === "none") continue;
    const mScreen = w2s(mp, cam);
    const tier = monsterTier(m);
    const tintStrength = tier === 3 ? 0.96 : tier === 2 ? 0.82 : 0.68;
    const frontAlpha = tier === 3 ? 0.88 : tier === 2 ? 0.76 : 0.64;
    if (tele.kind === "circle") {
      const { rx, ry } = projectGroundRadius(tele.reachMeters, halfW, halfH);
      enqueueCircleTelegraph(
        `mon:${m.id}`,
        mp.x,
        mp.y,
        tele.reachMeters,
        mScreen.x,
        mScreen.y,
        rx,
        ry,
        tele.progress,
        theme.telegraphDanger,
        tintStrength,
        tele.rimAlpha,
        tele.rimWidth,
        frontAlpha,
        i * 1.37
      );
    } else {
      const dx = targetPos.x - mp.x;
      const dy = targetPos.y - mp.y;
      const dist = Math.hypot(dx, dy);
      const endWorld = tele.inRange || dist < 1e-4
        ? targetPos
        : { x: mp.x + (dx / dist) * tele.reachMeters, y: mp.y + (dy / dist) * tele.reachMeters };
      const endScreen = w2s(endWorld, cam);
      ctx.save();
      ctx.beginPath();
      ctx.moveTo(mScreen.x, mScreen.y);
      ctx.lineTo(endScreen.x, endScreen.y);
      ctx.strokeStyle = theme.telegraphDanger;
      ctx.lineWidth = tele.inRange ? tele.rimWidth : 1;
      ctx.globalAlpha = tele.inRange ? tele.rimAlpha : tele.rimAlpha * 0.4;
      if (!tele.inRange) ctx.setLineDash([5, 5]);
      ctx.stroke();
      ctx.setLineDash([]);
      ctx.restore();
      if (tele.inRange) {
        const { rx, ry } = projectGroundRadius(0.68, halfW, halfH);
        enqueueCircleTelegraph(
          `monr:${m.id}`,
          endWorld.x,
          endWorld.y,
          0.68,
          endScreen.x,
          endScreen.y,
          rx,
          ry,
          tele.progress,
          theme.telegraphDanger,
          Math.min(1, tintStrength * 1.08),
          Math.min(1, tele.rimAlpha + 0.15),
          tele.rimWidth,
          Math.min(0.92, frontAlpha * 1.1),
          i * 1.91
        );
      }
    }
  }
  flushCircleTelegraphs(ctx, width, height, dt, elapsed, cam, halfW, halfH, w2s);

  // Optional skill range indicator ring around player
  const ringMeters = state.hoveredRangeMeters ?? (settings.showSkillRangeRing === "always" ? 11.5 : null);
  if (settings.showSkillRangeRing !== "off" && ringMeters && ringMeters > 0 && state.smoothPlayer) {
    const pCenter = w2s(state.smoothPlayer, cam);
    ctx.save();
    ctx.beginPath();
    const { rx, ry } = projectGroundRadius(ringMeters, halfW, halfH);
    ctx.ellipse(pCenter.x, pCenter.y, rx, ry, 0, 0, Math.PI * 2);
    ctx.setLineDash([6, 5]);
    ctx.strokeStyle = "rgba(232,195,106,0.48)";
    ctx.lineWidth = 1.5;
    ctx.stroke();
    ctx.restore();
  }

  const w2sCam = (pt: Vec2Dto) => w2s(pt, cam);
  state.motionFx.update(dt);
  state.motionFx.drawGround(ctx, w2sCam, zoom);
  state.anim.drawCorpses(ctx, w2sCam, zoom);

  const explored = tick.exploredBase64 ? decodeBase64Bytes(tick.exploredBase64) : null;

  // Unified depth sorted entities (pooled slots, zero per-frame closures)
  for (let i = 0; i < tick.monsters.length; i++) {
    const m = tick.monsters[i];
    const mp = state.smoothMonsters.get(m.id) ?? m.position;
    if (m.health <= 0) continue;
    if (terrain && !isTownArea(terrain) && !isWithinSight(tick, mp.x, mp.y, SIGHT_RADIUS) && !isWorldExplored(terrain, explored, mp.x, mp.y)) continue;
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
    wallActorsScratch.length = 0;
    wallActorsScratch.push(playerPos);
    if (otherPlayers) {
      for (let i = 0; i < otherPlayers.length; i++) {
        const other = otherPlayers[i];
        wallActorsScratch.push(state.smoothOthers.get(other.characterId) ?? other.position);
      }
    }
    for (let i = 0; i < tick.monsters.length; i++) {
      const monster = tick.monsters[i];
      wallActorsScratch.push(state.smoothMonsters.get(monster.id) ?? monster.position);
    }
    queuedWallsScratch.clear();
    const radius = 8;
    const actorMargin = 160 * zoom;
    const wallMargin = 120 * zoom;
    const queueWallsAround = (ax: number, ay: number) => {
      wallNpcPointScratch.x = ax;
      wallNpcPointScratch.y = ay;
      const actorScreen = w2s(wallNpcPointScratch, cam);
      if (actorScreen.x < -actorMargin || actorScreen.x > width + actorMargin || actorScreen.y < -actorMargin || actorScreen.y > height + actorMargin) return;
      const centerX = Math.floor(ax) - terrain.originX;
      const centerY = Math.floor(ay) - terrain.originY;
      for (let gy = Math.max(0, centerY - radius); gy <= Math.min(terrain.height - 1, centerY + radius); gy++) {
        for (let gx = Math.max(0, centerX - radius); gx <= Math.min(terrain.width - 1, centerX + radius); gx++) {
          const index = gy * terrain.width + gx;
          const tile = tiles[index];
          if ((tile !== 2 && tile !== 6) || queuedWallsScratch.has(index)) continue;
          const north = gy > 0 ? tiles[index - terrain.width] : 0;
          const west = gx > 0 ? tiles[index - 1] : 0;
          if (!isWalkableFloor(north) && !isWalkableFloor(west)) continue;
          const u = terrain.originX + gx;
          const v = terrain.originY + gy;
          wallNpcPointScratch.x = u + 0.5;
          wallNpcPointScratch.y = v + 0.5;
          const screen = w2s(wallNpcPointScratch, cam);
          if (screen.x < -wallMargin || screen.x > width + wallMargin || screen.y < -wallMargin || screen.y > height + wallMargin) continue;
          queuedWallsScratch.add(index);
          enqueueDrawSlot("wall", u + v + 1.05, index, u, v);
        }
      }
    };
    for (let i = 0; i < wallActorsScratch.length; i++) queueWallsAround(wallActorsScratch[i].x, wallActorsScratch[i].y);
    for (let i = 0; i < npcs.length; i++) queueWallsAround(npcs[i].worldX, npcs[i].worldY);
  }

  const pending = pendingImpacts(tick.visualPings);
  activeDrawQueue.sort((a, b) => a.depth - b.depth);

  try {
    for (let qi = 0; qi < activeDrawQueue.length; qi++) {
      const slot = activeDrawQueue[qi];
      switch (slot.kind) {
        case "wall": {
          const gx = slot.index % terrain!.width;
          const gy = Math.floor(slot.index / terrain!.width);
          const u = terrain!.originX + gx;
          const v = terrain!.originY + gy;
          if (smoothPlayer !== null && slot.depth > playerDepth && !xray.occluded) {
            const c0 = w2s({ x: u, y: v }, cam);
            const c1 = w2s({ x: u + 1, y: v }, cam);
            const c2 = w2s({ x: u + 1, y: v + 1 }, cam);
            const c3 = w2s({ x: u, y: v + 1 }, cam);
            const cap = 20 * zoom;
            const left = Math.min(c0.x, c1.x, c2.x, c3.x);
            const right = Math.max(c0.x, c1.x, c2.x, c3.x);
            const top = Math.min(c0.y, c1.y, c2.y, c3.y) - cap;
            const bottom = Math.max(c0.y, c1.y, c2.y, c3.y);
            if (pScreen.x >= left - 14 && pScreen.x <= right + 14 && pScreen.y >= top - 14 && pScreen.y <= bottom + 14) {
              xray.occluded = true;
            }
          }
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
          if (!b.isBroken) {
            const propImg = getPropImage(b.breakableType);
            const size = getBreakableDrawSize(b.breakableType, zoom);
            recordPickBox(state, { kind: "interactive", id: b.id }, spritePickRect(propImg ? { img: propImg } : null,
              { x: scratchScreen.x - size * 0.5, y: scratchScreen.y - size * 0.8, w: size, h: size }));
          }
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
          const isHovered = state.hoveredPick?.kind === "interactive" && state.hoveredPick.id === obj.id;
          const footY = posY + 8 * zoom;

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
            recordPickBox(state, { kind: "interactive", id: obj.id }, spritePickRect({ img: objImg },
              { x: posX - size * 0.5, y: posY - size * 0.72, w: size, h: size }));
            ctx.drawImage(objImg, posX - size * 0.5, posY - size * 0.72, size, size);
          } else {
            recordPickBox(state, { kind: "interactive", id: obj.id }, spritePickRect(null,
              { x: posX - 13 * zoom, y: posY - 14 * zoom, w: 26 * zoom, h: 28 * zoom }));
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
          const footY = pos.y + FOOT_OFFSET * zoom;

          const anim = state.anim.observe(m.id, mp, m.health, dt, { aiState: m.aiState, focus: smoothPlayer, hitDelay: pending.get(m.id) });
          const mTeleProgress = m.telegraphRemainingSeconds && m.telegraphRemainingSeconds > 0
            ? computeTelegraphProgress(m.telegraphRemainingSeconds, m.telegraphTotalSeconds)
            : null;
          const sheet = animatedSprite(m.templateId, false, anim, r * 2 / zoom, zoom, spriteDpr, elapsed, true, null, mTeleProgress, Boolean(m.isFrozen));
          const pose = sheet ? sheetPose(anim, elapsed, zoom, LONG_ACTION_SHEETS.has(m.templateId)) : computePose(anim, elapsed, zoom, isBoss ? 1.4 : isElite ? 1.15 : 1);
          if (state.anim.takeFootfall(anim)) {
            if (particles) state.motionFx.footstep(mp, anim.facing, isBoss ? 2.2 : isElite ? 1.4 : 0.85, biomeDustRgb);
            if (isBoss) playFootstep(true);
            if (isBoss && settings.screenShake > 0) addCameraKick(state, 0, 1, 4.5);
          }
          if (isBoss && settings.screenShake > 0 && anim.attackT === 1) {
            addCameraKick(state, anim.attackDir.x, anim.attackDir.y, 8.5);
          }

          if (settings.showShadows) {
            const sh = shadowScale(pose, zoom);
            drawDirectionalShadow(ctx, pos.x + pose.dx * 0.5, footY, r * 0.9 * sh, r * 0.36 * sh, r * (isBoss ? 2.4 : 1.9), biomeProfile, zoom, 1.0);
          }

          // Grounded isometric foot rings (under the sprite): status, rarity, target.
          ctx.save();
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

          const mSheetEntry = sheet ? null : getSheetEntry(m.templateId);
          const mSheetImg = mSheetEntry ? getEntitySheetImage(m.templateId) : null;
          const spr = (sheet || mSheetImg) ? null : getCombatantImage(m.templateId);
          const flash = state.vfx.hitFlash(m.id);
          if (isReturning) {
            ctx.save();
            ctx.globalAlpha = 0.62;
          }
          if (sheet) {
            const size = r * 2 / 0.72;
            pose.flashWhite = Math.max(pose.flashWhite, 0.85 * flash);
            anim.corpse = { sprite: sheet, w: size, h: size, heavy: isBoss, sheetId: m.templateId, sheetDpr: spriteDpr };
            const idle = getAnimationFrame(m.templateId, false, size * spriteDpr, 0, 0) ?? sheet;
            recordPickBox(state, { kind: "monster", id: m.id, inCombat: m.aiState !== "Idle" && m.aiState !== "Returning" }, spritePickRect(idle,
              { x: pos.x - size / 2, y: footY - size * (sheet.footRatio ?? 1), w: size, h: size }, anim.facing));
            drawPosedSprite(ctx, sheet, pos.x, footY, size, size, anim.facing, pose);
          } else if (mSheetImg && mSheetEntry) {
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
            mPose.flashWhite = Math.max(mPose.flashWhite, 0.85 * flash);
            const sprite: SpriteSource = { img: mSheetImg, src: rf.src };
            const size = r * 2;
            anim.corpse = { sprite, w: size, h: size, heavy: isBoss };
            recordPickBox(state, { kind: "monster", id: m.id, inCombat: m.aiState !== "Idle" && m.aiState !== "Returning" }, spritePickRect(sprite,
              { x: pos.x - size / 2, y: footY - size, w: size, h: size }, anim.facing));
            drawPosedSprite(ctx, sprite, pos.x, footY, size, size, anim.facing, mPose);
          } else if (spr) {
            const size = r * 2;
            const sprite: SpriteSource = { img: getMipmappedSprite(spr, size * spriteDpr) };
            pose.flashWhite = Math.max(pose.flashWhite, 0.85 * flash);
            anim.corpse = { sprite, w: size, h: size, heavy: isBoss };
            recordPickBox(state, { kind: "monster", id: m.id, inCombat: m.aiState !== "Idle" && m.aiState !== "Returning" }, spritePickRect(sprite,
              { x: pos.x - size / 2, y: footY - size, w: size, h: size }, anim.facing));
            drawPosedSprite(ctx, sprite, pos.x, footY, size, size, anim.facing, pose);
          } else {
            ctx.beginPath();
            recordPickBox(state, { kind: "monster", id: m.id, inCombat: m.aiState !== "Idle" && m.aiState !== "Returning" }, spritePickRect(null, { x: pos.x - r, y: footY - r * 2, w: r * 2, h: r * 2 }));
            ctx.arc(pos.x, footY - r, r, 0, Math.PI * 2);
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
          drawEntityStatusOverlays(ctx, pos.x, footY, r * 2, elapsed, zoom, {
            isFrozen: m.isFrozen,
            isStunned: m.isStunned,
            activeStatuses: m.activeStatuses,
            bossChoreographyState: m.bossChoreographyState,
          });
          enqueueOverlay("monster", slot.index, pos.x, footY - r, r, isTargeted);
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
          const oFootY = oScreen.y + FOOT_OFFSET * zoom;
          const oFootR = 18 * zoom;
          footEllipse(ctx, oScreen.x, oFootY, oFootR, pitch);
          ctx.fillStyle = auraFill;
          ctx.fill();
          ctx.strokeStyle = auraStroke;
          ctx.lineWidth = 2;
          ctx.stroke();

          const oAnim = state.anim.observe(o.characterId, op, o.health, dt, { isAlive: o.isAlive });
          const otherCast = state.anim.takeNewCastsFrom(tick.visualPings, op, oAnim);
          if (otherCast && o.isAlive) state.anim.startAttack(oAnim, op, otherCast, PLAYER_ATTACK_SECONDS);
          const otherId = heroAnimationId(o.archetype);
          const otherSheet = animatedSprite(otherId, true, oAnim, 52, zoom, spriteDpr, elapsed, o.isAlive);
          const oPose = otherSheet ? sheetPose(oAnim, elapsed, zoom, LONG_ACTION_SHEETS.has(otherId)) : o.isAlive ? computePose(oAnim, elapsed, zoom, 0.7) : deathPose(oAnim.deadSeconds, oAnim.facing, zoom);
          if (particles && o.isAlive && state.anim.takeFootfall(oAnim)) state.motionFx.footstep(op, oAnim.facing, 0.8, biomeDustRgb);
          if (otherSheet) {
            ctx.save();
            ctx.globalAlpha = 0.94;
            drawPosedSprite(ctx, otherSheet, oScreen.x, oFootY, 52 * zoom / 0.72, 52 * zoom / 0.72, oAnim.facing, oPose);
            ctx.restore();
          } else {
            const fallbackEntry = getSheetEntry(o.archetype);
            const fallbackSheet = fallbackEntry ? getHeroSheetImage(o.archetype) : null;
            if (fallbackSheet && fallbackEntry) {
              const otherFrame = resolveSpriteFrame(fallbackEntry, {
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
              drawPosedSprite(ctx, { img: fallbackSheet, src: otherFrame.src }, oScreen.x, oFootY, 52 * zoom, 52 * zoom, oAnim.facing, otherPose);
              ctx.restore();
            } else {
              const otherImg = getHeroSpriteImage(o.archetype);
              if (otherImg) {
                ctx.save();
                ctx.globalAlpha = 0.94;
                drawPosedSprite(ctx, { img: otherImg }, oScreen.x, oFootY, 52 * zoom, 52 * zoom, oAnim.facing, oPose);
                ctx.restore();
              } else {
                ctx.beginPath();
                ctx.arc(oScreen.x, oScreen.y + (FOOT_OFFSET - 11) * zoom, 11 * zoom, 0, Math.PI * 2);
                ctx.fillStyle = theme.allyCyan;
                ctx.fill();
              }
            }
          }

          enqueueOverlay("other", slot.index, oScreen.x, oScreen.y - 13 * zoom, oFootR, false, oFootY);
          break;
        }
        case "npc": {
          const npc = npcs[slot.index];
          const nScreen = w2s({ x: npc.worldX, y: npc.worldY }, cam);
          const isHovered = state.hoveredPick?.kind === "npc" && state.hoveredPick.id === npc.id;
          const isHostileFaction = npc.faction === "Ashen Choir";
          const ringColor = isHostileFaction ? theme.hostileRing : theme.textGold;
          const nFootY = nScreen.y + FOOT_OFFSET * zoom;
          const npcFootR = (isHovered ? 23 : 19) * zoom;

          if (settings.showShadows) {
            drawDirectionalShadow(ctx, nScreen.x, nFootY, 15 * zoom, 15 * zoom * pitch, 32 * zoom, biomeProfile, zoom, 1.0);
          }
          ctx.save();
          footEllipse(ctx, nScreen.x, nFootY, npcFootR, pitch);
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
            const image = getMipmappedSprite(npcImg, size * spriteDpr);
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
            recordPickBox(state, { kind: "npc", id: npc.id }, spritePickRect({ img: image }, { x: nScreen.x - size / 2, y: nFootY - size, w: size, h: size }));
            drawPosedSprite(ctx, { img: image }, nScreen.x, nFootY, size, size, 1, npcPose);
          } else {
            ctx.beginPath();
            recordPickBox(state, { kind: "npc", id: npc.id }, spritePickRect(null, { x: nScreen.x - 11 * zoom, y: nScreen.y - 17 * zoom, w: 22 * zoom, h: 22 * zoom }));
            ctx.arc(nScreen.x, nScreen.y - 6 * zoom, 11 * zoom, 0, Math.PI * 2);
            ctx.fillStyle = isHostileFaction ? theme.hostileNpc : theme.borderGold;
            ctx.fill();
          }

          enqueueOverlay("npc", slot.index, nScreen.x, nScreen.y - 11 * zoom, npcFootR, isHovered, nFootY);
          break;
        }
        case "player": {
          if (!smoothPlayer) break;
          const alive = tick.player.isAlive;
          const pAnim = state.anim.observe(tick.player.id, smoothPlayer, tick.player.health, dt, { isAlive: alive });
          const castTarget = state.anim.takeNewCastsFrom(tick.visualPings, smoothPlayer, pAnim);
          if (castTarget && alive) state.anim.startAttack(pAnim, smoothPlayer, castTarget, PLAYER_ATTACK_SECONDS);
          const heroId = heroAnimationId(tick.player.archetype);
          const heroSheet = animatedSprite(heroId, true, pAnim, 52, zoom, spriteDpr, elapsed, alive, tick.player.activeCast, null, Boolean(tick.player.isFrozen));
          const pPose: Pose = heroSheet
            ? sheetPose(pAnim, elapsed, zoom, LONG_ACTION_SHEETS.has(heroId), true)
            : alive
              ? computePose(pAnim, elapsed, zoom, 0.7)
              : deathPose(pAnim.deadSeconds, pAnim.facing, zoom);
          const pFacing = pAnim.facing;
          if (alive && state.anim.takeFootfall(pAnim)) {
            if (particles) state.motionFx.footstep(smoothPlayer, pAnim.facing, 1, biomeDustRgb, true);
            playFootstep();
          }
          if (alive && state.anim.takeSkid(pAnim, skidDirScratch) && particles) {
            state.motionFx.skid(smoothPlayer, skidDirScratch.x, skidDirScratch.y, 1, biomeDustRgb);
          }

          const pFootY = pScreen.y + FOOT_OFFSET * zoom;
          const pFootR = 20 * zoom;
          if (settings.showShadows) {
            const sh = shadowScale(pPose, zoom);
            drawDirectionalShadow(ctx, pScreen.x, pFootY, 15 * zoom * sh, 15 * zoom * sh * pitch, 34 * zoom, biomeProfile, zoom, 1.0);
          }
          // Hero focus: thin (~1px) and faint foot ring at normal HP, stronger warning ring only at low health.
          const hpRatio = tick.player.maxHealth > 0 ? tick.player.health / tick.player.maxHealth : 1;
          const lowHp = alive && hpRatio < 0.35 ? 1 - hpRatio / 0.35 : 0;
          ctx.save();
          footEllipse(ctx, pScreen.x, pFootY, pFootR, pitch);
          if (lowHp > 0) {
            const pulse = 0.82 + 0.18 * Math.sin(elapsed * 7);
            ctx.fillStyle = theme.resHealth;
            ctx.globalAlpha = (0.08 + 0.1 * lowHp) * pulse;
            ctx.fill();
            ctx.strokeStyle = theme.telegraphDanger;
            ctx.globalAlpha = (0.5 + 0.38 * lowHp) * pulse;
            ctx.lineWidth = 1.3 + 0.8 * lowHp;
            ctx.stroke();
          } else {
            ctx.strokeStyle = theme.beneficialTeal;
            ctx.globalAlpha = 0.24;
            ctx.lineWidth = 1;
            ctx.stroke();
          }
          ctx.restore();

          // Faint cloak/afterimage trail (2-3 ghosts at low alpha only while running fast).
          if (particles && !reducedMotion) {
            state.motionFx.drawGhosts(ctx, w2sCam, zoom, drawPosedSprite);
          }

          let activeHeroSprite: SpriteSource | null = null;
          let activeHeroSize = 52 * zoom;
          let activeHeroPose: Pose = pPose;

          if (heroSheet) {
            const sprite = heroSheet;
            const size = 52 * zoom / 0.72;
            activeHeroSprite = sprite;
            activeHeroSize = size;
            drawPosedSprite(ctx, sprite, pScreen.x, pFootY, size, size, pFacing, pPose);
            recordXraySprite(sprite, pScreen.x, pFootY, size, size, pFacing, pPose);
          } else {
            const fallbackEntry = getSheetEntry(tick.player.archetype);
            const fallbackSheet = fallbackEntry ? getHeroSheetImage(tick.player.archetype) : null;
            if (fallbackSheet && fallbackEntry) {
              const castProg = tick.player.activeCast
                ? Math.max(0, Math.min(1, tick.player.activeCast.elapsedSeconds / Math.max(0.05, tick.player.activeCast.totalSeconds)))
                : null;
              const rf = resolveSpriteFrame(fallbackEntry, {
                isAlive: alive,
                isFrozen: tick.player.isFrozen,
                attackT: pAnim.attackT,
                isCasting: Boolean(tick.player.activeCast),
                castProgress: castProg,
                speed: pAnim.speed,
                walkPhase: pAnim.walkPhase,
                elapsed,
              });
              const fallbackPose: Pose = alive ? computePose(pAnim, elapsed, zoom, 0.7 * rf.bobAttenuation) : pPose;
              const sprite: SpriteSource = { img: fallbackSheet, src: rf.src };
              activeHeroSprite = sprite;
              activeHeroPose = fallbackPose;
              drawPosedSprite(ctx, sprite, pScreen.x, pFootY, 52 * zoom, 52 * zoom, pFacing, fallbackPose);
              recordXraySprite(sprite, pScreen.x, pFootY, 52 * zoom, 52 * zoom, pFacing, fallbackPose);
            } else {
              const heroImg = getHeroSpriteImage(tick.player.archetype);
              if (heroImg) {
                const sprite: SpriteSource = { img: heroImg };
                activeHeroSprite = sprite;
                drawPosedSprite(ctx, sprite, pScreen.x, pFootY, 52 * zoom, 52 * zoom, pFacing, pPose);
                recordXraySprite(sprite, pScreen.x, pFootY, 52 * zoom, 52 * zoom, pFacing, pPose);
              } else {
                ctx.beginPath();
                ctx.arc(pScreen.x, pScreen.y + (FOOT_OFFSET - 12) * zoom, 12 * zoom, 0, Math.PI * 2);
                ctx.fillStyle = theme.heroFallback;
                ctx.fill();
              }
            }
          }
          if (alive && particles && !reducedMotion && activeHeroSprite && pAnim.speed >= HERO_FAST_RUN_SPEED) {
            state.motionFx.recordGhost(activeHeroSprite, smoothPlayer, activeHeroSize, activeHeroSize, pFacing, activeHeroPose, dt);
          } else {
            state.motionFx.resetGhostTimer();
          }
          if (alive) {
            drawEntityStatusOverlays(ctx, pScreen.x, pFootY, 52 * zoom, elapsed, zoom, {
              isFrozen: tick.player.isFrozen,
              isStunned: tick.player.isStunned,
              activeStatuses: tick.player.activeStatuses,
            });
          }

          const grace = tick.player.respawnGraceRemainingSeconds ?? 0;
          if (grace > 0) {
            ctx.save();
            footEllipse(ctx, pScreen.x, pFootY, (25 + Math.sin(elapsed * 6) * 1.5) * zoom, pitch);
            ctx.fillStyle = "rgba(232,195,106,0.16)";
            ctx.fill();
            ctx.setLineDash([5, 4]);
            ctx.strokeStyle = theme.textGold;
            ctx.lineWidth = 2;
            ctx.stroke();
            ctx.restore();
          }
          enqueueOverlay("player", 0, pScreen.x, pScreen.y - 13 * zoom, pFootR, false, pFootY);
          xray.x = pScreen.x;
          xray.y = pFootY;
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
  state.anim.endFrame(pending);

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
  if (state.pointerScreen) refreshHover(state);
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
  state: RenderState,
  settings: GameSettings,
  cam: Vec2Dto,
  w2s: (pt: Vec2Dto, c: Vec2Dto) => Vec2Dto
): void {
  if (!deferredUi.pending) return;
  deferredUi.pending = false;
  const theme = getCanvasTheme();
  if (xray.occluded && tick.player.isAlive) drawOcclusionXray(ctx, deferredUi.zoom);
  drawWorldOverlays(ctx, state, theme, tick, settings, deferredUi.npcs, deferredUi.npcQuestMarkers, deferredUi.zoom, deferredUi.elapsed, deferredUi.lang);
  flushWorldLabels(state);
  drawFloatingNumbers(ctx, theme, tick, settings, cam, w2s, deferredUi.zoom, deferredUi.lang);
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
    ctx.drawImage(sil, -xray.w / 2, -xray.h * (xray.sprite?.footRatio ?? 1), xray.w, xray.h);
    ctx.restore();
  }
  // Geometric rim: body capsule + foot ring (also the fallback when no sprite is loaded).
  ctx.globalAlpha = 0.9;
  ctx.strokeStyle = OCCLUSION_XRAY_TOKENS.outline;
  ctx.lineWidth = 1.4;
  ctx.beginPath();
  ctx.ellipse(xray.x, xray.y - 20 * zoom, 9 * zoom, 19 * zoom, 0, 0, Math.PI * 2);
  ctx.stroke();
  ctx.strokeStyle = OCCLUSION_XRAY_TOKENS.footRing;
  ctx.beginPath();
  ctx.ellipse(xray.x, xray.y, 15 * zoom, 6.5 * zoom, 0, 0, Math.PI * 2);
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
  w2s: (pt: Vec2Dto, c: Vec2Dto) => Vec2Dto,
  zoom: number,
  lang: UiLang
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
      let y = pt.y + FOOT_OFFSET * zoom - 48 * zoom - floatY;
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
      const displayText = getCachedFloatingNumberText(fn, lang);
      ctx.font = font;
      ctx.textAlign = "center";
      ctx.fillStyle = theme.shadowInk;
      ctx.fillText(displayText, x + 1, y + 1);
      ctx.fillStyle = col;
      ctx.fillText(displayText, x, y);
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
  ownName: CANVAS_FONTS.ui(10, 500),
  questMarker: CANVAS_FONTS.display(17, 700),
  npcName: CANVAS_FONTS.display(11, 600),
  npcNameHover: CANVAS_FONTS.display(12, 700),
  interactiveLabel: CANVAS_FONTS.ui(11, 600),
  interactiveLabelHover: CANVAS_FONTS.ui(11, 700),
};

function drawWorldOverlays(
  ctx: CanvasRenderingContext2D,
  state: RenderState,
  theme: ReturnType<typeof getCanvasTheme>,
  tick: WorldTickSnapshot,
  settings: GameSettings,
  npcs: readonly NpcDto[],
  npcQuestMarkers: Readonly<Record<string, string>> | undefined,
  zoom: number,
  elapsed: number,
  lang: UiLang
): void {
  const count = overlayCount;
  overlayCount = 0;
  if (count === 0) return;
  ctx.save();
  ctx.globalAlpha = 1;
  ctx.lineWidth = 1;
  for (let i = 0; i < count; i++) {
    const slot = overlayPool[i];
    const kind = slot.kind;
    const index = slot.index;
    const sx = slot.x;
    const sy = slot.y;
    const sr = slot.r;
    const sflag = slot.flag;
    const sFootY = slot.footY;
    const dist = kind === "npc"
      ? Math.hypot(tick.player.position.x - npcs[index].worldX, tick.player.position.y - npcs[index].worldY)
      : kind === "interactive"
        ? labelDistance(tick.player.position, tick.interactives[index].position)
        : kind === "monster"
          ? labelDistance(tick.player.position, tick.monsters[index].position)
          : kind === "other"
            ? labelDistance(tick.player.position, tick.otherPlayers![index].position)
            : 0;
    const id = kind === "npc"
      ? npcs[index].id
      : kind === "interactive"
        ? tick.interactives[index].id
        : kind === "monster"
          ? tick.monsters[index].id
          : kind === "other"
            ? tick.otherPlayers![index].characterId
            : tick.player.id;
    const queueName = (y: number, text: string, draw: () => void) => {
      const font = ctx.font;
      const w = Math.max(84, ctx.measureText(text).width + 14);
      state.worldLabels.push({ id: `${kind}:${id}`, distance: dist, hovered: sflag,
        x: sx - w / 2, y: y - 14, w, h: 18, draw: rect => {
          ctx.save(); ctx.font = font; ctx.translate(0, rect.y - (y - 14)); draw(); ctx.restore();
        } });
    };
    {
      ctx.save();
      switch (kind) {
        case "interactive": {
          const obj = tick.interactives?.[index];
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
          const baseLabel = getCachedInteractiveLabel(obj, lang);
          const labelText = isRareVein && obj.guardianActive ? `${baseLabel} [${t(lang, "guardianTag")}]` : baseLabel;
          const isHovered = sflag;
          const hasSprite = sr > 0;
          const labelY = sy - (hasSprite ? 31 : 19) * zoom;
          const font = isHovered ? OVERLAY_FONTS.interactiveLabelHover : OVERLAY_FONTS.interactiveLabel;
          ctx.font = font;
          const boxW = Math.max(52, Math.ceil(ctx.measureText(labelText).width) + 12);
          const alpha = worldLabelAlpha(dist, isHovered);
          if (alpha <= 0.01) break;
          state.worldLabels.push({
            id: `interactive:${obj.id}`,
            distance: dist,
            hovered: isHovered,
            x: sx - boxW / 2,
            y: labelY - 12,
            w: boxW,
            h: 17,
            draw: rect => {
              recordPickBox(state, { kind: "interactive", id: obj.id, label: true }, paddedPickRect(rect));
              ctx.save();
              ctx.font = font;
              drawShadowedWorldText(ctx, labelText, sx, rect.y + 12, isHovered ? theme.textHighlight : col, alpha);
              ctx.restore();
            },
          });
          break;
        }
        case "monster": {
          const m = tick.monsters[index];
          if (!m) break;
          const tier = monsterTier(m);
          const isBoss = tier === 3;
          const isRare = tier === 2;
          const isMagic = tier === 1;
          const isTargeted = sflag;
          const r = sr;
          const isHovered = m.id === state.hoveredTargetId;
          const isSelected = m.id === state.selectedTargetId;
          const showHpBar = shouldShowMonsterHealthBar(m, settings.healthBars, isHovered, isSelected);
          const barW = isBoss ? 92 : isRare ? 58 : isMagic ? 48 : 38;
          const barX = sx - barW / 2;
          const barY = sy - r - 14;
          if (showHpBar) {
            state.worldLabels.push({ id: `bar:${id}`, distance: 0, fixed: true, x: barX, y: barY, w: barW, h: 6 });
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
          const nameBoxH = 16;
          const nameBoxY = barY - 3 - nameBoxH;
          if (hasLabel) {
            const label = getCachedMonsterCanvasLabel(m, isBoss, lang);
            ctx.font = isBoss ? OVERLAY_FONTS.bossName : OVERLAY_FONTS.eliteName;
            const font = ctx.font;
            const color = isBoss ? theme.textGold : isRare ? theme.rarityRare : theme.rarityMagic;
            const labelW = Math.max(84, ctx.measureText(label).width + 14);
            state.worldLabels.push({
              id: `monster:${id}`,
              distance: dist,
              hovered: isTargeted,
              x: sx - labelW / 2,
              y: nameBoxY,
              w: labelW,
              h: nameBoxH,
              draw: rect => {
                ctx.save();
                ctx.font = font;
                drawShadowedWorldText(ctx, label, sx, rect.y + 13, color, 1, 200);
                ctx.restore();
              },
            });
          }
          if (m.dotCount > 0) {
            ctx.font = OVERLAY_FONTS.badge;
            ctx.textAlign = "left";
            ctx.fillStyle = theme.dotViolet;
            ctx.fillText(`${t(lang, "dotStackLabel")} x${m.dotCount}`, sx + barW / 2 + 5, sy - r - 8);
          }
          if (m.telegraphSkillName && (m.telegraphRemainingSeconds ?? 0) > 0) {
            const castLabel = m.telegraphSkillNameKey
              ? tServer(lang, m.telegraphSkillNameKey, m.telegraphSkillName)
              : m.telegraphSkillName;
            const total = Math.max(0.05, m.telegraphTotalSeconds ?? 1);
            const frac = Math.max(0, Math.min(1, 1 - (m.telegraphRemainingSeconds ?? 0) / total));
            const castW = Math.max(barW, 56);
            const castX = sx - castW / 2;
            ctx.font = OVERLAY_FONTS.cast;
            const castBoxW = Math.max(castW, Math.min(168, ctx.measureText(castLabel).width + 12));
            const castBlockH = 18;
            const castBoxY = (hasLabel ? nameBoxY : barY) - 3 - castBlockH;
            state.worldLabels.push({
              id: `cast:${id}`,
              distance: dist + 0.001,
              hovered: isTargeted,
              uncapped: true,
              x: sx - castBoxW / 2,
              y: castBoxY,
              w: castBoxW,
              h: castBlockH,
              draw: rect => {
                const barTop = rect.y + 13;
                ctx.save();
                ctx.fillStyle = theme.bgCanvas;
                ctx.fillRect(castX, barTop, castW, 5);
                ctx.fillStyle = theme.telegraphDanger;
                ctx.fillRect(castX, barTop, castW * frac, 5);
                ctx.strokeStyle = theme.borderSubtle;
                ctx.lineWidth = 1;
                ctx.strokeRect(castX, barTop, castW, 5);
                ctx.font = OVERLAY_FONTS.cast;
                ctx.textAlign = "center";
                ctx.fillStyle = theme.shadowInk;
                ctx.fillText(castLabel, sx + 1, rect.y + 10, 160);
                ctx.fillStyle = theme.telegraphDanger;
                ctx.fillText(castLabel, sx, rect.y + 9, 160);
                ctx.restore();
              },
            });
          }
          break;
        }
        case "other": {
          const o = tick.otherPlayers?.[index];
          if (!o) break;
          const otherHp = o.maxHealth > 0 ? Math.max(0, Math.min(1, o.health / o.maxHealth)) : 0;
          const oBarW = 44 * zoom;
          ctx.fillStyle = theme.bgCanvas;
          ctx.fillRect(sx - oBarW / 2, sy - 36 * zoom, oBarW, 5);
          ctx.fillStyle = theme.allyCyan;
          ctx.fillRect(sx - oBarW / 2, sy - 36 * zoom, oBarW * otherHp, 5);
          ctx.strokeStyle = theme.borderSubtle;
          ctx.lineWidth = 1;
          ctx.strokeRect(sx - oBarW / 2, sy - 36 * zoom, oBarW, 5);

          const oName = `${o.name} Lv.${o.level}`;
          const oAlpha = worldLabelAlpha(dist, false);
          if (oAlpha > 0.01) {
            ctx.font = OVERLAY_FONTS.label;
            const plateY = namePlateTopY(sFootY, sr, zoom);
            queueName(plateY + 12, oName, () => {
              drawShadowedWorldText(ctx, oName, sx, plateY + 12, theme.allyLabel, oAlpha);
            });
          }
          break;
        }
        case "npc": {
          const npc = npcs[index];
          if (!npc) break;
          const isHovered = sflag;
          const ringColor = npc.faction === "Ashen Choir" ? theme.hostileRing : theme.textGold;
          const markerY = sy - 35 * zoom + Math.sin(elapsed * 3.5 + npc.worldX) * 2;
          const qMarker = npcQuestMarkers?.[npc.id];
          if (qMarker === "TurnIn" || qMarker === "Available") {
            ctx.font = OVERLAY_FONTS.questMarker;
            ctx.textAlign = "center";
            ctx.fillStyle = theme.bgCanvas;
            ctx.fillText(qMarker === "TurnIn" ? "?" : "!", sx + 1, markerY + 5);
            ctx.fillStyle = qMarker === "TurnIn" ? theme.questTurnIn : theme.questAvailable;
            ctx.fillText(qMarker === "TurnIn" ? "?" : "!", sx, markerY + 4);
          } else {
            ctx.beginPath();
            ctx.moveTo(sx, markerY - 5);
            ctx.lineTo(sx + 4, markerY);
            ctx.lineTo(sx, markerY + 5);
            ctx.lineTo(sx - 4, markerY);
            ctx.closePath();
            ctx.fillStyle = isHovered ? theme.textHighlight : ringColor;
            ctx.fill();
          }

          const npcAlpha = worldLabelAlpha(dist, isHovered);
          if (npcAlpha > 0.01) {
            ctx.font = isHovered ? OVERLAY_FONTS.npcNameHover : OVERLAY_FONTS.npcName;
            const tag = getCachedNpcCanvasLabel(npc, lang);
            const plateY = namePlateTopY(sFootY, sr, zoom);
            queueName(plateY + 12, tag, () => {
              drawShadowedWorldText(ctx, tag, sx, plateY + 12, isHovered ? theme.textHighlight : ringColor, npcAlpha);
            });
          }
          break;
        }
        case "player": {
          const grace = tick.player.respawnGraceRemainingSeconds ?? 0;
          if (grace > 0) {
            const graceLabel = `${t(lang, "respawnGrace")} ${Math.ceil(grace)}s`;
            ctx.font = OVERLAY_FONTS.label;
            drawShadowedWorldText(ctx, graceLabel, sx, sy - 30 * zoom, theme.textGold, 1);
          }
          if (shouldDrawOwnNamePlate(deferredUi.terrain, tick.player.position, tick.otherPlayers)) {
            const pName = `${tick.player.name} Lv.${tick.player.level}`;
            ctx.font = OVERLAY_FONTS.ownName;
            const plateY = namePlateTopY(sFootY, sr, zoom);
            queueName(plateY + 12, pName, () => {
              drawShadowedWorldText(ctx, pName, sx, plateY + 12, theme.textPrimary, 0.85);
            });
          }
          break;
        }
      }
      ctx.restore();
    }
  }
  ctx.restore();
}

import type { MapTerrainSnapshot, Vec2Dto, WorldTickSnapshot } from "../../api/types";
import type { GameSettings } from "../gameSettings";
import { isTownArea, SIGHT_RADIUS } from "../minimapRenderer";
import type { VfxLightSource } from "../skillVfx";
import { BIOME_VISUAL_PROFILES, resolveBiomeProfile } from "./biomeVisuals";
import { decodeBase64Bytes, projectGroundRadius, type RenderState } from "./isoMath";
import { LIGHT_COLORS } from "./themeTokens";

/**
 * True half-resolution dynamic lighting pass.
 *
 * 1. Fill a reusable half-res lightmap with the biome ambient RGB.
 * 2. Additively ("lighter") stamp cached radial glow sprites for pooled lights: player lantern, luminous props,
 *    checkpoint / unlocked exit portal / shrines / wells, rare+unique loot beams and dynamic skill VFX lights.
 * 3. Darken unexplored cells outside sight radius (main-view fog of war) with a pre-blurred grid mask.
 * 4. Multiply the lightmap over the world, then (high preset) add a subtle bloom over strong light cores.
 */

const LIGHT_SCALE = 0.5;
const SPRITE_SIZE = 64;
export const PLAYER_LANTERN_RADIUS = 6.5;
export const TOWN_HERO_LANTERN_RADIUS = 3.0;
export const TOWN_HERO_LANTERN_INTENSITY = 0.42;
export const HERO_WARM_LIFT_ALPHA = 0.1;
export const TOWN_ADDITIVE_CAP_ALPHA = 0.09;
export const TOWN_FLOOR_SHADE_EXTRA_ALPHA = 0.45;
export const FIELD_ADDITIVE_CAP_ALPHA = 0.13;
const PROP_POOL_ALPHA_MED = 0.58;
const PROP_POOL_ALPHA_HIGH = 0.72;
const FOG_ALPHA = 0.7;
const BLOOM_ALPHA_MIN = 0.36;
const BLOOM_ALPHA_MAX = 0.54;

interface LightSlot {
  x: number;
  y: number;
  radiusMeters: number;
  color: string;
  intensity: number;
  bloom: boolean;
  spriteKind: "glow" | "hero";
  groundPoolAlpha: number;
  flameOffsetXPx: number;
  flameHeightPx: number;
}

interface PropLight {
  color: string;
  radius: number;
  intensity: number;
  flicker: number;
  bloom: boolean;
  groundPool: boolean;
  /** Flame horizontal offset from prop center in fraction of prop draw size (56 * scale * zoom). */
  flameOffsetX: number;
  /** Flame height above foot in fraction of prop draw size (56 * scale * zoom). */
  flameHeight: number;
}

export const PROP_LIGHTS: Readonly<Record<string, PropLight>> = {
  PROP_EMBER_BRAZIER: { color: LIGHT_COLORS.brazierFire, radius: 3.6, intensity: 0.96, flicker: 1, bloom: true, groundPool: true, flameOffsetX: 0.0, flameHeight: 0.49 },
  PROP_IRON_BRAZIER: { color: LIGHT_COLORS.brazierTeal, radius: 3.4, intensity: 0.92, flicker: 1, bloom: true, groundPool: true, flameOffsetX: -0.01, flameHeight: 0.50 },
  PROP_SANCTUARY_LANTERN: { color: LIGHT_COLORS.sanctuaryLantern, radius: 3.4, intensity: 0.92, flicker: 0.5, bloom: true, groundPool: true, flameOffsetX: -0.10, flameHeight: 0.36 },
  PROP_WARD_PYLON: { color: LIGHT_COLORS.wardPylon, radius: 3.4, intensity: 0.65, flicker: 0.25, bloom: false, groundPool: false, flameOffsetX: 0.06, flameHeight: 0.42 },
  PROP_CRATER_SHARD: { color: LIGHT_COLORS.magmaEmber, radius: 3.2, intensity: 0.65, flicker: 0.6, bloom: false, groundPool: false, flameOffsetX: 0.0, flameHeight: 0.36 },
  PROP_OBSIDIAN_SPIRE: { color: LIGHT_COLORS.magmaEmber, radius: 3.4, intensity: 0.55, flicker: 0.4, bloom: false, groundPool: false, flameOffsetX: 0.0, flameHeight: 0.34 },
  PROP_FROST_BRAZIER: { color: LIGHT_COLORS.frostLight, radius: 3.6, intensity: 0.92, flicker: 0.8, bloom: true, groundPool: true, flameOffsetX: 0.0, flameHeight: 0.47 },
  PROP_ACID_VENT: { color: LIGHT_COLORS.acidLight, radius: 3.2, intensity: 0.6, flicker: 0.7, bloom: false, groundPool: false, flameOffsetX: 0.0, flameHeight: 0.28 },
  PROP_CHASM_CRYSTAL: { color: LIGHT_COLORS.chasmLight, radius: 3.5, intensity: 0.7, flicker: 0.3, bloom: true, groundPool: false, flameOffsetX: 0.0, flameHeight: 0.36 },
  PROP_DEEP_OBELISK: { color: LIGHT_COLORS.chasmLight, radius: 3.8, intensity: 0.58, flicker: 0.25, bloom: false, groundPool: false, flameOffsetX: 0.0, flameHeight: 0.44 },
  PROP_ICE_SPIRE: { color: LIGHT_COLORS.frostLight, radius: 3.2, intensity: 0.52, flicker: 0.2, bloom: false, groundPool: false, flameOffsetX: 0.0, flameHeight: 0.40 },
  PROP_FROZEN_SHARD: { color: LIGHT_COLORS.frostLight, radius: 2.6, intensity: 0.48, flicker: 0.2, bloom: false, groundPool: false, flameOffsetX: 0.0, flameHeight: 0.32 },
};

const lightPool: LightSlot[] = [];
let lightCount = 0;
const skillLightScratch: VfxLightSource[] = [];

let lightCanvas: HTMLCanvasElement | null = null;
let lightCtx: CanvasRenderingContext2D | null = null;
let poolCanvas: HTMLCanvasElement | null = null;
let poolCtx: CanvasRenderingContext2D | null = null;
let fogCanvas: HTMLCanvasElement | null = null;
let fogCtx: CanvasRenderingContext2D | null = null;
let contextUnavailable = false;

const spriteCache = new Map<string, HTMLCanvasElement>();

let fogMaskCanvas: HTMLCanvasElement | null = null;
let fogMaskKey = "";
let fogMaskB64: string | null = null;

interface PreparedLightmapMeta {
  lw: number;
  lh: number;
  width: number;
  height: number;
  elapsed: number;
  areaSeed: number;
  isTown: boolean;
  high: boolean;
  rxPerMeter: number;
  ryPerMeter: number;
}
let preparedLightmap: PreparedLightmapMeta | null = null;

function withAlpha(rgb: string, a: number): string {
  return rgb.startsWith("rgb(") ? `rgba(${rgb.slice(4, -1)},${a})` : rgb;
}

function parseRgb(rgb: string): [number, number, number] {
  const m = /rgba?\((\d+)\s*,\s*(\d+)\s*,\s*(\d+)/.exec(rgb);
  return m ? [Number(m[1]), Number(m[2]), Number(m[3])] : [0, 0, 0];
}

function create2d(w: number, h: number): [HTMLCanvasElement, CanvasRenderingContext2D] | null {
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

/** Cached 64x64 radial sprite keyed by color + falloff kind ("glow", "hero" wide warm plateau, "hole" sight cutout). */
function radialSprite(color: string, kind: "glow" | "hero" | "hole"): HTMLCanvasElement | null {
  const key = `${kind}:${color}`;
  const hit = spriteCache.get(key);
  if (hit) return hit;
  const made = create2d(SPRITE_SIZE, SPRITE_SIZE);
  if (!made) return null;
  const [c, g] = made;
  if (typeof g.createRadialGradient !== "function") return null;
  const r = SPRITE_SIZE / 2;
  const grd = g.createRadialGradient(r, r, 0, r, r, r);
  if (kind === "hero") {
    grd.addColorStop(0, withAlpha(color, 1));
    grd.addColorStop(0.42, withAlpha(color, 0.82));
    grd.addColorStop(0.74, withAlpha(color, 0.28));
    grd.addColorStop(1, withAlpha(color, 0));
  } else if (kind === "glow") {
    grd.addColorStop(0, withAlpha(color, 1));
    grd.addColorStop(0.3, withAlpha(color, 0.52));
    grd.addColorStop(0.58, withAlpha(color, 0.15));
    grd.addColorStop(0.84, withAlpha(color, 0.025));
    grd.addColorStop(1, withAlpha(color, 0));
  } else {
    grd.addColorStop(0, withAlpha(color, 1));
    grd.addColorStop(0.62, withAlpha(color, 1));
    grd.addColorStop(1, withAlpha(color, 0));
  }
  g.fillStyle = grd;
  g.fillRect(0, 0, SPRITE_SIZE, SPRITE_SIZE);
  spriteCache.set(key, c);
  return c;
}

/** Pure luminance evaluator for a ground RGB pixel under multiply lightmap + additive hero/pool lift. */
export function evaluateLitGroundLuminance(
  groundRgb: readonly [number, number, number],
  ambientRgb: readonly [number, number, number],
  heroLightRgb: readonly [number, number, number],
  heroFalloff: number,
  heroAdditiveAlpha = HERO_WARM_LIFT_ALPHA
): number {
  const f = Math.max(0, Math.min(1, heroFalloff));
  const lr = Math.min(255, ambientRgb[0] + heroLightRgb[0] * f) / 255;
  const lg = Math.min(255, ambientRgb[1] + heroLightRgb[1] * f) / 255;
  const lb = Math.min(255, ambientRgb[2] + heroLightRgb[2] * f) / 255;
  const r = Math.min(255, groundRgb[0] * lr + heroLightRgb[0] * f * heroAdditiveAlpha);
  const g = Math.min(255, groundRgb[1] * lg + heroLightRgb[1] * f * heroAdditiveAlpha);
  const b = Math.min(255, groundRgb[2] * lb + heroLightRgb[2] * f * heroAdditiveAlpha);
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
}

function ensureLightmap(lw: number, lh: number): CanvasRenderingContext2D | null {
  if (contextUnavailable) return null;
  let canvas = lightCanvas;
  let g = lightCtx;
  if (!canvas || !g) {
    const made = create2d(lw, lh);
    if (!made) {
      contextUnavailable = true;
      return null;
    }
    canvas = made[0];
    g = made[1];
    lightCanvas = canvas;
    lightCtx = g;
  }
  if (canvas.width !== lw || canvas.height !== lh) {
    canvas.width = lw;
    canvas.height = lh;
  }
  return g;
}

/** Evaluates normalized "glow" radial falloff matching the cached radialSprite curve. */
export function evaluateGlowFalloff(distRatio: number): number {
  const t = Math.max(0, Math.min(1, distRatio));
  if (t <= 0.3) return 1 + (0.52 - 1) * (t / 0.3);
  if (t <= 0.58) return 0.52 + (0.15 - 0.52) * ((t - 0.3) / 0.28);
  if (t <= 0.84) return 0.15 + (0.025 - 0.15) * ((t - 0.58) / 0.26);
  return 0.025 * (1 - (t - 0.84) / 0.16);
}

/** Pure evaluator for a floor pixel lit by multiple pools using lightmap multiply + max-clamped additive buffer. */
export function evaluateClampedPoolRgb(
  groundRgb: readonly [number, number, number],
  ambientRgb: readonly [number, number, number],
  lights: ReadonlyArray<{ rgb: readonly [number, number, number]; falloff: number; poolAlpha: number }>,
  additiveCapAlpha = TOWN_ADDITIVE_CAP_ALPHA
): [number, number, number] {
  let lr = ambientRgb[0];
  let lg = ambientRgb[1];
  let lb = ambientRgb[2];
  let pr = 0;
  let pg = 0;
  let pb = 0;
  for (let i = 0; i < lights.length; i++) {
    const l = lights[i];
    const f = Math.max(0, Math.min(1, l.falloff));
    lr = Math.min(255, lr + l.rgb[0] * f);
    lg = Math.min(255, lg + l.rgb[1] * f);
    lb = Math.min(255, lb + l.rgb[2] * f);
    // Clamped additive buffer uses per-channel lighten (max) so overlapping pools never stack into haze.
    const pa = Math.max(0, Math.min(1, l.poolAlpha));
    pr = Math.max(pr, Math.min(255, l.rgb[0] * f * pa));
    pg = Math.max(pg, Math.min(255, l.rgb[1] * f * pa));
    pb = Math.max(pb, Math.min(255, l.rgb[2] * f * pa));
  }
  const r = Math.min(255, groundRgb[0] * (lr / 255) + pr * additiveCapAlpha);
  const g = Math.min(255, groundRgb[1] * (lg / 255) + pg * additiveCapAlpha);
  const b = Math.min(255, groundRgb[2] * (lb / 255) + pb * additiveCapAlpha);
  return [r, g, b];
}

/** Pure evaluator for a town floor pixel with extra cool floor-only pre-shade + main lightmap + clamped pool lift. */
export function evaluateTownFloorShadedRgb(
  groundRgb: readonly [number, number, number],
  ambientRgb: readonly [number, number, number],
  lights: ReadonlyArray<{ rgb: readonly [number, number, number]; falloff: number; poolAlpha: number }>,
  additiveCapAlpha = TOWN_ADDITIVE_CAP_ALPHA,
  floorShadeExtraAlpha = TOWN_FLOOR_SHADE_EXTRA_ALPHA
): [number, number, number] {
  let lr = ambientRgb[0];
  let lg = ambientRgb[1];
  let lb = ambientRgb[2];
  let pr = 0;
  let pg = 0;
  let pb = 0;
  for (let i = 0; i < lights.length; i++) {
    const l = lights[i];
    const f = Math.max(0, Math.min(1, l.falloff));
    lr = Math.min(255, lr + l.rgb[0] * f);
    lg = Math.min(255, lg + l.rgb[1] * f);
    lb = Math.min(255, lb + l.rgb[2] * f);
    const pa = Math.max(0, Math.min(1, l.poolAlpha));
    pr = Math.max(pr, Math.min(255, l.rgb[0] * f * pa));
    pg = Math.max(pg, Math.min(255, l.rgb[1] * f * pa));
    pb = Math.max(pb, Math.min(255, l.rgb[2] * f * pa));
  }
  const nr = lr / 255;
  const ng = lg / 255;
  const nb = lb / 255;
  const extra = Math.max(0, Math.min(1, floorShadeExtraAlpha));
  const preR = 1 - extra * (1 - nr);
  const preG = 1 - extra * (1 - ng);
  const preB = 1 - extra * (1 - nb);
  const r = Math.min(255, groundRgb[0] * preR * nr + pr * additiveCapAlpha);
  const g = Math.min(255, groundRgb[1] * preG * ng + pg * additiveCapAlpha);
  const b = Math.min(255, groundRgb[2] * preB * nb + pb * additiveCapAlpha);
  return [r, g, b];
}

/** Normalized luminance [0..1] of the town lightmap multiplying people/object sprites (unaffected by floor pre-shade). */
export function evaluateTownSpriteLitRatio(
  ambientRgb: readonly [number, number, number],
  lights: ReadonlyArray<{ rgb: readonly [number, number, number]; falloff: number }> = []
): number {
  let lr = ambientRgb[0];
  let lg = ambientRgb[1];
  let lb = ambientRgb[2];
  for (let i = 0; i < lights.length; i++) {
    const l = lights[i];
    const f = Math.max(0, Math.min(1, l.falloff));
    lr = Math.min(255, lr + l.rgb[0] * f);
    lg = Math.min(255, lg + l.rgb[1] * f);
    lb = Math.min(255, lb + l.rgb[2] * f);
  }
  return (0.2126 * lr + 0.7152 * lg + 0.0722 * lb) / 255;
}

function ensurePoolCanvas(lw: number, lh: number): CanvasRenderingContext2D | null {
  let canvas = poolCanvas;
  let g = poolCtx;
  if (!canvas || !g) {
    const made = create2d(lw, lh);
    if (!made) return null;
    canvas = made[0];
    g = made[1];
    poolCanvas = canvas;
    poolCtx = g;
  }
  if (canvas.width !== lw || canvas.height !== lh) {
    canvas.width = lw;
    canvas.height = lh;
  }
  return g;
}

function ensureFogCanvas(lw: number, lh: number): CanvasRenderingContext2D | null {
  let canvas = fogCanvas;
  let g = fogCtx;
  if (!canvas || !g) {
    const made = create2d(lw, lh);
    if (!made) return null;
    canvas = made[0];
    g = made[1];
    fogCanvas = canvas;
    fogCtx = g;
  }
  if (canvas.width !== lw || canvas.height !== lh) {
    canvas.width = lw;
    canvas.height = lh;
  }
  return g;
}

function pushLight(
  cap: number,
  x: number,
  y: number,
  radiusMeters: number,
  color: string,
  intensity: number,
  bloom: boolean,
  spriteKind: "glow" | "hero" = "glow",
  groundPoolAlpha = 0,
  flameHeightPx = 0,
  flameOffsetXPx = 0
): void {
  if (lightCount >= cap || intensity <= 0.01 || radiusMeters <= 0) return;
  let slot = lightPool[lightCount];
  if (!slot) {
    slot = { x, y, radiusMeters, color, intensity, bloom, spriteKind, groundPoolAlpha, flameOffsetXPx, flameHeightPx };
    lightPool[lightCount] = slot;
  } else {
    slot.x = x;
    slot.y = y;
    slot.radiusMeters = radiusMeters;
    slot.color = color;
    slot.intensity = intensity;
    slot.bloom = bloom;
    slot.spriteKind = spriteKind;
    slot.groundPoolAlpha = groundPoolAlpha;
    slot.flameOffsetXPx = flameOffsetXPx;
    slot.flameHeightPx = flameHeightPx;
  }
  lightCount++;
}

/** Gentle organic flicker: two incommensurate sines seeded by world position. */
function flicker(elapsed: number, seed: number, amount: number): number {
  const f = Math.sin(elapsed * 7.3 + seed) * 0.06 + Math.sin(elapsed * 12.7 + seed * 1.7) * 0.04;
  return 1 + f * amount;
}

function onScreen(sx: number, sy: number, rPx: number, width: number, height: number): boolean {
  return sx > -rPx && sx < width + rPx && sy > -rPx && sy < height + rPx;
}

function isBitSet(bits: Uint8Array, idx: number): boolean {
  const b = idx >> 3;
  return b < bits.length && (bits[b] & (1 << (idx & 7))) !== 0;
}

/** Separable 3-tap box blur, in place (`a` is mutated), repeated `passes` times — softens the cell grid. */
function blurAlpha(a: Float32Array, w: number, h: number, passes: number): Float32Array {
  const b = new Float32Array(a.length);
  for (let p = 0; p < passes; p++) {
    for (let y = 0; y < h; y++) {
      const row = y * w;
      for (let x = 0; x < w; x++) {
        const l = x > 0 ? a[row + x - 1] : 0;
        const r = x < w - 1 ? a[row + x + 1] : 0;
        b[row + x] = (l + a[row + x] + r) / 3;
      }
    }
    for (let y = 0; y < h; y++) {
      for (let x = 0; x < w; x++) {
        const i = y * w + x;
        const u = y > 0 ? b[i - w] : 0;
        const d = y < h - 1 ? b[i + w] : 0;
        a[i] = (u + b[i] + d) / 3;
      }
    }
  }
  return a;
}

/** 1px-per-cell fog mask (fog RGB, alpha = blurred "unexplored"), rebuilt only when the explored string changes. */
function getFogMask(terrain: MapTerrainSnapshot, exploredB64: string): HTMLCanvasElement | null {
  const key = `${terrain.areaSeed}:${terrain.width}x${terrain.height}`;
  if (fogMaskCanvas && fogMaskKey === key && fogMaskB64 === exploredB64) return fogMaskCanvas;
  const w = terrain.width;
  const h = terrain.height;
  if (!(w > 0 && h > 0)) return null;
  // Pad by 2 cells so the blur fades out past the map border instead of clipping hard.
  const pad = 2;
  const pw = w + pad * 2;
  const ph = h + pad * 2;
  let canvas = fogMaskCanvas;
  let g: CanvasRenderingContext2D | null = null;
  if (canvas && canvas.width === pw && canvas.height === ph) {
    g = canvas.getContext("2d");
  } else {
    const made = create2d(pw, ph);
    if (made) {
      canvas = made[0];
      g = made[1];
    }
  }
  if (!canvas || !g || typeof g.createImageData !== "function" || typeof g.putImageData !== "function") return null;
  const bits = decodeBase64Bytes(exploredB64);
  const alpha = new Float32Array(pw * ph);
  for (let gy = 0; gy < h; gy++) {
    for (let gx = 0; gx < w; gx++) {
      if (!isBitSet(bits, gy * w + gx)) alpha[(gy + pad) * pw + gx + pad] = 1;
    }
  }
  const soft = blurAlpha(alpha, pw, ph, 2);
  const img = g.createImageData(pw, ph);
  const [fr, fg, fb] = parseRgb(LIGHT_COLORS.fogOfWar);
  const data = img.data;
  for (let i = 0; i < soft.length; i++) {
    const o = i * 4;
    data[o] = fr;
    data[o + 1] = fg;
    data[o + 2] = fb;
    data[o + 3] = Math.round(Math.min(1, soft[i]) * 255);
  }
  g.putImageData(img, 0, 0);
  fogMaskCanvas = canvas;
  fogMaskKey = key;
  fogMaskB64 = exploredB64;
  return canvas;
}

function applyFogOfWar(
  lctx: CanvasRenderingContext2D,
  lw: number,
  lh: number,
  terrain: MapTerrainSnapshot,
  tick: WorldTickSnapshot,
  playerPos: Vec2Dto,
  cam: Vec2Dto,
  halfW: number,
  halfH: number,
  w2s: (pt: Vec2Dto, c: Vec2Dto) => Vec2Dto
): void {
  const exploredB64 = tick.exploredBase64;
  if (!exploredB64) return;
  const mask = getFogMask(terrain, exploredB64);
  const fctx = mask ? ensureFogCanvas(lw, lh) : null;
  const fogLayer = fogCanvas;
  if (!mask || !fctx || !fogLayer) return;
  const pad = 2;
  // Affine grid→screen basis derived from w2s itself so pitch/zoom stay consistent with the world render.
  const o = w2s({ x: terrain.originX - pad, y: terrain.originY - pad }, cam);
  const ex = w2s({ x: terrain.originX - pad + 1, y: terrain.originY - pad }, cam);
  const ey = w2s({ x: terrain.originX - pad, y: terrain.originY - pad + 1 }, cam);
  fctx.setTransform(1, 0, 0, 1, 0, 0);
  fctx.globalCompositeOperation = "source-over";
  fctx.globalAlpha = 1;
  fctx.clearRect(0, 0, lw, lh);
  fctx.imageSmoothingEnabled = true;
  fctx.setTransform(
    (ex.x - o.x) * LIGHT_SCALE,
    (ex.y - o.y) * LIGHT_SCALE,
    (ey.x - o.x) * LIGHT_SCALE,
    (ey.y - o.y) * LIGHT_SCALE,
    o.x * LIGHT_SCALE,
    o.y * LIGHT_SCALE
  );
  fctx.drawImage(mask, 0, 0);
  fctx.setTransform(1, 0, 0, 1, 0, 0);
  // Carve soft sight holes around the hero and living allies so nearby terrain is never fogged.
  const hole = radialSprite(LIGHT_COLORS.physical, "hole");
  if (hole) {
    fctx.globalCompositeOperation = "destination-out";
    const { rx, ry } = projectGroundRadius(SIGHT_RADIUS, halfW * LIGHT_SCALE, halfH * LIGHT_SCALE);
    const carve = (p: Vec2Dto) => {
      const s = w2s(p, cam);
      fctx.drawImage(hole, s.x * LIGHT_SCALE - rx, s.y * LIGHT_SCALE - ry, rx * 2, ry * 2);
    };
    carve(playerPos);
    const allies = tick.otherPlayers;
    if (allies) for (let i = 0; i < allies.length; i++) if (allies[i].isAlive) carve(allies[i].position);
    fctx.globalCompositeOperation = "source-over";
  }
  lctx.globalCompositeOperation = "source-over";
  lctx.globalAlpha = FOG_ALPHA;
  lctx.drawImage(fogLayer, 0, 0);
  lctx.globalAlpha = 1;
}

function collectLights(
  cap: number,
  high: boolean,
  isTown: boolean,
  width: number,
  height: number,
  elapsed: number,
  terrain: MapTerrainSnapshot,
  tick: WorldTickSnapshot,
  state: RenderState,
  playerPos: Vec2Dto,
  cam: Vec2Dto,
  zoom: number,
  w2s: (pt: Vec2Dto, c: Vec2Dto) => Vec2Dto
): void {
  lightCount = 0;
  // 1. Player warm light: full ~6.5m in combat fields; compact personal rim with zero additive haze in lit towns.
  if (isTown) {
    pushLight(
      cap,
      playerPos.x,
      playerPos.y,
      TOWN_HERO_LANTERN_RADIUS,
      LIGHT_COLORS.playerLantern,
      TOWN_HERO_LANTERN_INTENSITY * flicker(elapsed, 0.3, 0.08),
      false,
      "glow",
      0,
      14 * zoom
    );
  } else {
    pushLight(
      cap,
      playerPos.x,
      playerPos.y,
      PLAYER_LANTERN_RADIUS,
      LIGHT_COLORS.playerLantern,
      1.0 * flicker(elapsed, 0.3, 0.1),
      false,
      "hero",
      0.72,
      10 * zoom
    );
  }

  // 2. Unlocked exit portal + active checkpoint waypoint.
  const portal = terrain.exitPortalPosition;
  if (portal && tick.isExitUnlocked) {
    pushLight(cap, portal.x, portal.y, 5.2, LIGHT_COLORS.portal, 0.85 + Math.sin(elapsed * 2.4) * 0.1, true);
  }
  const cp = terrain.activeCheckpoint;
  if (cp) pushLight(cap, cp.x, cp.y, 3.6, LIGHT_COLORS.checkpoint, 0.6 * flicker(elapsed, cp.x * 3.1, 0.4), false);

  // 3. Dynamic skill VFX lights (projectiles, explosions, pools, novas).
  skillLightScratch.length = 0;
  state.vfx.collectLightSources(skillLightScratch, Math.max(0, cap - lightCount - 4));
  for (let i = 0; i < skillLightScratch.length; i++) {
    const l = skillLightScratch[i];
    pushLight(cap, l.x, l.y, l.radiusMeters, l.color, l.intensity, l.intensity > 0.6);
  }
  skillLightScratch.length = 0;

  const margin = 160 * zoom;
  // 4. Unactivated shrines / wells / town forge.
  const interactives = tick.interactives;
  if (interactives) {
    for (let i = 0; i < interactives.length && lightCount < cap; i++) {
      const it = interactives[i];
      if (it.isActivated) continue;
      const kind = it.kind;
      const isWell = /well/i.test(kind);
      const isForge = /crucible|forge|anvil/i.test(`${it.id} ${kind} ${it.displayName ?? ""}`);
      if (!isWell && !isForge && !it.isCorruptedShrine && !/shrine/i.test(kind)) continue;
      const s = w2s(it.position, cam);
      if (!onScreen(s.x, s.y, margin, width, height)) continue;
      if (isForge) {
        const f = flicker(elapsed, it.position.x * 2.1 + it.position.y * 1.7, 0.7);
        pushLight(cap, it.position.x, it.position.y, 2.4, LIGHT_COLORS.brazierFire, 0.58 * f, false, "glow", 0.25, 16 * zoom);
        continue;
      }
      const color = it.isCorruptedShrine ? LIGHT_COLORS.corruptedShrine : isWell ? LIGHT_COLORS.wellspring : LIGHT_COLORS.shrine;
      pushLight(cap, it.position.x, it.position.y, 3.4, color, 0.62 * flicker(elapsed, it.position.y * 2.3, 0.35), false);
    }
  }

  // 5. Rare / unique ground loot beams.
  const loot = tick.groundLoot;
  if (loot) {
    for (let i = 0; i < loot.length && lightCount < cap; i++) {
      const it = loot[i];
      const unique = it.rarity === "Unique";
      if (!unique && it.rarity !== "Rare") continue;
      const s = w2s(it.position, cam);
      if (!onScreen(s.x, s.y, margin, width, height)) continue;
      pushLight(cap, it.position.x, it.position.y, unique ? 2.6 : 2.1, unique ? LIGHT_COLORS.lootUnique : LIGHT_COLORS.lootRare, unique ? 0.6 : 0.45, false);
    }
  }

  // 6. Visible luminous props with gentle organic flicker.
  const props = terrain.props;
  if (props) {
    for (let i = 0; i < props.length && lightCount < cap; i++) {
      const prop = props[i];
      const def = PROP_LIGHTS[prop.propType];
      if (!def) continue;
      const s = w2s(prop.position, cam);
      if (!onScreen(s.x, s.y, margin, width, height)) continue;
      const seed = prop.position.x * 1.37 + prop.position.y * 2.11;
      const scale = Math.max(0.6, Math.min(1.6, prop.scale || 1));
      const f = flicker(elapsed, seed, def.flicker);
      const poolAlpha = def.groundPool ? (high ? PROP_POOL_ALPHA_HIGH : PROP_POOL_ALPHA_MED) * f : 0;
      const drawSz = 56 * scale * zoom;
      const flameHeightPx = def.flameHeight * drawSz;
      const flameOffsetXPx = def.flameOffsetX * drawSz;
      pushLight(cap, prop.position.x, prop.position.y, def.radius * scale, def.color, def.intensity * f, def.bloom, "glow", poolAlpha, flameHeightPx, flameOffsetXPx);
    }
  }
}

function buildLightmap(
  width: number,
  height: number,
  elapsed: number,
  terrain: MapTerrainSnapshot,
  tick: WorldTickSnapshot,
  state: RenderState,
  settings: GameSettings,
  cam: Vec2Dto,
  zoom: number,
  halfW: number,
  halfH: number,
  w2s: (pt: Vec2Dto, c: Vec2Dto) => Vec2Dto
): PreparedLightmapMeta | null {
  const lw = Math.max(1, Math.ceil(width * LIGHT_SCALE));
  const lh = Math.max(1, Math.ceil(height * LIGHT_SCALE));
  const lctx = ensureLightmap(lw, lh);
  if (!lctx || !lightCanvas) return null;

  const profile = BIOME_VISUAL_PROFILES[resolveBiomeProfile(terrain.areaId, terrain.tileset)] ?? BIOME_VISUAL_PROFILES.fields;
  const isTown = isTownArea(terrain);
  const high = settings.vfxLevel === "high";
  const cap = high ? 40 : 24;
  const playerPos = state.smoothPlayer ?? tick.player.position;

  lctx.setTransform(1, 0, 0, 1, 0, 0);
  lctx.globalCompositeOperation = "source-over";
  lctx.globalAlpha = 1;
  lctx.fillStyle = profile.tokens.ambientLight;
  lctx.fillRect(0, 0, lw, lh);

  collectLights(cap, high, isTown, width, height, elapsed, terrain, tick, state, playerPos, cam, zoom, w2s);

  lctx.globalCompositeOperation = "lighter";
  const { rx: rxPerMeter, ry: ryPerMeter } = projectGroundRadius(1, halfW, halfH);
  for (let i = 0; i < lightCount; i++) {
    const l = lightPool[i];
    const sprite = radialSprite(l.color, l.spriteKind);
    if (!sprite) continue;
    const radiusMult = l.spriteKind === "hero" ? 1.25 : 1.08;
    const rx = l.radiusMeters * radiusMult * rxPerMeter;
    const ry = l.radiusMeters * radiusMult * ryPerMeter;
    const s = w2s(l, cam);
    const lx = s.x + l.flameOffsetXPx;
    const ly = s.y - l.flameHeightPx * 0.65;
    if (!onScreen(lx, ly, Math.max(rx, ry), width, height)) continue;
    lctx.globalAlpha = Math.min(1, l.intensity);
    lctx.drawImage(sprite, (lx - rx) * LIGHT_SCALE, (ly - ry) * LIGHT_SCALE, rx * 2 * LIGHT_SCALE, ry * 2 * LIGHT_SCALE);
  }
  lctx.globalAlpha = 1;
  lctx.globalCompositeOperation = "source-over";

  if (tick.exploredBase64 && !isTown) {
    applyFogOfWar(lctx, lw, lh, terrain, tick, playerPos, cam, halfW, halfH, w2s);
  }

  return { lw, lh, width, height, elapsed, areaSeed: terrain.areaSeed, isTown, high, rxPerMeter, ryPerMeter };
}

/**
 * In towns, builds the half-res lightmap once and applies a gentle floor-only cool shade multiply before
 * entities draw so people/objects stay brighter (>=75%) while floor shade between pools reads at 62-70%.
 */
export function renderTownFloorPreShade(
  ctx: CanvasRenderingContext2D,
  width: number,
  height: number,
  elapsed: number,
  terrain: MapTerrainSnapshot,
  tick: WorldTickSnapshot,
  state: RenderState,
  settings: GameSettings,
  cam: Vec2Dto,
  zoom: number,
  halfW: number,
  halfH: number,
  w2s: (pt: Vec2Dto, c: Vec2Dto) => Vec2Dto
): void {
  preparedLightmap = null;
  if (typeof document === "undefined" || settings.vfxLevel === "low") return;
  if (!isTownArea(terrain)) return;
  if (!(width > 0 && height > 0) || typeof ctx.drawImage !== "function") return;
  const meta = buildLightmap(width, height, elapsed, terrain, tick, state, settings, cam, zoom, halfW, halfH, w2s);
  if (!meta || !lightCanvas) return;
  preparedLightmap = meta;

  ctx.save();
  ctx.imageSmoothingEnabled = true;
  ctx.globalCompositeOperation = "multiply";
  ctx.globalAlpha = TOWN_FLOOR_SHADE_EXTRA_ALPHA;
  ctx.drawImage(lightCanvas, 0, 0, meta.lw, meta.lh, 0, 0, width, height);
  ctx.restore();
}

export function renderLightingLayer(
  ctx: CanvasRenderingContext2D,
  width: number,
  height: number,
  elapsed: number,
  terrain: MapTerrainSnapshot,
  tick: WorldTickSnapshot,
  state: RenderState,
  settings: GameSettings,
  cam: Vec2Dto,
  zoom: number,
  halfW: number,
  halfH: number,
  w2s: (pt: Vec2Dto, c: Vec2Dto) => Vec2Dto
): void {
  if (typeof document === "undefined" || settings.vfxLevel === "low") {
    preparedLightmap = null;
    return;
  }
  if (!(width > 0 && height > 0) || typeof ctx.drawImage !== "function") {
    preparedLightmap = null;
    return;
  }
  let meta = preparedLightmap;
  preparedLightmap = null;
  if (
    !meta ||
    meta.width !== width ||
    meta.height !== height ||
    meta.elapsed !== elapsed ||
    meta.areaSeed !== terrain.areaSeed
  ) {
    meta = buildLightmap(width, height, elapsed, terrain, tick, state, settings, cam, zoom, halfW, halfH, w2s);
  }
  const lightmap = lightCanvas;
  if (!meta || !lightmap) return;
  const { lw, lh, isTown, high, rxPerMeter, ryPerMeter } = meta;

  ctx.save();
  ctx.globalAlpha = 1;
  ctx.imageSmoothingEnabled = true;
  ctx.globalCompositeOperation = "multiply";
  ctx.drawImage(lightmap, 0, 0, lw, lh, 0, 0, width, height);
  ctx.globalCompositeOperation = "source-over";

  // Clamped half-res additive pool & flame-bloom buffer: uses "lighten" (per-channel max) so overlapping
  // lantern pools stay separate and never sum into flat yellow-olive haze, then composites with a hard cap.
  const pctx = ensurePoolCanvas(lw, lh);
  const poolLayer = poolCanvas;
  if (pctx && poolLayer) {
    pctx.setTransform(1, 0, 0, 1, 0, 0);
    pctx.globalCompositeOperation = "source-over";
    pctx.globalAlpha = 1;
    pctx.fillStyle = "rgb(0,0,0)";
    pctx.fillRect(0, 0, lw, lh);
    pctx.globalCompositeOperation = "lighten";

    let hasPool = false;
    for (let i = 0; i < lightCount; i++) {
      const l = lightPool[i];
      if (l.groundPoolAlpha <= 0) continue;
      const sprite = radialSprite(l.color, l.spriteKind);
      if (!sprite) continue;
      const scaleRadius = l.spriteKind === "hero" ? 0.9 : 0.72;
      const rx = l.radiusMeters * scaleRadius * rxPerMeter;
      const ry = l.radiusMeters * scaleRadius * ryPerMeter;
      const s = w2s(l, cam);
      const px = s.x + l.flameOffsetXPx * 0.6;
      const py = s.y - l.flameHeightPx * 0.12;
      if (!onScreen(px, py, Math.max(rx, ry), width, height)) continue;
      pctx.globalAlpha = Math.min(1, l.groundPoolAlpha);
      pctx.drawImage(sprite, (px - rx) * LIGHT_SCALE, (py - ry) * LIGHT_SCALE, rx * 2 * LIGHT_SCALE, ry * 2 * LIGHT_SCALE);
      hasPool = true;
    }

    if (high) {
      for (let i = 0; i < lightCount; i++) {
        const l = lightPool[i];
        if (!l.bloom) continue;
        const sprite = radialSprite(l.color, "glow");
        if (!sprite) continue;
        const rx = l.radiusMeters * 0.42 * rxPerMeter;
        const ry = l.radiusMeters * 0.42 * ryPerMeter;
        const s = w2s(l, cam);
        const bx = s.x + l.flameOffsetXPx;
        const by = s.y - l.flameHeightPx;
        if (!onScreen(bx, by, Math.max(rx, ry), width, height)) continue;
        pctx.globalAlpha = BLOOM_ALPHA_MIN + (BLOOM_ALPHA_MAX - BLOOM_ALPHA_MIN) * Math.min(1, l.intensity);
        pctx.drawImage(sprite, (bx - rx) * LIGHT_SCALE, (by - ry) * LIGHT_SCALE, rx * 2 * LIGHT_SCALE, ry * 2 * LIGHT_SCALE);
        hasPool = true;
      }
    }

    pctx.globalAlpha = 1;
    pctx.globalCompositeOperation = "source-over";

    if (hasPool) {
      ctx.globalCompositeOperation = "lighter";
      ctx.globalAlpha = isTown ? TOWN_ADDITIVE_CAP_ALPHA : FIELD_ADDITIVE_CAP_ALPHA;
      ctx.drawImage(poolLayer, 0, 0, lw, lh, 0, 0, width, height);
    }
  }
  ctx.globalAlpha = 1;
  ctx.globalCompositeOperation = "source-over";
  ctx.restore();
}

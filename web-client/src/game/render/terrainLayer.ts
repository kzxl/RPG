import { labelDistance, queueWorldText } from "./worldLabels";
import type { MapTerrainSnapshot, NpcDto, Vec2Dto, WorldTickSnapshot } from "../../api/types";
import { getAreaDisplayName } from "../displayNames";
import { t, type UiLang } from "../../i18n/uiText";
import {
  getBiomeCliffImage,
  getBiomeGroundImage,
  getDecorImage,
  getLandmarkImage,
  getPropImage,
  getTilesetImage,
} from "../assetLoader";
import type { GameSettings } from "../gameSettings";
import {
  BIOME_VISUAL_PROFILES,
  drawDirectionalShadow,
  drawGroundSkirt,
  resolveBiomeProfile,
  type BiomeProfileKey,
  type DecorFamily,
} from "./biomeVisuals";
import { ISO_HALF_W, drawDiamond, spritePickRect, recordPickBox, projectGroundRadius, tileAt, type RenderState } from "./isoMath";
import { BIOME_PALETTES, CANVAS_FONTS, getCanvasTheme, type BiomePalette } from "./themeTokens";

export type Palette = BiomePalette;
export const PALETTES: Record<string, BiomePalette> = BIOME_PALETTES;

const MAX_OFFSCREEN_DIM = 6144;
const CHUNK_TILES = 16;
/** Large maps are 180x96 tiles = 12x6 = 72 chunks of 16; 64 keeps nearly the whole map warm without thrash. */
export const MAX_TERRAIN_CHUNKS = 64;
export const MOVE_MARKER_DURATION = 0.42;

let macroNoiseCanvas: HTMLCanvasElement | null = null;
let macroNoiseCtx: CanvasRenderingContext2D | null = null;
let overlayMaskCanvas: HTMLCanvasElement | null = null;
let overlayMaskCtx: CanvasRenderingContext2D | null = null;

export const OVERLAY_MASK_PAD_TILES = 2;
const OVERLAY_BLUR_SIDE = 0.15;
const OVERLAY_BLUR_CENTER = 1 - OVERLAY_BLUR_SIDE * 2;
const OVERLAY_STRENGTH_GAIN = 1.15;

export const SOFT_PATCH_SPRITE_PX = 64;
interface SoftRadialSpriteEntry {
  canvas: HTMLCanvasElement;
  peakAlpha: number;
}
interface RadialColorStop {
  offset: number;
  color: string;
}
const softPatchSpriteCache = new Map<string, SoftRadialSpriteEntry>();

export const GROUND_PATCH_VARIANT_COUNT = 8;
export const GROUND_PATCH_CELL_TILES = 3.5;
const GROUND_PATCH_PX = 160;
const MASONRY_BIOMES: ReadonlySet<BiomeProfileKey> = new Set(["hub", "crypt", "keep"]);
const featheredPatchCache = new WeakMap<HTMLImageElement, { masonry?: HTMLCanvasElement[]; organic?: HTMLCanvasElement[] }>();
const chunkMergeVisited = new Uint8Array(CHUNK_TILES * CHUNK_TILES);
let patchMaskCanvas: HTMLCanvasElement | null = null;

export interface MergedFloorRect {
  gx0: number;
  gy0: number;
  gx1: number;
  gy1: number;
}

/**
 * Merges contiguous walkable floor cells inside a chunk window into maximal axis-aligned rectangles,
 * eliminating interior 4-way diamond clip vertices and minimizing polygon count.
 */
export function collectMergedFloorRects(
  tiles: Uint8Array,
  mapWidth: number,
  gx0: number,
  gy0: number,
  gx1: number,
  gy1: number
): MergedFloorRect[] {
  const cw = gx1 - gx0;
  const ch = gy1 - gy0;
  if (cw <= 0 || ch <= 0) return [];
  const total = cw * ch;
  const visited = total <= chunkMergeVisited.length ? chunkMergeVisited : new Uint8Array(total);
  visited.fill(0, 0, total);
  const rects: MergedFloorRect[] = [];

  for (let ly = 0; ly < ch; ly++) {
    const rowOff = (gy0 + ly) * mapWidth;
    for (let lx = 0; lx < cw; lx++) {
      const idx = ly * cw + lx;
      if (visited[idx]) continue;
      if (!isWalkableFloor(tiles[rowOff + gx0 + lx])) continue;

      let rx = lx + 1;
      while (rx < cw && !visited[ly * cw + rx] && isWalkableFloor(tiles[rowOff + gx0 + rx])) {
        rx++;
      }

      let ry = ly + 1;
      while (ry < ch) {
        const nextRowOff = (gy0 + ry) * mapWidth;
        let fullRow = true;
        for (let x = lx; x < rx; x++) {
          if (visited[ry * cw + x] || !isWalkableFloor(tiles[nextRowOff + gx0 + x])) {
            fullRow = false;
            break;
          }
        }
        if (!fullRow) break;
        ry++;
      }

      for (let y = ly; y < ry; y++) {
        for (let x = lx; x < rx; x++) {
          visited[y * cw + x] = 1;
        }
      }
      rects.push({ gx0: gx0 + lx, gy0: gy0 + ly, gx1: gx0 + rx, gy1: gy0 + ry });
    }
  }
  return rects;
}

function getPatchFeatherMask(): HTMLCanvasElement | null {
  if (patchMaskCanvas) return patchMaskCanvas;
  if (typeof document === "undefined") return null;
  const c = document.createElement("canvas");
  c.width = GROUND_PATCH_PX;
  c.height = GROUND_PATCH_PX;
  const g = c.getContext("2d");
  if (!g || typeof g.createRadialGradient !== "function") return null;
  const half = GROUND_PATCH_PX * 0.5;
  const grad = g.createRadialGradient(half, half, half * 0.28, half, half, half);
  grad.addColorStop(0, "rgba(255,255,255,1)");
  grad.addColorStop(0.55, "rgba(255,255,255,0.82)");
  grad.addColorStop(0.82, "rgba(255,255,255,0.28)");
  grad.addColorStop(1, "rgba(255,255,255,0)");
  g.fillStyle = grad;
  g.fillRect(0, 0, GROUND_PATCH_PX, GROUND_PATCH_PX);
  patchMaskCanvas = c;
  return c;
}

const ORGANIC_PATCH_ANGLES_DEG = [17, 68, 121, 173, 219, 264, 308, 347] as const;
const MASONRY_PATCH_ANGLES_DEG = [45, 135, 225, 315, 45, 135, 225, 315] as const;
const PATCH_UV_SHIFTS: readonly (readonly [number, number])[] = [
  [0.07, 0.13],
  [0.53, 0.29],
  [0.23, 0.67],
  [0.79, 0.41],
  [0.37, 0.89],
  [0.61, 0.05],
  [0.11, 0.47],
  [0.83, 0.73],
];

/** Pre-bakes 8 soft-feathered rotated/flipped/UV-shifted ground patches once per biome image to break up tiling. */
function getFeatheredGroundVariants(img: HTMLImageElement, masonry: boolean): HTMLCanvasElement[] | null {
  if (typeof document === "undefined") return null;
  let bucket = featheredPatchCache.get(img);
  const cached = masonry ? bucket?.masonry : bucket?.organic;
  if (cached) return cached;
  const mask = getPatchFeatherMask();
  if (!mask) return null;
  const iw = img.naturalWidth || img.width;
  const ih = img.naturalHeight || img.height;
  if (!(iw > 0 && ih > 0)) return null;

  const angles = masonry ? MASONRY_PATCH_ANGLES_DEG : ORGANIC_PATCH_ANGLES_DEG;
  const variants: HTMLCanvasElement[] = [];
  const half = GROUND_PATCH_PX * 0.5;
  for (let v = 0; v < GROUND_PATCH_VARIANT_COUNT; v++) {
    const c = document.createElement("canvas");
    c.width = GROUND_PATCH_PX;
    c.height = GROUND_PATCH_PX;
    const g = c.getContext("2d");
    if (!g || typeof g.createPattern !== "function") return null;
    const pat = g.createPattern(img, "repeat");
    if (!pat) return null;
    const [uShift, vShift] = PATCH_UV_SHIFTS[v];
    const flipX = v % 2 === 1 ? -1 : 1;
    const flipY = v >= 4 ? -1 : 1;
    const rad = (angles[v] * Math.PI) / 180;
    g.save();
    g.translate(half, half);
    g.rotate(rad);
    g.scale(flipX, flipY);
    g.translate(-uShift * iw, -vShift * ih);
    g.fillStyle = pat;
    g.fillRect(uShift * iw - GROUND_PATCH_PX * 1.5, vShift * ih - GROUND_PATCH_PX * 1.5, GROUND_PATCH_PX * 3, GROUND_PATCH_PX * 3);
    g.restore();

    g.globalCompositeOperation = "destination-in";
    g.drawImage(mask, 0, 0);
    g.globalCompositeOperation = "source-over";
    variants.push(c);
  }
  if (!bucket) {
    bucket = {};
    featheredPatchCache.set(img, bucket);
  }
  if (masonry) bucket.masonry = variants;
  else bucket.organic = variants;
  return variants;
}

function smoothstep(t: number): number {
  return t * t * (3 - 2 * t);
}

/** Smooth non-periodic world-space value noise in [0, 1] so chunks join seamlessly with zero visible tiling. */
export function valueNoise2d(wx: number, wy: number, period: number, seed: number): number {
  const sx = wx / period;
  const sy = wy / period;
  const x0 = Math.floor(sx);
  const y0 = Math.floor(sy);
  const fx = smoothstep(sx - x0);
  const fy = smoothstep(sy - y0);
  const n00 = hashFloat(x0, y0, seed);
  const n10 = hashFloat(x0 + 1, y0, seed);
  const n01 = hashFloat(x0, y0 + 1, seed);
  const n11 = hashFloat(x0 + 1, y0 + 1, seed);
  const nx0 = n00 + (n10 - n00) * fx;
  const nx1 = n01 + (n11 - n01) * fx;
  return nx0 + (nx1 - nx0) * fy;
}

function getMacroVariationCanvas(chunkOriginX: number, chunkOriginY: number, cw: number, ch: number, seed: number): HTMLCanvasElement | null {
  if (typeof document === "undefined") return null;
  const w = cw + 1;
  const h = ch + 1;
  if (!macroNoiseCanvas || !macroNoiseCtx) {
    macroNoiseCanvas = document.createElement("canvas");
    macroNoiseCanvas.width = CHUNK_TILES + 1;
    macroNoiseCanvas.height = CHUNK_TILES + 1;
    macroNoiseCtx = macroNoiseCanvas.getContext("2d");
  }
  const g = macroNoiseCtx;
  if (!g || typeof g.createImageData !== "function" || typeof g.putImageData !== "function") return null;
  if (macroNoiseCanvas.width !== w || macroNoiseCanvas.height !== h) {
    macroNoiseCanvas.width = w;
    macroNoiseCanvas.height = h;
  }
  const img = g.createImageData(w, h);
  const data = img.data;
  for (let j = 0; j < h; j++) {
    const wy = chunkOriginY + j;
    for (let i = 0; i < w; i++) {
      const wx = chunkOriginX + i;
      const n1 = valueNoise2d(wx, wy, 16, seed + 701);
      const n2 = valueNoise2d(wx, wy, 8.5, seed + 1307);
      const n = n1 * 0.72 + n2 * 0.28;
      const o = (j * w + i) * 4;
      if (n > 0.52) {
        const a = Math.min(0.06, (n - 0.52) * 0.16);
        data[o] = 255;
        data[o + 1] = 240;
        data[o + 2] = 214;
        data[o + 3] = Math.round(a * 255);
      } else if (n < 0.48) {
        const a = Math.min(0.15, (0.48 - n) * 0.36);
        data[o] = 8;
        data[o + 1] = 10;
        data[o + 2] = 16;
        data[o + 3] = Math.round(a * 255);
      } else {
        data[o] = 0;
        data[o + 1] = 0;
        data[o + 2] = 0;
        data[o + 3] = 0;
      }
    }
  }
  g.putImageData(img, 0, 0);
  return macroNoiseCanvas;
}

function parseRgbaColor(css: string): [number, number, number, number] | null {
  const m = /rgba?\(\s*([\d.]+)\s*,\s*([\d.]+)\s*,\s*([\d.]+)(?:\s*,\s*([\d.]+))?\s*\)/.exec(css);
  if (!m) return null;
  return [Number(m[1]), Number(m[2]), Number(m[3]), m[4] === undefined ? 1 : Number(m[4])];
}

/**
 * Computes a 1-texel-per-tile slightly blurred coverage mask for one overlay tile type (7, 8, or 9)
 * with `pad` tiles of neighbour-chunk padding on each side so adjacent chunks join with zero seams.
 */
export function computeTileOverlayCoverageMask(
  tiles: Uint8Array,
  mapWidth: number,
  mapHeight: number,
  gx0: number,
  gy0: number,
  cw: number,
  ch: number,
  tileType: number,
  pad = OVERLAY_MASK_PAD_TILES
): Float32Array | null {
  if (cw <= 0 || ch <= 0 || mapWidth <= 0 || mapHeight <= 0) return null;
  const checkX0 = Math.max(0, gx0 - pad - 1);
  const checkX1 = Math.min(mapWidth, gx0 + cw + pad + 1);
  const checkY0 = Math.max(0, gy0 - pad - 1);
  const checkY1 = Math.min(mapHeight, gy0 + ch + pad + 1);
  let hasAny = false;
  for (let gy = checkY0; gy < checkY1 && !hasAny; gy++) {
    const rowOff = gy * mapWidth;
    for (let gx = checkX0; gx < checkX1; gx++) {
      if (tiles[rowOff + gx] === tileType) {
        hasAny = true;
        break;
      }
    }
  }
  if (!hasAny) return null;

  const mw = cw + pad * 2;
  const mh = ch + pad * 2;
  const horiz = new Float32Array(mw * (mh + 2));
  const sample = (gx: number, gy: number): number =>
    gx >= 0 && gy >= 0 && gx < mapWidth && gy < mapHeight && tiles[gy * mapWidth + gx] === tileType ? 1 : 0;

  for (let ry = 0; ry < mh + 2; ry++) {
    const gy = gy0 - pad - 1 + ry;
    const rowOff = ry * mw;
    for (let ix = 0; ix < mw; ix++) {
      const gx = gx0 - pad + ix;
      horiz[rowOff + ix] =
        sample(gx - 1, gy) * OVERLAY_BLUR_SIDE +
        sample(gx, gy) * OVERLAY_BLUR_CENTER +
        sample(gx + 1, gy) * OVERLAY_BLUR_SIDE;
    }
  }

  const out = new Float32Array(mw * mh);
  for (let iy = 0; iy < mh; iy++) {
    const r0 = iy * mw;
    const r1 = (iy + 1) * mw;
    const r2 = (iy + 2) * mw;
    const dst = iy * mw;
    for (let ix = 0; ix < mw; ix++) {
      const blurred =
        horiz[r0 + ix] * OVERLAY_BLUR_SIDE +
        horiz[r1 + ix] * OVERLAY_BLUR_CENTER +
        horiz[r2 + ix] * OVERLAY_BLUR_SIDE;
      out[dst + ix] = Math.min(1, blurred * OVERLAY_STRENGTH_GAIN);
    }
  }
  return out;
}

/**
 * Bilinearly samples a coverage mask (or RGBA alpha byte buffer) at chunk-local tile coordinates `(localX, localY)`,
 * matching `drawImage(maskCanvas, -pad, -pad, cw + pad * 2, ch + pad * 2)` with `imageSmoothingEnabled = true`.
 */
export function sampleCoverageMaskBilinear(
  mask: ArrayLike<number>,
  cw: number,
  ch: number,
  pad: number,
  localX: number,
  localY: number,
  stride = 1,
  offset = 0,
  scale = 1
): number {
  const mw = cw + pad * 2;
  const mh = ch + pad * 2;
  const fx = localX + pad - 0.5;
  const fy = localY + pad - 0.5;
  const x0 = Math.max(0, Math.min(mw - 1, Math.floor(fx)));
  const y0 = Math.max(0, Math.min(mh - 1, Math.floor(fy)));
  const x1 = Math.max(0, Math.min(mw - 1, x0 + 1));
  const y1 = Math.max(0, Math.min(mh - 1, y0 + 1));
  const tx = Math.max(0, Math.min(1, fx - x0));
  const ty = Math.max(0, Math.min(1, fy - y0));
  const at = (ix: number, iy: number) => mask[(iy * mw + ix) * stride + offset] * scale;
  const v00 = at(x0, y0);
  const v10 = at(x1, y0);
  const v01 = at(x0, y1);
  const v11 = at(x1, y1);
  const vx0 = v00 + (v10 - v00) * tx;
  const vx1 = v01 + (v11 - v01) * tx;
  return vx0 + (vx1 - vx0) * ty;
}

function getTileOverlayMaskCanvas(
  tiles: Uint8Array,
  mapWidth: number,
  mapHeight: number,
  gx0: number,
  gy0: number,
  cw: number,
  ch: number,
  tileType: number,
  tint: string
): { canvas: HTMLCanvasElement; alpha: number } | null {
  if (typeof document === "undefined") return null;
  const rgba = parseRgbaColor(tint);
  if (!rgba || rgba[3] <= 0) return null;
  const mask = computeTileOverlayCoverageMask(tiles, mapWidth, mapHeight, gx0, gy0, cw, ch, tileType, OVERLAY_MASK_PAD_TILES);
  if (!mask) return null;

  const mw = cw + OVERLAY_MASK_PAD_TILES * 2;
  const mh = ch + OVERLAY_MASK_PAD_TILES * 2;
  if (!overlayMaskCanvas || !overlayMaskCtx) {
    overlayMaskCanvas = document.createElement("canvas");
    overlayMaskCanvas.width = mw;
    overlayMaskCanvas.height = mh;
    overlayMaskCtx = overlayMaskCanvas.getContext("2d");
  }
  const g = overlayMaskCtx;
  if (!g || typeof g.createImageData !== "function" || typeof g.putImageData !== "function") return null;
  if (overlayMaskCanvas.width !== mw || overlayMaskCanvas.height !== mh) {
    overlayMaskCanvas.width = mw;
    overlayMaskCanvas.height = mh;
  }
  const img = g.createImageData(mw, mh);
  const data = img.data;
  const [r, gr, b, baseAlpha] = rgba;
  for (let i = 0; i < mask.length; i++) {
    const cov = mask[i];
    if (cov <= 0) continue;
    const o = i * 4;
    data[o] = r;
    data[o + 1] = gr;
    data[o + 2] = b;
    data[o + 3] = Math.round(cov * 255);
  }
  g.putImageData(img, 0, 0);
  return { canvas: overlayMaskCanvas, alpha: baseAlpha };
}

/**
 * Bakes a small dither-free cached radial sprite once per stop signature (normalized to full 8-bit alpha)
 * so enlarged terrain chunks stamp smooth bilinear sprites instead of browser-dithered canvas gradients.
 */
function getSoftRadialSprite(innerRatio: number, stops: readonly RadialColorStop[]): SoftRadialSpriteEntry | null {
  if (typeof document === "undefined") return null;
  const key = `${innerRatio}|${stops.map((s) => `${s.offset}:${s.color}`).join("|")}`;
  const hit = softPatchSpriteCache.get(key);
  if (hit) return hit;

  const pStops: Array<{ offset: number; r: number; g: number; b: number; a: number }> = [];
  let peakAlpha = 0;
  for (let i = 0; i < stops.length; i++) {
    const rgba = parseRgbaColor(stops[i].color);
    if (!rgba) return null;
    if (rgba[3] > peakAlpha) peakAlpha = rgba[3];
    pStops.push({ offset: stops[i].offset, r: rgba[0], g: rgba[1], b: rgba[2], a: rgba[3] });
  }
  if (peakAlpha <= 0) return null;

  const size = SOFT_PATCH_SPRITE_PX;
  const canvas = document.createElement("canvas");
  canvas.width = size;
  canvas.height = size;
  const g = canvas.getContext("2d");
  if (!g) return null;

  const half = size * 0.5;
  if (typeof g.createImageData === "function" && typeof g.putImageData === "function") {
    const img = g.createImageData(size, size);
    const data = img.data;
    const span = Math.max(1e-6, 1 - innerRatio);
    for (let y = 0; y < size; y++) {
      const dy = (y + 0.5 - half) / half;
      for (let x = 0; x < size; x++) {
        const dx = (x + 0.5 - half) / half;
        const dist = Math.hypot(dx, dy);
        if (dist >= 1) continue;
        const t = dist <= innerRatio ? 0 : (dist - innerRatio) / span;
        let s0 = pStops[0];
        let s1 = pStops[pStops.length - 1];
        for (let k = 0; k < pStops.length - 1; k++) {
          if (t >= pStops[k].offset && t <= pStops[k + 1].offset) {
            s0 = pStops[k];
            s1 = pStops[k + 1];
            break;
          }
        }
        const seg = Math.max(1e-6, s1.offset - s0.offset);
        const u = Math.max(0, Math.min(1, (t - s0.offset) / seg));
        const a0 = s0.a / peakAlpha;
        const a1 = s1.a / peakAlpha;
        const a = a0 + (a1 - a0) * u;
        if (a <= 1 / 510) continue;
        const pr = s0.r * a0 + (s1.r * a1 - s0.r * a0) * u;
        const pg = s0.g * a0 + (s1.g * a1 - s0.g * a0) * u;
        const pb = s0.b * a0 + (s1.b * a1 - s0.b * a0) * u;
        const o = (y * size + x) * 4;
        data[o] = Math.round(pr / a);
        data[o + 1] = Math.round(pg / a);
        data[o + 2] = Math.round(pb / a);
        data[o + 3] = Math.round(a * 255);
      }
    }
    g.putImageData(img, 0, 0);
  } else if (typeof g.createRadialGradient === "function") {
    const grad = g.createRadialGradient(half, half, half * innerRatio, half, half, half);
    for (let i = 0; i < pStops.length; i++) {
      const s = pStops[i];
      grad.addColorStop(s.offset, `rgba(${s.r},${s.g},${s.b},${s.a / peakAlpha})`);
    }
    g.fillStyle = grad;
    g.fillRect(0, 0, size, size);
  } else {
    return null;
  }

  const entry: SoftRadialSpriteEntry = { canvas, peakAlpha };
  softPatchSpriteCache.set(key, entry);
  return entry;
}

export type ElevationTier = "low" | "high" | "ramp";

/** Pure helper mapping raw elevation bytes (0=low, 1=high, 2=ramp) to terrace categories. */
export function classifyElevationTile(value: number): ElevationTier {
  if (value === 2) return "ramp";
  if (value === 1) return "high";
  return "low";
}

/** Pure Base64 decoder for optional 2-tier terrain elevation grids (row-major gy*width+gx). */
export function decodeElevationGrid(
  base64: string | null | undefined,
  width: number,
  height: number
): Uint8Array | null {
  if (!base64 || width <= 0 || height <= 0) return null;
  try {
    const binary = atob(base64);
    const expected = width * height;
    if (binary.length < expected) return null;
    const out = new Uint8Array(expected);
    for (let i = 0; i < expected; i++) out[i] = binary.charCodeAt(i);
    return out;
  } catch {
    return null;
  }
}

/** Same-spot tolerance (meters) when de-duplicating the primary exit from the multi-exit portal map. */
const PORTAL_DEDUPE_METERS = 0.5;

export const PORTAL_ARROW_GLYPH = "\u2192";

/** Formats a clean portal destination label ("→ X") without verbose "Lối ra ->" / "Exit ->" prefixes. */
export function formatPortalLabel(destName: string, isUnlocked: boolean, lang: UiLang): string {
  if (!destName) return `${PORTAL_ARROW_GLYPH} ${t(lang, "exitPortalLabel")}`;
  if (isUnlocked) return `${PORTAL_ARROW_GLYPH} ${destName}`;
  const locked = lang === "vi" ? "KHÓA" : "LOCKED";
  return `${PORTAL_ARROW_GLYPH} ${destName} [${locked}]`;
}

/**
 * Secondary exit portals from `exitPortalPositions` (Wave 2B2), excluding the primary `exitPortalPosition`,
 * sorted by destination id so draw order is deterministic.
 */
export function listSecondaryExitPortals(terrain: Pick<MapTerrainSnapshot, "exitPortalPosition" | "exitPortalPositions">): Array<{ areaId: string; position: Vec2Dto }> {
  const portals = terrain.exitPortalPositions;
  if (!portals) return [];
  const primary = terrain.exitPortalPosition;
  return Object.keys(portals)
    .sort()
    .map((areaId) => ({ areaId, position: portals[areaId] }))
    .filter((p) => p.position && Number.isFinite(p.position.x) && Number.isFinite(p.position.y))
    .filter((p) => !primary || Math.hypot(p.position.x - primary.x, p.position.y - primary.y) > PORTAL_DEDUPE_METERS);
}
const LANDMARK_SCENE_KINDS = [
  "AmbushCaravan",
  "WardenOutpost",
  "ChoirRitualCircle",
  "SunkenReliquary",
  "FrozenRift",
  "BlightGrove",
  "ChasmAltar",
] as const;
const DECOR_FAMILIES: readonly DecorFamily[] = ["pebble", "crack", "tuft", "bone", "frost", "moss"];
const cliffImgBuffer: (HTMLImageElement | null)[] = [null, null, null];
const decorImgBuffers: Record<DecorFamily, (HTMLImageElement | null)[]> = {
  pebble: [null, null, null, null],
  crack: [null, null, null, null, null, null, null, null],
  tuft: [null, null, null, null, null, null, null, null],
  bone: [null, null, null, null],
  frost: [null, null, null, null],
  moss: [null, null, null, null],
};
const landmarkImgMap = new Map<string, HTMLImageElement | null>();

interface TerrainChunk {
  canvas: HTMLCanvasElement;
  key: string;
  logicalW: number;
  logicalH: number;
  offsetX: number;
  offsetY: number;
  bakeZoom: number;
  dpr: number;
}

const terrainChunkCache = new Map<string, TerrainChunk>();
let lastTerrainBaseKey = "";

function resolveChunkDpr(dprScale: GameSettings["dprScale"]): number {
  if (dprScale === "0.75") return 0.75;
  if (dprScale === "1.0") return 1;
  return typeof window !== "undefined" ? Math.min(2, window.devicePixelRatio || 1) : 1;
}

/** Reduces a 64-bit JSON number areaSeed to uint32 by folding high and low 32-bit halves. */
export function normalizeAreaSeed(seed: number): number {
  if (!Number.isFinite(seed)) return 0;
  return (Math.floor(seed / 4294967296) ^ seed) >>> 0;
}

export function hashCell(u: number, v: number, seed: number): number {
  let h = (Math.imul(u, 374761393) + Math.imul(v, 668265263) + Math.imul(seed, 1442695041)) | 0;
  h = Math.imul(h ^ (h >>> 13), 1274126177);
  return ((h ^ (h >>> 16)) >>> 0) % 100;
}

export function hashFloat(u: number, v: number, seed: number): number {
  let h = (Math.imul(u, 2246822519) + Math.imul(v, 3266489917) + Math.imul(seed, 668265263)) | 0;
  h = Math.imul(h ^ (h >>> 15), 2246822507);
  h = Math.imul(h ^ (h >>> 13), 3266489909);
  return ((h ^ (h >>> 16)) >>> 0) / 4294967296;
}

export function resolveInteractivePropId(id: string, kind: string, displayName: string): string {
  const token = `${id} ${kind} ${displayName}`;
  if (/rare.?resource|heartstone|flame.?vein|vein/i.test(token)) return "PROP_FLAME_VEIN";
  if (/resource.?node/i.test(token)) {
    if (/herb/i.test(token)) return "PROP_SHRINE";
    if (/relic/i.test(token)) return "PROP_RESONANCE_DIAL";
    return "PROP_FLAME_VEIN";
  }
  if (/healing.?well|wellspring/i.test(token)) return "PROP_WELLSPRING";
  if (/well/i.test(token)) return "PROP_WELLSPRING";
  if (/vault|stash/i.test(token)) return "PROP_STASH_CHEST";
  if (/crucible|forge|anvil/i.test(token)) return "PROP_CRUCIBLE";
  if (/obelisk|spire|waygate/i.test(token)) return "PROP_SPIRE_GATE";
  if (/shrine/i.test(token)) return "PROP_SHRINE";
  if (/waypoint/i.test(token)) return "PROP_WAYPOINT";
  if (/resonance|dial/i.test(token)) return "PROP_RESONANCE_DIAL";
  if (/ambush|beacon/i.test(token)) return "PROP_EMBER_BRAZIER";
  return "PROP_TREASURE";
}

function isWalkableFloor(t: number): boolean {
  return t === 1 || t === 4 || t === 7 || t === 8 || t === 9;
}

function isWallTile(t: number): boolean {
  return t === 2 || t === 6;
}

function traceDiamond(
  ctx: CanvasRenderingContext2D,
  p0: Vec2Dto,
  p1: Vec2Dto,
  p2: Vec2Dto,
  p3: Vec2Dto
): void {
  ctx.moveTo(p0.x, p0.y);
  ctx.lineTo(p1.x, p1.y);
  ctx.lineTo(p2.x, p2.y);
  ctx.lineTo(p3.x, p3.y);
  ctx.closePath();
}

function drawWallExtrusion(
  ctx: CanvasRenderingContext2D,
  t: number,
  p0: Vec2Dto,
  p1: Vec2Dto,
  p2: Vec2Dto,
  p3: Vec2Dto,
  halfW: number,
  halfH: number,
  zoom: number,
  showShadows: boolean,
  pal: Palette,
  wallImg: HTMLImageElement | null,
  secretWallImg: HTMLImageElement | null
): void {
  const theme = getCanvasTheme();
  const tex = t === 6 ? (secretWallImg ?? wallImg) : wallImg;
  const fill = pal.wall;

  if (!showShadows) {
    drawDiamond(ctx, p0, p1, p2, p3, fill, "rgba(0,0,0,0.08)");
    if (tex) {
      ctx.save();
      ctx.beginPath();
      traceDiamond(ctx, p0, p1, p2, p3);
      ctx.clip();
      ctx.globalAlpha = 0.62;
      ctx.drawImage(tex, p3.x, p0.y, halfW * 2, halfH * 2);
      ctx.restore();
    }
    return;
  }

  const capH = 20 * zoom;
  // Left shaded rock face
  ctx.save();
  ctx.fillStyle = theme.wallFaceLeft;
  ctx.beginPath();
  ctx.moveTo(p3.x, p3.y);
  ctx.lineTo(p2.x, p2.y);
  ctx.lineTo(p2.x, p2.y - capH);
  ctx.lineTo(p3.x, p3.y - capH);
  ctx.closePath();
  ctx.fill();
  if (tex) {
    ctx.clip();
    ctx.globalAlpha = 0.24;
    ctx.drawImage(tex, p3.x, p2.y - capH - halfH, halfW * 1.15, capH + halfH * 1.1);
  }
  ctx.restore();

  // Right rock face
  ctx.save();
  ctx.fillStyle = theme.wallFaceRight;
  ctx.beginPath();
  ctx.moveTo(p2.x, p2.y);
  ctx.lineTo(p1.x, p1.y);
  ctx.lineTo(p1.x, p1.y - capH);
  ctx.lineTo(p2.x, p2.y - capH);
  ctx.closePath();
  ctx.fill();
  if (tex) {
    ctx.clip();
    ctx.globalAlpha = 0.34;
    ctx.drawImage(tex, p2.x - halfW * 0.1, p2.y - capH - halfH, halfW * 1.15, capH + halfH * 1.1);
  }
  ctx.restore();

  // Top plateau
  ctx.save();
  ctx.beginPath();
  ctx.moveTo(p0.x, p0.y - capH);
  ctx.lineTo(p1.x, p1.y - capH);
  ctx.lineTo(p2.x, p2.y - capH);
  ctx.lineTo(p3.x, p3.y - capH);
  ctx.closePath();
  ctx.fillStyle = t === 6 ? theme.interactableGold : fill;
  ctx.globalAlpha = t === 6 ? 0.44 : 0.96;
  ctx.fill();
  if (tex) {
    ctx.clip();
    ctx.globalAlpha = 0.52;
    ctx.drawImage(tex, p3.x, p0.y - capH, halfW * 2, halfH * 2);
  }
  ctx.restore();

  ctx.save();
  ctx.strokeStyle = theme.wallAoShadow;
  ctx.globalAlpha = 0.55;
  ctx.lineWidth = Math.max(0.8, zoom);
  ctx.beginPath();
  ctx.moveTo(p0.x, p0.y - capH);
  ctx.lineTo(p1.x, p1.y - capH);
  ctx.lineTo(p2.x, p2.y - capH);
  ctx.lineTo(p3.x, p3.y - capH);
  ctx.closePath();
  ctx.stroke();
  ctx.restore();
}

/** Draw one foreground wall tile over the terrain bake so actors can depth-sort against it. */
export function drawForegroundWallTile(
  ctx: CanvasRenderingContext2D,
  tileType: number,
  u: number,
  v: number,
  cam: Vec2Dto,
  halfW: number,
  halfH: number,
  zoom: number,
  showShadows: boolean,
  pal: Palette,
  tilesetKey: string,
  w2s: (pt: Vec2Dto, c: Vec2Dto) => Vec2Dto
): void {
  const areaId = tilesetKey === "crypt" ? "AR02" : tilesetKey === "keep" ? "AR03" : tilesetKey === "hub" ? "AR04" : "AR01";
  const wallImg = getTilesetImage(tilesetKey === "crypt" || tilesetKey === "keep" || tilesetKey === "hub" ? "TILE_WALL_BRICK" : "TILE_WALL_STONE") ?? getTilesetImage(areaId);
  const secretWallImg = getTilesetImage("TILE_SECRET_WALL");
  const p0 = w2s({ x: u, y: v }, cam);
  const p1 = w2s({ x: u + 1, y: v }, cam);
  const p2 = w2s({ x: u + 1, y: v + 1 }, cam);
  const p3 = w2s({ x: u, y: v + 1 }, cam);
  drawWallExtrusion(ctx, tileType, p0, p1, p2, p3, halfW, halfH, zoom, showShadows, pal, wallImg, secretWallImg);
}

function drawFallbackSingleTile(
  ctx: CanvasRenderingContext2D,
  t: number,
  u: number,
  v: number,
  seed: number,
  p0: Vec2Dto,
  p1: Vec2Dto,
  p2: Vec2Dto,
  p3: Vec2Dto,
  halfW: number,
  halfH: number,
  zoom: number,
  showShadows: boolean,
  isBossDoorLocked: boolean,
  pal: Palette,
  biomeGroundImg: HTMLImageElement | null,
  floorImg: HTMLImageElement | null,
  floorAltImg: HTMLImageElement | null,
  wallImg: HTMLImageElement | null,
  secretWallImg: HTMLImageElement | null,
  bossDoorImg: HTMLImageElement | null,
  waterImg: HTMLImageElement | null,
  bridgeImg: HTMLImageElement | null
): void {
  const theme = getCanvasTheme();
  if (isWallTile(t)) {
    drawWallExtrusion(ctx, t, p0, p1, p2, p3, halfW, halfH, zoom, showShadows, pal, wallImg, secretWallImg);
    return;
  }

  let fill = pal.floor;
  let tex: HTMLImageElement | null = biomeGroundImg ?? (hashCell(u, v, seed) < 22 && floorAltImg ? floorAltImg : floorImg);
  if (t === 3) {
    fill = theme.tileWater;
    tex = waterImg ?? floorImg;
  } else if (t === 4) {
    fill = theme.tileBridge;
    tex = bridgeImg ?? floorImg;
  } else if (t === 5) {
    fill = isBossDoorLocked ? theme.tileBossLocked : theme.tileBossOpen;
    tex = bossDoorImg ?? wallImg;
  } else if (t === 7) {
    fill = theme.tileRoad;
  } else if (t === 8) {
    fill = theme.tileSanctum;
    tex = floorAltImg ?? tex;
  } else if (t === 9) {
    fill = theme.tileShallowWater;
    tex = waterImg ?? tex;
  }

  // Seamless fill without hard dark checkerboard border
  drawDiamond(ctx, p0, p1, p2, p3, fill, undefined);
  if (tex) {
    ctx.save();
    ctx.beginPath();
    traceDiamond(ctx, p0, p1, p2, p3);
    ctx.clip();
    ctx.globalAlpha = t === 5 ? 0.65 : t === 4 ? 0.56 : 0.78;
    const cx = (p0.x + p2.x) * 0.5;
    const cy = (p0.y + p2.y) * 0.5;
    const flipX = hashFloat(u, v, seed + 51) > 0.5 ? -1 : 1;
    const flipY = hashFloat(u, v, seed + 53) > 0.5 ? -1 : 1;
    if (typeof ctx.translate === "function" && typeof ctx.scale === "function") {
      ctx.translate(cx, cy);
      ctx.scale(flipX, flipY);
      ctx.drawImage(tex, -halfW, -halfH, halfW * 2, halfH * 2);
    } else {
      ctx.drawImage(tex, p3.x, p0.y, halfW * 2, halfH * 2);
    }
    ctx.restore();
  }
}

function buildTerrainBaseKey(
  terrain: MapTerrainSnapshot,
  biomeKey: BiomeProfileKey,
  bakeZoom: number,
  pitch: number,
  dpr: number,
  showShadows: boolean,
  isBossDoorLocked: boolean,
  tilesetKey: string,
  biomeGroundImg: HTMLImageElement | null,
  floorImg: HTMLImageElement | null,
  floorAltImg: HTMLImageElement | null,
  wallImg: HTMLImageElement | null,
  secretWallImg: HTMLImageElement | null,
  bossDoorImg: HTMLImageElement | null,
  waterImg: HTMLImageElement | null,
  bridgeImg: HTMLImageElement | null,
  cliffImgs: (HTMLImageElement | null)[],
  decorImgs: Record<DecorFamily, (HTMLImageElement | null)[]>,
  landmarkImgs: Map<string, HTMLImageElement | null>
): string {
  const cliffMask = cliffImgs.map((img) => (img ? "1" : "0")).join("");
  const decorCount = Object.values(decorImgs).reduce((acc, arr) => acc + arr.filter(Boolean).length, 0);
  const landmarkMask = LANDMARK_SCENE_KINDS.map((k) => (landmarkImgs.get(k) ? "1" : "0")).join("");
  return [
    terrain.areaId,
    terrain.areaSeed,
    biomeKey,
    bakeZoom.toFixed(2),
    pitch.toFixed(3),
    dpr.toFixed(2),
    showShadows ? 1 : 0,
    isBossDoorLocked ? 1 : 0,
    tilesetKey,
    biomeGroundImg ? 1 : 0,
    floorImg ? 1 : 0,
    floorAltImg ? 1 : 0,
    wallImg ? 1 : 0,
    secretWallImg ? 1 : 0,
    bossDoorImg ? 1 : 0,
    waterImg ? 1 : 0,
    bridgeImg ? 1 : 0,
    cliffMask,
    decorCount,
    landmarkMask,
    terrain.scenes?.length ?? 0,
  ].join("|");
}

function getOrBuildTerrainChunk(
  terrain: MapTerrainSnapshot,
  tiles: Uint8Array | null,
  cx: number,
  cy: number,
  baseKey: string,
  halfW: number,
  halfH: number,
  zoom: number,
  pitch: number,
  dpr: number,
  showShadows: boolean,
  isBossDoorLocked: boolean,
  biomeKey: BiomeProfileKey,
  pal: Palette,
  biomeGroundImg: HTMLImageElement | null,
  floorImg: HTMLImageElement | null,
  _floorAltImg: HTMLImageElement | null,
  wallImg: HTMLImageElement | null,
  secretWallImg: HTMLImageElement | null,
  bossDoorImg: HTMLImageElement | null,
  waterImg: HTMLImageElement | null,
  bridgeImg: HTMLImageElement | null,
  cliffImgs: (HTMLImageElement | null)[],
  decorImgs: Record<DecorFamily, (HTMLImageElement | null)[]>,
  landmarkImgs: Map<string, HTMLImageElement | null>
): TerrainChunk | null {
  if (typeof document === "undefined" || !tiles || terrain.width <= 0 || terrain.height <= 0) {
    return null;
  }

  if (lastTerrainBaseKey !== baseKey) {
    terrainChunkCache.clear();
    lastTerrainBaseKey = baseKey;
  }

  const chunkKey = `${baseKey}|${cx},${cy}`;
  const existing = terrainChunkCache.get(chunkKey);
  if (existing) {
    terrainChunkCache.delete(chunkKey);
    terrainChunkCache.set(chunkKey, existing);
    return existing;
  }

  const w = terrain.width;
  const h = terrain.height;
  const gx0 = cx * CHUNK_TILES;
  const gy0 = cy * CHUNK_TILES;
  const gx1 = Math.min(w, gx0 + CHUNK_TILES);
  const gy1 = Math.min(h, gy0 + CHUNK_TILES);
  const cw = gx1 - gx0;
  const ch = gy1 - gy0;
  if (cw <= 0 || ch <= 0) return null;

  const profile = BIOME_VISUAL_PROFILES[biomeKey];
  const mistPad = Math.ceil(profile.voidMistRadiusTiles * halfW * 0.75 + 28 * zoom);
  const capPad = Math.ceil(68 * zoom) + mistPad;
  const botPad = Math.ceil(28 * zoom) + mistPad;
  const logicalW = Math.ceil((cw + ch) * halfW + mistPad * 2 + 8);
  const logicalH = Math.ceil((cw + ch) * halfH + capPad + botPad + 8);
  const physW = Math.ceil(logicalW * dpr);
  const physH = Math.ceil(logicalH * dpr);
  if (physW > MAX_OFFSCREEN_DIM || physH > MAX_OFFSCREEN_DIM) {
    return null;
  }

  const canvas = document.createElement("canvas");
  canvas.width = physW;
  canvas.height = physH;
  const octx = canvas.getContext("2d");
  if (!octx) return null;

  const theme = getCanvasTheme();
  octx.setTransform(dpr, 0, 0, dpr, 0, 0);
  octx.clearRect(0, 0, logicalW, logicalH);

  const chunkOriginX = terrain.originX + gx0;
  const chunkOriginY = terrain.originY + gy0;
  const offsetX = ch * halfW + mistPad + 4;
  const offsetY = capPad + 4;
  const seed = normalizeAreaSeed(terrain.areaSeed);

  const localPoint = (wx: number, wy: number): Vec2Dto => {
    const dx = wx - chunkOriginX;
    const dy = wy - chunkOriginY;
    return {
      x: (dx - dy) * halfW + offsetX,
      y: (dx + dy) * halfH + offsetY,
    };
  };

  const getTileAtGrid = (gx: number, gy: number): number => {
    if (gx < 0 || gy < 0 || gx >= w || gy >= h) return 0;
    return tiles[gy * w + gx];
  };

  // --- PASS 1: Layered void edge mist backdrop along perimeter facing Void (0) ---
  const voidMistEntry = getSoftRadialSprite(0.08, [
    { offset: 0, color: profile.tokens.voidMist },
    { offset: 0.55, color: profile.tokens.voidMistMid },
    { offset: 1, color: "rgba(0,0,0,0)" },
  ]);
  if (voidMistEntry && typeof octx.drawImage === "function") {
    const mistR = profile.voidMistRadiusTiles * halfW * 0.85;
    octx.save();
    octx.imageSmoothingEnabled = true;
    octx.globalAlpha = profile.voidMistDensity * 0.55 * voidMistEntry.peakAlpha;
    for (let gy = gy0; gy < gy1; gy++) {
      for (let gx = gx0; gx < gx1; gx++) {
        const t = tiles[gy * w + gx];
        if (t === 0) continue;
        const touchesVoid =
          getTileAtGrid(gx - 1, gy) === 0 ||
          getTileAtGrid(gx + 1, gy) === 0 ||
          getTileAtGrid(gx, gy - 1) === 0 ||
          getTileAtGrid(gx, gy + 1) === 0;
        if (!touchesVoid || ((gx + gy) % 2 === 1 && hashCell(gx, gy, seed) > 48)) continue;
        const c = localPoint(terrain.originX + gx + 0.5, terrain.originY + gy + 0.5);
        const r = mistR * (0.78 + hashFloat(gx, gy, seed + 17) * 0.55);
        const ry = r * 0.58;
        octx.drawImage(voidMistEntry.canvas, c.x - r, c.y - ry, r * 2, ry * 2);
      }
    }
    octx.restore();
  }

  // --- PASS 2: Seamless world-space ground (merged floor spans + aperiodic feathered patches, zero tiling/seams) ---
  const floorRects = collectMergedFloorRects(tiles, w, gx0, gy0, gx1, gy1);
  const hasFloor = floorRects.length > 0;
  octx.save();
  if (hasFloor) {
    // Tiny bleed along chunk edges bordering another walkable floor tile eliminates chunk-border and interior AA seams.
    const edgeBleed = 0.025;
    octx.beginPath();
    for (let ri = 0; ri < floorRects.length; ri++) {
      const r = floorRects[ri];
      let padLeft = 0;
      if (r.gx0 === gx0 && r.gx0 > 0) {
        let allNonVoid = true;
        let anyFloor = false;
        for (let y = r.gy0; y < r.gy1; y++) {
          const nt = getTileAtGrid(r.gx0 - 1, y);
          if (nt === 0) { allNonVoid = false; break; }
          if (isWalkableFloor(nt)) anyFloor = true;
        }
        if (allNonVoid && anyFloor) padLeft = edgeBleed;
      }
      let padRight = 0;
      if (r.gx1 === gx1 && r.gx1 < w) {
        let allNonVoid = true;
        let anyFloor = false;
        for (let y = r.gy0; y < r.gy1; y++) {
          const nt = getTileAtGrid(r.gx1, y);
          if (nt === 0) { allNonVoid = false; break; }
          if (isWalkableFloor(nt)) anyFloor = true;
        }
        if (allNonVoid && anyFloor) padRight = edgeBleed;
      }
      let padTop = 0;
      if (r.gy0 === gy0 && r.gy0 > 0) {
        let allNonVoid = true;
        let anyFloor = false;
        for (let x = r.gx0; x < r.gx1; x++) {
          const nt = getTileAtGrid(x, r.gy0 - 1);
          if (nt === 0) { allNonVoid = false; break; }
          if (isWalkableFloor(nt)) anyFloor = true;
        }
        if (allNonVoid && anyFloor) padTop = edgeBleed;
      }
      let padBot = 0;
      if (r.gy1 === gy1 && r.gy1 < h) {
        let allNonVoid = true;
        let anyFloor = false;
        for (let x = r.gx0; x < r.gx1; x++) {
          const nt = getTileAtGrid(x, r.gy1);
          if (nt === 0) { allNonVoid = false; break; }
          if (isWalkableFloor(nt)) anyFloor = true;
        }
        if (allNonVoid && anyFloor) padBot = edgeBleed;
      }
      const u0 = terrain.originX + r.gx0 - padLeft;
      const u1 = terrain.originX + r.gx1 + padRight;
      const v0 = terrain.originY + r.gy0 - padTop;
      const v1 = terrain.originY + r.gy1 + padBot;
      traceDiamond(octx, localPoint(u0, v0), localPoint(u1, v0), localPoint(u1, v1), localPoint(u0, v1));
    }
    octx.fillStyle = pal.floor;
    octx.fill();
    octx.clip();

    const groundSource = biomeGroundImg ?? floorImg;
    const isMasonry = MASONRY_BIOMES.has(biomeKey);
    if (groundSource && typeof octx.createPattern === "function") {
      const pattern = octx.createPattern(groundSource, "repeat");
      if (pattern) {
        const scale = Math.max(0.45, zoom * (isMasonry ? 0.85 : 1.02));
        const worldOrigin = localPoint(terrain.originX, terrain.originY);
        const canTransform = typeof DOMMatrix !== "undefined" && typeof pattern.setTransform === "function";
        octx.save();
        if (canTransform) {
          try {
            pattern.setTransform(
              new DOMMatrix()
                .translate(worldOrigin.x, worldOrigin.y)
                .scale(scale, scale * pitch * 2)
                .rotate(isMasonry ? 45 : 19)
            );
          } catch {
            // Draw pattern untransformed when DOMMatrix transforms are unavailable.
          }
        }
        octx.globalAlpha = biomeGroundImg ? 0.92 : 0.45;
        octx.fillStyle = pattern;
        octx.fillRect(0, 0, logicalW, logicalH);

        // World-space aperiodic stochastic feathered patches break up all repeating pebbles/specks across every biome.
        const patches = getFeatheredGroundVariants(groundSource, isMasonry);
        if (patches && patches.length > 0 && typeof octx.drawImage === "function") {
          const cell = GROUND_PATCH_CELL_TILES;
          const minCi = Math.floor((chunkOriginX - cell * 2) / cell);
          const maxCi = Math.ceil((chunkOriginX + cw + cell * 2) / cell);
          const minCj = Math.floor((chunkOriginY - cell * 2) / cell);
          const maxCj = Math.ceil((chunkOriginY + ch + cell * 2) / cell);
          for (let cj = minCj; cj <= maxCj; cj++) {
            for (let ci = minCi; ci <= maxCi; ci++) {
              const wx = (ci + 0.15 + hashFloat(ci, cj, seed + 503) * 0.7) * cell;
              const wy = (cj + 0.15 + hashFloat(ci, cj, seed + 509) * 0.7) * cell;
              const sp = localPoint(wx, wy);
              const radiusX = (isMasonry ? 2.125 : 2.8 + hashFloat(ci, cj, seed + 521) * 1.15) * halfW;
              const radiusY = radiusX * pitch * 2;
              if (sp.x + radiusX < 0 || sp.x - radiusX > logicalW || sp.y + radiusY < 0 || sp.y - radiusY > logicalH) {
                continue;
              }
              const variant = Math.floor(hashFloat(ci, cj, seed + 523) * patches.length);
              const patch = patches[variant];
              octx.globalAlpha = isMasonry
                ? 0.56 + hashFloat(ci, cj, seed + 541) * 0.24
                : 0.74 + hashFloat(ci, cj, seed + 541) * 0.22;
              octx.drawImage(patch, sp.x - radiusX, sp.y - radiusY, radiusX * 2, radiusY * 2);
            }
          }
        } else if (canTransform) {
          // Fallback second octave in headless mock environments without offscreen patch baking.
          try {
            pattern.setTransform(
              new DOMMatrix()
                .translate(worldOrigin.x + 73, worldOrigin.y + 41)
                .scale(scale * 1.39, scale * 1.39 * pitch * 2)
                .rotate(109)
            );
            octx.globalAlpha = biomeGroundImg ? 0.42 : 0.24;
            octx.fillRect(0, 0, logicalW, logicalH);
          } catch {
            // Ignore secondary transform failure in minimal mock DOMMatrix environments.
          }
        }
        octx.restore();
      }
    }

    // Large-scale low-contrast light/dark world-space variation cached per chunk (zero seams, zero visible tiling).
    const macroCanvas = getMacroVariationCanvas(chunkOriginX, chunkOriginY, cw, ch, seed);
    if (macroCanvas && typeof octx.transform === "function" && typeof octx.drawImage === "function") {
      const o = localPoint(chunkOriginX, chunkOriginY);
      const ex = localPoint(chunkOriginX + 1, chunkOriginY);
      const ey = localPoint(chunkOriginX, chunkOriginY + 1);
      octx.save();
      octx.imageSmoothingEnabled = true;
      octx.transform(ex.x - o.x, ex.y - o.y, ey.x - o.x, ey.y - o.y, o.x, o.y);
      octx.drawImage(macroCanvas, -0.5, -0.5, cw + 1, ch + 1);
      octx.restore();
    }

    // Subtle biome color-temperature patches aligned to world 7-tile grid (cached soft sprites, zero gradient dither)
    if (typeof octx.drawImage === "function") {
      const warmPatch = getSoftRadialSprite(0.1, [
        { offset: 0, color: profile.tokens.keyLight },
        { offset: 1, color: "rgba(0,0,0,0)" },
      ]);
      const coolPatch = getSoftRadialSprite(0.1, [
        { offset: 0, color: profile.tokens.coolFill },
        { offset: 1, color: "rgba(0,0,0,0)" },
      ]);
      if (warmPatch || coolPatch) {
        const patchStep = 7;
        const startGx = Math.max(0, Math.floor((gx0 - patchStep) / patchStep) * patchStep);
        const startGy = Math.max(0, Math.floor((gy0 - patchStep) / patchStep) * patchStep);
        const endGx = Math.min(w, gx1 + patchStep);
        const endGy = Math.min(h, gy1 + patchStep);
        octx.save();
        octx.imageSmoothingEnabled = true;
        for (let gy = startGy; gy < endGy; gy += patchStep) {
          for (let gx = startGx; gx < endGx; gx += patchStep) {
            if (!isWalkableFloor(getTileAtGrid(gx, gy))) continue;
            const jx = gx + (0.2 + hashFloat(gx, gy, seed + 5) * 0.6) * patchStep;
            const jy = gy + (0.2 + hashFloat(gx, gy, seed + 13) * 0.6) * patchStep;
            const center = localPoint(terrain.originX + jx, terrain.originY + jy);
            const radius = (5.0 + hashFloat(gx, gy, seed + 29) * 4.2) * halfW;
            const isWarm = hashFloat(gx, gy, seed + 41) > 0.48;
            const entry = isWarm ? warmPatch : coolPatch;
            if (!entry) continue;
            const ry = radius * 0.56;
            octx.globalAlpha = (isWarm ? 0.36 : 0.28) * entry.peakAlpha;
            octx.drawImage(entry.canvas, center.x - radius, center.y - ry, radius * 2, ry * 2);
          }
        }
        octx.restore();
      }
    }

    // Smooth chunk-level blurred coverage overlays for Road (7), SanctumFloor (8), ShallowWater (9)
    if (typeof octx.transform === "function" && typeof octx.drawImage === "function") {
      const o = localPoint(chunkOriginX, chunkOriginY);
      const ex = localPoint(chunkOriginX + 1, chunkOriginY);
      const ey = localPoint(chunkOriginX, chunkOriginY + 1);
      const pad = OVERLAY_MASK_PAD_TILES;
      const mw = cw + pad * 2;
      const mh = ch + pad * 2;
      const overlaySpecs: ReadonlyArray<readonly [number, string]> = [
        [7, profile.tokens.roadBlend],
        [8, profile.tokens.sanctumBlend],
        [9, profile.tokens.shallowWaterEdge],
      ];
      for (let si = 0; si < overlaySpecs.length; si++) {
        const [tileType, tint] = overlaySpecs[si];
        const overlay = getTileOverlayMaskCanvas(tiles, w, h, gx0, gy0, cw, ch, tileType, tint);
        if (!overlay) continue;
        octx.save();
        octx.imageSmoothingEnabled = true;
        octx.globalAlpha = overlay.alpha;
        octx.transform(ex.x - o.x, ex.y - o.y, ey.x - o.x, ey.y - o.y, o.x, o.y);
        octx.drawImage(overlay.canvas, -pad, -pad, mw, mh);
        octx.restore();
      }
    }

    // Bridge (4) plank tiles over walkable/water crossings
    for (let gy = gy0; gy < gy1; gy++) {
      const v = terrain.originY + gy;
      for (let gx = gx0; gx < gx1; gx++) {
        if (tiles[gy * w + gx] !== 4) continue;
        const u = terrain.originX + gx;
        const p0 = localPoint(u, v);
        const p1 = localPoint(u + 1, v);
        const p2 = localPoint(u + 1, v + 1);
        const p3 = localPoint(u, v + 1);
        drawDiamond(octx, p0, p1, p2, p3, theme.tileBridge, undefined);
        if (bridgeImg) {
          octx.save();
          octx.beginPath();
          traceDiamond(octx, p0, p1, p2, p3);
          octx.clip();
          octx.globalAlpha = 0.62;
          octx.drawImage(bridgeImg, p3.x, p0.y, halfW * 2, halfH * 2);
          octx.restore();
        }
      }
    }
  }
  octx.restore();

  // Deep water (3) & boss door (5) tiles with soft shoreline edge blending
  let shoreSprite: SoftRadialSpriteEntry | null | undefined;
  for (let gy = gy0; gy < gy1; gy++) {
    const v = terrain.originY + gy;
    for (let gx = gx0; gx < gx1; gx++) {
      const t = tiles[gy * w + gx];
      if (t !== 3 && t !== 5) continue;
      const u = terrain.originX + gx;
      const p0 = localPoint(u, v);
      const p1 = localPoint(u + 1, v);
      const p2 = localPoint(u + 1, v + 1);
      const p3 = localPoint(u, v + 1);
      const fill = t === 3 ? theme.tileWater : isBossDoorLocked ? theme.tileBossLocked : theme.tileBossOpen;
      const tex = t === 3 ? (waterImg ?? floorImg) : (bossDoorImg ?? wallImg);
      drawDiamond(octx, p0, p1, p2, p3, fill, undefined);
      if (tex) {
        octx.save();
        octx.beginPath();
        traceDiamond(octx, p0, p1, p2, p3);
        octx.clip();
        octx.globalAlpha = t === 5 ? 0.68 : 0.45;
        octx.drawImage(tex, p3.x, p0.y, halfW * 2, halfH * 2);
        octx.restore();
      }
      if (t === 3 && typeof octx.drawImage === "function") {
        const touchesFloor =
          isWalkableFloor(getTileAtGrid(gx - 1, gy)) ||
          isWalkableFloor(getTileAtGrid(gx + 1, gy)) ||
          isWalkableFloor(getTileAtGrid(gx, gy - 1)) ||
          isWalkableFloor(getTileAtGrid(gx, gy + 1));
        if (touchesFloor) {
          if (shoreSprite === undefined) {
            shoreSprite = getSoftRadialSprite(0.25, [
              { offset: 0, color: "rgba(0,0,0,0)" },
              { offset: 0.68, color: profile.tokens.shallowWaterEdge },
              { offset: 1, color: "rgba(0,0,0,0)" },
            ]);
          }
          if (shoreSprite) {
            const c = localPoint(u + 0.5, v + 0.5);
            const shoreR = halfW * 1.28;
            const shoreRy = shoreR * pitch * 1.04;
            octx.save();
            octx.imageSmoothingEnabled = true;
            octx.globalAlpha = 0.58 * shoreSprite.peakAlpha;
            octx.drawImage(shoreSprite.canvas, c.x - shoreR, c.y - shoreRy, shoreR * 2, shoreRy * 2);
            octx.restore();
          }
        }
      }
    }
  }

  // --- PASS 3: Baked deterministic per-cell micro-decals (chunk-local, zero seams) ---
  const families: DecorFamily[] = [profile.primaryDecor, profile.primaryDecor, profile.secondaryDecor, profile.tertiaryDecor];
  const excluded: Vec2Dto[] = [terrain.activeCheckpoint];
  if (terrain.exitPortalPosition) excluded.push(terrain.exitPortalPosition);
  for (const portal of listSecondaryExitPortals(terrain)) excluded.push(portal.position);
  for (let gy = gy0; gy < gy1; gy++) {
    for (let gx = gx0; gx < gx1; gx++) {
      if (tiles[gy * w + gx] !== 1) continue;
      if (hashFloat(gx, gy, seed + 101) > 0.14) continue;
      const wx = terrain.originX + gx + 0.18 + hashFloat(gx, gy, seed + 107) * 0.64;
      const wy = terrain.originY + gy + 0.18 + hashFloat(gx, gy, seed + 109) * 0.64;
      if (excluded.some((p) => Math.hypot(wx - p.x, wy - p.y) < 2.2)) continue;
      const fam = families[Math.floor(hashFloat(gx, gy, seed + 113) * families.length)];
      const baseVariant = Math.floor(hashFloat(gx, gy, seed + 127) * 4);
      let img: HTMLImageElement | null = null;
      if (fam === "tuft" && (biomeKey === "fen" || biomeKey === "hub" || biomeKey === "crypt")) {
        img = decorImgs.tuft[4 + baseVariant] ?? decorImgs.tuft[baseVariant] ?? null;
      } else if (fam === "crack" && (biomeKey === "caldera" || biomeKey === "fields")) {
        const crackVar = Math.floor(hashFloat(gx, gy, seed + 127) * 8);
        img = decorImgs.crack[crackVar] ?? decorImgs.crack[baseVariant] ?? null;
      } else {
        img = decorImgs[fam]?.[baseVariant] ?? null;
      }
      if (!img) continue;
      const sp = localPoint(wx, wy);
      const size = (15 + hashFloat(gx, gy, seed + 131) * 11) * zoom;
      const flip = hashFloat(gx, gy, seed + 137) > 0.5 ? -1 : 1;
      octx.save();
      octx.translate(sp.x, sp.y);
      octx.scale(flip, 1);
      octx.globalAlpha = 0.52 + hashFloat(gx, gy, seed + 139) * 0.28;
      octx.drawImage(img, -size * 0.5, -size * 0.68, size, size);
      octx.restore();
    }
  }

  // --- PASS 4: Baked 256×256 Multi-Tile Landmarks owned by this chunk ---
  for (const scene of terrain.scenes ?? []) {
    const sgx = Math.floor(scene.center.x) - terrain.originX;
    const sgy = Math.floor(scene.center.y) - terrain.originY;
    if (sgx < gx0 || sgx >= gx1 || sgy < gy0 || sgy >= gy1) continue;
    const sp = localPoint(scene.center.x, scene.center.y);
    const landmarkImg = landmarkImgs.get(scene.sceneKind) ?? null;
    const drawSize = Math.max(118, Math.min(256, scene.radiusMeters * halfW * 1.15)) * Math.max(0.85, zoom * 0.95);
    drawGroundSkirt(octx, sp.x, sp.y, drawSize * 0.58, drawSize * 0.29, biomeKey, 0.78);
    if (showShadows) {
      drawDirectionalShadow(octx, sp.x, sp.y + drawSize * 0.06, drawSize * 0.36, drawSize * 0.16, drawSize * 0.42, biomeKey, zoom, 0.72);
    }
    if (landmarkImg) {
      octx.save();
      octx.globalAlpha = 0.96;
      octx.drawImage(landmarkImg, sp.x - drawSize * 0.5, sp.y - drawSize * 0.74, drawSize, drawSize);
      octx.restore();
    }
  }

  // --- PASS 5: Extruded walls + directional cliff shadows + organic cliff rock stamps ---
  const loadedCliffs = cliffImgs.filter((img): img is HTMLImageElement => img !== null);
  for (let gy = gy0; gy < gy1; gy++) {
    const v = terrain.originY + gy;
    for (let gx = gx0; gx < gx1; gx++) {
      const t = tiles[gy * w + gx];
      if (isWalkableFloor(t)) {
        if (showShadows) {
          const p0 = localPoint(terrain.originX + gx, v);
          const p1 = localPoint(terrain.originX + gx + 1, v);
          const p3 = localPoint(terrain.originX + gx, v + 1);
          const northWall = isWallTile(getTileAtGrid(gx, gy - 1));
          const westWall = isWallTile(getTileAtGrid(gx - 1, gy));
          if (northWall || westWall) {
            octx.save();
            octx.strokeStyle = theme.wallAoShadow;
            octx.globalAlpha = 0.5;
            octx.lineWidth = Math.max(2, zoom * 4.5);
            if (northWall) {
              octx.beginPath();
              octx.moveTo(p0.x, p0.y);
              octx.lineTo(p1.x, p1.y);
              octx.stroke();
            }
            if (westWall) {
              octx.beginPath();
              octx.moveTo(p0.x, p0.y);
              octx.lineTo(p3.x, p3.y);
              octx.stroke();
            }
            octx.restore();
          }
        }
        continue;
      }

      if (!isWallTile(t)) continue;
      const u = terrain.originX + gx;
      const p0 = localPoint(u, v);
      const p1 = localPoint(u + 1, v);
      const p2 = localPoint(u + 1, v + 1);
      const p3 = localPoint(u, v + 1);
      drawWallExtrusion(octx, t, p0, p1, p2, p3, halfW, halfH, zoom, showShadows, pal, wallImg, secretWallImg);

      if (loadedCliffs.length > 0 && t === 2) {
        const edgeFloor =
          isWalkableFloor(getTileAtGrid(gx + 1, gy)) ||
          isWalkableFloor(getTileAtGrid(gx - 1, gy)) ||
          isWalkableFloor(getTileAtGrid(gx, gy + 1)) ||
          isWalkableFloor(getTileAtGrid(gx, gy - 1));
        const edgeVoid =
          getTileAtGrid(gx + 1, gy) === 0 ||
          getTileAtGrid(gx - 1, gy) === 0 ||
          getTileAtGrid(gx, gy + 1) === 0 ||
          getTileAtGrid(gx, gy - 1) === 0;
        if ((edgeFloor || edgeVoid) && hashFloat(gx, gy, seed + 211) < (edgeVoid ? 0.68 : 0.44)) {
          const cliff = loadedCliffs[Math.floor(hashFloat(gx, gy, seed + 223) * loadedCliffs.length)];
          const cPos = localPoint(u + 0.5, v + 0.5);
          const scale = 0.78 + hashFloat(gx, gy, seed + 227) * 0.48;
          const cw = halfW * 2.25 * scale;
          const ch = cw;
          const flip = hashFloat(gx, gy, seed + 229) > 0.5 ? -1 : 1;
          const jx = (hashFloat(gx, gy, seed + 233) - 0.5) * halfW * 0.45;
          const jy = (hashFloat(gx, gy, seed + 239) - 0.5) * halfH * 0.35;
          octx.save();
          octx.translate(cPos.x + jx, cPos.y + jy - 8 * zoom);
          octx.scale(flip, 1);
          octx.globalAlpha = 0.9;
          octx.drawImage(cliff, -cw * 0.5, -ch * 0.66, cw, ch);
          octx.restore();
        }
      }
    }
  }

  // Subtle stepped terrace shading/bevels for 2-tier elevation grids (0=low, 1=high, 2=ramp).
  const elevGrid = decodeElevationGrid(terrain.elevationBase64, terrain.width, terrain.height);
  if (elevGrid) {
    for (let gy = gy0; gy < gy1; gy++) {
      for (let gx = gx0; gx < gx1; gx++) {
        const tier = classifyElevationTile(elevGrid[gy * terrain.width + gx] ?? 0);
        if (tier === "low") continue;
        const u = terrain.originX + gx;
        const v = terrain.originY + gy;
        const p0 = localPoint(u, v);
        const p1 = localPoint(u + 1, v);
        const p2 = localPoint(u + 1, v + 1);
        const p3 = localPoint(u, v + 1);
        octx.save();
        octx.beginPath();
        octx.moveTo(p0.x, p0.y);
        octx.lineTo(p1.x, p1.y);
        octx.lineTo(p2.x, p2.y);
        octx.lineTo(p3.x, p3.y);
        octx.closePath();
        if (tier === "high") {
          octx.fillStyle = profile.tokens.keyLight;
          octx.globalAlpha = 0.22;
          octx.fill();
          octx.strokeStyle = profile.tokens.coolFill;
          octx.globalAlpha = 0.35;
          octx.lineWidth = Math.max(1, 1.2 * zoom);
          octx.stroke();
        } else {
          // Ramp hatch lines indicating walkable terrace step transition
          octx.strokeStyle = profile.tokens.keyLight;
          octx.globalAlpha = 0.38;
          octx.lineWidth = Math.max(1, 1.1 * zoom);
          octx.stroke();
        }
        octx.restore();
      }
    }
  }

  // --- PASS 6: Subtle foreground mist wisps hugging outer void cliffs ---
  const wispEntry = getSoftRadialSprite(0.08, [
    { offset: 0, color: profile.tokens.voidMistMid },
    { offset: 1, color: "rgba(0,0,0,0)" },
  ]);
  if (wispEntry && typeof octx.drawImage === "function") {
    const wispR = profile.voidMistRadiusTiles * halfW * 0.52;
    const wispRy = wispR * 0.46;
    const startGy = gy0 + (gy0 % 2);
    const startGx = gx0 + (gx0 % 2);
    octx.save();
    octx.imageSmoothingEnabled = true;
    octx.globalAlpha = profile.voidMistDensity * 0.42 * wispEntry.peakAlpha;
    for (let gy = startGy; gy < gy1; gy += 2) {
      for (let gx = startGx; gx < gx1; gx += 2) {
        if (!isWallTile(getTileAtGrid(gx, gy))) continue;
        const facesVoid =
          getTileAtGrid(gx + 1, gy) === 0 || getTileAtGrid(gx, gy + 1) === 0;
        if (!facesVoid || hashFloat(gx, gy, seed + 307) > 0.42) continue;
        const c = localPoint(terrain.originX + gx + 0.5, terrain.originY + gy + 0.5);
        octx.drawImage(wispEntry.canvas, c.x - wispR, c.y + halfH * 0.35 - wispRy, wispR * 2, wispRy * 2);
      }
    }
    octx.restore();
  }

  const chunk: TerrainChunk = {
    canvas,
    key: chunkKey,
    logicalW,
    logicalH,
    offsetX,
    offsetY,
    bakeZoom: zoom,
    dpr,
  };
  terrainChunkCache.set(chunkKey, chunk);
  while (terrainChunkCache.size > MAX_TERRAIN_CHUNKS) {
    const oldest = terrainChunkCache.keys().next().value;
    if (oldest === undefined) break;
    terrainChunkCache.delete(oldest);
  }
  return chunk;
}

export function renderTerrainLayer(
  ctx: CanvasRenderingContext2D,
  width: number,
  height: number,
  elapsed: number,
  terrain: MapTerrainSnapshot,
  tick: WorldTickSnapshot,
  state: RenderState,
  settings: GameSettings,
  cam: Vec2Dto,
  halfW: number,
  halfH: number,
  pal: Palette,
  tilesetKey: string,
  npcs: readonly NpcDto[],
  w2s: (pt: Vec2Dto, c: Vec2Dto) => Vec2Dto,
  lang: UiLang = "en"
): void {
  const theme = getCanvasTheme();
  const zoom = state.smoothZoom ?? settings.cameraZoom;
  const pitch = settings.isoPitch;
  const biomeKey = resolveBiomeProfile(terrain.areaId, tilesetKey);
  const profile = BIOME_VISUAL_PROFILES[biomeKey];

  const fallbackArea =
    tilesetKey === "crypt" ? "AR02" : tilesetKey === "keep" ? "AR03" : tilesetKey === "hub" ? "AR04" : "AR01";
  const biomeGroundImg = getBiomeGroundImage(biomeKey);
  const floorImg = getTilesetImage(terrain.areaId) ?? getTilesetImage(fallbackArea);
  const floorAltImg = getTilesetImage(
    tilesetKey === "crypt" ? "TILE_FLOOR_ALT_CRYPT" : tilesetKey === "keep" || tilesetKey === "hub" ? "TILE_FLOOR_ALT_KEEP" : "TILE_FLOOR_ALT_FIELDS"
  );
  const wallImg = getTilesetImage(
    tilesetKey === "crypt" || tilesetKey === "keep" || tilesetKey === "hub" ? "TILE_WALL_BRICK" : "TILE_WALL_STONE"
  );
  const secretWallImg = getTilesetImage("TILE_SECRET_WALL");
  const bossDoorImg = getTilesetImage("TILE_BOSS_DOOR");
  const waterImg = getTilesetImage("TILE_WATER");
  const bridgeImg = getTilesetImage("TILE_BRIDGE");

  for (let v = 0; v < 3; v++) {
    cliffImgBuffer[v] = getBiomeCliffImage(biomeKey, v);
  }
  for (let f = 0; f < DECOR_FAMILIES.length; f++) {
    const fam = DECOR_FAMILIES[f];
    const row = decorImgBuffers[fam];
    for (let v = 0; v < row.length; v++) {
      row[v] = getDecorImage(fam, v);
    }
  }
  for (let k = 0; k < LANDMARK_SCENE_KINDS.length; k++) {
    const kind = LANDMARK_SCENE_KINDS[k];
    landmarkImgMap.set(kind, getLandmarkImage(kind));
  }

  // DPR-aware 16x16 chunked terrain cache: bakes only viewport-visible chunks at native DPR
  // and scales smoothly during wheel zoom (zero 54MB hitches, zero >1.21x zoom fallback).
  const chunkDpr = resolveChunkDpr(settings.dprScale);
  const bakeZoom = 1.0;
  const bakeHalfW = ISO_HALF_W * bakeZoom;
  const bakeHalfH = bakeHalfW * pitch;
  const canUseChunkCache =
    typeof document !== "undefined" &&
    state.decodedTiles !== null &&
    terrain.width > 0 &&
    terrain.height > 0;

  let renderedViaChunks = false;
  if (canUseChunkCache) {
    const baseKey = buildTerrainBaseKey(
      terrain,
      biomeKey,
      bakeZoom,
      pitch,
      chunkDpr,
      settings.showShadows,
      tick.isBossDoorLocked,
      tilesetKey,
      biomeGroundImg,
      floorImg,
      floorAltImg,
      wallImg,
      secretWallImg,
      bossDoorImg,
      waterImg,
      bridgeImg,
      cliffImgBuffer,
      decorImgBuffers,
      landmarkImgMap
    );
    const numCx = Math.ceil(terrain.width / CHUNK_TILES);
    const numCy = Math.ceil(terrain.height / CHUNK_TILES);
    const span = Math.ceil(Math.max(width / Math.max(1, halfW * 2), height / Math.max(1, halfH * 2)) + 8);
    const minCx = Math.max(0, Math.floor((cam.x - span - terrain.originX) / CHUNK_TILES) - 1);
    const maxCx = Math.min(numCx - 1, Math.floor((cam.x + span - terrain.originX) / CHUNK_TILES) + 1);
    const minCy = Math.max(0, Math.floor((cam.y - span - terrain.originY) / CHUNK_TILES) - 1);
    const maxCy = Math.min(numCy - 1, Math.floor((cam.y + span - terrain.originY) / CHUNK_TILES) + 1);

    // Draw visible chunks in isometric back-to-front diagonal order (cx + cy ascending).
    const minDiag = minCx + minCy;
    const maxDiag = maxCx + maxCy;
    const scale = zoom / bakeZoom;
    let builtAny = false;
    for (let diag = minDiag; diag <= maxDiag; diag++) {
      const cxStart = Math.max(minCx, diag - maxCy);
      const cxEnd = Math.min(maxCx, diag - minCy);
      for (let cx = cxStart; cx <= cxEnd; cx++) {
        const cy = diag - cx;
        const chunkOriginX = terrain.originX + cx * CHUNK_TILES;
        const chunkOriginY = terrain.originY + cy * CHUNK_TILES;
        const chunkScreen = w2s({ x: chunkOriginX, y: chunkOriginY }, cam);
        const approxSpanX = CHUNK_TILES * halfW * 2 + 280 * zoom;
        const approxSpanY = CHUNK_TILES * halfH * 2 + 280 * zoom;
        if (
          chunkScreen.x + approxSpanX < -64 ||
          chunkScreen.x - approxSpanX > width + 64 ||
          chunkScreen.y + approxSpanY < -64 ||
          chunkScreen.y - approxSpanY > height + 64
        ) {
          continue;
        }
        const chunk = getOrBuildTerrainChunk(
          terrain,
          state.decodedTiles,
          cx,
          cy,
          baseKey,
          bakeHalfW,
          bakeHalfH,
          bakeZoom,
          pitch,
          chunkDpr,
          settings.showShadows,
          tick.isBossDoorLocked,
          biomeKey,
          pal,
          biomeGroundImg,
          floorImg,
          floorAltImg,
          wallImg,
          secretWallImg,
          bossDoorImg,
          waterImg,
          bridgeImg,
          cliffImgBuffer,
          decorImgBuffers,
          landmarkImgMap
        );
        if (!chunk) continue;
        builtAny = true;
        ctx.drawImage(
          chunk.canvas,
          chunkScreen.x - chunk.offsetX * scale,
          chunkScreen.y - chunk.offsetY * scale,
          chunk.logicalW * scale,
          chunk.logicalH * scale
        );
      }
    }
    renderedViaChunks = builtAny;
  }

  if (!renderedViaChunks) {
    const fallbackSeed = normalizeAreaSeed(terrain.areaSeed);
    const span = Math.ceil(Math.max(width / Math.max(1, halfW * 2), height / Math.max(1, halfH * 2)) + 6);
    const minU = Math.floor(cam.x) - span;
    const maxU = minU + span * 2;
    const minV = Math.floor(cam.y) - span;
    const maxV = minV + span * 2;

    for (let u = minU; u <= maxU; u++) {
      for (let v = minV; v <= maxV; v++) {
        const t = tileAt(terrain, state.decodedTiles, u + 0.5, v + 0.5);
        if (t === 0) continue;

        const p0 = w2s({ x: u, y: v }, cam);
        const p1 = w2s({ x: u + 1, y: v }, cam);
        const p2 = w2s({ x: u + 1, y: v + 1 }, cam);
        const p3 = w2s({ x: u, y: v + 1 }, cam);
        if (p2.x < -halfW * 2 || p0.x > width + halfW * 2 || p2.y < -halfH * 2 || p0.y > height + halfH * 2) continue;

        drawFallbackSingleTile(
          ctx,
          t,
          u,
          v,
          fallbackSeed,
          p0,
          p1,
          p2,
          p3,
          halfW,
          halfH,
          zoom,
          settings.showShadows,
          tick.isBossDoorLocked,
          pal,
          biomeGroundImg,
          floorImg,
          floorAltImg,
          wallImg,
          secretWallImg,
          bossDoorImg,
          waterImg,
          bridgeImg
        );
      }
    }
  }

  // Animated mystical shimmer on special landmarks (live frame, very cheap)
  for (const scene of terrain.scenes ?? []) {
    const kind = scene.sceneKind;
    const isMystical = /ChoirRitualCircle|ChasmAltar|FrozenRift|BlightGrove/.test(kind);
    if (!isMystical) continue;
    const sp = w2s(scene.center, cam);
    const { rx: r, ry } = projectGroundRadius(scene.radiusMeters, halfW, halfH);
    if (sp.x + r < 0 || sp.x - r > width || sp.y + ry < 0 || sp.y - ry > height) continue;
    const pulse = 0.72 + Math.sin(elapsed * 2.0 + scene.center.x * 0.5) * 0.28;
    const pulseR = r * 0.78 * pulse;
    const pulseRy = pulseR * (halfH / halfW);
    const runeEntry = getSoftRadialSprite(0.08, [
      { offset: 0, color: profile.tokens.runePulse },
      { offset: 1, color: "rgba(0,0,0,0)" },
    ]);
    if (runeEntry && typeof ctx.drawImage === "function") {
      ctx.save();
      ctx.globalAlpha = 0.55 * runeEntry.peakAlpha;
      ctx.drawImage(runeEntry.canvas, sp.x - pulseR, sp.y - pulseRy, pulseR * 2, pulseRy * 2);
      ctx.restore();
    } else if (typeof ctx.createRadialGradient === "function") {
      ctx.save();
      ctx.translate(sp.x, sp.y);
      ctx.scale(1, halfH / halfW);
      const rg = ctx.createRadialGradient(0, 0, r * 0.08, 0, 0, pulseR);
      rg.addColorStop(0, profile.tokens.runePulse);
      rg.addColorStop(1, "rgba(0,0,0,0)");
      ctx.globalAlpha = 0.55;
      ctx.fillStyle = rg;
      ctx.beginPath();
      ctx.arc(0, 0, pulseR, 0, Math.PI * 2);
      ctx.fill();
      ctx.restore();
    }
  }

  // Town hub lighting is handled by lightingLayer (skip duplicate radial glow pass here).
  void npcs;

  // Click-to-move marker: short animated collapsing double ring, drawn once per order.
  const orderDt = state.lastMarkerElapsed === null ? 0 : Math.min(0.1, Math.max(0, elapsed - state.lastMarkerElapsed));
  state.lastMarkerElapsed = elapsed;
  const curTarget = tick.player.moveTarget;
  if (curTarget) {
    const prev = state.lastMoveTarget;
    if (!prev || Math.hypot(curTarget.x - prev.x, curTarget.y - prev.y) > 0.08) {
      state.lastMoveTarget = { x: curTarget.x, y: curTarget.y };
      state.moveMarkerPos = { x: curTarget.x, y: curTarget.y };
      state.moveMarkerAge = 0;
    } else {
      state.moveMarkerAge += orderDt;
    }
  } else {
    state.lastMoveTarget = null;
    if (state.moveMarkerPos) state.moveMarkerAge += orderDt;
  }
  if (state.moveMarkerPos && state.moveMarkerAge < MOVE_MARKER_DURATION) {
    const mt = w2s(state.moveMarkerPos, cam);
    const k = Math.max(0, Math.min(1, state.moveMarkerAge / MOVE_MARKER_DURATION));
    const easeOuter = 1 - (1 - k) * (1 - k);
    const kInner = Math.min(1, k * 1.25);
    const easeInner = 1 - (1 - kInner) * (1 - kInner);
    const outerRx = (17 - 12.5 * easeOuter) * zoom;
    const innerRx = (10.5 - 8.2 * easeInner) * zoom;
    ctx.save();
    ctx.strokeStyle = theme.beneficialTeal;
    ctx.globalAlpha = (1 - k) * 0.84;
    ctx.lineWidth = 1.6;
    ctx.beginPath();
    ctx.ellipse(mt.x, mt.y, outerRx, outerRx * pitch, 0, 0, Math.PI * 2);
    ctx.stroke();
    if (kInner < 1) {
      ctx.globalAlpha = (1 - kInner) * 0.72;
      ctx.lineWidth = 1.15;
      ctx.beginPath();
      ctx.ellipse(mt.x, mt.y, innerRx, innerRx * pitch, 0, 0, Math.PI * 2);
      ctx.stroke();
    }
    ctx.restore();
  }

  // Checkpoint beacon (grounded 2.5D isometric ellipse)
  const cp = w2s(terrain.activeCheckpoint, cam);
  const cpRx = 21 * zoom;
  ctx.save();
  ctx.beginPath();
  ctx.ellipse(cp.x, cp.y + 4 * zoom, cpRx, cpRx * pitch, 0, 0, Math.PI * 2);
  ctx.fillStyle = "rgba(243,223,150,0.2)";
  ctx.fill();
  ctx.strokeStyle = theme.interactableGold;
  ctx.lineWidth = 1.8;
  ctx.stroke();
  ctx.restore();
  const waypointImg = getPropImage("PROP_WAYPOINT");
  if (waypointImg) ctx.drawImage(waypointImg, cp.x - 23 * zoom, cp.y - 23 * zoom, 46 * zoom, 46 * zoom);
  ctx.fillStyle = theme.interactableGold;
  ctx.font = CANVAS_FONTS.display(11, 600);
  ctx.textAlign = "center";
  queueWorldText(ctx, state, "waypoint", labelDistance(tick.player.position, terrain.activeCheckpoint), t(lang, "waypointLabel"), cp.x, cp.y - (waypointImg ? 29 : 17) * zoom);

  // Exit portal (grounded 2.5D isometric ellipse)
  if (terrain.exitPortalPosition) {
    const ex = w2s(terrain.exitPortalPosition, cam);
    const col = tick.isExitUnlocked ? theme.interactableGold : theme.telegraphDanger;
    const portalImg = getPropImage(tick.isExitUnlocked ? "PROP_PORTAL_OPEN" : "PROP_PORTAL_LOCKED");
    recordPickBox(state, { kind: "portal", id: "exit" }, spritePickRect(portalImg ? { img: portalImg } : null,
      portalImg ? { x: ex.x - 27 * zoom, y: ex.y - 34 * zoom, w: 54 * zoom, h: 54 * zoom } : { x: ex.x - 20 * zoom, y: ex.y - 20 * zoom, w: 40 * zoom, h: 40 * zoom }));
    const hovered = state.hoveredPick?.kind === "portal" && state.hoveredPick.id === "exit";
    const exRx = (hovered ? 26 : 21) * zoom;
    ctx.save();
    ctx.beginPath();
    ctx.ellipse(ex.x, ex.y + 8 * zoom, exRx, exRx * pitch, 0, 0, Math.PI * 2);
    ctx.fillStyle = tick.isExitUnlocked
      ? hovered ? "rgba(243,223,150,0.32)" : "rgba(243,223,150,0.2)"
      : hovered ? "rgba(217,74,42,0.32)" : "rgba(217,74,42,0.2)";
    ctx.fill();
    ctx.strokeStyle = col;
    ctx.lineWidth = hovered ? 2.6 : 2;
    ctx.stroke();
    ctx.restore();
    if (portalImg) ctx.drawImage(portalImg, ex.x - 27 * zoom, ex.y - 34 * zoom, 54 * zoom, 54 * zoom);
    ctx.fillStyle = hovered ? theme.textHighlight : col;
    ctx.font = CANVAS_FONTS.display(13, 600);
    ctx.textAlign = "center";
    const destName = terrain.nextExitAreaId
      ? getAreaDisplayName(terrain.nextExitAreaId, null, lang, terrain.nextExitAreaNameKey)
      : "";
    const label = formatPortalLabel(destName, tick.isExitUnlocked, lang);
    queueWorldText(ctx, state, "exit", labelDistance(tick.player.position, terrain.exitPortalPosition), label, ex.x, ex.y - (portalImg ? 40 : 26) * zoom, hovered);
  }

  // Multi-exit portals (hubs / crossroads): one grounded ring + destination label per extra exit.
  const secondary = listSecondaryExitPortals(terrain);
  if (secondary.length > 0) {
    const col = tick.isExitUnlocked ? theme.interactableGold : theme.telegraphDanger;
    const portalImg = getPropImage(tick.isExitUnlocked ? "PROP_PORTAL_OPEN" : "PROP_PORTAL_LOCKED");
    ctx.font = CANVAS_FONTS.display(12, 600);
    ctx.textAlign = "center";
    for (const portal of secondary) {
      const ex = w2s(portal.position, cam);
      const portalId = `exit:${portal.areaId}`;
      recordPickBox(state, { kind: "portal", id: portalId }, spritePickRect(portalImg ? { img: portalImg } : null,
        portalImg ? { x: ex.x - 24 * zoom, y: ex.y - 30 * zoom, w: 48 * zoom, h: 48 * zoom } : { x: ex.x - 19 * zoom, y: ex.y - 19 * zoom, w: 38 * zoom, h: 38 * zoom }));
      const secHovered = state.hoveredPick?.kind === "portal" && state.hoveredPick.id === portalId;
      const rx = (secHovered ? 23 : 19) * zoom;
      ctx.save();
      ctx.beginPath();
      ctx.ellipse(ex.x, ex.y + 8 * zoom, rx, rx * pitch, 0, 0, Math.PI * 2);
      ctx.globalAlpha = secHovered ? 1 : 0.85;
      ctx.strokeStyle = col;
      ctx.lineWidth = secHovered ? 2.4 : 1.8;
      ctx.stroke();
      ctx.restore();
      if (portalImg) ctx.drawImage(portalImg, ex.x - 24 * zoom, ex.y - 30 * zoom, 48 * zoom, 48 * zoom);
      ctx.fillStyle = secHovered ? theme.textHighlight : col;
      const secDest = getAreaDisplayName(portal.areaId, null, lang);
      const secLabel = formatPortalLabel(secDest, tick.isExitUnlocked, lang);
      queueWorldText(ctx, state, portalId, labelDistance(tick.player.position, portal.position), secLabel, ex.x, ex.y - (portalImg ? 36 : 22) * zoom, secHovered);
    }
  }
}

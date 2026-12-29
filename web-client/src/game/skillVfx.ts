import { projectGroundRadius } from "./render/isoMath";
import type { Vec2Dto, VisualPingDto } from "../api/types";
import { getPaintedFxSheet, getVfxSheetImage, type PaintedFxCachedSheet } from "./assetLoader";
import { playImpact } from "./gameAudio";
import { getGameSettings, type GameSettings, type VfxLevel } from "./gameSettings";
import { pixelFx } from "./render/pixelFx";
import { getVfxSheetEntry } from "./render/spriteSheetRegistry";
import { DAMAGE_LIGHT_COLORS, VFX_ACCENTS, VFX_ARCANE_PALETTE, VFX_PALETTES, type VfxPalette } from "./render/themeTokens";

// Mirrors ISO_HALF_W / ISO_HALF_H in isoRenderer (kept local to avoid a circular import).
const HW = 32;
const HH = 16;
const { rx: ISO_RX, ry: ISO_RY } = projectGroundRadius(1, HW, HH);
const TAU = Math.PI * 2;

export const MAX_SHEET_DRAWS_PER_FRAME = 60;
export const MAX_AREA_SHEETS_PER_CAST = 3;
export const ISO_GROUND_SQUASH = ISO_RY / ISO_RX;
export const VORTEX_PAINTED_SQUASH = 0.68;
export const MARK_PAINTED_SQUASH = 0.6;
export const GROUND_MARK_FADE_IN_RATIO = 0.6;
export const AREA_CONTRAST_PEAK_ALPHA = 0.45;
export const COLD_AREA_CONTRAST_PEAK_ALPHA = 0.55;
export const IMPACT_OVERSHOOT_SECONDS = 0.09;
export const IMPACT_OVERSHOOT_PEAK = 1.08;
export const IMPACT_PUNCH_SECONDS = 0.08;
export const CHAOS_WAVE_HEIGHT_SCALE = 1.3;
const SOFT_EDGE_MAX_SECONDS = 0.15;
const CRIT_SCALE = 1.35;
const CRIT_FLASH_MAX_ALPHA = 0.12;
const MAX_ACTIVE_MARKS = 24;
const MAX_ACTIVE_HITS = 36;
const MAX_ACTIVE_PARTICLES = 900;

export type VfxRuntimeSettings = Pick<GameSettings, "vfxLevel" | "screenShake">;

export const DAMAGE_TYPE_FX_SHEET: Readonly<Record<string, string>> = {
  Fire: "FX_FIRE_BURST",
  Cold: "FX_FROST_NOVA",
  Lightning: "FX_LIGHTNING",
  Acid: "FX_ACID",
  Chaos: "FX_ARCANE",
  Physical: "FX_CLEAVE",
};

export const DAMAGE_TYPE_MARK_SHEET: Readonly<Record<string, string>> = {
  Fire: "MARK_FIRE",
  Cold: "MARK_FROST",
  Lightning: "MARK_LIGHTNING",
  Acid: "MARK_ACID",
  Chaos: "MARK_CHAOS",
  Physical: "MARK_FIRE",
};

/** Dark tinted under-ellipse shades drawn source-over beneath area sheets for hue saturation without white-out. */
export const DAMAGE_CONTRAST_TINTS: Readonly<Record<string, string>> = {
  Fire: "#2e0a04",
  Cold: "#04244d",
  Lightning: "#140942",
  Acid: "#072e05",
  Chaos: "#240542",
  Physical: "#211812",
};

/** Saturated damage-colour flash tints for the 80 ms impact punch (non-white). */
export const DAMAGE_PUNCH_COLORS: Readonly<Record<string, string>> = {
  Fire: "#ff7a14",
  Cold: "#38b6ff",
  Lightning: "#8b5cf6",
  Acid: "#6ce626",
  Chaos: "#a855f7",
  Physical: "#e8c36a",
};

export type PaintedFxPixelTreatment = "none" | "cold" | "haze";

/** Selects the offscreen pixel treatment for a painted FX sheet (cached once per sheet). */
export function sheetPixelTreatment(sheetId: string): PaintedFxPixelTreatment {
  if (sheetId === "FX_FROST_NOVA" || sheetId === "MARK_FROST") return "cold";
  if (sheetId === "FX_VORTEX") return "haze";
  return "none";
}

/**
 * Transforms painted FX cell pixels offscreen (once when cell cache is built, never per frame):
 * - "cold": compresses low-luminance haze (<~25%) to near zero and tints grey-white midtones to clear
 *   ice blue / cyan while keeping only the brightest tips white.
 * - "haze": compresses low-luminance haze (<~25%) to near zero while preserving bright vortex/arcane arms.
 */
export function processPaintedFxPixels(data: Uint8ClampedArray, treatment: PaintedFxPixelTreatment): void {
  if (treatment === "none") return;
  if (treatment === "cold") {
    for (let i = 0; i < data.length; i += 4) {
      const r = data[i] / 255;
      const g = data[i + 1] / 255;
      const b = data[i + 2] / 255;
      const lum = 0.2126 * r + 0.7152 * g + 0.0722 * b;
      const hu = clamp01((lum - 0.19) / 0.27);
      const hazeGain = hu * hu * (3 - 2 * hu);
      if (hazeGain <= 0) {
        data[i] = 0;
        data[i + 1] = 0;
        data[i + 2] = 0;
        continue;
      }
      const mx = r > g ? (r > b ? r : b) : (g > b ? g : b);
      const tu = clamp01((lum - 0.82) / 0.15);
      const tip = tu * tu * (3 - 2 * tu);
      const val = 0.35 * lum + 0.65 * mx;
      const nr = val * (0.09 + 0.89 * tip);
      const ng = Math.min(1, val * (0.76 + 0.24 * tip) + 0.04 * Math.pow(val, 0.7) * (1 - tip));
      const nb = Math.min(1, Math.pow(val > 1e-6 ? val : 1e-6, 0.82) * (1.06 - 0.06 * tip));
      data[i] = Math.round(clamp01(nr * hazeGain) * 255);
      data[i + 1] = Math.round(clamp01(ng * hazeGain) * 255);
      data[i + 2] = Math.round(clamp01(nb * hazeGain) * 255);
    }
    return;
  }
  for (let i = 0; i < data.length; i += 4) {
    const r = data[i] / 255;
    const g = data[i + 1] / 255;
    const b = data[i + 2] / 255;
    const lum = 0.2126 * r + 0.7152 * g + 0.0722 * b;
    const mx = r > g ? (r > b ? r : b) : (g > b ? g : b);
    const metric = lum * 0.82 + mx * 0.18;
    const hu = clamp01((metric - 0.19) / 0.26);
    const hazeGain = hu * hu * (3 - 2 * hu);
    if (hazeGain >= 0.999) continue;
    data[i] = Math.round(data[i] * hazeGain);
    data[i + 1] = Math.round(data[i + 1] * hazeGain);
    data[i + 2] = Math.round(data[i + 2] * hazeGain);
  }
}

const processedSheetCache = new WeakMap<
  PaintedFxCachedSheet,
  Partial<Record<PaintedFxPixelTreatment, PaintedFxCachedSheet>>
>();

function buildProcessedPaintedFxSheet(
  raw: PaintedFxCachedSheet,
  treatment: PaintedFxPixelTreatment,
): PaintedFxCachedSheet {
  if (typeof document === "undefined" || typeof document.createElement !== "function") return raw;
  const cells = new Array<PaintedFxCachedSheet["cells"][number]>(raw.cells.length);
  for (let i = 0; i < raw.cells.length; i++) {
    const cell = raw.cells[i];
    const cw = Math.max(1, Math.round(cell.sw));
    const ch = Math.max(1, Math.round(cell.sh));
    const canvas = document.createElement("canvas");
    canvas.width = cw;
    canvas.height = ch;
    const ctx = canvas.getContext?.("2d", { willReadFrequently: true }) ?? canvas.getContext?.("2d");
    if (
      !ctx ||
      typeof ctx.drawImage !== "function" ||
      typeof ctx.getImageData !== "function" ||
      typeof ctx.putImageData !== "function"
    ) {
      return raw;
    }
    try {
      ctx.drawImage(cell.source, cell.sx, cell.sy, cell.sw, cell.sh, 0, 0, cw, ch);
      const imgData = ctx.getImageData(0, 0, cw, ch);
      processPaintedFxPixels(imgData.data, treatment);
      ctx.putImageData(imgData, 0, 0);
      cells[i] = { source: canvas, sx: 0, sy: 0, sw: cw, sh: ch };
    } catch {
      return raw;
    }
  }
  return { entry: raw.entry, cells };
}

/**
 * Returns the loaded painted FX sheet with any one-time offscreen tinting/haze compression applied
 * and cached in a WeakMap (zero per-frame canvas work or allocations).
 */
export function getProcessedPaintedFxSheet(
  sheetId: string,
  treatmentOverride?: PaintedFxPixelTreatment,
): PaintedFxCachedSheet | null {
  const raw = getPaintedFxSheet(sheetId);
  if (!raw) return null;
  const treatment = treatmentOverride ?? sheetPixelTreatment(sheetId);
  if (treatment === "none") return raw;
  let byTreatment = processedSheetCache.get(raw);
  if (!byTreatment) {
    byTreatment = {};
    processedSheetCache.set(raw, byTreatment);
  }
  let processed = byTreatment[treatment];
  if (!processed) {
    processed = buildProcessedPaintedFxSheet(raw, treatment);
    byTreatment[treatment] = processed;
  }
  return processed;
}

export interface FrameCrossFade {
  index0: number;
  index1: number;
  weight0: number;
  weight1: number;
}

/**
 * Selects neighbouring frame indices and additive cross-fade weights for smooth 60 fps playback
 * over an N-frame painted flipbook (typically 8 frames in a 4x2 grid).
 */
export function selectPaintedFrame(progress01: number, frameCount: number, loop = false): FrameCrossFade {
  const count = Math.max(1, Math.floor(frameCount));
  if (count === 1) return { index0: 0, index1: 0, weight0: 1, weight1: 0 };
  if (loop) {
    const wrapped = ((progress01 % 1) + 1) % 1;
    const f = wrapped * count;
    const i0 = Math.floor(f) % count;
    const i1 = (i0 + 1) % count;
    const blend = f - Math.floor(f);
    return { index0: i0, index1: i1, weight0: 1 - blend, weight1: blend };
  }
  const t = Math.max(0, Math.min(1, progress01));
  const f = t * (count - 1);
  const i0 = Math.min(count - 1, Math.floor(f));
  const i1 = Math.min(count - 1, i0 + 1);
  const blend = i0 === i1 ? 0 : f - i0;
  return { index0: i0, index1: i1, weight0: 1 - blend, weight1: blend };
}

/**
 * Computes the destination pixel width for a circular ground-area painted sheet so the visible
 * painted radius matches the true isometric ground radius `projectGroundRadius(radiusMeters)`.
 */
export function paintedRadiusDrawWidth(radiusMeters: number, fillRatioX: number, scale = 1): number {
  const { rx } = projectGroundRadius(Math.max(0.25, radiusMeters), HW, HH);
  const ratio = Math.max(0.35, Math.min(1, fillRatioX));
  return ((2 * rx) / ratio) * scale;
}

/**
 * Computes the destination pixel width for a single Chaos Wave crest inside a corridor of
 * `widthMeters` so a staggered lateral row fills the true corridor width.
 */
export function paintedCorridorCrestWidth(widthMeters: number, fillRatioX: number, lanes = 3): number {
  const { rx } = projectGroundRadius(Math.max(0.5, widthMeters * 0.5), HW, HH);
  const corridorSpanPx = 2 * rx;
  const ratio = Math.max(0.35, Math.min(1, fillRatioX));
  const laneCoverage = lanes <= 1 ? 1.0 : 0.72;
  return (corridorSpanPx * laneCoverage) / ratio;
}

/** Smooth scale factor along a Chaos Wave corridor (grows from 0.8 near caster to 1.25 at full reach). */
export function chaosWaveCrestScale(progress01: number): number {
  const t = progress01 <= 0 ? 0 : progress01 >= 1 ? 1 : progress01;
  return 0.8 + 0.45 * t;
}

/** Attenuates area-sheet alpha for large radii (> 3 m) while keeping wide AoEs vivid (floor 0.88). */
export function radiusAlphaScale(radiusMeters: number): number {
  if (radiusMeters <= 3) return 1;
  return Math.max(0.88, 1 - (radiusMeters - 3) * 0.06);
}

/**
 * Alpha curve for the dark contrast under-ellipse beneath an area sheet: rises rapidly with impact,
 * holds through the main animation, and fades out completely before the ground mark cools.
 */
export function areaContrastAlpha(
  elapsedSinceImpact: number,
  impactDuration: number,
  peakAlpha = AREA_CONTRAST_PEAK_ALPHA,
): number {
  if (elapsedSinceImpact < 0 || impactDuration <= 0 || elapsedSinceImpact >= impactDuration * 0.95) return 0;
  const riseEnd = Math.min(0.06, impactDuration * 0.12);
  const fadeStart = impactDuration * GROUND_MARK_FADE_IN_RATIO;
  const fadeEnd = impactDuration * 0.95;
  let env: number;
  if (elapsedSinceImpact < riseEnd) {
    const t = elapsedSinceImpact / Math.max(1e-4, riseEnd);
    env = 0.55 + 0.45 * (1 - (1 - t) * (1 - t));
  } else if (elapsedSinceImpact <= fadeStart) {
    env = 1;
  } else {
    const t = (elapsedSinceImpact - fadeStart) / Math.max(1e-4, fadeEnd - fadeStart);
    env = Math.max(0, 1 - t);
  }
  return peakAlpha * env;
}

/** Quick scale punch at impact: overshoots to 1.08 and settles smoothly back to 1.0 within 90 ms. */
export function impactOvershootScale(elapsedSinceImpact: number): number {
  if (elapsedSinceImpact < 0 || elapsedSinceImpact >= IMPACT_OVERSHOOT_SECONDS) return 1;
  const inv = 1 - elapsedSinceImpact / IMPACT_OVERSHOOT_SECONDS;
  return 1 + (IMPACT_OVERSHOOT_PEAK - 1) * inv * inv;
}

/** Alpha curve for the 80 ms damage-colour impact punch frame (gone before 100 ms). */
export function impactPunchAlpha(elapsedSinceImpact: number, peakAlpha = 0.52): number {
  if (elapsedSinceImpact < 0 || elapsedSinceImpact >= IMPACT_PUNCH_SECONDS) return 0;
  const t = elapsedSinceImpact / IMPACT_PUNCH_SECONDS;
  return peakAlpha * Math.pow(1 - t, 1.3);
}

/** Attenuates per-target FX_HIT alpha when multiple hit bursts overlap in the same frame. */
export function hitBurstAlphaScale(activeCount: number): number {
  if (activeCount <= 1) return 1;
  return Math.max(0.32, 1 / Math.sqrt(activeCount));
}

/** True when a cast may draw another simultaneous area sheet under the active VFX level. */
export function canDrawCastAreaSheet(
  drawnForCast: number,
  vfxLevel: VfxLevel,
  maxPerCast = MAX_AREA_SHEETS_PER_CAST,
): boolean {
  const limit = vfxLevel === "low" ? 1 : maxPerCast;
  return drawnForCast < limit;
}

/** Transform steps that rotate a pre-squashed ground sheet flat on the isometric floor. */
export interface GroundPlaneTransform {
  preScaleX: number;
  preScaleY: number;
  rotation: number;
  postScaleX: number;
  postScaleY: number;
}

/**
 * Computes the ground-plane rotation transform: undo the texture's painted ellipse squash to a circle,
 * rotate in the flat ground plane, then squash onto the isometric floor so it never stands up.
 */
export function computeGroundPlaneTransform(
  rotation: number,
  paintedSquash = VORTEX_PAINTED_SQUASH,
  groundSquash = ISO_GROUND_SQUASH,
  flipX = 1,
  flipY = 1,
): GroundPlaneTransform {
  const ps = Math.max(0.2, paintedSquash);
  return {
    preScaleX: flipX,
    preScaleY: flipY / ps,
    rotation,
    postScaleX: 1,
    postScaleY: groundSquash,
  };
}

/** Applies a GroundPlaneTransform to a local anchor-relative point (exact Canvas2D transform order). */
export function applyGroundPlanePoint(lx: number, ly: number, t: GroundPlaneTransform): { x: number; y: number } {
  const sx = lx * t.preScaleX;
  const sy = ly * t.preScaleY;
  const c = Math.cos(t.rotation);
  const s = Math.sin(t.rotation);
  const rx = sx * c - sy * s;
  const ry = sx * s + sy * c;
  return { x: rx * t.postScaleX, y: ry * t.postScaleY };
}

/**
 * Aligns early FX_FIRE_BURST frames (whose painted ignition sits low in the cell) onto the hit point.
 */
export function fireBurstAnchorY(progress01: number, baseAnchorY: number): number {
  const t = progress01 <= 0 ? 0 : progress01 >= 1 ? 1 : progress01;
  const ramp = 1 - Math.min(1, t / (3 / 7));
  return baseAnchorY + (0.72 - baseAnchorY) * ramp;
}

/**
 * Computes ground-mark visibility and hot-to-dark cooling curve: hidden until 60% of impact time,
 * fades in hot, then cools into a dark ground scorch before fading out.
 */
export function groundMarkPhase(
  age: number,
  impactDuration: number,
  duration: number,
): { visible: boolean; hotAlpha: number; coolDarkAlpha: number } {
  const fadeInStart = Math.max(0, impactDuration) * GROUND_MARK_FADE_IN_RATIO;
  if (age < fadeInStart || age >= duration || duration <= fadeInStart) {
    return { visible: false, hotAlpha: 0, coolDarkAlpha: 0 };
  }
  const fadeInWindow = Math.max(0.12, impactDuration * (1 - GROUND_MARK_FADE_IN_RATIO));
  const fadeInT = Math.min(1, (age - fadeInStart) / fadeInWindow);
  const fadeIn = 1 - (1 - fadeInT) * (1 - fadeInT);
  const coolT = Math.min(1, (age - fadeInStart) / Math.max(0.25, duration - fadeInStart));
  const hotAlpha = fadeIn * Math.pow(1 - coolT, 1.55);
  const coolDarkAlpha = fadeIn * Math.sin(coolT * Math.PI) * Math.min(1, coolT * 2.2);
  return { visible: true, hotAlpha, coolDarkAlpha };
}

/** Legacy combat flipbook fallback when a painted FX sheet is unavailable. */
function drawLegacyVfxFlipbook(
  ctx: CanvasRenderingContext2D,
  clipName: string,
  x: number,
  y: number,
  sizePx: number,
  progress01: number,
  alpha = 0.9,
): boolean {
  const entry = getVfxSheetEntry("VFX_COMBAT");
  const clip = entry?.clips[clipName];
  if (!entry || !clip) return false;
  const img = getVfxSheetImage("VFX_COMBAT");
  if (!img) return false;
  const col = Math.max(0, Math.min(clip.frames - 1, Math.floor(clamp01(progress01) * clip.frames)));
  const fw = entry.frameWidth;
  const fh = entry.frameHeight;
  ctx.save();
  ctx.globalCompositeOperation = entry.blendMode === "lighter" ? "screen" : entry.blendMode;
  ctx.globalAlpha = Math.max(0, Math.min(1, alpha));
  ctx.drawImage(img, col * fw, clip.row * fh, fw, fh, x - sizePx * 0.5, y - sizePx * 0.5, sizePx, sizePx);
  ctx.restore();
  return true;
}

interface P {
  x: number;
  y: number;
}

type Pal = VfxPalette;

const PALETTES = VFX_PALETTES;
const ARCANE = VFX_ARCANE_PALETTE;
const TOXIC = VFX_ACCENTS.toxic;
const ROT = VFX_ACCENTS.rot;

/** World meters → isometric pixel space (screen = iso - iso(camera) + viewport anchor). */
export function iso(w: Vec2Dto): P {
  return { x: (w.x - w.y) * HW, y: (w.x + w.y) * HH };
}

/** Caps per-target visual effects to at most `cap` targets, falling back to the primary cast center. */
export function capImpactTargets<T>(hitTargets: readonly T[], fallback: T, cap = 6): T[] {
  return hitTargets.length > 0 ? hitTargets.slice(0, cap) : [fallback];
}

/** World-space corners of a constant-width line corridor matching SkillExecutor.SelectTargets (along in [-backTail, length]). */
export function chaosWaveCorridorCorners(
  origin: Vec2Dto,
  aim: Vec2Dto,
  lengthMeters: number,
  widthMeters: number,
  backTailMeters = 0.5,
): { a0: Vec2Dto; a1: Vec2Dto; b0: Vec2Dto; b1: Vec2Dto } {
  let dx = aim.x - origin.x;
  let dy = aim.y - origin.y;
  const len = Math.hypot(dx, dy);
  if (len > 1e-4) { dx /= len; dy /= len; } else { dx = 1; dy = 0; }
  const halfW = Math.max(0.5, widthMeters * 0.5);
  const px = -dy * halfW;
  const py = dx * halfW;
  return {
    a0: { x: origin.x - dx * backTailMeters - px, y: origin.y - dy * backTailMeters - py },
    a1: { x: origin.x - dx * backTailMeters + px, y: origin.y - dy * backTailMeters + py },
    b0: { x: origin.x + dx * lengthMeters - px, y: origin.y + dy * lengthMeters - py },
    b1: { x: origin.x + dx * lengthMeters + px, y: origin.y + dy * lengthMeters + py },
  };
}

/** World-space polygon vertices `[origin, ...arc]` of a ground cone sector matching SkillExecutor.SelectTargets. */
export function acidSpraySectorPoints(
  origin: Vec2Dto,
  aim: Vec2Dto,
  reachMeters: number,
  coneAngleDegrees: number,
  segments = 16,
): Vec2Dto[] {
  const dx = aim.x - origin.x;
  const dy = aim.y - origin.y;
  const baseAngle = Math.hypot(dx, dy) > 1e-4 ? Math.atan2(dy, dx) : 0;
  const halfAngle = (Math.max(50, coneAngleDegrees) * Math.PI) / 360;
  const pts: Vec2Dto[] = [{ x: origin.x, y: origin.y }];
  for (let i = 0; i <= segments; i++) {
    const a = baseAngle - halfAngle + (2 * halfAngle * i) / segments;
    pts.push({ x: origin.x + Math.cos(a) * reachMeters, y: origin.y + Math.sin(a) * reachMeters });
  }
  return pts;
}

const rand = (min: number, max: number) => min + Math.random() * (max - min);
const clamp01 = (v: number) => (v <= 0 ? 0 : v >= 1 ? 1 : v);
const easeOut = (t: number) => 1 - (1 - t) * (1 - t);
const lerpP = (a: P, b: P, t: number): P => ({ x: a.x + (b.x - a.x) * t, y: a.y + (b.y - a.y) * t });

function rgba(hex: string, a: number): string {
  const n = parseInt(hex.slice(1), 16);
  return `rgba(${(n >> 16) & 255},${(n >> 8) & 255},${n & 255},${a})`;
}

const glowCache = new Map<string, HTMLCanvasElement>();
let lastGlowColor = "";
let lastGlowCanvas: HTMLCanvasElement | null = null;
function glowSprite(color: string): HTMLCanvasElement {
  if (color === lastGlowColor && lastGlowCanvas) return lastGlowCanvas;
  let c = glowCache.get(color);
  if (!c) {
    c = document.createElement("canvas");
    c.width = c.height = 64;
    const g = c.getContext("2d")!;
    const grd = g.createRadialGradient(32, 32, 0, 32, 32, 32);
    grd.addColorStop(0, rgba(color, 1));
    grd.addColorStop(0.35, rgba(color, 0.55));
    grd.addColorStop(1, rgba(color, 0));
    g.fillStyle = grd;
    g.fillRect(0, 0, 64, 64);
    glowCache.set(color, c);
  }
  lastGlowColor = color;
  lastGlowCanvas = c;
  return c;
}

function drawGlowXY(ctx: CanvasRenderingContext2D, color: string, x: number, y: number, radius: number, alpha: number, additive = true) {
  if (alpha <= 0.005 || radius <= 0) return;
  ctx.globalCompositeOperation = additive ? "screen" : "source-over";
  ctx.globalAlpha = alpha >= 1 ? 1 : alpha;
  ctx.drawImage(glowSprite(color), x - radius, y - radius, radius * 2, radius * 2);
}

function drawGlow(ctx: CanvasRenderingContext2D, color: string, at: P, radius: number, alpha: number, additive = true) {
  drawGlowXY(ctx, color, at.x, at.y, radius, alpha, additive);
}

const contrastCache = new Map<string, HTMLCanvasElement>();
let lastContrastColor = "";
let lastContrastCanvas: HTMLCanvasElement | null = null;
function contrastSprite(color: string): HTMLCanvasElement {
  if (color === lastContrastColor && lastContrastCanvas) return lastContrastCanvas;
  let c = contrastCache.get(color);
  if (!c) {
    c = document.createElement("canvas");
    c.width = c.height = 64;
    const g = c.getContext("2d")!;
    const grd = g.createRadialGradient(32, 32, 0, 32, 32, 32);
    grd.addColorStop(0, rgba(color, 1));
    grd.addColorStop(0.5, rgba(color, 0.78));
    grd.addColorStop(0.82, rgba(color, 0.28));
    grd.addColorStop(1, rgba(color, 0));
    g.fillStyle = grd;
    g.fillRect(0, 0, 64, 64);
    contrastCache.set(color, c);
  }
  lastContrastColor = color;
  lastContrastCanvas = c;
  return c;
}

/** Draws one cached soft dark ellipse (source-over) strictly inside `rMeters` beneath an area sheet. */
function drawAreaContrast(
  ctx: CanvasRenderingContext2D,
  x: number,
  y: number,
  rMeters: number,
  tintColor: string,
  elapsedSinceImpact: number,
  impactDuration: number,
  peakAlpha = AREA_CONTRAST_PEAK_ALPHA,
) {
  const a = areaContrastAlpha(elapsedSinceImpact, impactDuration, peakAlpha);
  if (a <= 0.005) return;
  const { rx, ry } = projectGroundRadius(Math.max(0.25, rMeters) * 0.96, HW, HH);
  ctx.globalCompositeOperation = "source-over";
  ctx.globalAlpha = a >= 1 ? 1 : a;
  ctx.drawImage(contrastSprite(tintColor), x - rx, y - ry, rx * 2, ry * 2);
}

/** Draws a brief (80 ms) damage-colour bright frame on the ground plane at impact (not white). */
function drawImpactPunch(
  ctx: CanvasRenderingContext2D,
  x: number,
  y: number,
  rMeters: number,
  color: string,
  elapsedSinceImpact: number,
  peakAlpha = 0.52,
) {
  const a = impactPunchAlpha(elapsedSinceImpact, peakAlpha);
  if (a <= 0.005) return;
  const t = clamp01(elapsedSinceImpact / IMPACT_PUNCH_SECONDS);
  const { rx, ry } = projectGroundRadius(Math.max(0.4, rMeters) * (0.78 + 0.14 * easeOut(t)), HW, HH);
  ctx.globalCompositeOperation = "screen";
  ctx.globalAlpha = a >= 1 ? 1 : a;
  ctx.drawImage(glowSprite(color), x - rx, y - ry, rx * 2, ry * 2);
}

function isoEllipseXY(ctx: CanvasRenderingContext2D, x: number, y: number, rMeters: number) {
  ctx.beginPath();
  const { rx, ry } = projectGroundRadius(rMeters, HW, HH);
  ctx.ellipse(x, y, Math.max(0.1, rx), Math.max(0.1, ry), 0, 0, TAU);
}

function drawRingXY(ctx: CanvasRenderingContext2D, x: number, y: number, rMeters: number, color: string, width: number, alpha: number) {
  if (alpha <= 0.005) return;
  ctx.globalCompositeOperation = "screen";
  ctx.globalAlpha = alpha >= 1 ? 1 : alpha;
  ctx.strokeStyle = color;
  ctx.lineWidth = width;
  isoEllipseXY(ctx, x, y, rMeters);
  ctx.stroke();
}

function drawRing(ctx: CanvasRenderingContext2D, c: P, rMeters: number, color: string, width: number, alpha: number) {
  drawRingXY(ctx, c.x, c.y, rMeters, color, width, alpha);
}

function drawDisc(ctx: CanvasRenderingContext2D, c: P, rMeters: number, color: string, alpha: number, additive = false) {
  if (alpha <= 0.005) return;
  ctx.globalCompositeOperation = additive ? "screen" : "source-over";
  ctx.globalAlpha = alpha >= 1 ? 1 : alpha;
  ctx.fillStyle = color;
  isoEllipseXY(ctx, c.x, c.y, rMeters);
  ctx.fill();
}

/** Faint soft ground-area edge shown for at most 150 ms so the true hit area reads without polygons. */
function drawSoftEdge(ctx: CanvasRenderingContext2D, x: number, y: number, rMeters: number, color: string, elapsedSinceStart: number, maxAlpha = 0.28) {
  if (elapsedSinceStart < 0 || elapsedSinceStart > SOFT_EDGE_MAX_SECONDS) return;
  const k = 1 - elapsedSinceStart / SOFT_EDGE_MAX_SECONDS;
  drawRingXY(ctx, x, y, rMeters, color, 1.4, maxAlpha * k);
}

/** Short gather glint at the caster's weapon hand (layer a). */
function drawWeaponGather(ctx: CanvasRenderingContext2D, origin: P, center: P, pal: Pal, age: number, power: number, low: boolean) {
  if (low || age < 0 || age > 0.14) return;
  const t = age / 0.14;
  const dx = center.x - origin.x;
  const dy = center.y - origin.y;
  const len = Math.hypot(dx, dy) || 1;
  const hx = origin.x + (dx / len) * 9;
  const hy = origin.y - 22 + (dy / len) * 4;
  const pulse = Math.sin(t * Math.PI);
  drawGlowXY(ctx, pal.mid, hx, hy, (9 + 12 * (1 - t)) * power, 0.45 * pulse);
  drawGlowXY(ctx, pal.core, hx, hy, (4 + 4 * pulse) * power, 0.65 * pulse);
}

/** Wide faint halo under a thin bright core. */
function drawGlowLine(ctx: CanvasRenderingContext2D, pts: P[], pal: Pal, width: number, alpha: number) {
  if (alpha <= 0.005 || pts.length < 2) return;
  ctx.globalCompositeOperation = "screen";
  ctx.lineCap = "round";
  ctx.lineJoin = "round";
  const pass = (color: string, w: number, a: number) => {
    ctx.globalAlpha = a >= 1 ? 1 : a;
    ctx.strokeStyle = color;
    ctx.lineWidth = w;
    ctx.beginPath();
    ctx.moveTo(pts[0].x, pts[0].y);
    for (let i = 1; i < pts.length; i++) ctx.lineTo(pts[i].x, pts[i].y);
    ctx.stroke();
  };
  pass(pal.dark, width * 3.0, alpha * 0.32);
  pass(pal.mid, width * 1.55, alpha * 0.85);
  pass(pal.core, Math.max(1, width * 0.5), alpha * 0.92);
}

function jagged(from: P, to: P, segments: number, jitter: number): P[] {
  const dx = to.x - from.x;
  const dy = to.y - from.y;
  const len = Math.hypot(dx, dy) || 1;
  const nx = -dy / len;
  const ny = dx / len;
  const pts: P[] = [];
  for (let i = 0; i <= segments; i++) {
    const t = i / segments;
    const off = rand(-jitter, jitter) * Math.sin(t * Math.PI);
    pts.push({ x: from.x + dx * t + nx * off, y: from.y + dy * t + ny * off });
  }
  return pts;
}

/** Random point inside a world-space circle, already in iso pixels. */
function pointInDisc(c: P, rMeters: number): P {
  const a = rand(0, TAU);
  const d = rMeters * Math.sqrt(Math.random());
  return { x: c.x + Math.cos(a) * d * ISO_RX, y: c.y + Math.sin(a) * d * ISO_RY };
}

/** World-space direction (radians) → iso pixel unit-ish vector, so floor motion keeps its 2:1 squash. */
function isoDir(worldAngle: number): P {
  const wx = Math.cos(worldAngle);
  const wy = Math.sin(worldAngle);
  return { x: (wx - wy) * HW, y: (wx + wy) * HH };
}

interface Particle {
  x: number;
  y: number;
  vx: number;
  vy: number;
  age: number;
  life: number;
  size: number;
  sizeEnd: number;
  colors: string[];
  headColor: string;
  alpha: number;
  additive: boolean;
  gravity: number;
  drag: number;
  streak: boolean;
  tailSec: number;
}

interface EmitOptions {
  at: P;
  colors: string[];
  headColor?: string;
  speed?: [number, number];
  /** Velocity direction in iso pixels (its length is the speed when `speed` is omitted); omit for radial on the floor plane. */
  dir?: P;
  spreadRad?: number;
  flat?: boolean;
  loft?: [number, number];
  life?: [number, number];
  size?: [number, number];
  sizeEnd?: number;
  alpha?: number;
  additive?: boolean;
  gravity?: number;
  drag?: number;
  streak?: boolean;
  tailSec?: [number, number];
  jitter?: number;
}

/** Pooled cooling ground mark (layer d, 1.5-2.5s cooldown; skipped on vfxLevel === "low"). */
interface GroundMark {
  active: boolean;
  sheetId: string;
  x: number;
  y: number;
  radiusMeters: number;
  color: string;
  coreColor: string;
  darkColor: string;
  age: number;
  impactDuration: number;
  duration: number;
  rotation: number;
  alpha: number;
}

/** Pooled per-target FX_HIT burst (layer e; doubled on crits). */
interface HitBurst {
  active: boolean;
  castId: number;
  x: number;
  y: number;
  delay: number;
  age: number;
  duration: number;
  sizePx: number;
  rotation: number;
  color: string;
  coreColor: string;
  alpha: number;
}

/** Pooled brief crit flash capped strictly to <= 0.12 alpha. */
interface CritFlash {
  active: boolean;
  x: number;
  y: number;
  radiusPx: number;
  color: string;
  age: number;
  duration: number;
}

type SheetDrawResult = "drawn" | "capped" | "missing";

interface CastInfo {
  castId: number;
  skillId: string;
  damageType: string;
  pal: Pal;
  originW: Vec2Dto;
  centerW: Vec2Dto;
  origin: P;
  center: P;
  radius: number;
  rangeMeters: number;
  lineWidthMeters: number;
  coneAngleDegrees: number;
  delay: number;
  hitIds: string[];
  hitPts: P[];
  hitW: Vec2Dto[];
  crit: boolean;
  power: number;
}

abstract class Effect {
  age = 0;
  abstract readonly lifetime: number;
  constructor(protected sys: SkillVfxSystem, protected cast: CastInfo) {}
  abstract update(dt: number): void;
  draw(_ctx: CanvasRenderingContext2D): void {}
  protected get pal() {
    return this.cast.pal;
  }
  protected phase(start: number, duration: number) {
    return clamp01((this.age - start) / duration);
  }
  /**
   * Writes this effect's emissive light (world meters) into `out`; returns false when it emits none.
   */
  light(out: VfxLightSource): boolean {
    const c = this.cast;
    const delay = Math.max(0, c.delay);
    out.color = DAMAGE_LIGHT_COLORS[c.damageType] ?? DAMAGE_LIGHT_COLORS.Physical;
    if (delay > 0.02 && this.age < delay) {
      const p = clamp01(this.age / delay);
      out.x = c.originW.x + (c.centerW.x - c.originW.x) * p;
      out.y = c.originW.y + (c.centerW.y - c.originW.y) * p;
      out.radiusMeters = 2.6 * c.power;
      out.intensity = 0.7;
      return true;
    }
    const span = Math.max(0.05, this.lifetime - delay);
    const since = Math.max(0, this.age - delay);
    const k = clamp01(since / span);
    if (k >= 1) return false;
    const burstPeak = Math.max(0, 1 - since / 0.35);
    const sustain = span > 1.2 ? 0.55 * (1 - k * k) : 0.35 * (1 - k);
    const intensity = Math.min(1.2, (burstPeak * 0.9 + sustain) * c.power);
    if (intensity <= 0.01) return false;
    out.x = c.centerW.x;
    out.y = c.centerW.y;
    out.radiusMeters = (Math.max(1.5, c.radius) + 2) * (0.85 + 0.3 * burstPeak);
    out.intensity = intensity;
    return true;
  }
}

/** Emissive light sample in world meters, consumed by the dynamic lighting pass. */
export interface VfxLightSource {
  x: number;
  y: number;
  radiusMeters: number;
  color: string;
  intensity: number;
}

class Flash extends Effect {
  readonly lifetime = 0.12;
  constructor(sys: SkillVfxSystem, cast: CastInfo, private at: P, private scale: number) {
    super(sys, cast);
  }
  update() {}
  light(): boolean {
    return false;
  }
  draw(ctx: CanvasRenderingContext2D) {
    const punchColor = DAMAGE_PUNCH_COLORS[this.cast.damageType] ?? this.pal.mid;
    const punchT = this.phase(0, IMPACT_PUNCH_SECONDS);
    if (punchT < 1) {
      drawGlow(ctx, punchColor, this.at, (12 + 28 * easeOut(punchT)) * this.scale, (1 - punchT) * 0.52);
      drawGlow(ctx, this.pal.core, this.at, (5 + 11 * easeOut(punchT)) * this.scale, (1 - punchT) * 0.34);
    }
    const t = this.phase(0, 0.12);
    drawGlow(ctx, this.pal.mid, this.at, (14 + 28 * easeOut(t)) * this.scale, 0.22 * (1 - t));
  }
}

/** Flash + tapered, gravity-curved spark burst in the damage colour with short bright heads. */
function burst(sys: SkillVfxSystem, cast: CastInfo, at: P, scale: number, sparks = 14) {
  sys.add(new Flash(sys, cast, at, scale));
  const dmgColor = DAMAGE_PUNCH_COLORS[cast.damageType] ?? cast.pal.mid;
  sys.emit(Math.max(1, Math.round(sparks)), {
    at,
    colors: [dmgColor, cast.pal.mid, cast.pal.dark],
    headColor: cast.pal.core,
    speed: [85 * scale, 265 * scale],
    loft: [22 * scale, 72 * scale],
    life: [0.24, 0.48],
    size: [1.0, 1.5],
    sizeEnd: 0.35,
    tailSec: [0.028, 0.068],
    gravity: 340,
    drag: 2.5,
    jitter: 6,
    streak: true,
  });
}

class Fireball extends Effect {
  private exploded = false;
  private impactAge = 0;
  private readonly targets: P[];
  constructor(sys: SkillVfxSystem, cast: CastInfo) {
    super(sys, cast);
    this.targets = capImpactTargets(cast.hitPts, cast.center, 6);
  }
  get lifetime() {
    return this.flight + 0.9;
  }
  private get flight() {
    return Math.max(0.05, this.cast.delay);
  }
  private get r() {
    return Math.max(1.0, this.cast.radius);
  }
  private posTo(target: P, p: number): P {
    const at = lerpP(this.cast.origin, target, p);
    return { x: at.x, y: at.y - 14 - Math.sin(p * Math.PI) * 22 };
  }
  update(dt: number) {
    if (this.exploded) {
      this.impactAge += dt;
      return;
    }
    const pal = this.pal;
    const rateScale = 1 / Math.sqrt(this.targets.length);
    const p = clamp01(this.age / this.flight);
    for (const target of this.targets) {
      const at = this.posTo(target, p);
      this.sys.emit(this.sys.rate(110 * rateScale, dt), { at, colors: [pal.core, pal.mid, pal.dark], speed: [12, 48], life: [0.22, 0.42], size: [2.8, 5.5], sizeEnd: 0, gravity: -42, jitter: 5 });
      if (p < 0.85) {
        this.sys.emit(this.sys.rate(20 * rateScale, dt), { at, colors: [VFX_ACCENTS.smokeAsh], speed: [5, 16], life: [0.28, 0.46], size: [6, 11], sizeEnd: 1.2, gravity: -26, additive: false, alpha: 0.18 });
      }
    }
    if (this.age >= this.flight) {
      this.exploded = true;
      const sparks = Math.max(6, Math.round(14 / Math.sqrt(this.targets.length)));
      for (let i = 0; i < this.targets.length; i++) {
        const c = this.targets[i];
        const s = (i === 0 ? 1.15 : 0.85) * this.cast.power;
        burst(this.sys, this.cast, c, s, sparks);
      }
      this.sys.spawnGroundMark("MARK_FIRE", this.cast.center.x, this.cast.center.y, this.r, pal.mid, pal.core, 2.2, 0.56);
      this.sys.spawnHitImpacts(this.cast, this.cast.center);
      this.sys.impact(this.cast, 1);
    }
  }
  draw(ctx: CanvasRenderingContext2D) {
    const pal = this.pal;
    const pw = this.cast.power;
    drawWeaponGather(ctx, this.cast.origin, this.cast.center, pal, this.age, pw, this.sys.isLowVfx());
    if (!this.exploded) {
      const p = clamp01(this.age / this.flight);
      const pop = 1 + 0.9 * Math.max(0, 1 - this.age / 0.08);
      const pulse = 1 + 0.14 * Math.sin(this.age * 42);
      for (const target of this.targets) {
        const at = this.posTo(target, p);
        const tail = this.posTo(target, Math.max(0, p - 0.14));
        drawGlowLine(ctx, [tail, at], pal, 4.5 * pw, 0.85);
        drawGlowXY(ctx, pal.mid, at.x, at.y, 60 * pw, 0.22);
        drawGlowXY(ctx, pal.mid, at.x, at.y, 18 * pw * pop * pulse, 0.92);
        drawGlowXY(ctx, pal.core, at.x, at.y, 8 * pw * pop, 0.9);
      }
      return;
    }
    const c = this.cast.center;
    const t = clamp01(this.impactAge / 0.56);
    if (t >= 1) return;
    const hasSheet = getPaintedFxSheet("FX_FIRE_BURST") !== null;
    if (hasSheet) {
      drawAreaContrast(ctx, c.x, c.y, this.r, DAMAGE_CONTRAST_TINTS.Fire, this.impactAge, 0.56, 0.42);
      drawImpactPunch(ctx, c.x, c.y, this.r, DAMAGE_PUNCH_COLORS.Fire, this.impactAge, 0.48);
    }
    drawGlowXY(ctx, pal.mid, c.x, c.y, 84 * pw, 0.22 * radiusAlphaScale(this.r) * (1 - clamp01(this.impactAge / 0.36)));
    const tailFade = 1 - clamp01((t - 0.72) / 0.28);
    const punchScale = (this.cast.crit ? CRIT_SCALE : 1) * impactOvershootScale(this.impactAge);
    const drawn = this.sys.drawPaintedRadius(ctx, this.cast.castId, "FX_FIRE_BURST", c.x, c.y, this.r, t, 0.86 * tailFade, punchScale);
    if (drawn !== "missing") {
      drawSoftEdge(ctx, c.x, c.y, this.r * easeOut(clamp01(this.impactAge / SOFT_EDGE_MAX_SECONDS)), pal.mid, this.impactAge, 0.24);
      for (let i = 1; i < this.targets.length && i < 3; i++) {
        this.sys.drawPaintedRadius(ctx, this.cast.castId, "FX_FIRE_BURST", this.targets[i].x, this.targets[i].y, Math.max(0.85, this.r * 0.5), t, 0.68 * tailFade, impactOvershootScale(this.impactAge));
      }
      return;
    }
    // Fallback when FX_FIRE_BURST sheet is missing
    const ft = clamp01(this.impactAge / 0.32);
    if (ft < 1) {
      drawLegacyVfxFlipbook(ctx, "fire_burst", c.x, c.y - 10, 118 * pw, ft, 0.9);
      const e = easeOut(ft);
      const strokeBoost = this.cast.crit ? 1.2 : 1;
      drawRing(ctx, c, this.r * e, pal.mid, (6 - 5 * ft) * strokeBoost, 1 - ft);
      drawRing(ctx, c, this.r * 0.65 * e, pal.core, 2, 0.6 * (1 - ft));
      for (let i = 1; i < this.targets.length; i++) {
        drawRing(ctx, this.targets[i], 0.9 * e, pal.mid, 3 - 2 * ft, 0.85 * (1 - ft));
      }
    }
  }
}

class IceNova extends Effect {
  readonly lifetime = 1.1;
  private started = false;
  private get r() {
    return Math.max(1.5, this.cast.radius);
  }
  update() {
    if (this.started) return;
    this.started = true;
    const c = this.cast.center;
    const pal = this.pal;
    for (let i = 0; i < 12; i++) {
      this.sys.emit(1, { at: pointInDisc(c, this.r * 0.8), colors: [DAMAGE_PUNCH_COLORS.Cold, pal.mid], speed: [10, 34], life: [0.42, 0.76], size: [1.4, 2.6], gravity: -48 });
    }
    burst(this.sys, this.cast, c, 0.92 * this.cast.power, 14);
    this.sys.spawnGroundMark("MARK_FROST", c.x, c.y, this.r, pal.mid, pal.core, 2.3, 0.72);
    this.sys.spawnHitImpacts(this.cast, c);
    this.sys.impact(this.cast, 1);
  }
  draw(ctx: CanvasRenderingContext2D) {
    const c = this.cast.center;
    const pal = this.pal;
    const rScale = radiusAlphaScale(this.r);
    drawWeaponGather(ctx, this.cast.origin, c, pal, this.age, this.cast.power, this.sys.isLowVfx());
    const hasSheet = getPaintedFxSheet("FX_FROST_NOVA") !== null;
    if (hasSheet) {
      drawAreaContrast(ctx, c.x, c.y, this.r, DAMAGE_CONTRAST_TINTS.Cold, this.age, 0.72, COLD_AREA_CONTRAST_PEAK_ALPHA);
      drawImpactPunch(ctx, c.x, c.y, this.r, DAMAGE_PUNCH_COLORS.Cold, this.age, 0.54);
    }
    drawGlowXY(ctx, pal.mid, c.x, c.y, this.r * ISO_RX * 0.85, 0.16 * rScale * (1 - this.phase(0, 0.5)));
    const t = this.phase(0, 0.72);
    const punchScale = (this.cast.crit ? CRIT_SCALE : 1) * impactOvershootScale(this.age);
    const drawn = t < 1
      ? this.sys.drawPaintedRadius(ctx, this.cast.castId, "FX_FROST_NOVA", c.x, c.y, this.r, t, 0.90 * (1 - this.phase(0.55, 0.35)), punchScale)
      : (hasSheet ? "drawn" : "missing");
    if (drawn !== "missing") {
      drawSoftEdge(ctx, c.x, c.y, this.r * easeOut(clamp01(this.age / SOFT_EDGE_MAX_SECONDS)), pal.core, this.age, 0.24);
      return;
    }
    // Fallback when FX_FROST_NOVA sheet is missing
    const floor = 1 - this.phase(0.25, 0.85);
    drawDisc(ctx, c, this.r, pal.mid, 0.2 * floor, true);
    drawRing(ctx, c, this.r, pal.core, 1.5, 0.35 * floor);
    const ft = this.phase(0, 0.28);
    if (ft < 1) {
      drawLegacyVfxFlipbook(ctx, "frost_shatter", c.x, c.y, this.r * ISO_RX * 1.45, ft, 0.85);
      const e = easeOut(ft);
      drawRing(ctx, c, this.r * e, pal.core, 9 - 7 * ft, 1 - ft);
      drawRing(ctx, c, this.r * e * 0.82, pal.mid, 3, 0.7 * (1 - ft));
    }
  }
}

class LightningBolt extends Effect {
  private static readonly Strikes = [0, 0.3, 0.6];
  private static readonly Visible = 0.16;
  readonly lifetime = 1.1;
  private fired = 0;
  private regen = 0;
  private bolt: P[] = [];
  private branchA: P[] = [];
  private branchB: P[] = [];
  private get from(): P {
    return { x: this.cast.origin.x, y: this.cast.origin.y - 24 };
  }
  private get to(): P {
    return { x: this.cast.center.x, y: this.cast.center.y - 10 };
  }
  private reshape() {
    const len = Math.hypot(this.to.x - this.from.x, this.to.y - this.from.y);
    this.bolt = jagged(this.from, this.to, Math.max(7, Math.round(len / 16)), Math.min(28, 10 + len * 0.065));
    const f1 = this.bolt[Math.floor(this.bolt.length * rand(0.25, 0.55))];
    const f2 = this.bolt[Math.floor(this.bolt.length * rand(0.55, 0.8))];
    this.branchA = jagged(f1, { x: f1.x + rand(-56, 56), y: f1.y + rand(-18, 44) }, 4, 11);
    this.branchB = jagged(f2, { x: f2.x + rand(-48, 48), y: f2.y + rand(-12, 38) }, 3, 9);
  }
  update(dt: number) {
    const strikes = LightningBolt.Strikes;
    while (this.fired < strikes.length && this.age >= strikes[this.fired]) {
      burst(this.sys, this.cast, this.cast.center, 0.72 * this.cast.power, this.fired === 0 ? 14 : 7);
      if (this.fired === 0) {
        this.sys.spawnGroundMark("MARK_LIGHTNING", this.cast.center.x, this.cast.center.y, Math.max(1.2, this.cast.radius), "#a855f7", "#f5f3ff", 2.0, 0.55);
        this.sys.spawnHitImpacts(this.cast, this.cast.center);
      }
      this.sys.impact(this.cast, this.fired === 0 ? 1 : 0.4);
      this.fired++;
      this.reshape();
    }
    this.regen -= dt;
    if (this.regen <= 0) {
      this.regen = 0.032;
      this.reshape();
    }
  }
  private activeStrike(): number {
    for (const s of LightningBolt.Strikes) {
      if (this.age >= s && this.age < s + LightningBolt.Visible) return s;
    }
    return -1;
  }
  draw(ctx: CanvasRenderingContext2D) {
    const pal = this.pal;
    drawWeaponGather(ctx, this.cast.origin, this.cast.center, pal, this.age, this.cast.power, this.sys.isLowVfx());
    const s = this.activeStrike();
    const strikeTime = s >= 0 ? this.age - s : -1;
    // Play FX_LIGHTNING at the target across each strike burst
    const lastStrikeStart = this.age >= 0.6 ? 0.6 : this.age >= 0.3 ? 0.3 : 0;
    const strikeAge = this.age - lastStrikeStart;
    const sheetProgress = clamp01(strikeAge / 0.28);
    if (sheetProgress < 1) {
      const sheetR = Math.max(1.3, this.cast.radius);
      if (getPaintedFxSheet("FX_LIGHTNING") !== null) {
        drawAreaContrast(ctx, this.cast.center.x, this.cast.center.y, sheetR, DAMAGE_CONTRAST_TINTS.Lightning, this.age, 0.55, 0.44);
        drawImpactPunch(ctx, this.cast.center.x, this.cast.center.y, sheetR, DAMAGE_PUNCH_COLORS.Lightning, strikeAge, 0.46);
      }
      this.sys.drawPaintedRadius(
        ctx,
        this.cast.castId,
        "FX_LIGHTNING",
        this.cast.center.x,
        this.cast.center.y,
        sheetR,
        sheetProgress,
        0.88 * (1 - sheetProgress * 0.25),
        (this.cast.crit ? CRIT_SCALE : 1) * impactOvershootScale(strikeAge),
      );
    }
    if (s < 0) return;
    const baseFade = 1 - strikeTime / LightningBolt.Visible;
    // Re-strike flicker modulation
    const flicker = 0.72 + 0.28 * Math.sin(this.age * 165);
    const a = baseFade * flicker;
    const violetPal: Pal = { core: "#ffffff", mid: "#c084fc", dark: "#6d28d9" };
    // Thick white core + violet glow + dual side branches (no filled purple ellipse)
    drawGlowLine(ctx, this.bolt, violetPal, 4.2 * this.cast.power, a);
    drawGlowLine(ctx, this.branchA, violetPal, 2.0 * this.cast.power, a * 0.85);
    drawGlowLine(ctx, this.branchB, violetPal, 1.5 * this.cast.power, a * 0.7);
    drawGlowXY(ctx, "#a855f7", this.to.x, this.to.y, 72 * this.cast.power, 0.26 * a);
    drawGlowXY(ctx, "#ffffff", this.from.x, this.from.y, 12, 0.65 * a);
  }
}

class PoisonCloud extends Effect {
  private static readonly EmitDuration = 0.22;
  readonly lifetime = 0.62;
  private started = false;
  private readonly splashes: Array<{ x: number; y: number; start: number; r: number }>;
  constructor(sys: SkillVfxSystem, cast: CastInfo) {
    super(sys, cast);
    const r = Math.max(1.5, cast.radius);
    this.splashes = [{ x: cast.center.x, y: cast.center.y, start: 0, r: r * 0.9 }];
    const baseAngle = rand(0, TAU);
    for (let i = 0; i < 2; i++) {
      const a = baseAngle + i * Math.PI + rand(-0.25, 0.25);
      const dist = r * rand(0.4, 0.5);
      this.splashes.push({
        x: cast.center.x + Math.cos(a) * dist * ISO_RX,
        y: cast.center.y + Math.sin(a) * dist * ISO_RY,
        start: 0.055 + i * 0.055,
        r: r * 0.6,
      });
    }
  }
  private get r() {
    return Math.max(1.5, this.cast.radius);
  }
  update(dt: number) {
    const c = this.cast.center;
    if (!this.started) {
      this.started = true;
      this.sys.emit(16, { at: c, colors: [VFX_ACCENTS.toxicHighlight, TOXIC, ROT], speed: [this.r * ISO_RX * 1.4, this.r * ISO_RX * 2.1], flat: true, life: [0.3, 0.48], size: [3, 5.5], sizeEnd: 0.4, gravity: 180, drag: 3.5, streak: false });
      this.sys.spawnGroundMark("MARK_ACID", c.x, c.y, this.r, TOXIC, VFX_ACCENTS.toxicHighlight, 2.2, this.lifetime);
      this.sys.spawnHitImpacts(this.cast, c);
      this.sys.impact(this.cast, 1);
    }
    if (this.age >= PoisonCloud.EmitDuration) return;
    for (let i = this.sys.rate(22, dt); i > 0; i--) {
      this.sys.emit(1, { at: pointInDisc(c, this.r * 0.82), colors: [VFX_ACCENTS.toxicHighlight, TOXIC], speed: [12, 36], life: [0.24, 0.42], size: [2.2, 4.2], sizeEnd: 0.4, gravity: 90, streak: false });
    }
  }
  draw(ctx: CanvasRenderingContext2D) {
    const c = this.cast.center;
    const castScale = radiusAlphaScale(this.r);
    drawWeaponGather(ctx, this.cast.origin, c, this.pal, this.age, this.cast.power, this.sys.isLowVfx());
    if (getPaintedFxSheet("FX_ACID") !== null) {
      drawAreaContrast(ctx, c.x, c.y, this.r, DAMAGE_CONTRAST_TINTS.Acid, this.age, this.lifetime, AREA_CONTRAST_PEAK_ALPHA);
      drawImpactPunch(ctx, c.x, c.y, this.r, DAMAGE_PUNCH_COLORS.Acid, this.age, 0.54);
    }
    let anySheet = false;
    let missing = false;
    const count = this.sys.isLowVfx() ? 1 : this.splashes.length;
    for (let i = 0; i < count; i++) {
      const sp = this.splashes[i];
      if (this.age < sp.start) continue;
      const elapsed = this.age - sp.start;
      const t = clamp01(elapsed / Math.max(0.25, this.lifetime - sp.start));
      const drawR = count === 1 ? this.r : sp.r;
      const baseAlpha = i === 0 ? 0.86 : 0.68;
      const extraAtten = Math.min(1, castScale / radiusAlphaScale(drawR));
      const punchScale = (this.cast.crit ? CRIT_SCALE : 1) * impactOvershootScale(elapsed);
      const res = this.sys.drawPaintedRadius(ctx, this.cast.castId, "FX_ACID", sp.x, sp.y, drawR, t, baseAlpha * extraAtten * (1 - t * 0.25), punchScale);
      if (res === "missing") { missing = true; break; }
      anySheet = true;
    }
    if (anySheet && !missing) {
      drawSoftEdge(ctx, c.x, c.y, this.r, TOXIC, this.age, 0.22);
      drawGlowXY(ctx, TOXIC, c.x, c.y, this.r * ISO_RX * 0.75, 0.12 * castScale * (1 - this.phase(0.15, 0.45)));
      return;
    }
    // Fallback when FX_ACID is missing
    const fade = this.phase(0, 0.08) * (1 - this.phase(0.15, 0.45));
    if (fade <= 0.005) return;
    drawDisc(ctx, c, this.r, VFX_ACCENTS.toxicPool, 0.34 * fade);
    drawRing(ctx, c, this.r, ROT, 2, 0.55 * fade);
    drawGlow(ctx, TOXIC, c, this.r * ISO_RX, 0.2 * fade);
  }
}

class Emberfall extends Effect {
  private static readonly Count = 7;
  private static readonly Stagger = 0.035;
  private static readonly Height = 260;
  private static readonly Burn = 0.2;
  private shards: Array<{ at: P; start: number; landed: boolean; landAge: number }> = [];
  private get fall() {
    return Math.max(0.1, this.cast.delay);
  }
  private get r() {
    return Math.max(1.2, this.cast.radius);
  }
  private get lastLanding() {
    return (Emberfall.Count - 1) * Emberfall.Stagger + this.fall;
  }
  get lifetime() {
    return this.lastLanding + Emberfall.Burn + 0.25;
  }
  constructor(sys: SkillVfxSystem, cast: CastInfo) {
    super(sys, cast);
    for (let i = 0; i < Emberfall.Count; i++) {
      const at = i === 0 ? cast.center : pointInDisc(cast.center, Math.max(1.2, cast.radius) * 0.85);
      this.shards.push({ at, start: i * Emberfall.Stagger, landed: false, landAge: 0 });
    }
  }
  update(dt: number) {
    const pal = this.pal;
    for (let i = 0; i < this.shards.length; i++) {
      const s = this.shards[i];
      if (s.landed) {
        s.landAge += dt;
        continue;
      }
      if (this.age >= s.start && this.age < s.start + this.fall && !this.sys.isLowVfx()) {
        const p = (this.age - s.start) / this.fall;
        const k = 1 - p * p;
        const hx = s.at.x + 0.35 * Emberfall.Height * k;
        const hy = s.at.y - Emberfall.Height * k;
        if (Math.random() < dt * 28) {
          this.sys.emit(1, { at: { x: hx, y: hy }, colors: [pal.core, pal.mid, pal.dark], speed: [8, 26], life: [0.16, 0.3], size: [2, 4], sizeEnd: 0, gravity: -30 });
        }
      }
      if (this.age < s.start + this.fall) continue;
      s.landed = true;
      burst(this.sys, this.cast, s.at, (i === 0 ? 1.05 : 0.65) * this.cast.power, i === 0 ? 14 : 4);
      if (i === 0) {
        this.sys.spawnGroundMark("MARK_FIRE", this.cast.center.x, this.cast.center.y, this.r, pal.mid, pal.core, 2.3, 0.45);
        this.sys.spawnHitImpacts(this.cast, this.cast.center);
      }
      this.sys.impact(this.cast, i === 0 ? 1 : 0.3);
    }
    if (this.age < this.fall || this.age > this.lastLanding + Emberfall.Burn) return;
    for (let i = this.sys.rate(26, dt); i > 0; i--) {
      this.sys.emit(1, { at: pointInDisc(this.cast.center, this.r * 0.8), colors: [pal.core, pal.mid, pal.dark], speed: [8, 26], life: [0.22, 0.38], size: [2, 4], gravity: -90 });
    }
  }
  draw(ctx: CanvasRenderingContext2D) {
    const pal = this.pal;
    const c = this.cast.center;
    drawWeaponGather(ctx, this.cast.origin, c, pal, this.age, this.cast.power, this.sys.isLowVfx());

    let anyPainted = false;
    let missingSheet = false;
    const castScale = radiusAlphaScale(this.r);
    // Prioritize primary center shard plus the 2 freshest active shards (<= 3 simultaneous area sheets)
    const primary = this.shards[0];
    if (primary.landed && getPaintedFxSheet("FX_FIRE_BURST") !== null) {
      drawAreaContrast(ctx, c.x, c.y, this.r, DAMAGE_CONTRAST_TINTS.Fire, primary.landAge, 0.5, 0.42);
      drawImpactPunch(ctx, c.x, c.y, this.r, DAMAGE_PUNCH_COLORS.Fire, primary.landAge, 0.48);
    }
    if (primary.landed) {
      const t = clamp01(primary.landAge / 0.42);
      if (t < 1) {
        const res = this.sys.drawPaintedRadius(ctx, this.cast.castId, "FX_FIRE_BURST", primary.at.x, primary.at.y, this.r * 0.85, t, 0.84 * (1 - t * 0.2), (this.cast.crit ? CRIT_SCALE : 1) * impactOvershootScale(primary.landAge));
        if (res === "missing") missingSheet = true;
        else anyPainted = true;
      }
    }
    if (!missingSheet) {
      for (let i = this.shards.length - 1; i >= 1; i--) {
        const s = this.shards[i];
        if (!s.landed) continue;
        const t = clamp01(s.landAge / 0.42);
        if (t >= 1) continue;
        const burstR = Math.max(0.75, this.r * 0.5);
        const extraAtten = Math.min(1, castScale / radiusAlphaScale(burstR));
        const res = this.sys.drawPaintedRadius(ctx, this.cast.castId, "FX_FIRE_BURST", s.at.x, s.at.y, burstR, t, 0.66 * extraAtten * (1 - t * 0.2), (this.cast.crit ? CRIT_SCALE : 1) * impactOvershootScale(s.landAge));
        if (res === "missing") { missingSheet = true; break; }
        anyPainted = true;
      }
    }

    if (anyPainted && !missingSheet) {
      drawSoftEdge(ctx, c.x, c.y, this.r, pal.mid, this.age - this.fall, 0.22);
      drawGlowXY(ctx, pal.mid, c.x, c.y, this.r * ISO_RX * 0.8, 0.16 * castScale * this.phase(this.fall, 0.08) * (1 - this.phase(this.fall + 0.15, 0.45)));
    } else if (missingSheet) {
      const burn = this.phase(this.fall, 0.08) * (1 - this.phase(this.fall + 0.15, 0.45));
      if (burn > 0.005) {
        drawDisc(ctx, c, this.r, pal.dark, 0.28 * burn);
        drawRing(ctx, c, this.r, pal.mid, 2, 0.5 * burn);
        drawGlow(ctx, pal.mid, c, this.r * ISO_RX, 0.25 * burn);
      }
    }

    // Falling meteors with bright glowing trails
    const H = Emberfall.Height;
    const sx = 0.35 * H;
    const sy = -H;
    const slantLen = Math.hypot(sx, sy);
    const ux = sx / slantLen;
    const uy = sy / slantLen;
    for (const s of this.shards) {
      if (s.landed || this.age < s.start) continue;
      const p = (this.age - s.start) / this.fall;
      const k = 1 - p * p;
      const head = { x: s.at.x + sx * k, y: s.at.y + sy * k };
      const tail = { x: head.x + ux * 54, y: head.y + uy * 54 };
      drawGlowLine(ctx, [tail, head], pal, 4.4 * this.cast.power, 1);
      drawGlowXY(ctx, pal.mid, head.x, head.y, 18 * this.cast.power, 0.65);
      drawGlowXY(ctx, pal.core, head.x, head.y, 9 * this.cast.power, 1);
      drawSoftEdge(ctx, s.at.x, s.at.y, 0.35 + 0.25 * p, pal.mid, (1 - p) * SOFT_EDGE_MAX_SECONDS, 0.24);
    }
  }
}

class ArcaneLash extends Effect {
  readonly lifetime = 0.6;
  private hit = false;
  private side = Math.random() < 0.5 ? -1 : 1;
  private readonly targets: P[];
  constructor(sys: SkillVfxSystem, cast: CastInfo) {
    super(sys, cast);
    this.targets = capImpactTargets(cast.hitPts, cast.center, 6);
  }
  protected get pal() {
    return ARCANE;
  }
  private get r() {
    return Math.max(1.0, this.cast.radius);
  }
  private curveTo(target: P, upTo: number, sideSign: number): P[] {
    const a = { x: this.cast.origin.x, y: this.cast.origin.y - 20 };
    const b = { x: target.x, y: target.y - 10 };
    const dx = b.x - a.x;
    const dy = b.y - a.y;
    const len = Math.hypot(dx, dy) || 1;
    const ctrl = { x: (a.x + b.x) / 2 + (-dy / len) * len * 0.35 * sideSign, y: (a.y + b.y) / 2 + (dx / len) * len * 0.35 * sideSign - 20 };
    const pts: P[] = [];
    const n = 16;
    for (let i = 0; i <= n * upTo; i++) {
      const t = i / n;
      const u = 1 - t;
      pts.push({
        x: u * u * a.x + 2 * u * t * ctrl.x + t * t * b.x + rand(-2.2, 2.2),
        y: u * u * a.y + 2 * u * t * ctrl.y + t * t * b.y + rand(-2.2, 2.2),
      });
    }
    return pts;
  }
  update() {
    if (this.hit || this.age < 0.06) return;
    this.hit = true;
    const sparks = Math.max(6, Math.round(14 / Math.sqrt(this.targets.length)));
    for (let i = 0; i < this.targets.length; i++) {
      burst(this.sys, { ...this.cast, pal: ARCANE }, this.targets[i], (i === 0 ? 1.0 : 0.78) * this.cast.power, sparks);
    }
    this.sys.spawnGroundMark("MARK_CHAOS", this.cast.center.x, this.cast.center.y, this.r, ARCANE.mid, ARCANE.core, 1.8, 0.5);
    this.sys.spawnHitImpacts(this.cast, this.cast.center);
    this.sys.impact(this.cast, 1);
  }
  draw(ctx: CanvasRenderingContext2D) {
    drawWeaponGather(ctx, this.cast.origin, this.cast.center, ARCANE, this.age, this.cast.power, this.sys.isLowVfx());
    const sweep = easeOut(this.phase(0, 0.08));
    const fade = 1 - this.phase(0.14, 0.36);
    const impactElapsed = this.age - 0.04;
    if (getPaintedFxSheet("FX_ARCANE") !== null) {
      drawAreaContrast(ctx, this.cast.center.x, this.cast.center.y, this.r, DAMAGE_CONTRAST_TINTS.Chaos, this.age, 0.54, AREA_CONTRAST_PEAK_ALPHA);
      drawImpactPunch(ctx, this.cast.center.x, this.cast.center.y, this.r, DAMAGE_PUNCH_COLORS.Chaos, impactElapsed, 0.54);
    }
    const t = this.phase(0.04, 0.5);
    const punchScale = (this.cast.crit ? CRIT_SCALE : 1) * impactOvershootScale(impactElapsed);
    const drawn = this.sys.drawPaintedRadius(ctx, this.cast.castId, "FX_ARCANE", this.cast.center.x, this.cast.center.y, this.r, t, 0.92 * (1 - t * 0.2), punchScale);
    if (drawn !== "missing") {
      drawSoftEdge(ctx, this.cast.center.x, this.cast.center.y, this.r, ARCANE.mid, this.age, 0.22);
    } else if (fade > 0.005) {
      // Fallback when FX_ARCANE sheet is missing
      drawDisc(ctx, this.cast.center, this.r, ARCANE.dark, 0.14 * fade);
      drawRing(ctx, this.cast.center, this.r, ARCANE.mid, 1.5, 0.45 * fade);
    }
    if (fade <= 0.005) return;
    for (let i = 0; i < this.targets.length; i++) {
      const sideSign = (i % 2 === 0 ? 1 : -1) * this.side;
      const pts = this.curveTo(this.targets[i], sweep, sideSign);
      drawGlowLine(ctx, pts, ARCANE, (i === 0 ? 4.2 : 3.0) * this.cast.power, fade);
      if (pts.length) drawGlow(ctx, ARCANE.core, pts[pts.length - 1], 10, 0.65 * fade);
    }
  }
}

class ColdSnap extends Effect {
  readonly lifetime = 1.1;
  private static readonly Shatter = 0.45;
  private spikes: Array<{ base: P; h: number; w: number; lean: number }> = [];
  private shattered = false;
  constructor(sys: SkillVfxSystem, cast: CastInfo) {
    super(sys, cast);
    for (let i = 0; i < 7; i++) {
      const base = i === 0 ? cast.center : pointInDisc(cast.center, 0.7);
      this.spikes.push({ base, h: i === 0 ? 80 : rand(38, 66), w: rand(8, 13), lean: rand(-0.35, 0.35) });
    }
    this.spikes.sort((a, b) => a.base.y - b.base.y);
    burst(sys, cast, cast.center, 0.72 * cast.power, 12);
    sys.spawnGroundMark("MARK_FROST", cast.center.x, cast.center.y, Math.max(1.2, cast.radius), cast.pal.mid, cast.pal.core, 2.2, 0.7);
    sys.spawnHitImpacts(cast, cast.center);
    sys.impact(cast, 1);
  }
  private get r() {
    return Math.max(1.25, this.cast.radius);
  }
  update() {
    if (this.shattered || this.age < ColdSnap.Shatter) return;
    this.shattered = true;
    const pal = this.pal;
    for (const s of this.spikes) {
      this.sys.emit(2, {
        at: { x: s.base.x, y: s.base.y - s.h * 0.45 },
        colors: [DAMAGE_PUNCH_COLORS.Cold, pal.mid, pal.dark],
        headColor: pal.core,
        speed: [75, 215],
        loft: [20, 60],
        life: [0.28, 0.5],
        size: [1.0, 1.5],
        sizeEnd: 0.35,
        tailSec: [0.028, 0.065],
        gravity: 380,
        drag: 1.8,
        streak: true,
        jitter: s.h * 0.25,
      });
    }
    this.sys.impact(this.cast, 0.35);
  }
  draw(ctx: CanvasRenderingContext2D) {
    const pal = this.pal;
    const c = this.cast.center;
    drawWeaponGather(ctx, this.cast.origin, c, pal, this.age, this.cast.power, this.sys.isLowVfx());
    if (getPaintedFxSheet("FX_FROST_NOVA") !== null) {
      drawAreaContrast(ctx, c.x, c.y, this.r, DAMAGE_CONTRAST_TINTS.Cold, this.age, 0.85, COLD_AREA_CONTRAST_PEAK_ALPHA);
      drawImpactPunch(ctx, c.x, c.y, this.r, DAMAGE_PUNCH_COLORS.Cold, this.age, 0.54);
    }
    // Replace triangle spikes with painted FX_FROST_NOVA (hold peak spike frames 2..4 then shatter into 5..7)
    const prog = this.age < ColdSnap.Shatter
      ? clamp01(this.age / ColdSnap.Shatter) * 0.52
      : 0.52 + clamp01((this.age - ColdSnap.Shatter) / (this.lifetime - ColdSnap.Shatter)) * 0.48;
    const punchScale = (this.cast.crit ? CRIT_SCALE : 1) * impactOvershootScale(this.age);
    const drawn = this.sys.drawPaintedRadius(ctx, this.cast.castId, "FX_FROST_NOVA", c.x, c.y, this.r, prog, 0.90 * (1 - this.phase(0.75, 0.35)), punchScale);
    if (drawn !== "missing") {
      drawSoftEdge(ctx, c.x, c.y, this.r, pal.core, this.age, 0.22);
      drawGlowXY(ctx, pal.mid, c.x, c.y - 18, 60 * this.cast.power, 0.16 * radiusAlphaScale(this.r) * (1 - this.phase(0.45, 0.55)));
      return;
    }
    // Fallback triangle spikes when FX_FROST_NOVA is missing
    drawDisc(ctx, c, 1.0, pal.mid, 0.22 * (1 - this.phase(0.5, 0.6)), true);
    if (this.shattered) return;
    const grow = easeOut(this.phase(0, 0.1));
    ctx.globalCompositeOperation = "source-over";
    for (const s of this.spikes) {
      const h = s.h * grow * this.cast.power;
      const tip = { x: s.base.x + s.lean * h, y: s.base.y - h };
      const grd = ctx.createLinearGradient(s.base.x, s.base.y, tip.x, tip.y);
      grd.addColorStop(0, rgba(pal.dark, 0.9));
      grd.addColorStop(0.6, rgba(pal.mid, 0.95));
      grd.addColorStop(1, rgba(pal.core, 1));
      ctx.globalAlpha = 1;
      ctx.fillStyle = grd;
      ctx.beginPath();
      ctx.moveTo(s.base.x - s.w, s.base.y);
      ctx.lineTo(tip.x, tip.y);
      ctx.lineTo(s.base.x + s.w, s.base.y);
      ctx.lineTo(s.base.x, s.base.y + s.w * 0.35);
      ctx.closePath();
      ctx.fill();
      ctx.strokeStyle = rgba(pal.core, 0.8);
      ctx.lineWidth = 1;
      ctx.stroke();
    }
    drawGlow(ctx, pal.mid, { x: c.x, y: c.y - 30 }, 90, 0.35);
  }
}

class AcidSpray extends Effect {
  private static readonly FallbackReach = 6.5;
  private static readonly FallbackAngleDeg = 60;
  readonly lifetime = 1.9;
  private hit = false;
  private readonly sectorIso: P[];
  private readonly coneSplashes: Array<{ x: number; y: number; start: number; r: number }>;
  private readonly coneMid: P;
  constructor(sys: SkillVfxSystem, cast: CastInfo) {
    super(sys, cast);
    this.sectorIso = acidSpraySectorPoints(cast.originW, cast.centerW, this.reach, this.coneDeg, 16).map(iso);
    // Precompute 3 staggered FX_ACID splash sites filling the cone area (<= 3 simultaneous area sheets)
    const baseAngle = this.worldAngle;
    const ha = this.halfAngle;
    const reach = this.reach;
    this.coneMid = iso({
      x: cast.originW.x + Math.cos(baseAngle) * reach * 0.62,
      y: cast.originW.y + Math.sin(baseAngle) * reach * 0.62,
    });
    const specs: Array<[number, number, number, number]> = [
      [0.38, 0.0, 0.0, 1.0],
      [0.78, -0.52, 0.07, 1.3],
      [0.78, 0.52, 0.11, 1.3],
    ];
    this.coneSplashes = specs.map(([frac, angFrac, start, r]) => {
      const a = baseAngle + angFrac * ha;
      const w: Vec2Dto = {
        x: cast.originW.x + Math.cos(a) * reach * frac,
        y: cast.originW.y + Math.sin(a) * reach * frac,
      };
      const pt = iso(w);
      return { x: pt.x, y: pt.y, start, r: Math.max(0.95, r * (reach / 6.5)) };
    });
  }
  private get reach() {
    return this.cast.rangeMeters > 0 ? this.cast.rangeMeters : AcidSpray.FallbackReach;
  }
  private get coneDeg() {
    return this.cast.coneAngleDegrees > 0 ? this.cast.coneAngleDegrees : AcidSpray.FallbackAngleDeg;
  }
  private get halfAngle() {
    return (Math.max(50, this.coneDeg) * Math.PI) / 360;
  }
  private get worldAngle() {
    const d = { x: this.cast.centerW.x - this.cast.originW.x, y: this.cast.centerW.y - this.cast.originW.y };
    return Math.hypot(d.x, d.y) > 1e-4 ? Math.atan2(d.y, d.x) : 0;
  }
  private velocity(scale: number): P {
    const d = isoDir(this.worldAngle + rand(-this.halfAngle, this.halfAngle));
    return { x: d.x * scale, y: d.y * scale };
  }
  update(dt: number) {
    const pal = this.pal;
    const start = { x: this.cast.origin.x, y: this.cast.origin.y - 10 };
    const dropletBase = (this.reach * 3.8) / (1 - Math.exp(-3.8 * 0.5));
    const mistBase = (this.reach * 2.8) / (1 - Math.exp(-2.8 * 0.62));
    if (this.age < 0.25) {
      // Real rounded acid droplets (no straight green lines)
      for (let i = this.sys.rate(150, dt); i > 0; i--) {
        const dir = this.velocity(dropletBase * rand(0.65, 1.02));
        this.sys.emit(1, { at: start, colors: [VFX_ACCENTS.toxicHighlight, pal.mid, pal.dark], dir, spreadRad: 0.08, life: [0.38, 0.54], size: [2.2, 4.4], sizeEnd: 0.45, drag: 3.8, gravity: 115, streak: false });
      }
      for (let i = this.sys.rate(26, dt); i > 0; i--) {
        const dir = this.velocity(mistBase * rand(0.5, 0.95));
        this.sys.emit(1, { at: start, colors: [TOXIC, VFX_ACCENTS.acidMist], dir, spreadRad: 0.1, life: [0.5, 0.75], size: [12, 20], sizeEnd: 1.5, drag: 2.8, additive: false, alpha: 0.26 });
      }
    }
    if (!this.hit && this.age >= Math.max(0.05, this.cast.delay)) {
      this.hit = true;
      for (const at of this.cast.hitPts) {
        this.sys.emit(9, { at, colors: [VFX_ACCENTS.toxicHighlight, pal.mid], speed: [36, 110], life: [0.28, 0.46], size: [2.2, 4], gravity: 240, streak: false });
      }
      const midW: Vec2Dto = {
        x: this.cast.originW.x + Math.cos(this.worldAngle) * this.reach * 0.62,
        y: this.cast.originW.y + Math.sin(this.worldAngle) * this.reach * 0.62,
      };
      const mid = iso(midW);
      this.sys.spawnGroundMark("MARK_ACID", mid.x, mid.y, Math.max(1.6, this.reach * 0.38), TOXIC, VFX_ACCENTS.toxicHighlight, 2.1, 0.65);
      this.sys.spawnHitImpacts(this.cast, this.cast.center);
      this.sys.impact(this.cast, 1);
    }
  }
  draw(ctx: CanvasRenderingContext2D) {
    drawWeaponGather(ctx, this.cast.origin, this.cast.center, this.pal, this.age, this.cast.power, this.sys.isLowVfx());
    let anyPainted = false;
    let missingSheet = false;
    const coneScale = radiusAlphaScale(this.reach * 0.5);
    const coneR = Math.max(1.4, this.reach * 0.4);
    if (getPaintedFxSheet("FX_ACID") !== null) {
      drawAreaContrast(ctx, this.coneMid.x, this.coneMid.y, coneR, DAMAGE_CONTRAST_TINTS.Acid, this.age, 0.72, AREA_CONTRAST_PEAK_ALPHA);
      drawImpactPunch(ctx, this.coneMid.x, this.coneMid.y, coneR, DAMAGE_PUNCH_COLORS.Acid, this.age, 0.50);
    }
    const count = this.sys.isLowVfx() ? 1 : this.coneSplashes.length;
    for (let i = 0; i < count; i++) {
      const sp = count === 1 ? this.coneSplashes[0] : this.coneSplashes[i];
      const spStart = count === 1 ? 0 : sp.start;
      if (this.age < spStart) continue;
      const elapsed = this.age - spStart;
      const t = clamp01(elapsed / 0.8);
      if (t >= 1) { anyPainted = true; continue; }
      const drawR = count === 1 ? this.reach * 0.45 : sp.r;
      const extraAtten = Math.min(1, coneScale / radiusAlphaScale(drawR));
      const punchScale = (this.cast.crit ? CRIT_SCALE : 1) * impactOvershootScale(elapsed);
      const res = this.sys.drawPaintedRadius(ctx, this.cast.castId, "FX_ACID", sp.x, sp.y, drawR, t, 0.84 * extraAtten * (1 - t * 0.25), punchScale);
      if (res === "missing") { missingSheet = true; break; }
      anyPainted = true;
    }

    if (anyPainted && !missingSheet) {
      // Faint soft cone outline for at most 150ms (no filled polygon)
      if (this.age <= SOFT_EDGE_MAX_SECONDS && this.sectorIso.length >= 3) {
        const k = 1 - this.age / SOFT_EDGE_MAX_SECONDS;
        ctx.globalCompositeOperation = "screen";
        ctx.globalAlpha = 0.24 * k;
        ctx.strokeStyle = this.pal.mid;
        ctx.lineWidth = 1.4;
        ctx.beginPath();
        ctx.moveTo(this.sectorIso[0].x, this.sectorIso[0].y);
        for (let i = 1; i < this.sectorIso.length; i++) ctx.lineTo(this.sectorIso[i].x, this.sectorIso[i].y);
        ctx.closePath();
        ctx.stroke();
      }
      return;
    }

    // Fallback when FX_ACID sheet is missing
    const sectorFade = this.phase(0, 0.08) * (1 - this.phase(0.25, 0.45));
    if (sectorFade > 0.005 && this.sectorIso.length >= 3) {
      ctx.globalCompositeOperation = "source-over";
      ctx.beginPath();
      ctx.moveTo(this.sectorIso[0].x, this.sectorIso[0].y);
      for (let i = 1; i < this.sectorIso.length; i++) ctx.lineTo(this.sectorIso[i].x, this.sectorIso[i].y);
      ctx.closePath();
      ctx.globalAlpha = 0.14 * sectorFade;
      ctx.fillStyle = VFX_ACCENTS.acidPuddle;
      ctx.fill();
      ctx.globalAlpha = 0.42 * sectorFade;
      ctx.strokeStyle = this.pal.mid;
      ctx.lineWidth = 1.5;
      ctx.stroke();
    }
    if (!this.hit) return;
    const fade = 1 - this.phase(this.cast.delay + 0.3, 1.3);
    for (const at of this.cast.hitPts) {
      drawDisc(ctx, at, 0.55, VFX_ACCENTS.acidPuddle, 0.55 * fade);
      drawDisc(ctx, { x: at.x + 6, y: at.y + 2 }, 0.3, this.pal.mid, 0.35 * fade, true);
    }
  }
}

class ChaosWave extends Effect {
  private static readonly Travel = 0.38;
  private static readonly FallbackWidth = 2.0;
  readonly lifetime = 1.0;
  private hit = false;
  private marksPlaced = 0;
  private readonly dx: number;
  private readonly dy: number;
  private readonly px: number;
  private readonly py: number;
  private readonly dirIso: P;
  private readonly flipX: number;
  private readonly laneOffsets: readonly number[] = [-0.44, 0, 0.44];
  constructor(sys: SkillVfxSystem, cast: CastInfo) {
    super(sys, cast);
    const o = cast.originW;
    let dx = cast.centerW.x - o.x;
    let dy = cast.centerW.y - o.y;
    const len = Math.hypot(dx, dy);
    if (len > 1e-4) { dx /= len; dy /= len; } else { dx = 1; dy = 0; }
    this.dx = dx;
    this.dy = dy;
    const hw = this.halfWidth;
    this.px = -dy * hw;
    this.py = dx * hw;
    this.dirIso = iso({ x: dx, y: dy });
    this.flipX = this.dirIso.x < 0 ? -1 : 1;
  }
  private get width() {
    return this.cast.lineWidthMeters > 0 ? this.cast.lineWidthMeters : ChaosWave.FallbackWidth;
  }
  private get halfWidth() {
    return Math.max(0.5, this.width * 0.5);
  }
  private get length() {
    return this.cast.rangeMeters > 0 ? this.cast.rangeMeters : Math.max(3, this.cast.radius);
  }
  private atPoint(d: number, side: number): P {
    const o = this.cast.originW;
    return iso({ x: o.x + this.dx * d + this.px * side, y: o.y + this.dy * d + this.py * side });
  }
  update(dt: number) {
    const pal = this.pal;
    const dist = this.length * easeOut(this.phase(0, ChaosWave.Travel));
    if (this.age < ChaosWave.Travel + 0.06) {
      for (let i = this.sys.rate(140, dt); i > 0; i--) {
        const at = this.atPoint(dist, rand(-1, 1));
        this.sys.emit(1, { at, colors: [pal.core, pal.mid, pal.dark], speed: [22, 68], dir: this.dirIso, spreadRad: 0.75, life: [0.28, 0.5], size: [2, 3.8], sizeEnd: 0.2, gravity: -55 });
      }
    }
    // Leave overlapping cooling MARK_CHAOS wake along the corridor as the rolling wave passes
    const desiredMarks = dist >= this.length * 0.74 ? 3 : dist >= this.length * 0.48 ? 2 : dist >= this.length * 0.22 ? 1 : 0;
    while (this.marksPlaced < desiredMarks) {
      const frac = 0.25 + this.marksPlaced * 0.25;
      const pt = this.atPoint(this.length * frac, 0);
      const wakeScale = 0.9 + this.marksPlaced * 0.14;
      this.sys.spawnGroundMark("MARK_CHAOS", pt.x, pt.y, Math.max(1.1, this.halfWidth * 1.2 * wakeScale), pal.mid, pal.core, 2.0, 0.45);
      this.marksPlaced++;
    }
    if (!this.hit && this.age >= this.cast.delay) {
      this.hit = true;
      this.sys.spawnHitImpacts(this.cast, this.cast.center);
      this.sys.impact(this.cast, 1);
    }
  }
  draw(ctx: CanvasRenderingContext2D) {
    const pal = this.pal;
    const dist = this.length * easeOut(this.phase(0, ChaosWave.Travel));
    drawWeaponGather(ctx, this.cast.origin, this.cast.center, pal, this.age, this.cast.power, this.sys.isLowVfx());

    const low = this.sys.isLowVfx();
    const lanes = low ? 1 : this.laneOffsets.length;
    let anyPainted = false;
    let missingSheet = false;

    const frameProg = clamp01(this.age / 0.64);
    if (frameProg < 1) {
      if (getPaintedFxSheet("FX_CHAOS_WAVE") !== null) {
        const front = this.atPoint(dist, 0);
        const frontR = Math.max(0.9, this.halfWidth * 1.1);
        drawAreaContrast(ctx, front.x, front.y, frontR, DAMAGE_CONTRAST_TINTS.Chaos, this.age, 0.55, 0.42);
        drawImpactPunch(ctx, front.x, front.y, frontR, DAMAGE_PUNCH_COLORS.Chaos, this.age, 0.46);
      }
      for (let li = 0; li < lanes; li++) {
        const side = lanes === 1 ? 0 : this.laneOffsets[li];
        const stagger = Math.abs(side) * 0.035;
        const crestAge = Math.max(0, this.age - stagger);
        const travelU = easeOut(clamp01(crestAge / ChaosWave.Travel));
        const localProg = clamp01(crestAge / 0.6);
        const bow = side === 0 ? 0.28 : -0.22;
        const crestDist = Math.max(0, this.length * travelU + bow);
        const pt = this.atPoint(crestDist, side);
        const crestScale = chaosWaveCrestScale(travelU) * (this.cast.crit ? CRIT_SCALE : 1) * impactOvershootScale(crestAge);
        const res = this.sys.drawPaintedCorridorCrest(
          ctx,
          this.cast.castId,
          "FX_CHAOS_WAVE",
          pt.x,
          pt.y,
          this.width,
          lanes,
          localProg,
          0.90 * (1 - localProg * 0.2),
          this.flipX,
          crestScale,
        );
        if (res === "missing") { missingSheet = true; break; }
        anyPainted = true;
      }
    } else if (getPaintedFxSheet("FX_CHAOS_WAVE")) {
      anyPainted = true;
    }

    if (anyPainted && !missingSheet) {
      // Faint soft corridor edge for at most 150 ms (no flat purple filled rectangle)
      if (this.age <= SOFT_EDGE_MAX_SECONDS) {
        const k = 1 - this.age / SOFT_EDGE_MAX_SECONDS;
        const corners = chaosWaveCorridorCorners(this.cast.originW, this.cast.centerW, this.length, this.width, 0.5);
        const a0 = iso(corners.a0);
        const a1 = iso(corners.a1);
        const b0 = iso(corners.b0);
        const b1 = iso(corners.b1);
        ctx.globalCompositeOperation = "screen";
        ctx.globalAlpha = 0.22 * k;
        ctx.strokeStyle = pal.mid;
        ctx.lineWidth = 1.3;
        ctx.beginPath();
        ctx.moveTo(a0.x, a0.y);
        ctx.lineTo(b0.x, b0.y);
        ctx.lineTo(b1.x, b1.y);
        ctx.lineTo(a1.x, a1.y);
        ctx.closePath();
        ctx.stroke();
      }
      const front = this.atPoint(dist, 0);
      drawGlowXY(ctx, pal.mid, front.x, front.y, 58 * this.cast.power, 0.2 * (1 - this.phase(ChaosWave.Travel, 0.2)));
      return;
    }

    // Fallback when FX_CHAOS_WAVE sheet is missing
    const fade = 1 - this.phase(0.3, 0.6);
    const corners = chaosWaveCorridorCorners(this.cast.originW, this.cast.centerW, dist, this.width, 0.5);
    const a0 = iso(corners.a0);
    const a1 = iso(corners.a1);
    const b0 = iso(corners.b0);
    const b1 = iso(corners.b1);
    ctx.globalCompositeOperation = "source-over";
    ctx.globalAlpha = 0.42 * fade;
    ctx.fillStyle = pal.dark;
    ctx.beginPath();
    ctx.moveTo(a0.x, a0.y);
    ctx.lineTo(b0.x, b0.y);
    ctx.lineTo(b1.x, b1.y);
    ctx.lineTo(a1.x, a1.y);
    ctx.closePath();
    ctx.fill();
    drawGlowLine(ctx, [a0, b0], pal, 1.4, 0.72 * fade);
    drawGlowLine(ctx, [a1, b1], pal, 1.4, 0.72 * fade);
  }
}

class EnergyVortex extends Effect {
  private static readonly Implode = 0.6;
  readonly lifetime = 1.5;
  private imploded = false;
  protected get pal() {
    return ARCANE;
  }
  private get r() {
    return Math.max(1.2, this.cast.radius);
  }
  update(dt: number) {
    const c = this.cast.center;
    if (this.age < EnergyVortex.Implode) {
      for (let i = this.sys.rate(36, dt); i > 0; i--) {
        const a = rand(0, TAU);
        const at = { x: c.x + Math.cos(a) * this.r * ISO_RX, y: c.y + Math.sin(a) * this.r * ISO_RY };
        const inward = { x: c.x - at.x, y: c.y - at.y };
        const swirl = { x: -inward.y * 2, y: inward.x * 0.5 };
        this.sys.emit(1, {
          at,
          colors: [DAMAGE_PUNCH_COLORS.Chaos, ARCANE.mid, ARCANE.dark],
          headColor: ARCANE.core,
          dir: { x: inward.x * 2.2 + swirl.x, y: inward.y * 2.2 + swirl.y },
          spreadRad: 0,
          life: [0.2, 0.3],
          size: [1.0, 1.4],
          sizeEnd: 0.35,
          tailSec: [0.024, 0.046],
          streak: true,
        });
      }
      return;
    }
    if (this.imploded) return;
    this.imploded = true;
    const cast = { ...this.cast, pal: ARCANE };
    burst(this.sys, cast, c, 0.95 * this.cast.power, 14);
    this.sys.spawnGroundMark("MARK_CHAOS", c.x, c.y, this.r, ARCANE.mid, ARCANE.core, 2.1, 0.48);
    this.sys.spawnHitImpacts(this.cast, c);
    this.sys.impact(this.cast, 0.6);
  }
  draw(ctx: CanvasRenderingContext2D) {
    const c = this.cast.center;
    drawWeaponGather(ctx, this.cast.origin, c, ARCANE, this.age, this.cast.power, this.sys.isLowVfx());
    const build = this.phase(0, EnergyVortex.Implode);
    const fade = this.age < EnergyVortex.Implode ? 1 : 1 - this.phase(EnergyVortex.Implode, 0.32);
    if (getPaintedFxSheet("FX_VORTEX") !== null) {
      drawAreaContrast(ctx, c.x, c.y, this.r, DAMAGE_CONTRAST_TINTS.Chaos, this.age, 1.02, AREA_CONTRAST_PEAK_ALPHA);
      drawImpactPunch(ctx, c.x, c.y, this.r, DAMAGE_PUNCH_COLORS.Chaos, this.age, 0.50);
      if (this.imploded) {
        drawImpactPunch(ctx, c.x, c.y, this.r, DAMAGE_PUNCH_COLORS.Chaos, this.age - EnergyVortex.Implode, 0.42);
      }
    }
    const vortexProg = this.age < EnergyVortex.Implode
      ? 0.25 + ((this.age * 1.4) % 0.45)
      : 0.65 + clamp01((this.age - EnergyVortex.Implode) / 0.38) * 0.35;
    const rot = this.age * 3.6;
    const scale = (this.age < EnergyVortex.Implode ? 0.85 + 0.2 * build : 1.05 - 0.3 * this.phase(EnergyVortex.Implode, 0.38))
      * (this.cast.crit ? CRIT_SCALE : 1)
      * impactOvershootScale(this.age);
    const drawn = this.sys.drawPaintedRadius(ctx, this.cast.castId, "FX_VORTEX", c.x, c.y, this.r, vortexProg, 0.92 * fade, scale, rot, 1, 1, true);
    if (drawn !== "missing") {
      drawSoftEdge(ctx, c.x, c.y, this.r, ARCANE.mid, this.age, 0.22);
      if (this.imploded) {
        const impElapsed = this.age - EnergyVortex.Implode;
        const impT = this.phase(EnergyVortex.Implode, 0.48);
        if (impT < 1) {
          this.sys.drawPaintedRadius(ctx, this.cast.castId, "FX_ARCANE", c.x, c.y, this.r * 0.9, impT, 0.88 * (1 - impT * 0.25), (this.cast.crit ? CRIT_SCALE : 1) * impactOvershootScale(impElapsed), 0, 1, 1, false, "haze");
        }
      }
      const coreFade = this.age < EnergyVortex.Implode ? 1 : 1 - this.phase(EnergyVortex.Implode, 0.1);
      drawGlowXY(ctx, ARCANE.mid, c.x, c.y, 18 + 28 * build, 0.22 * fade);
      drawGlowXY(ctx, ARCANE.core, c.x, c.y, 5 + 7 * build, 0.42 * coreFade);
      return;
    }
    // Fallback when FX_VORTEX sheet is missing
    const rr = this.r * (1 - 0.6 * build);
    drawRing(ctx, c, this.r, ARCANE.mid, 1.5, 0.5 * fade);
    drawDisc(ctx, c, rr, ARCANE.dark, 0.35 * fade);
    ctx.globalCompositeOperation = "screen";
    for (let i = 0; i < 3; i++) {
      const a = this.age * (5 + i * 2) + (i * TAU) / 3;
      ctx.globalAlpha = 0.85 * fade;
      ctx.strokeStyle = i === 0 ? ARCANE.core : ARCANE.mid;
      ctx.lineWidth = 3 - i * 0.6;
      ctx.beginPath();
      ctx.ellipse(c.x, c.y, rr * ISO_RX * (1 - i * 0.18), rr * ISO_RY * (1 - i * 0.18), 0, a, a + Math.PI * 0.9);
      ctx.stroke();
    }
    drawGlow(ctx, ARCANE.mid, c, 24 + 42 * build, 0.35 * fade);
    drawGlow(ctx, ARCANE.core, c, 6 + 10 * build, 0.65 * fade);
  }
}

/** Melee basic attack: painted FX_SLASH sized to the reach and rotated by cast direction, FX_HIT on hit. */
class BasicSlash extends Effect {
  readonly lifetime = 0.34;
  private hit = false;
  private readonly side = Math.random() < 0.5 ? -1 : 1;
  update() {
    if (this.hit || this.age < 0.05) return;
    this.hit = true;
    burst(this.sys, this.cast, this.cast.center, 0.55 * this.cast.power, 10);
    this.sys.spawnHitImpacts(this.cast, this.cast.center);
    this.sys.impact(this.cast, 1);
  }
  draw(ctx: CanvasRenderingContext2D) {
    const o = this.cast.origin;
    const c = this.cast.center;
    drawWeaponGather(ctx, o, c, this.pal, this.age, this.cast.power * 0.75, this.sys.isLowVfx());
    const cx = c.x;
    const cy = c.y - 18;
    const facing = Math.atan2(cy - (o.y - 18), cx - o.x);
    const reach = Math.max(1.25, this.cast.radius);
    const t = this.phase(0, 0.32);
    const drawn = this.sys.drawPaintedRadius(
      ctx,
      this.cast.castId,
      "FX_SLASH",
      cx,
      cy,
      reach * 1.06,
      t,
      0.92 * (1 - this.phase(0.18, 0.16)),
      this.cast.crit ? CRIT_SCALE : 1,
      facing,
      1,
      this.side,
    );
    if (drawn !== "missing") {
      // Bright leading edge along the front of the melee swing
      const edgeT = this.phase(0, 0.22);
      if (edgeT < 1) {
        const sweep = easeOut(edgeT);
        const arcSpan = Math.PI * 0.85;
        const headA = facing + (-arcSpan * 0.45 + arcSpan * 0.95 * sweep) * this.side;
        const tailA = headA - arcSpan * 0.42 * this.side;
        const rx = reach * ISO_RX * 0.88;
        const ry = reach * ISO_RY * 0.96;
        const pts: P[] = [];
        for (let i = 0; i <= 8; i++) {
          const a = tailA + ((headA - tailA) * i) / 8;
          pts.push({ x: cx + Math.cos(a) * rx, y: cy + Math.sin(a) * ry });
        }
        drawGlowLine(ctx, pts, { core: "#ffffff", mid: "#fef08a", dark: this.pal.mid }, 2.8 * this.cast.power, 0.9 * (1 - edgeT * 0.65));
      }
      return;
    }
    // Fallback when FX_SLASH is missing
    const sweep = easeOut(this.phase(0, 0.09));
    const fade = 1 - this.phase(0.08, 0.22);
    const arc = Math.PI * 0.85;
    const start = facing - (arc / 2) * this.side;
    const pts: P[] = [];
    for (let i = 0; i <= 12 * sweep; i++) {
      const a = start + ((arc * i) / 12) * this.side;
      pts.push({ x: cx + Math.cos(a) * 38, y: cy + Math.sin(a) * 19 });
    }
    drawGlowLine(ctx, pts, this.pal, 3.6 * this.cast.power, fade);
    drawLegacyVfxFlipbook(ctx, "slash_arc", cx, cy, 98 * this.cast.power, this.phase(0, 0.28), fade * 0.85);
  }
}

/** SKL011 Iron Cleave: wide 100-degree painted FX_SLASH + FX_CLEAVE impact with bleed sparks. */
class IronCleave extends Effect {
  readonly lifetime = 0.48;
  private hit = false;
  update() {
    if (this.hit || this.age < Math.max(0.06, this.cast.delay * 0.6)) return;
    this.hit = true;
    burst(this.sys, this.cast, this.cast.center, 0.9 * this.cast.power, 12);
    this.sys.emit(6, { at: this.cast.center, colors: ["#dc2626", "#f87171", "#7f1d1d"], headColor: "#fff1f2", speed: [55, 165], loft: [16, 48], life: [0.24, 0.46], size: [1.0, 1.5], sizeEnd: 0.35, tailSec: [0.026, 0.06], gravity: 280, drag: 2.2, jitter: 5, streak: true });
    this.sys.spawnGroundMark("MARK_FIRE", this.cast.center.x, this.cast.center.y, Math.max(1.4, this.cast.radius * 0.65), "#dc2626", "#fecaca", 1.7, 0.38);
    this.sys.spawnHitImpacts(this.cast, this.cast.center);
    this.sys.impact(this.cast, 1);
  }
  draw(ctx: CanvasRenderingContext2D) {
    const o = { x: this.cast.origin.x, y: this.cast.origin.y - 16 };
    const c = { x: this.cast.center.x, y: this.cast.center.y - 16 };
    const facing = Math.atan2(c.y - o.y, c.x - o.x);
    const rMeters = Math.max(2.2, this.cast.radius);
    const midX = o.x + (c.x - o.x) * 0.62;
    const midY = o.y + (c.y - o.y) * 0.62;
    drawWeaponGather(ctx, this.cast.origin, this.cast.center, { core: "#fff1f2", mid: "#dc2626", dark: "#7f1d1d" }, this.age, this.cast.power, this.sys.isLowVfx());

    const t = this.phase(0, 0.44);
    const slashRes = this.sys.drawPaintedRadius(
      ctx,
      this.cast.castId,
      "FX_SLASH",
      midX,
      midY,
      rMeters * 0.92,
      t,
      0.9 * (1 - this.phase(0.28, 0.2)),
      this.cast.crit ? CRIT_SCALE : 1,
      facing,
      1,
      1,
    );
    if (slashRes !== "missing") {
      if (this.hit) {
        const ct = this.phase(Math.max(0.06, this.cast.delay * 0.6), 0.38);
        this.sys.drawPaintedRadius(
          ctx,
          this.cast.castId,
          "FX_CLEAVE",
          this.cast.center.x,
          this.cast.center.y,
          rMeters * 0.72,
          ct,
          0.76 * (1 - ct * 0.25),
          this.cast.crit ? CRIT_SCALE : 1,
          0,
          c.x < o.x ? -1 : 1,
        );
      }
      drawSoftEdge(ctx, midX, midY + 14, rMeters * 0.75, "#dc2626", this.age, 0.22);
      return;
    }

    // Fallback when FX_SLASH is missing
    const sweep = easeOut(this.phase(0, 0.14));
    const fade = 1 - this.phase(0.14, 0.34);
    const arc = (100 * Math.PI) / 180;
    const start = facing - arc / 2;
    const pts: P[] = [];
    for (let i = 0; i <= 16 * sweep; i++) {
      const a = start + (arc * i) / 16;
      pts.push({ x: o.x + Math.cos(a) * rMeters * 28, y: o.y + Math.sin(a) * rMeters * 14 });
    }
    drawGlowLine(ctx, pts, { core: "#fff1f2", mid: "#dc2626", dark: "#7f1d1d" }, 5.2 * this.cast.power, fade);
    drawLegacyVfxFlipbook(ctx, "slash_arc", midX, midY, rMeters * 46, this.phase(0, 0.38), fade * 0.95);
  }
}

/** SKL012 Sundering Strike: thrust streak from caster to target followed by heavy overhead cleave and shockwave. */
class SunderingStrike extends Effect {
  readonly lifetime = 0.72;
  private hit = false;
  update() {
    if (this.hit || this.age < Math.max(0.08, this.cast.delay)) return;
    this.hit = true;
    burst(this.sys, this.cast, this.cast.center, 1.05 * this.cast.power, 14);
    this.sys.emit(6, { at: this.cast.center, colors: ["#d97706", "#f2c464", "#78350f"], headColor: "#fef3c7", speed: [75, 195], loft: [20, 56], flat: true, life: [0.3, 0.54], size: [1.0, 1.5], sizeEnd: 0.35, tailSec: [0.028, 0.064], gravity: 320, drag: 2.4, jitter: 6, streak: true });
    this.sys.spawnGroundMark("MARK_FIRE", this.cast.center.x, this.cast.center.y, Math.max(1.6, this.cast.radius), "#f59e0b", "#fef3c7", 2.4, 0.56);
    this.sys.spawnHitImpacts(this.cast, this.cast.center);
    this.sys.impact(this.cast, 1.25);
  }
  draw(ctx: CanvasRenderingContext2D) {
    const c = this.cast.center;
    const impactStart = Math.max(0.08, this.cast.delay);
    const thrustPal: Pal = { core: "#ffffff", mid: "#fde68a", dark: "#d97706" };
    drawWeaponGather(ctx, this.cast.origin, c, { core: "#fef3c7", mid: "#f59e0b", dark: "#78350f" }, this.age, this.cast.power * 1.1, this.sys.isLowVfx());

    // Short straight thrust streak from caster to target leading into the burst
    if (this.age < impactStart + 0.06) {
      const from: P = { x: this.cast.origin.x, y: this.cast.origin.y - 18 };
      const to: P = { x: c.x, y: c.y - 16 };
      const p = easeOut(clamp01(this.age / impactStart));
      const head = lerpP(from, to, Math.max(0.28, p));
      const tail = lerpP(from, to, Math.max(0, p - 0.58));
      const streakAlpha = this.age <= impactStart ? 0.95 : 0.95 * (1 - (this.age - impactStart) / 0.06);
      drawGlowLine(ctx, [tail, head], thrustPal, 4.4 * this.cast.power, streakAlpha);
      drawGlowXY(ctx, "#fffbeb", head.x, head.y, 12 * this.cast.power, 0.72 * streakAlpha);
    }

    if (!this.hit) return;

    const impactElapsed = this.age - impactStart;
    const t = this.phase(impactStart, 0.56);
    const slamR = Math.max(1.8, this.cast.radius);
    const flipX = c.x < this.cast.origin.x ? -1 : 1;
    if (getPaintedFxSheet("FX_CLEAVE") !== null) {
      drawAreaContrast(ctx, c.x, c.y, slamR, DAMAGE_CONTRAST_TINTS.Physical, impactElapsed, 0.56, 0.40);
      drawImpactPunch(ctx, c.x, c.y, slamR, DAMAGE_PUNCH_COLORS.Physical, impactElapsed, 0.45);
    }
    const drawn = this.sys.drawPaintedRadius(ctx, this.cast.castId, "FX_CLEAVE", c.x, c.y, slamR, t, 0.86 * (1 - t * 0.15), (this.cast.crit ? CRIT_SCALE : 1) * impactOvershootScale(impactElapsed), 0, flipX);
    if (drawn !== "missing") {
      if (t < 0.55 && !this.sys.isLowVfx()) {
        const slashT = t / 0.55;
        this.sys.drawPaintedRadius(ctx, this.cast.castId, "FX_SLASH", c.x, c.y - 22, slamR * 0.88, slashT, 0.86 * (1 - slashT * 0.55), this.cast.crit ? CRIT_SCALE : 1, Math.PI * 0.42 * flipX, flipX);
      }
      // Bright leading edge across the overhead strike arc
      if (t < 0.36) {
        const edgeT = t / 0.36;
        const facing = Math.atan2(c.y - this.cast.origin.y, c.x - this.cast.origin.x);
        const arcSpan = Math.PI * 0.92;
        const headA = facing + (-arcSpan * 0.45 + arcSpan * easeOut(edgeT)) * flipX;
        const tailA = headA - arcSpan * 0.45 * flipX;
        const rx = slamR * ISO_RX * 0.86;
        const ry = slamR * ISO_RY * 0.92;
        const pts: P[] = [];
        for (let i = 0; i <= 8; i++) {
          const a = tailA + ((headA - tailA) * i) / 8;
          pts.push({ x: c.x + Math.cos(a) * rx, y: c.y - 14 + Math.sin(a) * ry });
        }
        drawGlowLine(ctx, pts, thrustPal, 3.4 * this.cast.power, 0.92 * (1 - edgeT * 0.7));
      }
      drawSoftEdge(ctx, c.x, c.y, slamR * easeOut(clamp01((this.age - impactStart) / SOFT_EDGE_MAX_SECONDS)), "#e8c36a", this.age - impactStart, 0.24);
      return;
    }
    // Fallback when FX_CLEAVE is missing
    const e = easeOut(t);
    const fade = 1 - t;
    drawRing(ctx, c, (0.4 + 1.9 * e) * this.cast.power, "#e8c36a", 6 - 4.5 * t, fade);
    drawRing(ctx, c, (0.25 + 1.15 * e) * this.cast.power, "#dc2626", 3 - 2 * t, fade * 0.85);
    drawLegacyVfxFlipbook(ctx, "crit_impact", c.x, c.y - 10, 132 * this.cast.power, t, fade);
  }
}

/** Ranged basic attack: arrow or arcane bolt with brighter luminous trail and FX_HIT on arrival. */
class BasicShot extends Effect {
  private landed = false;
  constructor(sys: SkillVfxSystem, cast: CastInfo, private readonly bolt: boolean) {
    super(sys, cast);
  }
  get lifetime() {
    return this.flight + 0.4;
  }
  protected get pal() {
    return this.bolt ? ARCANE : this.cast.pal;
  }
  private get flight() {
    return Math.max(0.05, this.cast.delay);
  }
  private pos(t: number): P {
    const at = lerpP(this.cast.origin, this.cast.center, clamp01(t));
    return { x: at.x, y: at.y - 18 };
  }
  update(dt: number) {
    if (this.landed) return;
    const pal = this.pal;
    const p = this.age / this.flight;
    const at = this.pos(p);
    this.sys.emit(this.sys.rate(this.bolt ? 90 : 50, dt), {
      at,
      colors: [pal.core, pal.mid],
      speed: [6, 26],
      life: [0.14, 0.28],
      size: [1.8, 3.4],
      sizeEnd: 0,
    });
    if (this.age < this.flight) return;
    this.landed = true;
    const impactPt = this.pos(1);
    burst(this.sys, { ...this.cast, pal }, impactPt, 0.52 * this.cast.power, 10);
    this.sys.spawnHitImpacts(this.cast, this.cast.center);
    this.sys.impact(this.cast, 1);
  }
  draw(ctx: CanvasRenderingContext2D) {
    drawWeaponGather(ctx, this.cast.origin, this.cast.center, this.pal, this.age, this.cast.power * 0.7, this.sys.isLowVfx());
    if (this.landed) return;
    const t = clamp01(this.age / this.flight);
    const head = this.pos(t);
    const tail = this.pos(Math.max(0, t - (this.bolt ? 0.24 : 0.26)));
    if (this.bolt) {
      drawGlowLine(ctx, [tail, head], this.pal, 3.0 * this.cast.power, 0.95);
      drawGlowXY(ctx, this.pal.mid, head.x, head.y, 18 * this.cast.power, 0.95);
      drawGlowXY(ctx, this.pal.core, head.x, head.y, 7 * this.cast.power, 1);
      return;
    }
    drawGlowLine(ctx, [tail, head], this.pal, 2.6 * this.cast.power, 1);
    drawGlowXY(ctx, this.pal.core, head.x, head.y, 8 * this.cast.power, 0.95);
  }
}

class GenericBurst extends Effect {
  readonly lifetime = 0.8;
  private fired = false;
  update() {
    if (this.fired || this.age < this.cast.delay) return;
    this.fired = true;
    burst(this.sys, this.cast, this.cast.center, this.cast.power, 14);
    const markId = DAMAGE_TYPE_MARK_SHEET[this.cast.damageType] ?? "MARK_FIRE";
    this.sys.spawnGroundMark(markId, this.cast.center.x, this.cast.center.y, Math.max(1, this.cast.radius), this.pal.mid, this.pal.core, 1.8, 0.55);
    this.sys.spawnHitImpacts(this.cast, this.cast.center);
    this.sys.impact(this.cast, 1);
  }
  draw(ctx: CanvasRenderingContext2D) {
    drawWeaponGather(ctx, this.cast.origin, this.cast.center, this.pal, this.age, this.cast.power * 0.85, this.sys.isLowVfx());
    if (!this.fired) return;
    const since = this.age - this.cast.delay;
    const t = this.phase(this.cast.delay, 0.55);
    const sheetId = DAMAGE_TYPE_FX_SHEET[this.cast.damageType] ?? "FX_CLEAVE";
    const r = Math.max(1, this.cast.radius);
    if (getPaintedFxSheet(sheetId) !== null) {
      const contrastPeak = this.cast.damageType === "Cold" ? COLD_AREA_CONTRAST_PEAK_ALPHA : AREA_CONTRAST_PEAK_ALPHA;
      drawAreaContrast(ctx, this.cast.center.x, this.cast.center.y, r, DAMAGE_CONTRAST_TINTS[this.cast.damageType] ?? DAMAGE_CONTRAST_TINTS.Physical, since, 0.55, contrastPeak);
      drawImpactPunch(ctx, this.cast.center.x, this.cast.center.y, r, DAMAGE_PUNCH_COLORS[this.cast.damageType] ?? DAMAGE_PUNCH_COLORS.Physical, since, 0.48);
    }
    const drawn = this.sys.drawPaintedRadius(ctx, this.cast.castId, sheetId, this.cast.center.x, this.cast.center.y, r, t, 0.86 * (1 - t * 0.2), (this.cast.crit ? CRIT_SCALE : 1) * impactOvershootScale(since));
    if (drawn !== "missing") {
      drawSoftEdge(ctx, this.cast.center.x, this.cast.center.y, r * easeOut(clamp01(since / SOFT_EDGE_MAX_SECONDS)), this.pal.mid, since, 0.25);
      return;
    }
    const ft = this.phase(this.cast.delay, 0.35);
    if (ft < 1) drawRing(ctx, this.cast.center, r * easeOut(ft), this.pal.mid, 4 - 3 * ft, 1 - ft);
  }
}

type EffectCtor = new (sys: SkillVfxSystem, cast: CastInfo) => Effect;

const SKILL_EFFECTS: Record<string, EffectCtor> = {
  SKL001: Fireball,
  SKL002: IceNova,
  SKL003: LightningBolt,
  SKL004: PoisonCloud,
  SKL005: Emberfall,
  SKL006: ArcaneLash,
  SKL007: ColdSnap,
  SKL008: AcidSpray,
  SKL009: ChaosWave,
  SKL010: EnergyVortex,
  SKL011: IronCleave,
  SKL012: SunderingStrike,
  BASIC_MELEE: BasicSlash,
  BASIC_ARROW: class extends BasicShot {
    constructor(sys: SkillVfxSystem, cast: CastInfo) {
      super(sys, cast, false);
    }
  },
  BASIC_BOLT: class extends BasicShot {
    constructor(sys: SkillVfxSystem, cast: CastInfo) {
      super(sys, cast, true);
    }
  },
};

/**
 * Client-side skill presentation driven by server visual pings. Purely cosmetic: combat is resolved on the
 * server, this only decides how a cast looks and feels (painted flipbooks, cooling marks, particles,
 * screen shake, hit flash, VFX hitstop).
 */
export class SkillVfxSystem {
  private particles: Particle[] = [];
  private particlePool: Particle[] = [];
  private effects: Effect[] = [];
  private marks: GroundMark[] = [];
  private hitBursts: HitBurst[] = [];
  private critFlashes: CritFlash[] = [];
  private seen = new Map<number, number>();
  private trauma = 0;
  private hitStop = 0;
  private flashes = new Map<string, number>();
  private lightPool: VfxLightSource[] = [];
  private nextCastId = 1;
  private settingsOverride: Partial<VfxRuntimeSettings> | null = null;
  private sheetDrawsThisFrame = 0;
  private lastFrameSheetDraws = 0;
  private castSheetDrawn = new Set<number>();
  private castAreaSheetCount = new Map<number, number>();
  private activeVfxLevel: VfxLevel = "high";
  readonly shake: P = { x: 0, y: 0 };

  /** Optional runtime override for vfxLevel / screenShake (defaults to live getGameSettings()). */
  setSettings(settings: Partial<VfxRuntimeSettings> | null): void {
    this.settingsOverride = settings;
  }

  private resolveSettings(override?: Partial<VfxRuntimeSettings>): VfxRuntimeSettings {
    const live = getGameSettings();
    return {
      vfxLevel: override?.vfxLevel ?? this.settingsOverride?.vfxLevel ?? live.vfxLevel,
      screenShake: override?.screenShake ?? this.settingsOverride?.screenShake ?? live.screenShake,
    };
  }

  /** Number of painted sheet cell draws executed during the most recent draw() call. */
  get lastSheetDrawCount(): number {
    return this.lastFrameSheetDraws;
  }

  /** True when currently drawing/updating under vfxLevel === "low". */
  isLowVfx(): boolean {
    return this.activeVfxLevel === "low";
  }

  /** True when a ping is rendered by a dedicated effect instead of the legacy ellipse. */
  handles(ping: VisualPingDto): boolean {
    return (ping.sequence ?? 0) > 0;
  }

  ingest(pings: VisualPingDto[]): void {
    const now = performance.now();
    for (const p of pings) {
      const seq = p.sequence ?? 0;
      if (seq <= 0 || this.seen.has(seq)) continue;
      this.seen.set(seq, now);
      this.spawn(p);
    }
    for (const [seq, at] of this.seen) {
      if (now - at > 10000) this.seen.delete(seq);
    }
  }

  private spawn(p: VisualPingDto) {
    const originW = p.origin ?? p.center;
    const crit = p.anyCritical ?? false;
    const cast: CastInfo = {
      castId: this.nextCastId++,
      skillId: p.skillId ?? "",
      damageType: p.damageType,
      pal: PALETTES[p.damageType] ?? PALETTES.Physical,
      originW,
      centerW: p.center,
      origin: iso(originW),
      center: iso(p.center),
      radius: p.radiusMeters,
      rangeMeters: p.rangeMeters ?? 0,
      lineWidthMeters: p.lineWidthMeters ?? 0,
      coneAngleDegrees: p.coneAngleDegrees ?? 0,
      delay: p.impactDelaySeconds ?? 0,
      hitIds: p.hitTargetIds ?? [],
      hitPts: (p.hitPositions ?? []).map(iso),
      hitW: p.hitPositions ?? [],
      crit,
      power: crit ? CRIT_SCALE : 1,
    };
    const Ctor = SKILL_EFFECTS[cast.skillId] ?? GenericBurst;
    this.add(new Ctor(this, cast));
  }

  add(effect: Effect) {
    this.effects.push(effect);
  }

  /** Probabilistic per-frame count for a continuous emission rate, scaled by vfxLevel. */
  rate(perSecond: number, dt: number): number {
    const scale = this.activeVfxLevel === "low" ? 0.25 : this.activeVfxLevel === "medium" ? 0.65 : 1;
    const n = perSecond * scale * dt;
    return Math.floor(n) + (Math.random() < n % 1 ? 1 : 0);
  }

  emit(count: number, o: EmitOptions) {
    const scale = this.activeVfxLevel === "low" ? 0.25 : this.activeVfxLevel === "medium" ? 0.65 : 1;
    const scaledCount = scale < 1 ? Math.max(count > 0 ? 1 : 0, Math.round(count * scale)) : count;
    for (let i = 0; i < scaledCount; i++) {
      let vx: number;
      let vy: number;
      const speed = o.speed ? rand(o.speed[0], o.speed[1]) : 0;
      if (o.dir) {
        const base = Math.atan2(o.dir.y, o.dir.x) + rand(-(o.spreadRad ?? 0.25), o.spreadRad ?? 0.25);
        const mag = o.speed ? speed : Math.hypot(o.dir.x, o.dir.y);
        vx = Math.cos(base) * mag;
        vy = Math.sin(base) * mag;
      } else {
        const a = rand(0, TAU);
        vx = Math.cos(a) * speed;
        vy = Math.sin(a) * speed * (o.flat ? 0.5 : 1);
      }
      if (o.loft) {
        vy -= rand(o.loft[0], o.loft[1]);
      }
      const j = o.jitter ?? 0;
      const size = o.size ? rand(o.size[0], o.size[1]) : 3;
      const headColor = o.headColor ?? "";
      const tailSec = o.tailSec ? rand(o.tailSec[0], o.tailSec[1]) : 0.035;
      const p = this.particlePool.pop();
      if (p) {
        p.x = o.at.x + rand(-j, j);
        p.y = o.at.y + rand(-j, j) * 0.5;
        p.vx = vx;
        p.vy = vy;
        p.age = 0;
        p.life = o.life ? rand(o.life[0], o.life[1]) : 0.5;
        p.size = size;
        p.sizeEnd = size * (o.sizeEnd ?? 1);
        p.colors = o.colors;
        p.headColor = headColor;
        p.alpha = o.alpha ?? 1;
        p.additive = o.additive ?? true;
        p.gravity = o.gravity ?? 0;
        p.drag = o.drag ?? 0;
        p.streak = o.streak ?? false;
        p.tailSec = tailSec;
        this.particles.push(p);
      } else {
        this.particles.push({
          x: o.at.x + rand(-j, j),
          y: o.at.y + rand(-j, j) * 0.5,
          vx,
          vy,
          age: 0,
          life: o.life ? rand(o.life[0], o.life[1]) : 0.5,
          size,
          sizeEnd: size * (o.sizeEnd ?? 1),
          colors: o.colors,
          headColor,
          alpha: o.alpha ?? 1,
          additive: o.additive ?? true,
          gravity: o.gravity ?? 0,
          drag: o.drag ?? 0,
          streak: o.streak ?? false,
          tailSec,
        });
      }
    }
  }

  /** Spawns a pooled cooling ground mark (fades in from 60% of impactDuration, cools to dark). Skipped on vfxLevel === "low". */
  spawnGroundMark(
    sheetId: string,
    x: number,
    y: number,
    radiusMeters: number,
    color: string,
    coreColor: string,
    duration = 2.0,
    impactDuration = 0.5,
  ): void {
    if (this.activeVfxLevel === "low") return;
    const clampedDur = Math.max(1.5, Math.min(2.5, duration));
    let slot: GroundMark | null = null;
    for (let i = 0; i < this.marks.length; i++) {
      if (!this.marks[i].active) { slot = this.marks[i]; break; }
    }
    if (!slot) {
      if (this.marks.length >= MAX_ACTIVE_MARKS) {
        // Recycle oldest active mark
        slot = this.marks[0];
        for (let i = 1; i < this.marks.length; i++) {
          if (this.marks[i].age > slot.age) slot = this.marks[i];
        }
      } else {
        slot = { active: false, sheetId: "", x: 0, y: 0, radiusMeters: 1, color: "", coreColor: "", darkColor: "#1b1410", age: 0, impactDuration: 0.5, duration: 2, rotation: 0, alpha: 0.68 };
        this.marks.push(slot);
      }
    }
    slot.active = true;
    slot.sheetId = sheetId;
    slot.x = x;
    slot.y = y;
    slot.radiusMeters = Math.max(0.75, radiusMeters);
    slot.color = color;
    slot.coreColor = coreColor;
    slot.darkColor =
      sheetId === "MARK_FROST" ? "#0f1c29"
        : sheetId === "MARK_ACID" ? "#111f0d"
          : sheetId === "MARK_CHAOS" || sheetId === "MARK_LIGHTNING" ? "#160a21"
            : "#1c120d";
    slot.age = 0;
    slot.impactDuration = Math.max(0.15, impactDuration);
    slot.duration = clampedDur;
    slot.rotation = 0;
    slot.alpha = 0.68 * radiusAlphaScale(slot.radiusMeters);
  }

  private allocHitBurst(): HitBurst {
    for (let i = 0; i < this.hitBursts.length; i++) {
      if (!this.hitBursts[i].active) return this.hitBursts[i];
    }
    if (this.hitBursts.length < MAX_ACTIVE_HITS) {
      const slot: HitBurst = { active: false, castId: 0, x: 0, y: 0, delay: 0, age: 0, duration: 0.24, sizePx: 64, rotation: 0, color: "#ff851a", coreColor: "#fff5c7", alpha: 0.95 };
      this.hitBursts.push(slot);
      return slot;
    }
    let oldest = this.hitBursts[0];
    for (let i = 1; i < this.hitBursts.length; i++) {
      if (this.hitBursts[i].age > oldest.age) oldest = this.hitBursts[i];
    }
    return oldest;
  }

  /** Spawns FX_HIT on every target hit (capped by vfxLevel). Crits spawn a second staggered FX_HIT + brief flash (<= 0.12 alpha). */
  spawnHitImpacts(cast: CastInfo, fallback: P): void {
    const targets = cast.hitPts.length > 0
      ? cast.hitPts.slice(0, this.activeVfxLevel === "low" ? 1 : this.activeVfxLevel === "medium" ? 3 : 6)
      : cast.hitIds.length > 0
        ? [fallback]
        : [];
    if (targets.length === 0) return;

    const baseSize = 68 * (cast.crit ? CRIT_SCALE : 1);
    for (let i = 0; i < targets.length; i++) {
      const pt = targets[i];
      const h = this.allocHitBurst();
      h.active = true;
      h.castId = cast.castId;
      h.x = pt.x;
      h.y = pt.y - 16;
      h.delay = 0;
      h.age = 0;
      h.duration = cast.crit ? 0.28 : 0.23;
      h.sizePx = baseSize;
      h.rotation = rand(0, TAU);
      h.color = cast.pal.mid;
      h.coreColor = cast.pal.core;
      h.alpha = 0.76;

      // Crits trigger a second staggered FX_HIT burst for unmistakable weight
      if (cast.crit && this.activeVfxLevel !== "low") {
        const h2 = this.allocHitBurst();
        h2.active = true;
        h2.castId = cast.castId;
        h2.x = pt.x + rand(-6, 6);
        h2.y = pt.y - 18 + rand(-4, 4);
        h2.delay = 0.055;
        h2.age = 0;
        h2.duration = 0.28;
        h2.sizePx = baseSize * 1.15;
        h2.rotation = h.rotation + 0.65;
        h2.color = cast.pal.core;
        h2.coreColor = "#ffffff";
        h2.alpha = 0.68;
      }
    }

    if (cast.crit && this.activeVfxLevel !== "low") {
      this.spawnCritFlash(targets[0].x, targets[0].y - 16, Math.max(110, cast.radius * ISO_RX * 1.4), cast.pal.core);
    }
  }

  private spawnCritFlash(x: number, y: number, radiusPx: number, color: string): void {
    let slot: CritFlash | null = null;
    for (let i = 0; i < this.critFlashes.length; i++) {
      if (!this.critFlashes[i].active) { slot = this.critFlashes[i]; break; }
    }
    if (!slot) {
      slot = { active: false, x: 0, y: 0, radiusPx: 120, color: "#ffffff", age: 0, duration: 0.12 };
      this.critFlashes.push(slot);
    }
    slot.active = true;
    slot.x = x;
    slot.y = y;
    slot.radiusPx = radiusPx;
    slot.color = color;
    slot.age = 0;
    slot.duration = 0.12;
  }

  /**
   * Low-level screen-blended painted sheet cell player with smooth neighbouring-frame cross-fade,
   * 60-draw-per-frame cap, per-cast 3-area-sheet cap (1 on low VFX), and zero per-frame allocations.
   */
  private drawPaintedCellSet(
    ctx: CanvasRenderingContext2D,
    castId: number,
    sheet: PaintedFxCachedSheet,
    x: number,
    y: number,
    drawW: number,
    drawH: number,
    progress01: number,
    alpha: number,
    rotation = 0,
    flipX = 1,
    flipY = 1,
    loop = false,
    groundPlaneSquash = 0,
    isAreaSheet = false,
    anchorYOverride?: number,
  ): SheetDrawResult {
    if (alpha <= 0.005 || drawW <= 0 || drawH <= 0) return "drawn";
    const low = this.activeVfxLevel === "low";
    if (low && castId > 0 && this.castSheetDrawn.has(castId)) return "capped";
    if (isAreaSheet && castId > 0) {
      const drawnForCast = this.castAreaSheetCount.get(castId) ?? 0;
      if (!canDrawCastAreaSheet(drawnForCast, this.activeVfxLevel)) return "capped";
    }
    if (this.sheetDrawsThisFrame >= MAX_SHEET_DRAWS_PER_FRAME) return "capped";

    const cells = sheet.cells;
    const count = cells.length;
    if (count === 0) return "missing";

    const entry = sheet.entry;
    const anchorY = anchorYOverride ?? entry.anchor.y;
    const ox = -entry.anchor.x * drawW;
    const oy = -anchorY * drawH;

    // Inline frame selection (zero object allocations in hot loop)
    let i0 = 0;
    let i1 = 0;
    let w0 = 1;
    let w1 = 0;
    if (count > 1) {
      if (loop) {
        const wrapped = ((progress01 % 1) + 1) % 1;
        const f = wrapped * count;
        i0 = Math.floor(f) % count;
        i1 = (i0 + 1) % count;
        const blend = f - Math.floor(f);
        w0 = 1 - blend;
        w1 = blend;
      } else {
        const t = clamp01(progress01);
        const f = t * (count - 1);
        i0 = Math.min(count - 1, Math.floor(f));
        i1 = Math.min(count - 1, i0 + 1);
        const blend = i0 === i1 ? 0 : f - i0;
        w0 = 1 - blend;
        w1 = blend;
      }
    }

    // On low VFX or when only 1 draw slot remains, snap to dominant frame so 1 sheet = 1 draw
    const remaining = MAX_SHEET_DRAWS_PER_FRAME - this.sheetDrawsThisFrame;
    const crossFade = !low && count > 1 && i0 !== i1 && w1 > 0.03 && w0 > 0.03 && remaining >= 2;
    if (!crossFade && w1 > w0) {
      i0 = i1;
      w0 = 1;
      w1 = 0;
    } else if (!crossFade) {
      w0 = 1;
      w1 = 0;
    }

    if (low && castId > 0) this.castSheetDrawn.add(castId);
    if (isAreaSheet && castId > 0) {
      this.castAreaSheetCount.set(castId, (this.castAreaSheetCount.get(castId) ?? 0) + 1);
    }

    const useGroundPlane = groundPlaneSquash > 0;
    const needsTransform = rotation !== 0 || flipX !== 1 || flipY !== 1 || useGroundPlane;
    ctx.globalCompositeOperation = entry.blendMode === "lighter" ? "screen" : entry.blendMode;

    if (needsTransform) {
      ctx.save();
      ctx.translate(x, y);
      if (useGroundPlane) {
        const gt = computeGroundPlaneTransform(rotation, groundPlaneSquash, ISO_GROUND_SQUASH, flipX, flipY);
        ctx.scale(gt.postScaleX, gt.postScaleY);
        if (gt.rotation !== 0) ctx.rotate(gt.rotation);
        ctx.scale(gt.preScaleX, gt.preScaleY);
      } else {
        if (rotation !== 0) ctx.rotate(rotation);
        if (flipX !== 1 || flipY !== 1) ctx.scale(flipX, flipY);
      }
      const c0 = cells[i0];
      ctx.globalAlpha = Math.min(1, alpha * w0);
      ctx.drawImage(c0.source, c0.sx, c0.sy, c0.sw, c0.sh, ox, oy, drawW, drawH);
      this.sheetDrawsThisFrame++;
      if (crossFade) {
        const c1 = cells[i1];
        ctx.globalAlpha = Math.min(1, alpha * w1);
        ctx.drawImage(c1.source, c1.sx, c1.sy, c1.sw, c1.sh, ox, oy, drawW, drawH);
        this.sheetDrawsThisFrame++;
      }
      ctx.restore();
    } else {
      const dx = x + ox;
      const dy = y + oy;
      const c0 = cells[i0];
      ctx.globalAlpha = Math.min(1, alpha * w0);
      ctx.drawImage(c0.source, c0.sx, c0.sy, c0.sw, c0.sh, dx, dy, drawW, drawH);
      this.sheetDrawsThisFrame++;
      if (crossFade) {
        const c1 = cells[i1];
        ctx.globalAlpha = Math.min(1, alpha * w1);
        ctx.drawImage(c1.source, c1.sx, c1.sy, c1.sw, c1.sh, dx, dy, drawW, drawH);
        this.sheetDrawsThisFrame++;
      }
    }
    return "drawn";
  }

  /** Draws a painted FX sheet scaled so its visible span matches `radiusMeters` on the isometric floor. */
  drawPaintedRadius(
    ctx: CanvasRenderingContext2D,
    castId: number,
    sheetId: string,
    x: number,
    y: number,
    radiusMeters: number,
    progress01: number,
    alpha: number,
    scale = 1,
    rotation = 0,
    flipX = 1,
    flipY = 1,
    loop = false,
    treatmentOverride?: PaintedFxPixelTreatment,
  ): SheetDrawResult {
    const sheet = getProcessedPaintedFxSheet(sheetId, treatmentOverride);
    if (!sheet) return "missing";
    const drawW = paintedRadiusDrawWidth(radiusMeters, sheet.entry.fillRatioX, scale);
    const aspect = sheet.entry.frameHeight / Math.max(1, sheet.entry.frameWidth);
    const drawH = drawW * aspect;
    const effectiveAlpha = alpha * radiusAlphaScale(radiusMeters);
    const groundPlaneSquash = sheetId === "FX_VORTEX" ? VORTEX_PAINTED_SQUASH : 0;
    const anchorYOverride = sheetId === "FX_FIRE_BURST" ? fireBurstAnchorY(progress01, sheet.entry.anchor.y) : undefined;
    return this.drawPaintedCellSet(
      ctx,
      castId,
      sheet,
      x,
      y,
      drawW,
      drawH,
      progress01,
      effectiveAlpha,
      rotation,
      flipX,
      flipY,
      loop,
      groundPlaneSquash,
      true,
      anchorYOverride,
    );
  }

  /** Draws one Chaos Wave crest sized to fill its lane across a corridor of `widthMeters`. */
  drawPaintedCorridorCrest(
    ctx: CanvasRenderingContext2D,
    castId: number,
    sheetId: string,
    x: number,
    y: number,
    widthMeters: number,
    lanes: number,
    progress01: number,
    alpha: number,
    flipX = 1,
    scale = 1,
  ): SheetDrawResult {
    const sheet = getPaintedFxSheet(sheetId);
    if (!sheet) return "missing";
    const drawW = paintedCorridorCrestWidth(widthMeters, sheet.entry.fillRatioX, lanes) * scale;
    const aspect = sheet.entry.frameHeight / Math.max(1, sheet.entry.frameWidth);
    const drawH = drawW * aspect * CHAOS_WAVE_HEIGHT_SCALE;
    return this.drawPaintedCellSet(ctx, castId, sheet, x, y, drawW, drawH, progress01, alpha, 0, flipX, 1, false, 0, true);
  }

  impact(cast: CastInfo, intensity: number) {
    if (intensity >= 1) {
      if (cast.hitIds.length > 0) playImpact(cast.damageType, cast.crit);
      if (cast.crit) {
        for (const w of cast.hitW.slice(0, 3)) pixelFx.crit(w, w.x - w.y >= cast.originW.x - cast.originW.y);
      }
      for (const id of cast.hitIds) this.flashes.set(id, 0.12);
      if (cast.hitIds.length > 0) this.hitStop = Math.max(this.hitStop, cast.crit ? 0.055 : intensity >= 1.2 ? 0.07 : 0.032);
      this.trauma = Math.min(1, this.trauma + (cast.hitIds.length > 0 ? (cast.crit ? 0.55 : intensity >= 1.2 ? 0.45 : 0.28) : 0.12));
    } else {
      this.trauma = Math.min(1, this.trauma + 0.25 * intensity);
    }
  }

  /** Simulation time scale for world actors: near-frozen during hitstop, 1 otherwise. */
  get timeScale(): number {
    return this.hitStop > 0 ? 0.05 : 1;
  }

  /** Adds camera trauma (unified screen shake), clamped to [0, 1]. */
  addTrauma(amount: number): void {
    this.trauma = Math.min(1, this.trauma + Math.max(0, amount));
  }

  /**
   * Appends active emissive skill lights (projectiles, explosions, ground pools, novas) to `out` in world
   * meters, at most `maxLights` entries. Zero-allocation after warm-up.
   */
  collectLightSources(out: VfxLightSource[], maxLights = 16): void {
    let used = 0;
    const limit = Math.max(0, maxLights);
    for (let i = 0; i < this.effects.length && used < limit; i++) {
      let slot = this.lightPool[used];
      if (!slot) {
        slot = { x: 0, y: 0, radiusMeters: 0, color: DAMAGE_LIGHT_COLORS.Physical, intensity: 0 };
        this.lightPool[used] = slot;
      }
      if (!this.effects[i].light(slot)) continue;
      out.push(slot);
      used++;
    }
  }

  hitFlash(monsterId: string): number {
    return (this.flashes.get(monsterId) ?? 0) / 0.12;
  }

  update(realDt: number, settingsOverride?: Partial<VfxRuntimeSettings>) {
    const settings = this.resolveSettings(settingsOverride);
    this.activeVfxLevel = settings.vfxLevel;
    const shakeSetting = clamp01(settings.screenShake);

    const dt = this.hitStop > 0 ? realDt * 0.05 : realDt;
    this.hitStop = Math.max(0, this.hitStop - realDt);

    this.trauma = Math.max(0, this.trauma - 1.8 * realDt);
    const s = this.trauma * this.trauma * 14 * shakeSetting;
    this.shake.x = s > 0 ? rand(-1, 1) * s : 0;
    this.shake.y = s > 0 ? rand(-1, 1) * s : 0;

    for (const [id, t] of this.flashes) {
      if (t - realDt <= 0) this.flashes.delete(id);
      else this.flashes.set(id, t - realDt);
    }

    // Update active effects with in-place compaction (zero array allocation)
    let ew = 0;
    for (let i = 0; i < this.effects.length; i++) {
      const e = this.effects[i];
      e.age += dt;
      e.update(dt);
      if (e.age < e.lifetime) this.effects[ew++] = e;
    }
    this.effects.length = ew;

    // Update pooled ground marks
    for (let i = 0; i < this.marks.length; i++) {
      const m = this.marks[i];
      if (!m.active) continue;
      m.age += dt;
      if (m.age >= m.duration) m.active = false;
    }

    // Update pooled FX_HIT bursts (real-time stagger so crit double-pop lands crisply at hitstop release)
    for (let i = 0; i < this.hitBursts.length; i++) {
      const h = this.hitBursts[i];
      if (!h.active) continue;
      if (h.delay > 0) {
        h.delay -= realDt;
        continue;
      }
      h.age += dt;
      if (h.age >= h.duration) h.active = false;
    }

    // Update pooled crit flashes
    for (let i = 0; i < this.critFlashes.length; i++) {
      const cf = this.critFlashes[i];
      if (!cf.active) continue;
      cf.age += realDt;
      if (cf.age >= cf.duration) cf.active = false;
    }

    // Update particles with in-place compaction + pool recycling (zero per-frame allocations)
    let pw = 0;
    for (let i = 0; i < this.particles.length; i++) {
      const p = this.particles[i];
      p.age += dt;
      if (p.age >= p.life) {
        if (this.particlePool.length < MAX_ACTIVE_PARTICLES) this.particlePool.push(p);
        continue;
      }
      const damp = Math.exp(-p.drag * dt);
      p.vx *= damp;
      p.vy = p.vy * damp + p.gravity * dt;
      p.x += p.vx * dt;
      p.y += p.vy * dt;
      this.particles[pw++] = p;
    }
    this.particles.length = pw;
    if (this.particles.length > MAX_ACTIVE_PARTICLES) {
      const drop = this.particles.length - MAX_ACTIVE_PARTICLES;
      for (let i = 0; i < drop; i++) {
        if (this.particlePool.length < MAX_ACTIVE_PARTICLES) this.particlePool.push(this.particles[i]);
      }
      this.particles.splice(0, drop);
    }
  }

  /** Expects the context already translated so iso pixel (0,0) sits at world origin on screen. */
  draw(ctx: CanvasRenderingContext2D, settingsOverride?: Partial<VfxRuntimeSettings>) {
    const settings = this.resolveSettings(settingsOverride);
    this.activeVfxLevel = settings.vfxLevel;
    this.sheetDrawsThisFrame = 0;
    this.castSheetDrawn.clear();
    this.castAreaSheetCount.clear();

    ctx.save();

    // 1. Ground marks cooling down on the floor (layer d; fade in from 60% of impact time, start hot and cool to dark)
    if (this.activeVfxLevel !== "low") {
      for (let i = 0; i < this.marks.length; i++) {
        const m = this.marks[i];
        if (!m.active) continue;
        const phase = groundMarkPhase(m.age, m.impactDuration, m.duration);
        if (!phase.visible) continue;
        const darkAlpha = 0.3 * phase.coolDarkAlpha;
        if (darkAlpha > 0.01) {
          const { rx, ry } = projectGroundRadius(m.radiusMeters, HW, HH);
          ctx.globalCompositeOperation = "source-over";
          ctx.globalAlpha = darkAlpha;
          ctx.drawImage(glowSprite(m.darkColor), m.x - rx, m.y - ry, rx * 2, ry * 2);
        }
        const hotAlpha = m.alpha * phase.hotAlpha;
        if (hotAlpha <= 0.01) continue;
        const sheet = getProcessedPaintedFxSheet(m.sheetId);
        if (sheet) {
          const drawW = paintedRadiusDrawWidth(m.radiusMeters, sheet.entry.fillRatioX, 1);
          const drawH = drawW * (sheet.entry.frameHeight / Math.max(1, sheet.entry.frameWidth)) * 0.85;
          const groundSquash = m.rotation !== 0 ? MARK_PAINTED_SQUASH : 0;
          this.drawPaintedCellSet(ctx, 0, sheet, m.x, m.y, drawW, drawH, 0, hotAlpha, m.rotation, 1, 1, false, groundSquash, false);
        } else {
          // Soft glow fallback when a MARK_* texture is still being painted
          const rx = m.radiusMeters * ISO_RX;
          drawGlowXY(ctx, m.color, m.x, m.y, rx * 0.85, hotAlpha * 0.28);
          drawGlowXY(ctx, m.coreColor, m.x, m.y, rx * 0.3, hotAlpha * 0.18 * phase.hotAlpha);
        }
      }
    }

    // 2. Active skill effects (layers a, b, c)
    for (let i = 0; i < this.effects.length; i++) {
      this.effects[i].draw(ctx);
    }

    // 3. Per-target FX_HIT bursts (layer e; screen-blended & attenuated when multiple bursts overlap)
    let activeHitCount = 0;
    for (let i = 0; i < this.hitBursts.length; i++) {
      const h = this.hitBursts[i];
      if (h.active && h.delay <= 0) activeHitCount++;
    }
    const hitScale = hitBurstAlphaScale(activeHitCount);
    for (let i = 0; i < this.hitBursts.length; i++) {
      const h = this.hitBursts[i];
      if (!h.active || h.delay > 0) continue;
      const t = clamp01(h.age / h.duration);
      const sheet = getPaintedFxSheet("FX_HIT");
      const burstAlpha = h.alpha * hitScale * (1 - t * 0.2);
      if (sheet) {
        const drawW = h.sizePx / Math.max(0.35, sheet.entry.fillRatioX);
        const drawH = drawW * (sheet.entry.frameHeight / Math.max(1, sheet.entry.frameWidth));
        this.drawPaintedCellSet(ctx, h.castId, sheet, h.x, h.y, drawW, drawH, t, burstAlpha, h.rotation, 1, 1, false, 0, false);
      } else {
        drawGlowXY(ctx, h.coreColor, h.x, h.y, h.sizePx * 0.36 * (1 - t * 0.5), burstAlpha * (1 - t));
      }
    }

    // 4. Particles (only toggle composite op / lineCap on change)
    let lastOp: GlobalCompositeOperation | null = null;
    let lineCapSet = false;
    for (let i = 0; i < this.particles.length; i++) {
      const p = this.particles[i];
      const t = p.age / p.life;
      const alpha = p.alpha * (1 - t * t);
      if (alpha <= 0.005) continue;
      const color = p.colors[Math.min(p.colors.length - 1, Math.floor(t * p.colors.length))];
      const size = p.size + (p.sizeEnd - p.size) * t;
      const op: GlobalCompositeOperation = p.additive ? "screen" : "source-over";
      if (p.streak) {
        if (op !== lastOp) { ctx.globalCompositeOperation = op; lastOp = op; }
        if (!lineCapSet) { ctx.lineCap = "round"; lineCapSet = true; }
        const tau = p.tailSec;
        const curve = 1.1 * p.gravity * tau * tau;
        const x0 = p.x - p.vx * tau;
        const y0 = p.y - p.vy * tau + curve;
        const x1 = p.x - p.vx * tau * 0.6;
        const y1 = p.y - p.vy * tau * 0.6 + curve * 0.36;
        const x2 = p.x - p.vx * tau * 0.22;
        const y2 = p.y - p.vy * tau * 0.22 + curve * 0.0484;
        const aBase = alpha >= 1 ? 1 : alpha;
        // Tapered tail -> mid body in damage colour -> short bright head (~22% of length)
        ctx.strokeStyle = color;
        ctx.globalAlpha = aBase * 0.42;
        ctx.lineWidth = Math.max(0.4, size * 0.42);
        ctx.beginPath();
        ctx.moveTo(x0, y0);
        ctx.lineTo(x1, y1);
        ctx.stroke();
        ctx.globalAlpha = aBase * 0.85;
        ctx.lineWidth = Math.max(0.65, size * 0.78);
        ctx.beginPath();
        ctx.moveTo(x1, y1);
        ctx.lineTo(x2, y2);
        ctx.lineTo(p.x, p.y);
        ctx.stroke();
        if (p.headColor) {
          ctx.strokeStyle = p.headColor;
          ctx.globalAlpha = aBase;
          ctx.lineWidth = Math.max(0.85, size);
          ctx.beginPath();
          ctx.moveTo(x2, y2);
          ctx.lineTo(p.x, p.y);
          ctx.stroke();
        }
      } else {
        const radius = size * 2;
        if (radius <= 0) continue;
        if (op !== lastOp) { ctx.globalCompositeOperation = op; lastOp = op; }
        ctx.globalAlpha = alpha >= 1 ? 1 : alpha;
        ctx.drawImage(glowSprite(color), p.x - radius, p.y - radius, radius * 2, radius * 2);
      }
    }

    // 5. Brief crit impact flash (strictly limited to <= 0.12 alpha, respects vfxLevel)
    if (this.activeVfxLevel !== "low") {
      for (let i = 0; i < this.critFlashes.length; i++) {
        const cf = this.critFlashes[i];
        if (!cf.active) continue;
        const k = 1 - clamp01(cf.age / cf.duration);
        const alpha = Math.min(CRIT_FLASH_MAX_ALPHA, CRIT_FLASH_MAX_ALPHA * k);
        drawGlowXY(ctx, cf.color, cf.x, cf.y, cf.radiusPx * (1 + 0.25 * (1 - k)), alpha, true);
      }
    }

    this.lastFrameSheetDraws = this.sheetDrawsThisFrame;
    ctx.restore();
  }
}

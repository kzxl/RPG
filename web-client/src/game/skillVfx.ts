import { projectGroundRadius } from "./render/isoMath";
import type { Vec2Dto, VisualPingDto } from "../api/types";
import { getVfxSheetImage } from "./assetLoader";
import { playImpact } from "./gameAudio";
import { pixelFx } from "./render/pixelFx";
import { getVfxSheetEntry } from "./render/spriteSheetRegistry";
import { DAMAGE_LIGHT_COLORS, VFX_ACCENTS, VFX_ARCANE_PALETTE, VFX_PALETTES, type VfxPalette } from "./render/themeTokens";

/** Draws one additive flipbook frame from `VFX_COMBAT_SHEET` if loaded; returns true when rendered. */
function drawVfxFlipbook(
  ctx: CanvasRenderingContext2D,
  clipName: string,
  at: P,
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
  ctx.globalCompositeOperation = entry.blendMode;
  ctx.globalAlpha = Math.max(0, Math.min(1, alpha));
  ctx.drawImage(img, col * fw, clip.row * fh, fw, fh, at.x - sizePx / 2, at.y - sizePx / 2, sizePx, sizePx);
  ctx.restore();
  return true;
}

// Mirrors ISO_HALF_W / ISO_HALF_H in isoRenderer (kept local to avoid a circular import).
const HW = 32;
const HH = 16;
const { rx: ISO_RX, ry: ISO_RY } = projectGroundRadius(1, HW, HH);
const TAU = Math.PI * 2;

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
  backTailMeters = 0.5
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
  segments = 16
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
const clamp01 = (v: number) => Math.max(0, Math.min(1, v));
const easeOut = (t: number) => 1 - (1 - t) * (1 - t);
const lerpP = (a: P, b: P, t: number): P => ({ x: a.x + (b.x - a.x) * t, y: a.y + (b.y - a.y) * t });

function rgba(hex: string, a: number): string {
  const n = parseInt(hex.slice(1), 16);
  return `rgba(${(n >> 16) & 255},${(n >> 8) & 255},${n & 255},${a})`;
}

const glowCache = new Map<string, HTMLCanvasElement>();
function glowSprite(color: string): HTMLCanvasElement {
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
  return c;
}

function drawGlow(ctx: CanvasRenderingContext2D, color: string, at: P, radius: number, alpha: number, additive = true) {
  if (alpha <= 0 || radius <= 0) return;
  ctx.globalCompositeOperation = additive ? "lighter" : "source-over";
  ctx.globalAlpha = Math.min(1, alpha);
  ctx.drawImage(glowSprite(color), at.x - radius, at.y - radius, radius * 2, radius * 2);
}

function isoEllipse(ctx: CanvasRenderingContext2D, c: P, rMeters: number) {
  ctx.beginPath();
  const { rx, ry } = projectGroundRadius(rMeters, HW, HH);
  ctx.ellipse(c.x, c.y, Math.max(0.1, rx), Math.max(0.1, ry), 0, 0, TAU);
}

function drawRing(ctx: CanvasRenderingContext2D, c: P, rMeters: number, color: string, width: number, alpha: number) {
  if (alpha <= 0) return;
  ctx.globalCompositeOperation = "lighter";
  ctx.globalAlpha = Math.min(1, alpha);
  ctx.strokeStyle = color;
  ctx.lineWidth = width;
  isoEllipse(ctx, c, rMeters);
  ctx.stroke();
}

function drawDisc(ctx: CanvasRenderingContext2D, c: P, rMeters: number, color: string, alpha: number, additive = false) {
  if (alpha <= 0) return;
  ctx.globalCompositeOperation = additive ? "lighter" : "source-over";
  ctx.globalAlpha = Math.min(1, alpha);
  ctx.fillStyle = color;
  isoEllipse(ctx, c, rMeters);
  ctx.fill();
}

/** Wide faint halo under a thin bright core. */
function drawGlowLine(ctx: CanvasRenderingContext2D, pts: P[], pal: Pal, width: number, alpha: number) {
  if (alpha <= 0 || pts.length < 2) return;
  ctx.globalCompositeOperation = "lighter";
  ctx.lineCap = "round";
  ctx.lineJoin = "round";
  const pass = (color: string, w: number, a: number) => {
    ctx.globalAlpha = Math.min(1, a);
    ctx.strokeStyle = color;
    ctx.lineWidth = w;
    ctx.beginPath();
    ctx.moveTo(pts[0].x, pts[0].y);
    for (let i = 1; i < pts.length; i++) ctx.lineTo(pts[i].x, pts[i].y);
    ctx.stroke();
  };
  pass(pal.dark, width * 3.2, alpha * 0.35);
  pass(pal.mid, width * 1.6, alpha * 0.9);
  pass(pal.core, Math.max(1, width * 0.55), alpha);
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
  alpha: number;
  additive: boolean;
  gravity: number;
  drag: number;
  streak: boolean;
}

interface EmitOptions {
  at: P;
  colors: string[];
  speed?: [number, number];
  /** Velocity direction in iso pixels (its length is the speed when `speed` is omitted); omit for radial on the floor plane. */
  dir?: P;
  spreadRad?: number;
  flat?: boolean;
  life?: [number, number];
  size?: [number, number];
  sizeEnd?: number;
  alpha?: number;
  additive?: boolean;
  gravity?: number;
  drag?: number;
  streak?: boolean;
  jitter?: number;
}

interface CastInfo {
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
   * Pre-impact: a travelling glow from origin to center. Post-impact: a bright burst that settles into a
   * sustained glow for long-lived ground pools / novas.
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
  readonly lifetime = 0.2;
  constructor(sys: SkillVfxSystem, cast: CastInfo, private at: P, private scale: number) {
    super(sys, cast);
  }
  update() {}
  /** Sub-flash of a parent effect whose own light already covers the burst. */
  light(): boolean {
    return false;
  }
  draw(ctx: CanvasRenderingContext2D) {
    const t = this.phase(0, 0.18);
    drawGlow(ctx, this.pal.core, this.at, (14 + 46 * easeOut(t)) * this.scale, 1 - t);
    drawGlow(ctx, this.pal.mid, this.at, (30 + 70 * easeOut(t)) * this.scale, 0.6 * (1 - t));
  }
}

/** Flash + spark burst: the standard "it hit" punctuation. */
function burst(sys: SkillVfxSystem, cast: CastInfo, at: P, scale: number, sparks = 36) {
  sys.add(new Flash(sys, cast, at, scale));
  sys.emit(Math.round(sparks * scale), {
    at,
    colors: [cast.pal.core, cast.pal.mid, cast.pal.dark],
    speed: [140 * scale, 320 * scale],
    life: [0.3, 0.55],
    size: [2, 4.5],
    sizeEnd: 0.2,
    gravity: 320,
    drag: 3,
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
  private posTo(target: P): P {
    const p = clamp01(this.age / this.flight);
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
    for (const target of this.targets) {
      const at = this.posTo(target);
      this.sys.emit(this.sys.rate(140 * rateScale, dt), { at, colors: [pal.core, pal.mid, pal.mid, pal.dark], speed: [10, 45], life: [0.25, 0.45], size: [3, 6], sizeEnd: 0, gravity: -40, jitter: 5 });
      this.sys.emit(this.sys.rate(34 * rateScale, dt), { at, colors: [VFX_ACCENTS.smokeAsh], speed: [5, 20], life: [0.45, 0.7], size: [10, 16], sizeEnd: 1.6, gravity: -28, additive: false, alpha: 0.32 });
    }
    if (this.age >= this.flight) {
      this.exploded = true;
      const sparks = Math.max(14, Math.round(40 / Math.sqrt(this.targets.length)));
      for (let i = 0; i < this.targets.length; i++) {
        const c = this.targets[i];
        const s = (i === 0 ? 1.25 : 0.9) * this.cast.power;
        burst(this.sys, this.cast, c, s, sparks);
        if (i === 0) {
          this.sys.emit(14, { at: c, colors: [VFX_ACCENTS.smokeEmber, VFX_ACCENTS.smokeChar], speed: [20, 70], life: [0.55, 0.85], size: [18, 28], sizeEnd: 1.6, gravity: -24, drag: 2, additive: false, alpha: 0.45, jitter: 10 });
        }
      }
      this.sys.impact(this.cast, 1);
    }
  }
  draw(ctx: CanvasRenderingContext2D) {
    const pal = this.pal;
    const pw = this.cast.power;
    if (!this.exploded) {
      const pop = 1 + 1.2 * Math.max(0, 1 - this.age / 0.08);
      const pulse = 1 + 0.12 * Math.sin(this.age * 40);
      for (const target of this.targets) {
        const at = this.posTo(target);
        drawGlow(ctx, pal.mid, at, 85 * pw, 0.2);
        drawGlow(ctx, pal.mid, at, 20 * pw * pop * pulse, 1);
        drawGlow(ctx, pal.core, at, 9 * pw * pop, 1);
      }
      return;
    }
    const c = this.cast.center;
    drawGlow(ctx, pal.mid, c, 130 * pw, 0.5 * (1 - clamp01(this.impactAge / 0.42)));
    const t = clamp01(this.impactAge / 0.32);
    if (t < 1) {
      drawVfxFlipbook(ctx, "fire_burst", { x: c.x, y: c.y - 10 }, 118 * pw, t, 0.9);
      const e = easeOut(t);
      const strokeBoost = this.cast.crit ? 1.2 : 1;
      drawRing(ctx, c, this.r * e, pal.mid, (6 - 5 * t) * strokeBoost, 1 - t);
      drawRing(ctx, c, this.r * 0.65 * e, pal.core, 2, 0.6 * (1 - t));
      for (let i = 1; i < this.targets.length; i++) {
        drawRing(ctx, this.targets[i], 0.9 * e, pal.mid, 3 - 2 * t, 0.85 * (1 - t));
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
    const reach = this.r * ISO_RX;
    this.sys.emit(Math.round(70 * this.cast.power), { at: c, colors: [pal.core, pal.mid, pal.dark], speed: [reach * 5, reach * 6.5], flat: true, life: [0.35, 0.5], size: [2.5, 4.5], sizeEnd: 0.3, drag: 6, streak: true });
    this.sys.emit(22, { at: c, colors: [pal.mid, pal.dark], speed: [reach * 2, reach * 3], flat: true, life: [0.7, 1.0], size: [16, 26], sizeEnd: 1.6, drag: 4, alpha: 0.12 });
    for (let i = 0; i < 30; i++) {
      this.sys.emit(1, { at: pointInDisc(c, this.r * 0.8), colors: [pal.core, pal.mid], speed: [10, 40], life: [0.5, 0.9], size: [1.5, 3], gravity: -50 });
    }
    burst(this.sys, this.cast, c, 1.1 * this.cast.power, 24);
    this.sys.impact(this.cast, 1);
  }
  draw(ctx: CanvasRenderingContext2D) {
    const c = this.cast.center;
    const pal = this.pal;
    const floor = 1 - this.phase(0.25, 0.85);
    drawDisc(ctx, c, this.r, pal.mid, 0.2 * floor, true);
    drawRing(ctx, c, this.r, pal.core, 1.5, 0.35 * floor);
    drawGlow(ctx, pal.mid, c, this.r * ISO_RX * 1.2, 0.3 * (1 - this.phase(0, 0.5)));
    const t = this.phase(0, 0.28);
    if (t < 1) {
      drawVfxFlipbook(ctx, "frost_shatter", c, this.r * ISO_RX * 1.45, t, 0.85);
      const e = easeOut(t);
      drawRing(ctx, c, this.r * e, pal.core, 9 - 7 * t, 1 - t);
      drawRing(ctx, c, this.r * e * 0.82, pal.mid, 3, 0.7 * (1 - t));
    }
    const t2 = this.phase(0.07, 0.3);
    if (t2 > 0 && t2 < 1) drawRing(ctx, c, this.r * easeOut(t2) * 0.65, pal.dark, 2, 0.8 * (1 - t2));
  }
}

class LightningBolt extends Effect {
  private static readonly Strikes = [0, 0.3, 0.6];
  private static readonly Visible = 0.14;
  readonly lifetime = 1.1;
  private fired = 0;
  private regen = 0;
  private bolt: P[] = [];
  private branch: P[] = [];
  private get from(): P {
    return { x: this.cast.origin.x, y: this.cast.origin.y - 24 };
  }
  private get to(): P {
    return { x: this.cast.center.x, y: this.cast.center.y - 10 };
  }
  private reshape() {
    const len = Math.hypot(this.to.x - this.from.x, this.to.y - this.from.y);
    this.bolt = jagged(this.from, this.to, Math.max(6, Math.round(len / 18)), Math.min(26, 8 + len * 0.06));
    const fork = this.bolt[Math.floor(this.bolt.length * rand(0.3, 0.7))];
    this.branch = jagged(fork, { x: fork.x + rand(-50, 50), y: fork.y + rand(-10, 40) }, 4, 10);
  }
  update(dt: number) {
    const strikes = LightningBolt.Strikes;
    while (this.fired < strikes.length && this.age >= strikes[this.fired]) {
      burst(this.sys, this.cast, this.cast.center, 0.8 * this.cast.power, 22);
      this.sys.impact(this.cast, this.fired === 0 ? 1 : 0.4);
      this.fired++;
      this.reshape();
    }
    this.regen -= dt;
    if (this.regen <= 0) {
      this.regen = 0.04;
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
    const s = this.activeStrike();
    if (s < 0) return;
    const a = 1 - (this.age - s) / LightningBolt.Visible;
    const pal = this.pal;
    drawGlowLine(ctx, this.bolt, pal, 3.2 * this.cast.power, a);
    drawGlowLine(ctx, this.branch, pal, 1.6, a * 0.8);
    drawGlow(ctx, pal.mid, this.to, 110, 0.5 * a);
    drawGlow(ctx, pal.core, this.from, 18, a);
  }
}

class PoisonCloud extends Effect {
  private static readonly EmitDuration = 0.22;
  readonly lifetime = 0.62;
  private started = false;
  private get r() {
    return Math.max(1.5, this.cast.radius);
  }
  update(dt: number) {
    const c = this.cast.center;
    if (!this.started) {
      this.started = true;
      this.sys.emit(20, { at: c, colors: [TOXIC, ROT], speed: [this.r * ISO_RX * 1.8, this.r * ISO_RX * 2.5], flat: true, life: [0.35, 0.52], size: [24, 36], sizeEnd: 1.4, drag: 3.5, additive: false, alpha: 0.42 });
      this.sys.impact(this.cast, 1);
    }
    if (this.age >= PoisonCloud.EmitDuration) return;
    for (let i = this.sys.rate(26, dt); i > 0; i--) {
      this.sys.emit(1, { at: pointInDisc(c, this.r * 0.85), colors: [TOXIC, ROT], speed: [4, 14], life: [0.3, 0.48], size: [26, 44], sizeEnd: 1.4, gravity: -12, additive: false, alpha: 0.28 });
    }
    for (let i = this.sys.rate(18, dt); i > 0; i--) {
      this.sys.emit(1, { at: pointInDisc(c, this.r * 0.8), colors: [VFX_ACCENTS.toxicHighlight, TOXIC], speed: [4, 12], life: [0.28, 0.45], size: [2, 4], gravity: -55 });
    }
  }
  draw(ctx: CanvasRenderingContext2D) {
    const c = this.cast.center;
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
  private shards: Array<{ at: P; start: number; landed: boolean }> = [];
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
      this.shards.push({ at, start: i * Emberfall.Stagger, landed: false });
    }
  }
  update(dt: number) {
    this.shards.forEach((s, i) => {
      if (s.landed || this.age < s.start + this.fall) return;
      s.landed = true;
      burst(this.sys, this.cast, s.at, (i === 0 ? 1.1 : 0.7) * this.cast.power, 24);
      this.sys.impact(this.cast, i === 0 ? 1 : 0.3);
    });
    if (this.age < this.fall || this.age > this.lastLanding + Emberfall.Burn) return;
    const pal = this.pal;
    for (let i = this.sys.rate(34, dt); i > 0; i--) {
      this.sys.emit(1, { at: pointInDisc(this.cast.center, this.r * 0.8), colors: [pal.core, pal.mid, pal.dark], speed: [8, 28], life: [0.22, 0.4], size: [2, 4], gravity: -90 });
    }
  }
  draw(ctx: CanvasRenderingContext2D) {
    const pal = this.pal;
    const c = this.cast.center;
    const burn = this.phase(this.fall, 0.08) * (1 - this.phase(this.fall + 0.15, 0.45));
    if (burn > 0.005) {
      drawDisc(ctx, c, this.r, pal.dark, 0.28 * burn);
      drawRing(ctx, c, this.r, pal.mid, 2, 0.5 * burn);
      drawGlow(ctx, pal.mid, c, this.r * ISO_RX, 0.25 * burn);
    }

    const H = Emberfall.Height;
    const slant = { x: 0.35 * H, y: -H };
    const slantLen = Math.hypot(slant.x, slant.y);
    for (const s of this.shards) {
      if (s.landed || this.age < s.start) continue;
      const p = (this.age - s.start) / this.fall;
      const k = 1 - p * p;
      const head = { x: s.at.x + slant.x * k, y: s.at.y + slant.y * k };
      const tail = { x: head.x + (slant.x / slantLen) * 46, y: head.y + (slant.y / slantLen) * 46 };
      drawGlowLine(ctx, [tail, head], pal, 4 * this.cast.power, 1);
      drawGlow(ctx, pal.core, head, 9 * this.cast.power, 1);
      drawDisc(ctx, s.at, 0.35 + 0.3 * p, pal.mid, 0.25 * p, true);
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
    const n = 18;
    for (let i = 0; i <= n * upTo; i++) {
      const t = i / n;
      const u = 1 - t;
      pts.push({
        x: u * u * a.x + 2 * u * t * ctrl.x + t * t * b.x + rand(-2.5, 2.5),
        y: u * u * a.y + 2 * u * t * ctrl.y + t * t * b.y + rand(-2.5, 2.5),
      });
    }
    return pts;
  }
  update() {
    if (this.hit || this.age < 0.06) return;
    this.hit = true;
    const sparks = Math.max(12, Math.round(30 / Math.sqrt(this.targets.length)));
    for (let i = 0; i < this.targets.length; i++) {
      burst(this.sys, { ...this.cast, pal: ARCANE }, this.targets[i], (i === 0 ? 1.0 : 0.8) * this.cast.power, sparks);
    }
    this.sys.impact(this.cast, 1);
  }
  draw(ctx: CanvasRenderingContext2D) {
    const sweep = easeOut(this.phase(0, 0.08));
    const fade = 1 - this.phase(0.1, 0.25);
    if (fade <= 0.005) return;
    drawDisc(ctx, this.cast.center, this.r, ARCANE.dark, 0.14 * fade);
    drawRing(ctx, this.cast.center, this.r, ARCANE.mid, 1.5, 0.45 * fade);
    for (let i = 0; i < this.targets.length; i++) {
      const sideSign = (i % 2 === 0 ? 1 : -1) * this.side;
      const pts = this.curveTo(this.targets[i], sweep, sideSign);
      drawGlowLine(ctx, pts, ARCANE, (i === 0 ? 4.5 : 3.4) * this.cast.power, fade);
      if (pts.length) drawGlow(ctx, ARCANE.core, pts[pts.length - 1], 16, fade);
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
    burst(sys, cast, cast.center, 0.8 * cast.power, 16);
    sys.impact(cast, 1);
  }
  update() {
    if (this.shattered || this.age < ColdSnap.Shatter) return;
    this.shattered = true;
    const pal = this.pal;
    for (const s of this.spikes) {
      this.sys.emit(10, { at: { x: s.base.x, y: s.base.y - s.h * 0.5 }, colors: [pal.core, pal.mid, pal.dark], speed: [80, 220], life: [0.4, 0.6], size: [2, 4], gravity: 420, drag: 1.5, streak: true, jitter: s.h * 0.3 });
    }
    this.sys.impact(this.cast, 0.35);
  }
  draw(ctx: CanvasRenderingContext2D) {
    const pal = this.pal;
    const c = this.cast.center;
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
  constructor(sys: SkillVfxSystem, cast: CastInfo) {
    super(sys, cast);
    this.sectorIso = acidSpraySectorPoints(cast.originW, cast.centerW, this.reach, this.coneDeg, 16).map(iso);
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
  /** Random direction inside the cone; compensates drag so droplets coast the full cone reach on the ground plane. */
  private velocity(scale: number): P {
    const d = isoDir(this.worldAngle + rand(-this.halfAngle, this.halfAngle));
    return { x: d.x * scale, y: d.y * scale };
  }
  update(dt: number) {
    const pal = this.pal;
    const start = { x: this.cast.origin.x, y: this.cast.origin.y - 10 };
    const dropletBase = (this.reach * 4) / (1 - Math.exp(-4 * 0.52));
    const mistBase = (this.reach * 3) / (1 - Math.exp(-3 * 0.65));
    if (this.age < 0.25) {
      for (let i = this.sys.rate(380, dt); i > 0; i--) {
        const dir = this.velocity(dropletBase * rand(0.75, 1.05));
        this.sys.emit(1, { at: start, colors: [pal.core, pal.mid, pal.dark], dir, spreadRad: 0, life: [0.45, 0.58], size: [2, 4], sizeEnd: 0.5, drag: 4, gravity: 0, streak: true });
      }
      for (let i = this.sys.rate(40, dt); i > 0; i--) {
        const dir = this.velocity(mistBase * rand(0.55, 0.98));
        this.sys.emit(1, { at: start, colors: [TOXIC, VFX_ACCENTS.acidMist], dir, spreadRad: 0, life: [0.55, 0.8], size: [14, 22], sizeEnd: 1.6, drag: 3, additive: false, alpha: 0.3 });
      }
    }
    if (!this.hit && this.age >= Math.max(0.05, this.cast.delay)) {
      this.hit = true;
      for (const at of this.cast.hitPts) {
        this.sys.emit(12, { at, colors: [pal.core, pal.mid], speed: [40, 120], life: [0.3, 0.5], size: [2, 3.5], gravity: 260, streak: true });
      }
      this.sys.impact(this.cast, 1);
    }
  }
  draw(ctx: CanvasRenderingContext2D) {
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
  private static readonly Travel = 0.3;
  private static readonly FallbackWidth = 2.0;
  readonly lifetime = 1.0;
  private hit = false;
  private get width() {
    return this.cast.lineWidthMeters > 0 ? this.cast.lineWidthMeters : ChaosWave.FallbackWidth;
  }
  private get halfWidth() {
    return Math.max(0.5, this.width * 0.5);
  }
  private get length() {
    return this.cast.rangeMeters > 0 ? this.cast.rangeMeters : Math.max(3, this.cast.radius);
  }
  private geometry(dist: number) {
    const o = this.cast.originW;
    let dx = this.cast.centerW.x - o.x;
    let dy = this.cast.centerW.y - o.y;
    const len = Math.hypot(dx, dy);
    if (len > 1e-4) { dx /= len; dy /= len; } else { dx = 1; dy = 0; }
    const hw = this.halfWidth;
    const px = -dy * hw;
    const py = dx * hw;
    const at = (d: number, side: number, bow = 0) =>
      iso({ x: o.x + dx * (d + bow) + px * side, y: o.y + dy * (d + bow) + py * side });
    return { at, dirIso: iso({ x: dx, y: dy }), front: iso({ x: o.x + dx * dist, y: o.y + dy * dist }) };
  }
  update(dt: number) {
    const pal = this.pal;
    const dist = this.length * easeOut(this.phase(0, ChaosWave.Travel));
    const g = this.geometry(dist);
    if (this.age < ChaosWave.Travel + 0.05) {
      for (let i = this.sys.rate(220, dt); i > 0; i--) {
        const at = g.at(dist, rand(-1, 1));
        this.sys.emit(1, { at, colors: [pal.core, pal.mid, pal.dark], speed: [20, 70], dir: g.dirIso, spreadRad: 0.8, life: [0.3, 0.55], size: [2, 4], sizeEnd: 0.2, gravity: -60 });
      }
      for (let i = this.sys.rate(50, dt); i > 0; i--) {
        this.sys.emit(1, { at: g.at(dist * rand(0.2, 1), rand(-0.9, 0.9)), colors: [pal.dark, VFX_ACCENTS.voidSmoke], speed: [5, 20], life: [0.7, 1.0], size: [14, 22], sizeEnd: 1.5, gravity: -20, additive: false, alpha: 0.4 });
      }
    }
    if (!this.hit && this.age >= this.cast.delay) {
      this.hit = true;
      this.sys.impact(this.cast, 1);
    }
  }
  draw(ctx: CanvasRenderingContext2D) {
    const pal = this.pal;
    const dist = this.length * easeOut(this.phase(0, ChaosWave.Travel));
    const fade = 1 - this.phase(0.3, 0.6);
    const g = this.geometry(dist);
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
    if (this.age < ChaosWave.Travel + 0.15) {
      const arc: P[] = [];
      for (let i = 0; i <= 10; i++) {
        const side = -1 + (2 * i) / 10;
        arc.push(g.at(dist, side, 0.25 * Math.cos(side * Math.PI * 0.5)));
      }
      const frontFade = 1 - this.phase(ChaosWave.Travel, 0.15);
      drawGlowLine(ctx, arc, pal, 5 * this.cast.power, frontFade);
      drawGlow(ctx, pal.mid, g.front, 90, 0.45 * frontFade);
    }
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
    return this.cast.radius;
  }
  update(dt: number) {
    const c = this.cast.center;
    if (this.age < EnergyVortex.Implode) {
      for (let i = this.sys.rate(120, dt); i > 0; i--) {
        const a = rand(0, TAU);
        const at = { x: c.x + Math.cos(a) * this.r * ISO_RX, y: c.y + Math.sin(a) * this.r * ISO_RY };
        const inward = { x: c.x - at.x, y: c.y - at.y };
        const swirl = { x: -inward.y * 2, y: inward.x * 0.5 };
        this.sys.emit(1, { at, colors: [ARCANE.core, ARCANE.mid, ARCANE.dark], dir: { x: inward.x * 2.2 + swirl.x, y: inward.y * 2.2 + swirl.y }, spreadRad: 0, life: [0.35, 0.45], size: [2, 3.5], sizeEnd: 0.3, streak: true });
      }
      return;
    }
    if (this.imploded) return;
    this.imploded = true;
    const cast = { ...this.cast, pal: ARCANE };
    burst(this.sys, cast, c, 1.4 * this.cast.power, 44);
    this.sys.emit(30, { at: c, colors: [ARCANE.core, ARCANE.mid], speed: [this.r * ISO_RX * 3, this.r * ISO_RX * 4], flat: true, life: [0.3, 0.45], size: [2.5, 4], drag: 5, streak: true });
    this.sys.impact(this.cast, 0.6);
  }
  draw(ctx: CanvasRenderingContext2D) {
    const c = this.cast.center;
    const build = this.phase(0, EnergyVortex.Implode);
    const fade = this.age < EnergyVortex.Implode ? 1 : 1 - this.phase(EnergyVortex.Implode, 0.4);
    const rr = this.r * (1 - 0.6 * build);
    // The swirl contracts decoratively; the outer boundary remains at the ping radius.
    drawRing(ctx, c, this.r, ARCANE.mid, 1.5, 0.5 * fade);
    drawDisc(ctx, c, rr, ARCANE.dark, 0.35 * fade);
    ctx.globalCompositeOperation = "lighter";
    for (let i = 0; i < 3; i++) {
      const rot = this.age * (5 + i * 2) + (i * TAU) / 3;
      ctx.globalAlpha = 0.85 * fade;
      ctx.strokeStyle = i === 0 ? ARCANE.core : ARCANE.mid;
      ctx.lineWidth = 3 - i * 0.6;
      ctx.beginPath();
      ctx.ellipse(c.x, c.y, rr * ISO_RX * (1 - i * 0.18), rr * ISO_RY * (1 - i * 0.18), 0, rot, rot + Math.PI * 0.9);
      ctx.stroke();
    }
    drawGlow(ctx, ARCANE.mid, c, 30 + 60 * build, 0.6 * fade);
    drawGlow(ctx, ARCANE.core, c, 8 + 14 * build, fade);
  }
}

/** Melee basic attack: a quick crescent swept across the target, facing away from the hero. */
class BasicSlash extends Effect {
  readonly lifetime = 0.32;
  private hit = false;
  private readonly side = Math.random() < 0.5 ? -1 : 1;
  update() {
    if (this.hit || this.age < 0.05) return;
    this.hit = true;
    burst(this.sys, this.cast, this.cast.center, 0.55 * this.cast.power, 14);
    this.sys.impact(this.cast, 1);
  }
  draw(ctx: CanvasRenderingContext2D) {
    const c = { x: this.cast.center.x, y: this.cast.center.y - 18 };
    const facing = Math.atan2(c.y - this.cast.origin.y, c.x - this.cast.origin.x);
    const sweep = easeOut(this.phase(0, 0.09));
    const fade = 1 - this.phase(0.08, 0.22);
    const arc = Math.PI * 0.85;
    const start = facing - (arc / 2) * this.side;
    const pts: P[] = [];
    for (let i = 0; i <= 12 * sweep; i++) {
      const a = start + ((arc * i) / 12) * this.side;
      pts.push({ x: c.x + Math.cos(a) * 30, y: c.y + Math.sin(a) * 15 });
    }
    drawGlowLine(ctx, pts, this.pal, 3.2 * this.cast.power, fade);
    drawVfxFlipbook(ctx, "slash_arc", c, 78 * this.cast.power, this.phase(0, 0.28), fade * 0.85);
  }
}

/** SKL011 Iron Cleave: wide 100-degree steel & crimson cone slash that applies Bleed. */
class IronCleave extends Effect {
  readonly lifetime = 0.48;
  private hit = false;
  update() {
    if (this.hit || this.age < Math.max(0.06, this.cast.delay * 0.6)) return;
    this.hit = true;
    burst(this.sys, this.cast, this.cast.center, 0.9 * this.cast.power, 22);
    this.sys.emit(10, { at: this.cast.center, colors: ["#f87171", "#dc2626", "#7f1d1d"], speed: [60, 150], life: [0.25, 0.5], size: [2, 3.5], gravity: 240, streak: true });
    this.sys.impact(this.cast, 1);
  }
  draw(ctx: CanvasRenderingContext2D) {
    const o = { x: this.cast.origin.x, y: this.cast.origin.y - 16 };
    const c = { x: this.cast.center.x, y: this.cast.center.y - 16 };
    const facing = Math.atan2(c.y - o.y, c.x - o.x);
    const sweep = easeOut(this.phase(0, 0.14));
    const fade = 1 - this.phase(0.14, 0.34);
    const rMeters = Math.max(2.2, this.cast.radius);
    const arc = (100 * Math.PI) / 180;
    const start = facing - arc / 2;
    const pts: P[] = [];
    for (let i = 0; i <= 16 * sweep; i++) {
      const a = start + (arc * i) / 16;
      pts.push({ x: o.x + Math.cos(a) * rMeters * 28, y: o.y + Math.sin(a) * rMeters * 14 });
    }
    drawGlowLine(ctx, pts, { core: "#fff1f2", mid: "#dc2626", dark: "#7f1d1d" }, 5.2 * this.cast.power, fade);
    drawVfxFlipbook(ctx, "slash_arc", lerpP(o, c, 0.6), rMeters * 46, this.phase(0, 0.38), fade * 0.95);
  }
}

/** SKL012 Sundering Strike: heavy overhead impact with cracked shockwave and stun ring. */
class SunderingStrike extends Effect {
  readonly lifetime = 0.72;
  private hit = false;
  update() {
    if (this.hit || this.age < Math.max(0.08, this.cast.delay)) return;
    this.hit = true;
    burst(this.sys, this.cast, this.cast.center, 1.3 * this.cast.power, 32);
    this.sys.emit(16, { at: this.cast.center, colors: ["#f2c464", "#d97706", "#78350f"], speed: [80, 190], flat: true, life: [0.35, 0.65], size: [2.5, 4.5], gravity: 280, streak: true });
    this.sys.impact(this.cast, 1.25);
  }
  draw(ctx: CanvasRenderingContext2D) {
    const c = this.cast.center;
    const t = this.phase(Math.max(0.06, this.cast.delay * 0.8), 0.52);
    if (!this.hit) {
      drawGlow(ctx, "#f2c464", { x: c.x, y: c.y - 24 }, 28 * this.cast.power, 0.7);
      return;
    }
    const e = easeOut(t);
    const fade = 1 - t;
    drawRing(ctx, c, (0.4 + 1.9 * e) * this.cast.power, "#e8c36a", 6 - 4.5 * t, fade);
    drawRing(ctx, c, (0.25 + 1.15 * e) * this.cast.power, "#dc2626", 3 - 2 * t, fade * 0.85);
    drawVfxFlipbook(ctx, "crit_impact", { x: c.x, y: c.y - 10 }, 108 * this.cast.power, t, fade);
  }
}

/** Ranged basic attack: a streaking arrow (bow) or a small arcane bolt (wand) that pops on arrival. */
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
    if (this.bolt) this.sys.emit(this.sys.rate(90, dt), { at: this.pos(this.age / this.flight), colors: [pal.core, pal.mid], speed: [5, 25], life: [0.15, 0.3], size: [2, 3.5], sizeEnd: 0 });
    if (this.age < this.flight) return;
    this.landed = true;
    burst(this.sys, { ...this.cast, pal }, this.pos(1), 0.5 * this.cast.power, 12);
    this.sys.impact(this.cast, 1);
  }
  draw(ctx: CanvasRenderingContext2D) {
    if (this.landed) return;
    const t = this.age / this.flight;
    const head = this.pos(t);
    if (this.bolt) {
      drawGlow(ctx, this.pal.mid, head, 16 * this.cast.power, 0.9);
      drawGlow(ctx, this.pal.core, head, 6 * this.cast.power, 1);
      return;
    }
    drawGlowLine(ctx, [this.pos(t - 0.18), head], this.pal, 1.6, 1);
  }
}

class GenericBurst extends Effect {
  readonly lifetime = 0.8;
  private fired = false;
  update() {
    if (this.fired || this.age < this.cast.delay) return;
    this.fired = true;
    burst(this.sys, this.cast, this.cast.center, this.cast.power, 30);
    this.sys.impact(this.cast, 1);
  }
  draw(ctx: CanvasRenderingContext2D) {
    if (!this.fired) return;
    const t = this.phase(this.cast.delay, 0.35);
    if (t < 1) drawRing(ctx, this.cast.center, Math.max(1, this.cast.radius) * easeOut(t), this.pal.mid, 4 - 3 * t, 1 - t);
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
 * server, this only decides how a cast looks and feels (particles, screen shake, hit flash, VFX hitstop).
 */
export class SkillVfxSystem {
  private particles: Particle[] = [];
  private effects: Effect[] = [];
  private seen = new Map<number, number>();
  private trauma = 0;
  private hitStop = 0;
  private flashes = new Map<string, number>();
  private lightPool: VfxLightSource[] = [];
  readonly shake: P = { x: 0, y: 0 };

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
      power: crit ? 1.4 : 1,
    };
    const Ctor = SKILL_EFFECTS[cast.skillId] ?? GenericBurst;
    this.add(new Ctor(this, cast));
  }

  add(effect: Effect) {
    this.effects.push(effect);
  }

  /** Probabilistic per-frame count for a continuous emission rate. */
  rate(perSecond: number, dt: number): number {
    const n = perSecond * dt;
    return Math.floor(n) + (Math.random() < n % 1 ? 1 : 0);
  }

  emit(count: number, o: EmitOptions) {
    for (let i = 0; i < count; i++) {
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
      const j = o.jitter ?? 0;
      const size = o.size ? rand(o.size[0], o.size[1]) : 3;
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
        alpha: o.alpha ?? 1,
        additive: o.additive ?? true,
        gravity: o.gravity ?? 0,
        drag: o.drag ?? 0,
        streak: o.streak ?? false,
      });
    }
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
   * meters, at most `maxLights` entries. Zero-allocation after warm-up: appended objects come from an
   * internal pool and are overwritten by the next call, so consume them before collecting again.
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

  update(realDt: number) {
    const dt = this.hitStop > 0 ? realDt * 0.05 : realDt;
    this.hitStop = Math.max(0, this.hitStop - realDt);

    this.trauma = Math.max(0, this.trauma - 1.8 * realDt);
    const s = this.trauma * this.trauma * 14;
    this.shake.x = rand(-1, 1) * s;
    this.shake.y = rand(-1, 1) * s;
    for (const [id, t] of this.flashes) {
      if (t - realDt <= 0) this.flashes.delete(id);
      else this.flashes.set(id, t - realDt);
    }

    for (const e of this.effects) {
      e.age += dt;
      e.update(dt);
    }
    this.effects = this.effects.filter((e) => e.age < e.lifetime);

    for (const p of this.particles) {
      p.age += dt;
      const damp = Math.exp(-p.drag * dt);
      p.vx *= damp;
      p.vy = p.vy * damp + p.gravity * dt;
      p.x += p.vx * dt;
      p.y += p.vy * dt;
    }
    this.particles = this.particles.filter((p) => p.age < p.life);
    if (this.particles.length > 2500) this.particles.splice(0, this.particles.length - 2500);
  }

  /** Expects the context already translated so iso pixel (0,0) sits at world origin on screen. */
  draw(ctx: CanvasRenderingContext2D) {
    ctx.save();
    for (const e of this.effects) e.draw(ctx);
    // Particles: only touch globalCompositeOperation / lineCap when they actually change.
    let lastOp: GlobalCompositeOperation | null = null;
    let lineCapSet = false;
    for (const p of this.particles) {
      const t = p.age / p.life;
      const alpha = p.alpha * (1 - t * t);
      if (alpha <= 0) continue;
      const color = p.colors[Math.min(p.colors.length - 1, Math.floor(t * p.colors.length))];
      const size = p.size + (p.sizeEnd - p.size) * t;
      const op: GlobalCompositeOperation = p.additive ? "lighter" : "source-over";
      if (p.streak) {
        if (op !== lastOp) { ctx.globalCompositeOperation = op; lastOp = op; }
        if (!lineCapSet) { ctx.lineCap = "round"; lineCapSet = true; }
        ctx.globalAlpha = Math.min(1, alpha);
        ctx.strokeStyle = color;
        ctx.lineWidth = Math.max(0.5, size);
        ctx.beginPath();
        ctx.moveTo(p.x - p.vx * 0.035, p.y - p.vy * 0.035);
        ctx.lineTo(p.x, p.y);
        ctx.stroke();
      } else {
        const radius = size * 2;
        if (radius <= 0) continue;
        if (op !== lastOp) { ctx.globalCompositeOperation = op; lastOp = op; }
        ctx.globalAlpha = Math.min(1, alpha);
        ctx.drawImage(glowSprite(color), p.x - radius, p.y - radius, radius * 2, radius * 2);
      }
    }
    ctx.restore();
  }
}

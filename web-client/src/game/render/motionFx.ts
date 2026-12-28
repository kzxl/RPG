import { FOOT_OFFSET } from "./actorFrames";
import type { Vec2Dto } from "../../api/types";
import type { Pose, SpriteSource } from "./entityAnimator";

const MAX_PUFFS = 220;
const DUST_SPRITE_SIZE = 48;
const DUST_VARIANTS = 3;
const MAX_GHOSTS = 3;
const GHOST_INTERVAL_SEC = 0.055;
const GHOST_LIFE_SEC = 0.19;

/** Tuned footstep dust alphas (~45% lower than brief 28's 0.56/0.38) while keeping hard-stop skid puffs strong. */
export const HERO_FOOTSTEP_ALPHA = 0.3;
export const OTHER_FOOTSTEP_ALPHA = 0.21;
export const SKID_PUFF_ALPHA = 0.62;
export const FOOTSTEP_FADE_POWER = 2.45;
export const SKID_FADE_POWER = 1.45;

interface Puff {
  x: number;
  y: number;
  age: number;
  life: number;
  size: number;
  driftX: number;
  driftY: number;
  alpha: number;
  rgb: string;
  variant: number;
  rot: number;
  aspect: number;
  fadePow: number;
}

interface AfterimageGhost {
  active: boolean;
  worldX: number;
  worldY: number;
  w: number;
  h: number;
  facing: number;
  sprite: SpriteSource | null;
  dx: number;
  dy: number;
  rot: number;
  sx: number;
  sy: number;
  age: number;
  life: number;
}

const rand = (min: number, max: number) => min + Math.random() * (max - min);
const dustSpriteCache = new Map<string, HTMLCanvasElement>();
const scratchWorld: Vec2Dto = { x: 0, y: 0 };
const scratchGhostPose: Pose = { dx: 0, dy: 0, rot: 0, sx: 1, sy: 1, alpha: 1, tintRed: 0, flashWhite: 0, gray: 0 };

/** Irregular multi-lobe wispy puff shapes (x, y, radius, alpha) in normalized [0..1] sprite coords. */
const DUST_VARIANT_LOBES: ReadonlyArray<ReadonlyArray<readonly [number, number, number, number]>> = [
  [
    [0.42, 0.52, 0.34, 0.52],
    [0.64, 0.44, 0.28, 0.42],
    [0.52, 0.64, 0.26, 0.32],
  ],
  [
    [0.36, 0.46, 0.3, 0.48],
    [0.58, 0.56, 0.34, 0.46],
    [0.68, 0.38, 0.22, 0.3],
    [0.34, 0.64, 0.2, 0.26],
  ],
  [
    [0.5, 0.44, 0.32, 0.5],
    [0.34, 0.58, 0.26, 0.38],
    [0.68, 0.56, 0.24, 0.34],
  ],
];

function getDustSprite(rgb: string, variant = 0): HTMLCanvasElement | null {
  const v = ((variant % DUST_VARIANTS) + DUST_VARIANTS) % DUST_VARIANTS;
  const key = `${rgb}:${v}`;
  const cached = dustSpriteCache.get(key);
  if (cached) return cached;
  if (typeof document === "undefined") return null;
  const c = document.createElement("canvas");
  c.width = DUST_SPRITE_SIZE;
  c.height = DUST_SPRITE_SIZE;
  const g = c.getContext("2d");
  if (!g || typeof g.createRadialGradient !== "function") return null;
  const lobes = DUST_VARIANT_LOBES[v];
  for (let i = 0; i < lobes.length; i++) {
    const [nx, ny, nr, na] = lobes[i];
    const cx = nx * DUST_SPRITE_SIZE;
    const cy = ny * DUST_SPRITE_SIZE;
    const r = nr * DUST_SPRITE_SIZE;
    const grad = g.createRadialGradient(cx, cy, r * 0.05, cx, cy, r);
    grad.addColorStop(0, `rgba(${rgb},${na})`);
    grad.addColorStop(0.5, `rgba(${rgb},${(na * 0.42).toFixed(3)})`);
    grad.addColorStop(1, `rgba(${rgb},0)`);
    g.fillStyle = grad;
    g.fillRect(0, 0, DUST_SPRITE_SIZE, DUST_SPRITE_SIZE);
  }
  dustSpriteCache.set(key, c);
  return c;
}

/** Footstep/skid dust and fast-run cloak afterimages anchored in world space with pooled zero-alloc slots. */
export class MotionFx {
  private readonly puffs: Puff[] = [];
  private puffCount = 0;
  private readonly ghosts: AfterimageGhost[] = [];
  private ghostCursor = 0;
  private ghostTimer = 0;

  constructor() {
    for (let i = 0; i < MAX_PUFFS; i++) {
      this.puffs.push({
        x: 0, y: 0, age: 0, life: 1, size: 4, driftX: 0, driftY: 0, alpha: 0.25,
        rgb: "196,178,152", variant: 0, rot: 0, aspect: 0.8, fadePow: FOOTSTEP_FADE_POWER,
      });
    }
    for (let i = 0; i < MAX_GHOSTS; i++) {
      this.ghosts.push({
        active: false, worldX: 0, worldY: 0, w: 0, h: 0, facing: 1, sprite: null,
        dx: 0, dy: 0, rot: 0, sx: 1, sy: 1, age: 0, life: GHOST_LIFE_SEC,
      });
    }
  }

  private emitPuff(
    x: number,
    y: number,
    life: number,
    size: number,
    driftX: number,
    driftY: number,
    alpha: number,
    rgb: string,
    fadePow = FOOTSTEP_FADE_POWER
  ): void {
    const idx = this.puffCount < MAX_PUFFS ? this.puffCount++ : Math.floor(Math.random() * MAX_PUFFS);
    const p = this.puffs[idx];
    p.x = x;
    p.y = y;
    p.age = 0;
    p.life = life;
    p.size = size;
    p.driftX = driftX;
    p.driftY = driftY;
    p.alpha = alpha;
    p.rgb = rgb;
    p.variant = Math.floor(Math.random() * DUST_VARIANTS);
    p.rot = rand(0, Math.PI * 2);
    p.aspect = rand(0.62, 1.08);
    p.fadePow = fadePow;
  }

  footstep(pos: Vec2Dto, facing: number, scale: number, rgb: string, isHero = false): void {
    const count = isHero ? (Math.random() < 0.55 ? 2 : 3) : scale > 1.3 ? 3 : 2;
    const baseSizeMin = isHero ? 3.2 : 2.4;
    const baseSizeMax = isHero ? 7.4 : 4.8;
    const baseAlpha = isHero ? HERO_FOOTSTEP_ALPHA : OTHER_FOOTSTEP_ALPHA;
    const dir = Math.sign(facing || 1);
    for (let i = 0; i < count; i++) {
      this.emitPuff(
        pos.x + rand(-0.26, 0.26) * scale,
        pos.y + rand(-0.24, 0.24) * scale,
        rand(0.26, 0.48) * Math.min(1.5, scale),
        rand(baseSizeMin, baseSizeMax) * scale,
        -dir * rand(6, 22) + rand(-10, 10),
        rand(-14, -4),
        baseAlpha * rand(0.72, 1.08),
        rgb,
        FOOTSTEP_FADE_POWER
      );
    }
  }

  /** Burst of dust on a hard stop or sharp directional turn (stays stronger than normal footsteps). */
  skid(pos: Vec2Dto, screenDirX: number, screenDirY: number, scale: number, rgb: string): void {
    const len = Math.hypot(screenDirX, screenDirY);
    const nx = len > 1e-4 ? screenDirX / len : 1;
    const ny = len > 1e-4 ? screenDirY / len : 0;
    const count = 8;
    for (let i = 0; i < count; i++) {
      const spread = rand(-15, 15);
      const kick = rand(14, 34);
      this.emitPuff(
        pos.x + rand(-0.26, 0.26) * scale,
        pos.y + rand(-0.26, 0.26) * scale,
        rand(0.48, 0.82) * Math.min(1.5, scale),
        rand(5.8, 10.2) * scale,
        nx * kick + spread,
        ny * kick * 0.45 + rand(-18, -7),
        SKID_PUFF_ALPHA * rand(0.85, 1.05),
        rgb,
        SKID_FADE_POWER
      );
    }
  }

  /** Samples a faint afterimage ghost while the hero is running at full speed. */
  recordGhost(sprite: SpriteSource, worldPos: Vec2Dto, w: number, h: number, facing: number, pose: Pose, dt: number): void {
    this.ghostTimer += dt;
    if (this.ghostTimer < GHOST_INTERVAL_SEC) return;
    this.ghostTimer -= GHOST_INTERVAL_SEC;
    if (this.ghostTimer > GHOST_INTERVAL_SEC) this.ghostTimer = 0;
    const g = this.ghosts[this.ghostCursor];
    this.ghostCursor = (this.ghostCursor + 1) % MAX_GHOSTS;
    g.active = true;
    g.worldX = worldPos.x;
    g.worldY = worldPos.y;
    g.w = w;
    g.h = h;
    g.facing = facing;
    g.sprite = sprite;
    g.dx = pose.dx;
    g.dy = pose.dy;
    g.rot = pose.rot;
    g.sx = pose.sx;
    g.sy = pose.sy;
    g.age = 0;
    g.life = GHOST_LIFE_SEC;
  }

  resetGhostTimer(): void {
    this.ghostTimer = 0;
  }

  get activePuffCount(): number {
    return this.puffCount;
  }

  get activeGhostCount(): number {
    let n = 0;
    for (let i = 0; i < MAX_GHOSTS; i++) if (this.ghosts[i].active) n++;
    return n;
  }

  update(dt: number): void {
    for (let i = this.puffCount - 1; i >= 0; i--) {
      const p = this.puffs[i];
      p.age += dt;
      if (p.age >= p.life) {
        const last = --this.puffCount;
        if (i !== last) {
          const tail = this.puffs[last];
          this.puffs[last] = p;
          this.puffs[i] = tail;
        }
      }
    }
    for (let i = 0; i < MAX_GHOSTS; i++) {
      const g = this.ghosts[i];
      if (!g.active) continue;
      g.age += dt;
      if (g.age >= g.life) {
        g.active = false;
        g.sprite = null;
      }
    }
  }

  drawGround(ctx: CanvasRenderingContext2D, w2s: (pt: Vec2Dto) => Vec2Dto, zoom: number): void {
    if (this.puffCount === 0) return;
    const canBlit = typeof ctx.drawImage === "function";
    const canRotate = typeof ctx.translate === "function" && typeof ctx.rotate === "function";
    ctx.save();
    for (let i = 0; i < this.puffCount; i++) {
      const p = this.puffs[i];
      const k = p.age / p.life;
      scratchWorld.x = p.x;
      scratchWorld.y = p.y;
      const pt = w2s(scratchWorld);
      const r = p.size * zoom * (1 + 1.3 * k);
      const ease = 1 - (1 - k) * (1 - k);
      const x = pt.x + p.driftX * p.life * 0.65 * ease * zoom;
      const y = pt.y + FOOT_OFFSET * zoom + p.driftY * p.life * 0.85 * ease * zoom;
      const alpha = p.alpha * Math.pow(1 - k, p.fadePow);
      if (alpha <= 0.01) continue;
      ctx.globalAlpha = alpha;
      const sprite = canBlit ? getDustSprite(p.rgb, p.variant) : null;
      const ry = r * p.aspect;
      if (sprite) {
        if (canRotate) {
          ctx.save();
          ctx.translate(x, y);
          ctx.rotate(p.rot + k * 0.35);
          ctx.drawImage(sprite, -r, -ry, r * 2, ry * 2);
          ctx.restore();
        } else {
          ctx.drawImage(sprite, x - r, y - ry, r * 2, ry * 2);
        }
      } else {
        ctx.fillStyle = `rgb(${p.rgb})`;
        ctx.beginPath();
        ctx.ellipse(x, y, r, ry * 0.85, p.rot, 0, Math.PI * 2);
        ctx.fill();
      }
    }
    ctx.restore();
  }

  drawGhosts(
    ctx: CanvasRenderingContext2D,
    w2s: (pt: Vec2Dto) => Vec2Dto,
    zoom: number,
    drawSprite: (ctx: CanvasRenderingContext2D, sprite: SpriteSource, footX: number, footY: number, w: number, h: number, facing: number, pose: Pose) => void
  ): void {
    for (let i = 0; i < MAX_GHOSTS; i++) {
      const g = this.ghosts[i];
      if (!g.active || !g.sprite) continue;
      const k = g.age / g.life;
      const alpha = 0.14 * (1 - k) * (1 - k);
      if (alpha <= 0.008) continue;
      scratchWorld.x = g.worldX;
      scratchWorld.y = g.worldY;
      const pt = w2s(scratchWorld);
      scratchGhostPose.dx = g.dx;
      scratchGhostPose.dy = g.dy;
      scratchGhostPose.rot = g.rot;
      scratchGhostPose.sx = g.sx;
      scratchGhostPose.sy = g.sy;
      scratchGhostPose.alpha = alpha;
      scratchGhostPose.tintRed = 0;
      scratchGhostPose.flashWhite = 0;
      scratchGhostPose.gray = 0;
      drawSprite(ctx, g.sprite, pt.x, pt.y + FOOT_OFFSET * zoom, g.w, g.h, g.facing, scratchGhostPose);
    }
  }
}

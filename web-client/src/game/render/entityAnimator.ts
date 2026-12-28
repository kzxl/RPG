import { chooseActorFrame, FOOT_OFFSET } from "./actorFrames";
import { getAnimationFrame } from "../assetLoader";
import type { Vec2Dto } from "../../api/types";
import { playSfx } from "../soundEngine";

const HIT_SECONDS = 0.24;
const MONSTER_ATTACK_SECONDS = 0.3;
const CORPSE_SECONDS = 2.5;
const MAX_CORPSES = 24;

export type SpriteSource = { img: CanvasImageSource; src?: readonly [number, number, number, number]; footRatio?: number };

export interface Pose {
  dx: number;
  dy: number;
  rot: number;
  sx: number;
  sy: number;
  alpha: number;
  tintRed: number;
  flashWhite: number;
  gray: number;
}

export interface ActorAnim {
  prev: Vec2Dto;
  speed: number;
  accel: number;
  facing: 1 | -1;
  /** 1 right after the sprite flips, decaying to 0; drives a pivot hop that hides the mirror snap. */
  turnT: number;
  /** Smoothed screen-space heading (-1 left .. 1 right) of the current motion. */
  headingX: number;
  /** Body lean in radians, driven by a damped spring so starts, stops and turns overshoot and settle. */
  lean: number;
  leanVel: number;
  /** Smoothed hero run lean (up to ~0.09 rad) along the screen-space heading. */
  heroLean: number;
  /** Last normalized screen-space run direction for sharp-turn and hard-stop skid detection. */
  moveDirX: number;
  moveDirY: number;
  wasMoving: boolean;
  /** 1 -> 0 squash pulse when starting to move or pivoting sharply. */
  startSquashT: number;
  /** 1 -> 0 settle squash when coming to a stop. */
  stopSettleT: number;
  skidCooldown: number;
  skidPending: boolean;
  skidDirX: number;
  skidDirY: number;
  /** Per-actor gait tempo multiplier so a pack does not march in lockstep. */
  tempo: number;
  walkPhase: number;
  distance: number;
  skillRelease: boolean;
  lastFootStep: number;
  lastHealth: number;
  hitT: number;
  hitDir: Vec2Dto;
  pendingHitDelay: number;
  pendingHitDir: Vec2Dto;
  lastAi: string;
  windup: boolean;
  attackT: number;
  attackSeconds: number;
  attackDir: Vec2Dto;
  deadSeconds: number;
  seed: number;
  seenFrame: number;
  corpse: CorpseVisual | null;
}

/** How to redraw an actor once it is removed. */
export interface CorpseVisual {
  sprite: SpriteSource;
  w: number;
  h: number;
  heavy?: boolean;
  sheetId?: string;
  sheetDpr?: number;
}

interface Corpse extends CorpseVisual {
  pos: Vec2Dto;
  facing: 1 | -1;
  age: number;
  /** Seconds the body keeps standing until the killing projectile visually lands. */
  delay: number;
}

type ImpactPing = { remainingSeconds: number; totalSeconds: number; impactDelaySeconds?: number; hitTargetIds?: string[] | null };

/** Seconds until a ping's delayed impact lands on screen (server damage is applied at cast time). */
export function impactRemaining(p: ImpactPing): number {
  return Math.max(0, (p.impactDelaySeconds ?? 0) - (p.totalSeconds - p.remainingSeconds));
}

export function pendingImpacts(pings: ReadonlyArray<ImpactPing>): Map<string, number> {
  const out = new Map<string, number>();
  for (const p of pings) {
    const rem = impactRemaining(p);
    if (rem <= 0) continue;
    for (const id of p.hitTargetIds ?? []) out.set(id, Math.max(out.get(id) ?? 0, rem));
  }
  return out;
}

export interface ObserveOptions {
  aiState?: string;
  /** World point the actor attacks toward and gets knocked away from. */
  focus?: Vec2Dto | null;
  isAlive?: boolean;
  /** Seconds to defer hit recoil and hit frame until a visual projectile arrives. */
  hitDelay?: number;
}

function isoDir(dx: number, dy: number): Vec2Dto {
  const sx = dx - dy;
  const sy = (dx + dy) * 0.5;
  const len = Math.hypot(sx, sy);
  return len > 1e-5 ? { x: sx / len, y: sy / len } : { x: 0, y: 0 };
}

export class EntityAnimator {
  private readonly actors = new Map<string, ActorAnim>();
  private readonly corpses: Corpse[] = [];
  private frame = 0;
  private lastPingSequence = 0;
  private readonly actorPingSequences = new WeakMap<ActorAnim, number>();

  beginFrame(dt: number): void {
    this.frame++;
    for (let i = this.corpses.length - 1; i >= 0; i--) {
      const c = this.corpses[i];
      if (c.delay > 0) {
        c.delay -= dt;
        continue;
      }
      if (c.age === 0) playSfx(c.heavy ? "BOSS_DIE" : "MONSTER_DIE");
      c.age += dt;
      if (c.age >= CORPSE_SECONDS) this.corpses.splice(i, 1);
    }
  }

  /** Drops actors not observed this frame; those registered with a corpse sprite fall over and fade. */
  endFrame(pendingImpact?: ReadonlyMap<string, number>): void {
    for (const [id, a] of this.actors) {
      if (a.seenFrame === this.frame) continue;
      if (a.corpse) {
        this.corpses.push({ ...a.corpse, pos: a.prev, facing: a.facing, age: 0, delay: pendingImpact?.get(id) ?? 0 });
        if (this.corpses.length > MAX_CORPSES) this.corpses.shift();
      }
      this.actors.delete(id);
    }
  }

  observe(id: string, pos: Vec2Dto, health: number, dt: number, opts: ObserveOptions = {}): ActorAnim {
    let a = this.actors.get(id);
    if (!a) {
      let seed = 0;
      for (let i = 0; i < id.length; i++) seed = (seed * 31 + id.charCodeAt(i)) % 6283;
      a = {
        prev: { ...pos }, speed: 0, accel: 0, facing: 1, turnT: 0, headingX: 0, lean: 0, leanVel: 0,
        heroLean: 0, moveDirX: 0, moveDirY: 0, wasMoving: false, startSquashT: 0, stopSettleT: 0,
        skidCooldown: 0, skidPending: false, skidDirX: 0, skidDirY: 0,
        tempo: 0.88 + (seed % 100) / 400, distance: 0, skillRelease: false, walkPhase: (seed % 100) / 100, lastFootStep: 0, lastHealth: health,
        hitT: 0, hitDir: { x: -1, y: 0 }, pendingHitDelay: 0, pendingHitDir: { x: -1, y: 0 }, lastAi: "", windup: false,
        attackT: 0, attackSeconds: MONSTER_ATTACK_SECONDS, attackDir: { x: 1, y: 0 },
        deadSeconds: 0, seed: seed / 1000, seenFrame: this.frame, corpse: null,
      };
      this.actors.set(id, a);
    }

    const dx = pos.x - a.prev.x;
    const dy = pos.y - a.prev.y;
    const step = Math.hypot(dx, dy);
    const instSpeed = dt > 0 && step < 3 ? step / dt : 0;
    const prevSpeed = a.speed;
    a.speed += (Math.min(instSpeed, 16) - a.speed) * (1 - Math.exp(-12 * dt));
    if (dt > 0) a.accel += ((a.speed - prevSpeed) / dt - a.accel) * (1 - Math.exp(-8 * dt));
    const sx = dx - dy;
    if (step > 1e-4 && Math.abs(sx) > 1e-4) {
      const next: 1 | -1 = sx > 0 ? 1 : -1;
      if (next !== a.facing && a.speed > 0.5) a.turnT = 1;
      a.facing = next;
    }
    const sy = (dx + dy) * 0.5;
    const screenLen = Math.hypot(sx, sy);
    const targetHeading = screenLen > 1e-5 && a.speed > 0.35 ? sx / screenLen : 0;
    a.headingX += (targetHeading - a.headingX) * (1 - Math.exp(-10 * dt));
    if (step < 3) a.distance += step;
    a.walkPhase += dt * Math.min(a.speed, 8) * 1.7 * a.tempo;
    a.prev = { ...pos };

    const gait = Math.min(1, a.speed / 3);
    const leanTarget = a.headingX * 0.13 * gait + Math.max(-0.12, Math.min(0.12, a.accel / 160)) * a.facing;
    a.leanVel += ((leanTarget - a.lean) * 110 - a.leanVel * 13) * dt;
    a.lean += a.leanVel * dt;
    a.heroLean += (a.headingX * 0.09 * gait - a.heroLean) * (1 - Math.exp(-10 * dt));
    a.turnT = Math.max(0, a.turnT - dt / 0.18);

    // Ease-in/out squash/settle and sharp-turn / hard-stop skid detection.
    a.startSquashT = Math.max(0, a.startSquashT - dt / 0.18);
    a.stopSettleT = Math.max(0, a.stopSettleT - dt / 0.22);
    a.skidCooldown = Math.max(0, a.skidCooldown - dt);
    const movingNow = instSpeed > 0.45 && step < 3;
    if (movingNow && screenLen > 1e-5) {
      const curDirX = sx / screenLen;
      const curDirY = sy / screenLen;
      if (!a.wasMoving) {
        a.startSquashT = 1;
      } else if (a.speed > 1.8 && (a.moveDirX !== 0 || a.moveDirY !== 0)) {
        const dot = curDirX * a.moveDirX + curDirY * a.moveDirY;
        if (dot < 0.25 && a.skidCooldown <= 0) {
          a.skidPending = true;
          a.skidDirX = a.moveDirX;
          a.skidDirY = a.moveDirY;
          a.skidCooldown = 0.22;
          a.startSquashT = Math.max(a.startSquashT, 0.75);
        }
      }
      a.moveDirX = curDirX;
      a.moveDirY = curDirY;
    } else if (a.wasMoving) {
      a.stopSettleT = prevSpeed > 2.0 ? 1 : 0.65;
      if (prevSpeed > 2.0 && a.skidCooldown <= 0 && (a.moveDirX !== 0 || a.moveDirY !== 0)) {
        a.skidPending = true;
        a.skidDirX = a.moveDirX;
        a.skidDirY = a.moveDirY;
        a.skidCooldown = 0.22;
      }
    }
    a.wasMoving = movingNow;

    a.hitT = Math.max(0, a.hitT - dt / HIT_SECONDS);
    if (a.pendingHitDelay > 0) {
      a.pendingHitDelay -= dt;
      if (a.pendingHitDelay <= 0) {
        a.pendingHitDelay = 0;
        a.hitT = 1;
        a.hitDir = a.pendingHitDir;
      }
    }
    if (health < a.lastHealth - 0.5) {
      const dir = opts.focus ? isoDir(pos.x - opts.focus.x, pos.y - opts.focus.y) : { x: -a.facing, y: 0 };
      const resolvedDir = dir.x === 0 && dir.y === 0 ? { x: -a.facing, y: 0 } : dir;
      const delay = opts.hitDelay ?? 0;
      if (delay > 0) {
        a.pendingHitDelay = a.pendingHitDelay > 0 ? Math.min(a.pendingHitDelay, delay) : delay;
        a.pendingHitDir = resolvedDir;
      } else {
        a.hitT = 1;
        a.hitDir = resolvedDir;
      }
    }
    a.lastHealth = health;
    a.attackT = Math.max(0, a.attackT - dt / a.attackSeconds);

    if (opts.aiState !== undefined) {
      const ai = opts.aiState;
      if (a.lastAi === "Windup" && ai !== "Windup" && ai !== "Stunned" && ai !== "Dead") {
        this.startAttack(a, pos, opts.focus ?? null, MONSTER_ATTACK_SECONDS);
      }
      a.windup = ai === "Windup";
      a.lastAi = ai;
      if (a.windup && opts.focus) this.faceToward(a, pos, opts.focus);
    }

    a.deadSeconds = opts.isAlive === false ? a.deadSeconds + dt : 0;
    a.seenFrame = this.frame;
    return a;
  }

  /** True once per foot contact while walking (each whole step of `walkPhase`). */
  takeFootfall(a: ActorAnim): boolean {
    const step = Math.floor(a.walkPhase);
    if (step === a.lastFootStep) return false;
    a.lastFootStep = step;
    return a.speed > 0.6;
  }

  /** Consumes a pending skid event (hard stop or sharp turn), populating `out` with screen-space momentum direction. */
  takeSkid(a: ActorAnim, out: Vec2Dto): boolean {
    if (!a.skidPending) return false;
    a.skidPending = false;
    out.x = a.skidDirX;
    out.y = a.skidDirY;
    return true;
  }

  startAttack(a: ActorAnim, from: Vec2Dto, target: Vec2Dto | null, seconds: number): void {
    a.attackT = 1;
    a.attackSeconds = seconds;
    if (target) this.faceToward(a, from, target);
  }

  /** Returns casts with an origin at `pos` that have not been seen before (one per new ping sequence). */
  takeNewCastsFrom(pings: ReadonlyArray<{ skillId?: string; sequence?: number; origin?: Vec2Dto | null; center: Vec2Dto }>, pos: Vec2Dto, actor?: ActorAnim): Vec2Dto | null {
    let target: Vec2Dto | null = null;
    const lastSeq = actor ? this.actorPingSequences.get(actor) ?? 0 : this.lastPingSequence;
    let maxSeq = lastSeq;
    for (const p of pings) {
      const seq = p.sequence ?? 0;
      if (seq <= lastSeq) continue;
      maxSeq = Math.max(maxSeq, seq);
      const origin = p.origin ?? p.center;
      if (Math.hypot(origin.x - pos.x, origin.y - pos.y) < 1.8) {
        target = p.center;
        if (actor) actor.skillRelease = !p.skillId?.startsWith("BASIC_");
      }
    }
    if (actor) this.actorPingSequences.set(actor, maxSeq);
    else this.lastPingSequence = maxSeq;
    return target;
  }

  private faceToward(a: ActorAnim, from: Vec2Dto, target: Vec2Dto): void {
    const dir = isoDir(target.x - from.x, target.y - from.y);
    if (dir.x === 0 && dir.y === 0) return;
    a.attackDir = dir;
    if (Math.abs(dir.x) > 0.05) a.facing = dir.x > 0 ? 1 : -1;
  }

  drawCorpses(ctx: CanvasRenderingContext2D, w2s: (pt: Vec2Dto) => Vec2Dto, zoom: number): void {
    for (const c of this.corpses) {
      const base = w2s(c.pos);
      const pt = { x: base.x, y: base.y + FOOT_OFFSET * zoom };
      if (c.delay > 0) {
        drawPosedSprite(ctx, c.sprite, pt.x, pt.y, c.w, c.h, c.facing, neutralPose());
        continue;
      }
      const pose = c.sheetId ? neutralPose() : deathPose(c.age, c.facing, zoom);
      let sprite = c.sprite;
      if (c.sheetId) {
        const death = chooseActorFrame({ hero: false, alive: false, deathAge: c.age, hitAge: 1, windup: false, attackAge: -1, castProgress: null, moving: false, distance: 0, size: 38, elapsed: 0, phase: 0 });
        sprite = getAnimationFrame(c.sheetId, false, c.w * (c.sheetDpr ?? 1), death.row, death.frame) ?? c.sprite;
      }
      pose.alpha = c.age < 1.9 ? 1 : Math.max(0, 1 - (c.age - 1.9) / (CORPSE_SECONDS - 1.9));
      if (c.age > 0.3 && c.age < 0.9) {
        const k = (c.age - 0.3) / 0.6;
        ctx.save();
        ctx.globalAlpha = 0.35 * (1 - k);
        ctx.strokeStyle = "rgba(190,170,150,1)";
        ctx.lineWidth = 2;
        ctx.beginPath();
        ctx.ellipse(pt.x - c.facing * c.w * 0.3, pt.y, c.w * (0.3 + 0.5 * k), c.w * (0.12 + 0.2 * k), 0, 0, Math.PI * 2);
        ctx.stroke();
        ctx.restore();
      }
      drawPosedSprite(ctx, sprite, pt.x, pt.y, c.w, c.h, c.facing, pose);
    }
  }
}

export function neutralPose(): Pose {
  return { dx: 0, dy: 0, rot: 0, sx: 1, sy: 1, alpha: 1, tintRed: 0, flashWhite: 0, gray: 0 };
}

/** Procedural pose layered on top of any sprite: walk bob/lean, idle breathing, windup, lunge, and hit recoil. */
export function computePose(a: ActorAnim, elapsed: number, zoom: number, amp = 1): Pose {
  const p = neutralPose();
  const gait = Math.min(1, a.speed / 3);
  if (gait > 0.02) {
    // One walkPhase unit = one step; the body rises mid-stride, sinks on contact and rocks toward the planted foot.
    const s = Math.sin(a.walkPhase * Math.PI);
    const lift = Math.abs(s);
    const contact = Math.pow(1 - lift, 4);
    const rock = Math.sin(a.walkPhase * Math.PI * 0.5 + 0.6);
    p.dy -= Math.pow(lift, 0.8) * 4.2 * zoom * amp * gait;
    p.dx += rock * 1.8 * zoom * amp * gait;
    p.rot += rock * 0.085 * amp * gait;
    p.sy *= 1 + (0.045 * lift - 0.1 * contact) * amp * gait;
    p.sx *= 1 + (0.08 * contact - 0.025 * lift) * amp * gait;
  }
  if (gait < 1) {
    const idle = 1 - gait;
    const breath = Math.sin(elapsed * 2.4 + a.seed);
    const sway = Math.sin(elapsed * 1.1 + a.seed * 2);
    p.sy *= 1 + breath * 0.025 * idle;
    p.sx *= 1 - breath * 0.015 * idle;
    p.rot += sway * 0.025 * idle;
  }

  p.rot += a.lean * Math.max(0.6, amp);

  if (a.startSquashT > 0) {
    const k = Math.sin(a.startSquashT * Math.PI);
    p.sy *= 1 - 0.075 * k;
    p.sx *= 1 + 0.065 * k;
  }
  if (a.stopSettleT > 0) {
    const k = Math.sin(a.stopSettleT * Math.PI) * a.stopSettleT;
    p.sy *= 1 - 0.065 * k;
    p.sx *= 1 + 0.055 * k;
  }

  if (a.turnT > 0) {
    const k = Math.sin(a.turnT * Math.PI);
    p.dy -= 3.5 * zoom * k * Math.max(0.6, amp);
    p.sx *= 1 - 0.28 * a.turnT * a.turnT;
    p.sy *= 1 + 0.06 * k;
    p.rot -= a.facing * 0.1 * k;
  }

  if (a.windup) {
    const shiver = Math.sin(elapsed * 40) * 0.015;
    p.rot += -a.facing * 0.13 + shiver;
    p.sy *= 0.92;
    p.sx *= 1.07;
    p.dx -= a.attackDir.x * 3.5 * zoom;
    p.dy -= a.attackDir.y * 3.5 * zoom;
  }

  if (a.attackT > 0) {
    const k = Math.sin((1 - a.attackT) * Math.PI);
    p.dx += a.attackDir.x * 12 * zoom * k * amp;
    p.dy += a.attackDir.y * 12 * zoom * k * amp;
    p.rot += a.facing * 0.2 * k * amp;
    p.sx *= 1 + 0.08 * k;
    p.sy *= 1 - 0.04 * k;
  }

  if (a.hitT > 0) {
    const k = a.hitT * a.hitT;
    p.dx += a.hitDir.x * 7 * zoom * k;
    p.dy += a.hitDir.y * 7 * zoom * k;
    p.rot -= a.facing * 0.17 * k;
    p.sy *= 1 - 0.1 * k;
    p.sx *= 1 + 0.06 * k;
    p.tintRed = 0.6 * a.hitT;
  }
  return p;
}

/** Topple backwards with a small bounce, desaturating as it lands. */
export function deathPose(age: number, facing: 1 | -1, zoom: number): Pose {
  const p = neutralPose();
  const t = Math.min(1, age / 0.45);
  const fall = 1 - Math.pow(1 - t, 3);
  const bounce = t >= 1 ? Math.max(0, Math.sin(Math.min(1, (age - 0.45) / 0.2) * Math.PI)) * 0.06 : 0;
  p.rot = -facing * (Math.PI / 2) * (fall * 0.9 - bounce);
  p.dy = 2 * zoom * fall;
  p.sy = 1 - 0.06 * fall;
  p.gray = Math.min(0.85, age / 0.5);
  p.flashWhite = Math.max(0, 1 - age / 0.12);
  p.tintRed = Math.max(0, 0.7 - age * 1.6);
  return p;
}

/** Shadow shrinks while the body is lifted by the walk bob or a hop. */
export function shadowScale(pose: Pose, zoom: number): number {
  return 1 - Math.max(0, Math.min(0.35, -pose.dy / (24 * zoom)));
}

const spriteImageIds = new WeakMap<object, number>();
const tintedSprites = new Map<string, HTMLCanvasElement>();
let nextSpriteImageId = 1;
const TINT_CACHE_LIMIT = 192;

function getTintedSprite(sprite: SpriteSource, variant: "white" | "red" | "gray"): HTMLCanvasElement | null {
  if (typeof document === "undefined") return null;
  const img = sprite.img as unknown as object;
  let imageId = spriteImageIds.get(img);
  if (imageId === undefined) { imageId = nextSpriteImageId++; spriteImageIds.set(img, imageId); }
  const [sx, sy, sw, sh] = sprite.src ?? [0, 0, (sprite.img as HTMLImageElement).naturalWidth || (sprite.img as HTMLCanvasElement).width, (sprite.img as HTMLImageElement).naturalHeight || (sprite.img as HTMLCanvasElement).height];
  const key = `${imageId}:${sx},${sy},${sw},${sh}:${variant}`;
  const cached = tintedSprites.get(key);
  if (cached) { tintedSprites.delete(key); tintedSprites.set(key, cached); return cached; }
  if (!(sw > 0 && sh > 0)) return null;
  const canvas = document.createElement("canvas");
  canvas.width = Math.ceil(sw); canvas.height = Math.ceil(sh);
  const tintCtx = canvas.getContext("2d");
  if (!tintCtx) return null;
  try { tintCtx.drawImage(sprite.img, sx, sy, sw, sh, 0, 0, canvas.width, canvas.height); } catch { return null; }
  tintCtx.globalCompositeOperation = "source-atop";
  tintCtx.fillStyle = variant === "white" ? "rgba(255,255,255,1)" : variant === "red" ? "rgba(220,40,40,0.82)" : "rgba(128,128,128,0.72)";
  tintCtx.fillRect(0, 0, canvas.width, canvas.height);
  tintedSprites.set(key, canvas);
  if (tintedSprites.size > TINT_CACHE_LIMIT) tintedSprites.delete(tintedSprites.keys().next().value!);
  return canvas;
}

/** Draws a sprite pivoted at its feet (footX, footY) so rotation and squash read as body motion. */
export function drawPosedSprite(
  ctx: CanvasRenderingContext2D,
  sprite: SpriteSource,
  footX: number,
  footY: number,
  w: number,
  h: number,
  facingScale: number,
  pose: Pose
): void {
  const facing = (facingScale >= 0 ? 1 : -1) * Math.max(0.15, Math.abs(facingScale));
  const draw = (source: CanvasImageSource = sprite.img) => {
    if (sprite.src) {
      const [sx, sy, sw, sh] = sprite.src;
      ctx.drawImage(source, source === sprite.img ? sx : 0, source === sprite.img ? sy : 0, source === sprite.img ? sw : (source as HTMLCanvasElement).width, source === sprite.img ? sh : (source as HTMLCanvasElement).height, -w / 2, -h * (sprite.footRatio ?? 1), w, h);
    } else {
      ctx.drawImage(source, -w / 2, -h * (sprite.footRatio ?? 1), w, h);
    }
  };
  ctx.save();
  ctx.translate(footX + pose.dx, footY + pose.dy);
  ctx.rotate(pose.rot);
  ctx.scale(facing * pose.sx, pose.sy);
  const baseAlpha = ctx.globalAlpha * pose.alpha;
  ctx.globalAlpha = baseAlpha;
  draw();
  if (pose.tintRed > 0.01) {
    ctx.globalAlpha = baseAlpha * pose.tintRed;
    draw(getTintedSprite(sprite, "red") ?? sprite.img);
  }
  if (pose.flashWhite > 0.01) {
    ctx.globalAlpha = baseAlpha * Math.min(1, pose.flashWhite);
    draw(getTintedSprite(sprite, "white") ?? sprite.img);
  }
  if (pose.gray > 0.01) { ctx.globalAlpha = baseAlpha * pose.gray; draw(getTintedSprite(sprite, "gray") ?? sprite.img); }
  ctx.restore();
}

export function sheetPose(a: ActorAnim, elapsed: number, zoom: number, longAction = false, isHero = false): Pose {
  const p = neutralPose();
  if (isHero) {
    p.rot = Math.max(-0.09, Math.min(0.09, a.heroLean));
    if (a.startSquashT > 0) {
      const k = Math.sin(a.startSquashT * Math.PI);
      p.sy *= 1 - 0.07 * k;
      p.sx *= 1 + 0.06 * k;
    }
    if (a.stopSettleT > 0) {
      const k = Math.sin(a.stopSettleT * Math.PI) * a.stopSettleT;
      p.sy *= 1 - 0.06 * k;
      p.sx *= 1 + 0.05 * k;
    }
  } else {
    p.rot = Math.max(-0.04, Math.min(0.04, a.lean));
  }
  if (a.windup && !longAction) p.dx = Math.sin(elapsed * 45) * 0.6 * zoom;
  if (a.attackT > 0 && !longAction) {
    const k = Math.sin((1 - a.attackT) * Math.PI) * 5 * zoom;
    p.dx += a.attackDir.x * k; p.dy += a.attackDir.y * k;
  }
  const recoil = a.hitT * a.hitT * 4 * zoom;
  p.dx += a.hitDir.x * recoil; p.dy += a.hitDir.y * recoil;
  p.tintRed = a.hitT * 0.6;
  if (a.deadSeconds > 0) p.alpha = a.deadSeconds < 1.9 ? 1 : Math.max(0, 1 - (a.deadSeconds - 1.9) / 0.6);
  return p;
}

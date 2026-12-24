import type { Vec2Dto } from "../../api/types";
import { playSfx } from "../soundEngine";
import { impactRemaining } from "./entityAnimator";
import { getCanvasTheme } from "./themeTokens";

const FLIGHT_SECONDS = 0.55;
const BOUNCE_SECONDS = 0.18;
const LAND_SECONDS = FLIGHT_SECONDS + BOUNCE_SECONDS;
const BURST_SECONDS = 0.9;
const MAX_SPARKS = 220;

interface Drop {
  age: number;
  startDx: number;
  startDy: number;
  spin: number;
  landed: boolean;
}

interface Spark {
  pos: Vec2Dto;
  ox: number;
  z: number;
  vx: number;
  vz: number;
  age: number;
  life: number;
  size: number;
  color: string;
  gravity: number;
}

interface Burst {
  pos: Vec2Dto;
  age: number;
  color: string;
  tier: number;
}

export interface DropPose {
  /** Screen-space offset of the item icon from its resting point (already zoom-scaled). */
  dx: number;
  dy: number;
  rot: number;
  scale: number;
  /** 0 while airborne, ramps to 1 shortly after landing; drives label fade-in. */
  settled: number;
  /** False until the drop starts (waiting for the killing blow to land on screen). */
  visible: boolean;
}

const rand = (min: number, max: number) => min + Math.random() * (max - min);

const glowCache = new Map<string, HTMLCanvasElement>();
function glow(color: string): HTMLCanvasElement {
  let c = glowCache.get(color);
  if (!c) {
    c = document.createElement("canvas");
    c.width = c.height = 64;
    const g = c.getContext("2d")!;
    g.globalAlpha = 1;
    const grd = g.createRadialGradient(32, 32, 0, 32, 32, 32);
    grd.addColorStop(0, getCanvasTheme().hitFlash);
    grd.addColorStop(0.18, color);
    grd.addColorStop(1, "rgba(0,0,0,0)");
    g.fillStyle = grd;
    g.fillRect(0, 0, 64, 64);
    glowCache.set(color, c);
  }
  return c;
}

export function rarityTier(rarity: string): number {
  return rarity === "Unique" ? 3 : rarity === "Rare" ? 2 : rarity === "Magic" ? 1 : 0;
}

/** Drop arc, landing burst, and idle shimmer for ground loot; items present when an area loads skip the drop. */
export class LootFx {
  private readonly drops = new Map<string, Drop>();
  private readonly known = new Set<string>();
  private readonly sparks: Spark[] = [];
  private readonly bursts: Burst[] = [];
  private primed = false;
  private elapsed = 0;

  /** `pings` lets a drop wait for the killing projectile to land near it before popping out. */
  sync(
    loot: ReadonlyArray<{ itemInstanceId: string; position: Vec2Dto }>,
    pings: ReadonlyArray<{ hitPositions?: Vec2Dto[] | null; remainingSeconds: number; totalSeconds: number; impactDelaySeconds?: number }> = []
  ): void {
    const present = new Set<string>();
    for (const l of loot) {
      present.add(l.itemInstanceId);
      if (this.known.has(l.itemInstanceId)) continue;
      this.known.add(l.itemInstanceId);
      if (!this.primed) continue;
      let wait = 0;
      for (const p of pings) {
        const rem = impactRemaining(p);
        if (rem > wait && (p.hitPositions ?? []).some((h) => Math.hypot(h.x - l.position.x, h.y - l.position.y) < 2.5)) wait = rem;
      }
      this.drops.set(l.itemInstanceId, {
        age: -wait,
        startDx: rand(-34, 34),
        startDy: rand(-14, 4),
        spin: rand(-1, 1) > 0 ? 1 : -1,
        landed: false,
      });
    }
    this.primed = true;
    for (const id of this.known) {
      if (!present.has(id)) {
        this.known.delete(id);
        this.drops.delete(id);
      }
    }
  }

  update(dt: number): void {
    this.elapsed += dt;
    for (const d of this.drops.values()) d.age += dt;
    for (let i = this.sparks.length - 1; i >= 0; i--) {
      const s = this.sparks[i];
      s.age += dt;
      s.vz -= s.gravity * dt;
      s.z = Math.max(0, s.z + s.vz * dt);
      s.ox += s.vx * dt;
      if (s.age >= s.life) this.sparks.splice(i, 1);
    }
    for (let i = this.bursts.length - 1; i >= 0; i--) {
      this.bursts[i].age += dt;
      if (this.bursts[i].age >= BURST_SECONDS) this.bursts.splice(i, 1);
    }
  }

  /** Pose for an item this frame; fires the landing burst once when the arc touches down. */
  dropPose(id: string, pos: Vec2Dto, rarity: string, color: string, zoom: number, particles: boolean): DropPose {
    const tier = rarityTier(rarity);
    const bob = Math.sin(this.elapsed * 2.4 + pos.x * 3.1 + pos.y * 1.7) * (1.5 + tier * 0.6) * zoom;
    const d = this.drops.get(id);
    if (!d) return { dx: 0, dy: -3 * zoom + bob, rot: 0, scale: 1, settled: 1, visible: true };
    if (d.age < 0) return { dx: 0, dy: 0, rot: 0, scale: 0, settled: 0, visible: false };

    if (!d.landed && d.age >= FLIGHT_SECONDS) {
      d.landed = true;
      playSfx(tier >= 3 ? "LOOT_LAND_UNIQUE" : tier === 2 ? "LOOT_LAND_RARE" : "LOOT_LAND");
      if (particles) this.emitLanding(pos, color, tier);
    }

    if (d.age < FLIGHT_SECONDS) {
      const t = d.age / FLIGHT_SECONDS;
      const height = (46 + tier * 10) * 4 * t * (1 - t);
      return {
        dx: d.startDx * (1 - t) * zoom,
        dy: (d.startDy * (1 - t) - height) * zoom,
        rot: d.spin * t * Math.PI * 2,
        scale: 0.75 + 0.25 * t,
        settled: 0,
        visible: true,
      };
    }
    if (d.age < LAND_SECONDS) {
      const t = (d.age - FLIGHT_SECONDS) / BOUNCE_SECONDS;
      const squash = Math.max(0, 1 - t * 2.5);
      return { dx: 0, dy: -9 * 4 * t * (1 - t) * zoom, rot: 0, scale: 1 + 0.18 * squash, settled: 0, visible: true };
    }
    const settle = Math.min(1, (d.age - LAND_SECONDS) / 0.25);
    if (settle >= 1 && d.age > LAND_SECONDS + BURST_SECONDS) this.drops.delete(id);
    return { dx: 0, dy: (-3 * zoom + bob) * settle, rot: 0, scale: 1, settled: settle, visible: true };
  }

  /** Persistent aura under Rare/Unique items with occasional rising motes. */
  drawIdleAura(ctx: CanvasRenderingContext2D, pos: Vec2Dto, pt: Vec2Dto, rarity: string, color: string, zoom: number, dt: number, particles: boolean): void {
    const tier = rarityTier(rarity);
    if (tier < 2) return;
    const pulse = 0.65 + 0.35 * Math.sin(this.elapsed * (tier === 3 ? 4.2 : 3) + pos.x);
    ctx.save();
    ctx.globalCompositeOperation = "lighter";
    ctx.globalAlpha = (tier === 3 ? 0.42 : 0.28) * pulse;
    const r = (tier === 3 ? 26 : 20) * zoom;
    ctx.drawImage(glow(color), pt.x - r, pt.y - r * 0.5, r * 2, r);

    const beamH = (tier === 3 ? 120 : 78) * zoom * (0.9 + 0.1 * pulse);
    const beamW = (tier === 3 ? 7 : 5) * zoom;
    const beam = ctx.createLinearGradient(pt.x, pt.y, pt.x, pt.y - beamH);
    beam.addColorStop(0, color);
    beam.addColorStop(0.25, color);
    beam.addColorStop(1, "rgba(0,0,0,0)");
    ctx.fillStyle = beam;
    ctx.globalAlpha = (tier === 3 ? 0.34 : 0.24) * pulse;
    ctx.fillRect(pt.x - beamW / 2, pt.y - beamH, beamW, beamH);
    ctx.globalAlpha = (tier === 3 ? 0.5 : 0.36) * pulse;
    ctx.fillRect(pt.x - beamW / 6, pt.y - beamH * 0.85, beamW / 3, beamH * 0.85);

    if (tier === 3) {
      ctx.globalAlpha = 0.18 * pulse;
      ctx.strokeStyle = color;
      ctx.lineWidth = 1.5;
      ctx.beginPath();
      ctx.ellipse(pt.x, pt.y, r * 0.85, r * 0.38, 0, 0, Math.PI * 2);
      ctx.stroke();
    }
    ctx.restore();
    if (particles && Math.random() < dt * (tier === 3 ? 7 : 3.5) && this.sparks.length < MAX_SPARKS) {
      this.sparks.push({
        pos: { ...pos }, ox: rand(-10, 10), z: rand(0, 6), vx: rand(-4, 4), vz: rand(18, 34),
        age: 0, life: rand(0.8, 1.4), size: rand(1.2, 2.2), color, gravity: 0,
      });
    }
  }

  drawEffects(ctx: CanvasRenderingContext2D, w2s: (pt: Vec2Dto) => Vec2Dto, zoom: number): void {
    if (this.bursts.length === 0 && this.sparks.length === 0) return;
    ctx.save();
    ctx.globalCompositeOperation = "lighter";
    for (const b of this.bursts) {
      const pt = w2s(b.pos);
      const k = b.age / BURST_SECONDS;
      const ease = 1 - Math.pow(1 - k, 3);

      const ringR = (14 + 34 * ease + b.tier * 8 * ease) * zoom;
      ctx.globalAlpha = 0.75 * (1 - k);
      ctx.strokeStyle = b.color;
      ctx.lineWidth = Math.max(1, 3.2 * (1 - k)) * zoom;
      ctx.beginPath();
      ctx.ellipse(pt.x, pt.y, ringR, ringR * 0.45, 0, 0, Math.PI * 2);
      ctx.stroke();

      ctx.globalAlpha = 0.55 * Math.max(0, 1 - k * 1.6);
      const fr = (22 + b.tier * 8) * zoom;
      ctx.drawImage(glow(b.color), pt.x - fr, pt.y - fr * 0.55, fr * 2, fr * 1.1);

      const beamH = (90 + b.tier * 50) * zoom * (0.6 + 0.4 * ease);
      const beamW = (4 + b.tier * 2.5) * zoom * (1 - k * 0.6);
      const grad = ctx.createLinearGradient(pt.x, pt.y, pt.x, pt.y - beamH);
      grad.addColorStop(0, b.color);
      grad.addColorStop(0.35, b.color);
      grad.addColorStop(1, "rgba(0,0,0,0)");
      ctx.globalAlpha = (0.5 + b.tier * 0.12) * (1 - k);
      ctx.fillStyle = grad;
      ctx.fillRect(pt.x - beamW / 2, pt.y - beamH, beamW, beamH);

      if (b.tier >= 3) {
        ctx.globalAlpha = 0.35 * (1 - k);
        ctx.strokeStyle = b.color;
        ctx.lineWidth = 2 * zoom;
        for (let i = 0; i < 8; i++) {
          const a = (i / 8) * Math.PI * 2 + b.age * 1.5;
          const r0 = 10 * zoom;
          const r1 = (30 + 40 * ease) * zoom;
          ctx.beginPath();
          ctx.moveTo(pt.x + Math.cos(a) * r0, pt.y - 10 * zoom + Math.sin(a) * r0 * 0.5);
          ctx.lineTo(pt.x + Math.cos(a) * r1, pt.y - 10 * zoom + Math.sin(a) * r1 * 0.5);
          ctx.stroke();
        }
      }
    }
    for (const s of this.sparks) {
      const pt = w2s(s.pos);
      const k = s.age / s.life;
      const x = pt.x + s.ox * zoom;
      const y = pt.y - s.z * zoom;
      const r = s.size * zoom * 3;
      ctx.globalAlpha = Math.min(1, 1.4 * (1 - k));
      ctx.drawImage(glow(s.color), x - r, y - r, r * 2, r * 2);
    }
    ctx.restore();
  }

  private emitLanding(pos: Vec2Dto, color: string, tier: number): void {
    this.bursts.push({ pos: { ...pos }, age: 0, color, tier });
    const count = 10 + tier * 9;
    for (let i = 0; i < count && this.sparks.length < MAX_SPARKS; i++) {
      this.sparks.push({
        pos: { ...pos },
        ox: rand(-4, 4),
        z: rand(2, 8),
        vx: rand(-60, 60),
        vz: rand(40, 110 + tier * 30),
        age: 0,
        life: rand(0.5, 0.9 + tier * 0.15),
        size: rand(1, 2.2),
        color,
        gravity: 220,
      });
    }
  }
}

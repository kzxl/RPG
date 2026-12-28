import { FOOT_OFFSET } from "./actorFrames";
import type { Vec2Dto } from "../../api/types";

const MAX_PUFFS = 180;

interface Puff {
  pos: Vec2Dto;
  age: number;
  life: number;
  size: number;
  driftX: number;
  driftY: number;
  rgb: string;
}

const rand = (min: number, max: number) => min + Math.random() * (max - min);

/** Footstep dust anchored in world space so puffs stay put while the camera moves. */
export class MotionFx {
  private readonly puffs: Puff[] = [];

  footstep(pos: Vec2Dto, facing: number, scale: number, rgb: string): void {
    const count = scale > 1.3 ? 5 : 3;
    for (let i = 0; i < count; i++) {
      this.puffs.push({
        pos: { x: pos.x + rand(-0.18, 0.18) * scale, y: pos.y + rand(-0.18, 0.18) * scale },
        age: 0,
        life: rand(0.45, 0.75) * Math.min(1.6, scale),
        size: rand(2.6, 4.4) * scale,
        driftX: -Math.sign(facing || 1) * rand(5, 16) + rand(-6, 6),
        driftY: rand(-9, -3),
        rgb,
      });
    }
    if (this.puffs.length > MAX_PUFFS) this.puffs.splice(0, this.puffs.length - MAX_PUFFS);
  }

  update(dt: number): void {
    for (let i = this.puffs.length - 1; i >= 0; i--) {
      this.puffs[i].age += dt;
      if (this.puffs[i].age >= this.puffs[i].life) this.puffs.splice(i, 1);
    }
  }

  drawGround(ctx: CanvasRenderingContext2D, w2s: (pt: Vec2Dto) => Vec2Dto, zoom: number): void {
    if (this.puffs.length === 0) return;
    ctx.save();
    for (const p of this.puffs) {
      const k = p.age / p.life;
      const pt = w2s(p.pos);
      const r = p.size * zoom * (1 + 1.8 * k);
      const x = pt.x + p.driftX * p.age * zoom;
      const y = pt.y + FOOT_OFFSET * zoom + p.driftY * p.age * zoom;
      ctx.globalAlpha = 0.34 * Math.pow(1 - k, 1.6);
      ctx.fillStyle = `rgb(${p.rgb})`;
      ctx.beginPath();
      ctx.ellipse(x, y, r, r * 0.6, 0, 0, Math.PI * 2);
      ctx.fill();
    }
    ctx.restore();
  }
}

import type { Vec2Dto } from "../../api/types";
import { getPaintedFxSheet } from "../assetLoader";
import { selectPaintedFrame } from "../skillVfx";
import {
  clearFrame,
  composite,
  createFrame,
  createFx,
  type PixelFrame,
  type PixelFxInstance,
  type PixelFxModule,
} from "../../vendor/pixelfx/core/index.js";
import * as portal from "../../vendor/pixelfx/fx/arcane/portal.js";

export const PORTAL_LOOP_FPS = 10;

interface FallbackPortalInstance {
  fx: PixelFxInstance;
  mod: PixelFxModule;
  frame: PixelFrame;
  image: ImageData;
  canvas: HTMLCanvasElement;
}

interface PortalLoop {
  world: Vec2Dto;
  elapsed: number;
  fallback: FallbackPortalInstance | null;
}

/**
 * World fixture loop VFX: renders the painted 4x2 additive cross-faded FX_PORTAL loop from
 * `/assets/vfx/fx/FX_PORTAL.webp` (via `spriteSheetRegistry` / `getPaintedFxSheet`), falling back
 * to the legacy pixel-art portal only while the painted sheet is missing/unloaded.
 * Pixel-art crit bursts are removed (replaced by painted FX_HIT in SkillVfxSystem).
 */
class PixelFxLayer {
  private loops = new Map<string, PortalLoop>();

  private makeFallback(mod: PixelFxModule): FallbackPortalInstance | null {
    if (typeof document === "undefined" || typeof ImageData === "undefined") return null;
    const [w, h] = mod.meta.size;
    const [ox, oy] = mod.meta.origin;
    const canvas = document.createElement("canvas");
    canvas.width = w;
    canvas.height = h;
    return {
      fx: createFx(mod, { x: ox, y: oy }),
      mod,
      frame: createFrame(w, h),
      image: new ImageData(w, h),
      canvas,
    };
  }

  /** No-op: pixel-art crit burst removed; painted FX_HIT handles crits in SkillVfxSystem. */
  crit(_world: Vec2Dto, _aimRight: boolean): void {
    // Intentionally empty (kept for caller compatibility with SkillVfxSystem).
  }

  /** Keeps a looping effect alive at `world` while called each frame with a position; `null` removes it. */
  loop(key: "portal", world: Vec2Dto | null): void {
    const cur = this.loops.get(key);
    if (!world) {
      this.loops.delete(key);
      return;
    }
    if (cur && Math.hypot(cur.world.x - world.x, cur.world.y - world.y) < 0.01) return;
    this.loops.set(key, { world: { ...world }, elapsed: 0, fallback: null });
  }

  reset(): void {
    this.loops.clear();
  }

  update(dt: number): void {
    for (const loop of this.loops.values()) {
      loop.elapsed += dt;
      if (loop.fallback) loop.fallback.fx.update(dt);
    }
  }

  /** `ground` = looping world portal (drawn under actors), `overlay` = no-op (pixel crit burst removed). */
  draw(ctx: CanvasRenderingContext2D, w2s: (p: Vec2Dto) => Vec2Dto, zoom: number, layer: "ground" | "overlay"): void {
    if (layer !== "ground" || this.loops.size === 0) return;

    const painted = getPaintedFxSheet("FX_PORTAL");
    for (const loop of this.loops.values()) {
      const pt = w2s(loop.world);
      if (painted && painted.cells.length > 0 && typeof ctx.drawImage === "function") {
        const frames = painted.cells.length;
        const cycleProgress = (loop.elapsed * PORTAL_LOOP_FPS) / frames;
        const { index0, index1, weight0, weight1 } = selectPaintedFrame(cycleProgress, frames, true);
        const entry = painted.entry;
        const aspect = entry.frameHeight / Math.max(1, entry.frameWidth);
        const drawW = 92 * zoom;
        const drawH = drawW * aspect;
        const dx = pt.x - drawW * entry.anchor.x;
        const dy = pt.y - drawH * entry.anchor.y - 6 * zoom;
        const cellA = painted.cells[index0];
        const cellB = painted.cells[index1];
        ctx.save();
        ctx.imageSmoothingEnabled = true;
        ctx.globalCompositeOperation = entry.blendMode;
        if (weight0 > 0.01) {
          ctx.globalAlpha = 0.92 * weight0;
          ctx.drawImage(cellA.source, cellA.sx, cellA.sy, cellA.sw, cellA.sh, dx, dy, drawW, drawH);
        }
        if (weight1 > 0.01) {
          ctx.globalAlpha = 0.92 * weight1;
          ctx.drawImage(cellB.source, cellB.sx, cellB.sy, cellB.sw, cellB.sh, dx, dy, drawW, drawH);
        }
        ctx.restore();
        continue;
      }

      // Fallback to existing pixel-art portal only while FX_PORTAL.webp is missing/loading.
      if (!loop.fallback) loop.fallback = this.makeFallback(portal);
      const fb = loop.fallback;
      if (!fb) continue;
      const scale = Math.max(1, Math.round(zoom));
      const prev = ctx.imageSmoothingEnabled;
      ctx.imageSmoothingEnabled = false;
      clearFrame(fb.frame);
      fb.fx.draw(fb.frame, "back");
      fb.fx.draw(fb.frame, "front");
      composite(fb.frame, fb.image.data, null);
      fb.canvas.getContext("2d")?.putImageData(fb.image, 0, 0);
      const [w, h] = fb.mod.meta.size;
      const [ox, oy] = fb.mod.meta.origin;
      ctx.drawImage(fb.canvas, Math.round(pt.x - ox * scale), Math.round(pt.y - oy * scale), w * scale, h * scale);
      ctx.imageSmoothingEnabled = prev;
    }
  }
}

export const pixelFx = new PixelFxLayer();

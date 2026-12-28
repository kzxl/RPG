import type { Vec2Dto } from "../../api/types";
import type { RenderState, ScreenRect } from "./isoMath";

export interface WorldLabel extends ScreenRect {
  id: string;
  distance: number;
  hovered?: boolean;
  fixed?: boolean;
  uncapped?: boolean;
  draw?: (rect: ScreenRect) => void;
}

/** Recompute from steady anchors, never from last frame's displaced boxes. */
export function stackWorldLabels<T extends WorldLabel>(labels: readonly T[]): T[] {
  const placed: T[] = [];
  for (const label of [...labels].sort((a, b) => Number(!!b.fixed) - Number(!!a.fixed) || Number(!!b.hovered) - Number(!!a.hovered) || a.distance - b.distance || a.id.localeCompare(b.id))) {
    const rect = { ...label };
    for (; !rect.fixed;) {
      const overlap = placed.find(b => rect.x < b.x + b.w + 3 && rect.x + rect.w + 3 > b.x && rect.y < b.y + b.h + 3 && rect.y + rect.h + 3 > b.y);
      if (!overlap) break;
      rect.y = overlap.y - rect.h - 3;
    }
    const cap = 3 * (label.h + 3);
    if (rect.hovered && label.y - rect.y > cap) rect.y = label.y - cap;
    if (rect.fixed || rect.uncapped || label.y - rect.y <= cap) placed.push(rect);
  }
  return placed;
}

export function labelDistance(player: Vec2Dto, position: Vec2Dto): number {
  return Math.hypot(player.x - position.x, player.y - position.y);
}

export function queueWorldText(ctx: CanvasRenderingContext2D, state: RenderState, id: string, distance: number, text: string, x: number, y: number): void {
  const font = ctx.font;
  const fillStyle = ctx.fillStyle;
  const w = ctx.measureText(text).width + 8;
  state.worldLabels.push({ id, distance, x: x - w / 2, y: y - 14, w, h: 18, draw: rect => {
    ctx.save();
    ctx.font = font;
    ctx.fillStyle = fillStyle;
    ctx.textAlign = "center";
    ctx.fillText(text, x, rect.y + 14);
    ctx.restore();
  } });
}

export function flushWorldLabels(state: RenderState): void {
  for (const label of stackWorldLabels(state.worldLabels)) label.draw?.(label);
  state.worldLabels.length = 0;
}

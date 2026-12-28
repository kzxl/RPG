import type { Vec2Dto } from "../../api/types";
import type { RenderState, ScreenRect } from "./isoMath";

export const WORLD_LABEL_FADE_START_METERS = 9;
export const WORLD_LABEL_FADE_END_METERS = 14;

export interface WorldLabel extends ScreenRect {
  id: string;
  distance: number;
  hovered?: boolean;
  fixed?: boolean;
  uncapped?: boolean;
  draw?: (rect: ScreenRect) => void;
}

/** Distance fade for world labels: full opacity within ~9 m or when hovered, fading smoothly to 0 past 14 m. */
export function worldLabelAlpha(distance: number, hovered = false): number {
  if (hovered) return 1;
  if (distance <= WORLD_LABEL_FADE_START_METERS) return 1;
  if (distance >= WORLD_LABEL_FADE_END_METERS) return 0;
  return 1 - (distance - WORLD_LABEL_FADE_START_METERS) / (WORLD_LABEL_FADE_END_METERS - WORLD_LABEL_FADE_START_METERS);
}

/** Draws clean box-free world label text with a soft dark drop shadow. */
export function drawShadowedWorldText(
  ctx: CanvasRenderingContext2D,
  text: string,
  x: number,
  y: number,
  color: string,
  alpha = 1,
  maxWidth?: number
): void {
  if (alpha <= 0.01) return;
  ctx.save();
  ctx.textAlign = "center";
  ctx.shadowColor = "rgba(4,3,3,0.92)";
  ctx.shadowBlur = 5;
  ctx.shadowOffsetX = 0;
  ctx.shadowOffsetY = 1;
  ctx.globalAlpha = alpha * 0.85;
  ctx.fillStyle = "rgba(8,6,5,0.88)";
  if (maxWidth !== undefined) ctx.fillText(text, x, y + 1, maxWidth);
  else ctx.fillText(text, x, y + 1);
  ctx.globalAlpha = alpha;
  ctx.fillStyle = color;
  if (maxWidth !== undefined) ctx.fillText(text, x, y, maxWidth);
  else ctx.fillText(text, x, y);
  ctx.restore();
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

export function queueWorldText(
  ctx: CanvasRenderingContext2D,
  state: RenderState,
  id: string,
  distance: number,
  text: string,
  x: number,
  y: number,
  hovered = false
): void {
  const font = ctx.font;
  const fillStyle = String(ctx.fillStyle);
  const w = ctx.measureText(text).width + 8;
  state.worldLabels.push({
    id,
    distance,
    hovered,
    x: x - w / 2,
    y: y - 14,
    w,
    h: 18,
    draw: rect => {
      const alpha = worldLabelAlpha(distance, hovered);
      if (alpha <= 0.01) return;
      ctx.save();
      ctx.font = font;
      drawShadowedWorldText(ctx, text, x, rect.y + 14, fillStyle, alpha);
      ctx.restore();
    },
  });
}

export function flushWorldLabels(state: RenderState): void {
  for (const label of stackWorldLabels(state.worldLabels)) label.draw?.(label);
  state.worldLabels.length = 0;
}

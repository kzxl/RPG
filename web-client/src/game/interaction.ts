import type { Vec2Dto } from "../api/types";

export const INTERACTION_START_GRACE_MS = 800;
export const INTERACTION_STOP_CANCEL_MS = 250;
const MOVE_EPSILON_METERS = 0.005;

export interface PendingInteraction {
  kind: "loot" | "interactive" | "npc" | "portal";
  id: string;
  areaId: string;
  areaSeed: number;
  position: Vec2Dto;
  orderRevision?: number;
  startedAtMs?: number;
  moveObserved?: boolean;
  lastPosition?: Vec2Dto;
  stoppedAtMs?: number;
}

// Explicit server calls allow these ranges (RuntimeConfig plus the existing click slack).
export function planInteraction(
  p: PendingInteraction,
  player: Vec2Dto,
  alive: boolean,
  areaId: string,
  areaSeed: number,
  available: boolean,
  orderRevision?: number,
  moveTarget?: Vec2Dto | null,
  nowMs?: number
): "walk" | "act" | "cancel" {
  if (!alive || p.areaId !== areaId || p.areaSeed !== areaSeed || !available) return "cancel";
  if (orderRevision !== undefined && p.orderRevision !== undefined && p.orderRevision !== orderRevision) return "cancel";
  const range = p.kind === "loot" ? 3.9 : p.kind === "portal" ? 4.2 : p.kind === "npc" ? 3 : 3.6;
  if (Math.hypot(player.x - p.position.x, player.y - p.position.y) <= range) return "act";

  if (nowMs !== undefined && moveTarget !== undefined) {
    if (p.startedAtMs === undefined) p.startedAtMs = nowMs;
    const moved =
      p.lastPosition !== undefined &&
      Math.hypot(player.x - p.lastPosition.x, player.y - p.lastPosition.y) > MOVE_EPSILON_METERS;
    if (p.lastPosition === undefined) p.lastPosition = { x: player.x, y: player.y };

    if (moveTarget !== null || moved) {
      p.moveObserved = true;
      p.lastPosition = { x: player.x, y: player.y };
      p.stoppedAtMs = undefined;
      return "walk";
    }

    if (!p.moveObserved) {
      return nowMs - p.startedAtMs >= INTERACTION_START_GRACE_MS ? "cancel" : "walk";
    }

    if (p.stoppedAtMs === undefined) p.stoppedAtMs = nowMs;
    if (nowMs - p.stoppedAtMs >= INTERACTION_STOP_CANCEL_MS) return "cancel";
  }

  return "walk";
}

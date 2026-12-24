import type { Vec2Dto } from "../api/types";

/** Server skill slot reserved for the weapon basic attack (`BasicAttack.SlotIndex`). */
export const BASIC_ATTACK_SLOT = 0;
export const DEFAULT_BASIC_ATTACK_RANGE = 2.2;

export type BasicAttackPlan = "attack" | "chase" | "wait";

export function planBasicAttack(
  playerPos: Vec2Dto,
  targetPos: Vec2Dto,
  rangeMeters: number,
  cooldownSeconds: number,
  standStill: boolean
): BasicAttackPlan {
  const dist = Math.hypot(targetPos.x - playerPos.x, targetPos.y - playerPos.y);
  if (dist > rangeMeters) return standStill ? "wait" : "chase";
  return cooldownSeconds > 0 ? "wait" : "attack";
}

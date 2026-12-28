/** All actor feet share this offset in CSS pixels before zoom. */
export const FOOT_OFFSET = 5;
export const SHEET_FOOT_RATIO = 236 / 256;
export interface ActorFrameInput {
  hero: boolean; alive: boolean; deathAge: number; hitAge: number; windup: boolean;
  attackAge: number; castProgress: number | null; basicCast?: boolean; skillRelease?: boolean;
  moving: boolean; distance: number; size: number; elapsed: number; phase: number;
  telegraphProgress?: number | null; isFrozen?: boolean;
}
export function chooseActorFrame(a: ActorFrameInput): { row: number; frame: number } {
  const hitRow = a.hero ? 4 : 3;
  if (!a.alive) return { row: hitRow, frame: Math.min(3, 1 + Math.floor(a.deathAge / 0.225)) };
  const attacking = a.windup || a.attackAge >= 0 || a.castProgress !== null;
  if (a.hitAge < 0.12 && !attacking) return { row: hitRow, frame: 0 };
  if (a.windup) {
    const tp = a.telegraphProgress;
    return { row: 2, frame: tp != null && tp >= 0.65 ? 1 : 0 };
  }
  if (a.attackAge >= 0) return { row: a.hero && a.skillRelease ? 3 : 2,
    frame: a.hero ? (a.attackAge < 0.14 ? 2 : 3) : (a.attackAge < 0.035 ? 1 : a.attackAge < 0.14 ? 2 : 3) };
  if (a.castProgress !== null) return { row: a.basicCast ? 2 : 3, frame: Math.min(1, Math.floor(a.castProgress * 2)) };
  const freezeScale = a.isFrozen ? 0.12 : 1;
  if (a.moving) return { row: 1, frame: Math.floor((a.distance * freezeScale) / (a.hero ? 2.6 : 1.7 * a.size / 38) * (a.hero ? 8 : 4)) % (a.hero ? 8 : 4) };
  return { row: 0, frame: Math.floor(a.elapsed * 4 * freezeScale + a.phase) % 4 };
}
export function sheetLevel(targetPx: number): number {
  return [64, 96, 128, 192, 256].find(n => n >= targetPx) ?? 256;
}

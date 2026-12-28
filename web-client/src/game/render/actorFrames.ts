/** All actor feet share this offset in CSS pixels before zoom. */
export const FOOT_OFFSET = 5;
export const SHEET_FOOT_RATIO = 236 / 256;
export const LONG_ACTION_SHEETS: ReadonlySet<string> = new Set(["HERO_ASHWALKER_MALE", "B01"]);
export interface ActorFrameInput {
  hero: boolean; alive: boolean; deathAge: number; hitAge: number; windup: boolean;
  attackAge: number; attackSeconds?: number; castProgress: number | null; basicCast?: boolean; skillRelease?: boolean;
  moving: boolean; distance: number; size: number; elapsed: number; phase: number;
  telegraphProgress?: number | null; isFrozen?: boolean; longAction?: boolean;
}
export function chooseActorFrame(a: ActorFrameInput): { row: number; frame: number } {
  const hitRow = a.hero ? 4 : 3;
  if (!a.alive) return { row: hitRow, frame: Math.min(3, 1 + Math.floor(a.deathAge / 0.225)) };
  const attacking = a.windup || a.attackAge >= 0 || a.castProgress !== null;
  if (a.hitAge < 0.12 && !attacking) return { row: hitRow, frame: 0 };
  if (a.windup) {
    const tp = a.telegraphProgress;
    if (a.longAction) {
      return { row: 2, frame: tp == null ? 2 : tp < 0.2 ? 0 : tp < 0.45 ? 1 : tp < 0.92 ? 2 : 3 };
    }
    return { row: 2, frame: tp != null && tp >= 0.65 ? 1 : 0 };
  }
  if (a.attackAge >= 0) {
    const row = a.hero && a.skillRelease ? 3 : 2;
    if (a.longAction) {
      if (a.attackAge < 0.035) return { row, frame: 3 };
      if (a.attackAge < 0.14) return { row, frame: 4 };
      if (a.attackSeconds !== undefined && a.attackSeconds <= 0.3) {
        const rem = a.attackSeconds - 0.14;
        if (rem <= 0) return { row, frame: 7 };
        return { row, frame: Math.min(7, 5 + Math.floor(((a.attackAge - 0.14) / rem) * 3)) };
      }
      return { row, frame: a.attackAge < 0.22 ? 5 : a.attackAge < 0.3 ? 6 : 7 };
    }
    return { row, frame: a.hero ? (a.attackAge < 0.14 ? 2 : 3) : (a.attackAge < 0.035 ? 1 : a.attackAge < 0.14 ? 2 : 3) };
  }
  if (a.castProgress !== null) {
    const row = a.basicCast ? 2 : 3;
    if (a.longAction) {
      const p = a.castProgress;
      return { row, frame: p < 0.2 ? 0 : p < 0.45 ? 1 : p < 0.85 ? 2 : 3 };
    }
    return { row, frame: Math.min(1, Math.floor(a.castProgress * 2)) };
  }
  const freezeScale = a.isFrozen ? 0.12 : 1;
  if (a.moving) return { row: 1, frame: Math.floor((a.distance * freezeScale) / (a.hero ? 2.6 : 1.7 * a.size / 38) * (a.hero ? 8 : 4)) % (a.hero ? 8 : 4) };
  return { row: 0, frame: Math.floor(a.elapsed * 4 * freezeScale + a.phase) % 4 };
}
export function sheetLevel(targetPx: number): number {
  return [64, 96, 128, 192, 256].find(n => n >= targetPx) ?? 256;
}

import type { SpriteAnimClip, SpriteSheetEntry } from "./spriteSheetRegistry";

export type SpriteAnimStateName = "idle" | "run" | "attack" | "cast" | "windup" | "dead";

export interface SpriteAnimInput {
  isAlive: boolean;
  isFrozen?: boolean;
  windup?: boolean;
  /** 0..1 normalized progress through a committed telegraph windup. */
  telegraphProgress?: number | null;
  /** 1 -> 0 remaining normalized fraction of an active melee/attack swing. */
  attackT?: number;
  isCasting?: boolean;
  /** 0..1 normalized progress through an active cast/channel bar. */
  castProgress?: number | null;
  speed: number;
  walkPhase: number;
  elapsed: number;
}

export interface ResolvedSpriteFrame {
  row: number;
  col: number;
  src: readonly [number, number, number, number];
  stateName: SpriteAnimStateName;
  /** Scale factor applied to EntityAnimator procedural bob (softer on multi-frame sheets). */
  bobAttenuation: number;
}

function clampFrame(idx: number, count: number): number {
  if (count <= 1) return 0;
  return Math.max(0, Math.min(count - 1, idx));
}

function resolveClip(entry: SpriteSheetEntry, preferred: string[]): SpriteAnimClip {
  for (const name of preferred) {
    if (entry.animations[name]) return entry.animations[name];
  }
  return entry.animations.idle ?? { row: 0, frames: entry.cols, fps: 5, loop: true };
}

/**
 * Pure state-to-frame resolver backed by `sheets_manifest.json` v2 metadata.
 * Supports Anticipation/Active/Recovery scrubbing for casts/telegraphs and slows playback while Frozen.
 */
export function resolveSpriteFrame(entry: SpriteSheetEntry, input: SpriteAnimInput): ResolvedSpriteFrame {
  const timeRate = input.isFrozen ? 0.08 : 1;
  const effElapsed = input.elapsed * timeRate;
  const fw = entry.frameWidth;
  const fh = entry.frameHeight;

  let stateName: SpriteAnimStateName = "idle";
  let clip = resolveClip(entry, ["idle"]);
  let col = 0;

  if (!input.isAlive) {
    stateName = "dead";
    clip = resolveClip(entry, ["death", "dead", "idle"]);
    col = clip.row === entry.animations.death?.row ? clip.frames - 1 : 0;
  } else if (input.windup) {
    stateName = "windup";
    clip = resolveClip(entry, ["windup", "cast", "attack", "idle"]);
    if (input.telegraphProgress != null && Number.isFinite(input.telegraphProgress)) {
      const p = Math.max(0, Math.min(0.999, input.telegraphProgress));
      col = clampFrame(Math.floor(p * clip.frames), clip.frames);
    } else {
      col = Math.floor(effElapsed * clip.fps) % Math.max(1, clip.frames);
    }
  } else if ((input.attackT ?? 0) > 0) {
    stateName = "attack";
    clip = resolveClip(entry, ["attack", "idle"]);
    const progress = Math.max(0, Math.min(0.999, 1 - (input.attackT ?? 0)));
    col = clampFrame(Math.floor(progress * clip.frames), clip.frames);
  } else if (input.isCasting) {
    stateName = "cast";
    clip = resolveClip(entry, ["cast", "attack", "idle"]);
    if (input.castProgress != null && Number.isFinite(input.castProgress)) {
      const p = Math.max(0, Math.min(0.999, input.castProgress));
      col = clampFrame(Math.floor(p * clip.frames), clip.frames);
    } else {
      col = Math.floor(effElapsed * clip.fps) % Math.max(1, clip.frames);
    }
  } else if (input.speed > 0.35) {
    stateName = "run";
    clip = resolveClip(entry, ["run", "walk", "idle"]);
    col = Math.floor(input.walkPhase * timeRate * 2) % Math.max(1, clip.frames);
  } else {
    stateName = "idle";
    clip = resolveClip(entry, ["idle"]);
    col = Math.floor(effElapsed * clip.fps) % Math.max(1, clip.frames);
  }

  return {
    row: clip.row,
    col,
    src: [col * fw, clip.row * fh, fw, fh],
    stateName,
    bobAttenuation: 0.42,
  };
}

import { expect, it } from "vitest";
import { chooseActorFrame, sheetLevel, FOOT_OFFSET } from "../game/render/actorFrames";
const idle = { hero: false, alive: true, deathAge: 0, hitAge: 1, windup: false, attackAge: -1, castProgress: null, moving: false, distance: 0, size: 38, elapsed: 0, phase: 0 };
it("prioritizes death, hit, windup, attack, cast, movement, idle", () => {
  expect(chooseActorFrame({ ...idle, alive: false, deathAge: 1 })).toEqual({ row: 3, frame: 3 });
  expect(chooseActorFrame({ ...idle, hitAge: 0.05 })).toEqual({ row: 3, frame: 0 });
  expect(chooseActorFrame({ ...idle, hitAge: 0, windup: true })).toEqual({ row: 2, frame: 0 });
  expect(chooseActorFrame({ ...idle, hitAge: 0, attackAge: 0.05 })).toEqual({ row: 2, frame: 2 });
  expect(chooseActorFrame({ ...idle, hero: true, hitAge: 0, castProgress: 0.5 })).toEqual({ row: 3, frame: 1 });
  expect(chooseActorFrame({ ...idle, hero: true, basicCast: true, castProgress: 0.5 })).toEqual({ row: 2, frame: 1 });
  expect(chooseActorFrame({ ...idle, hero: true, attackAge: 0.05, skillRelease: false })).toEqual({ row: 2, frame: 2 });
  expect(chooseActorFrame({ ...idle, hero: true, attackAge: 0.05, skillRelease: true })).toEqual({ row: 3, frame: 2 });
});
it("advances movement by distance and scales the monster stride", () => {
  const run = { ...idle, moving: true };
  expect(chooseActorFrame({ ...run, distance: 1.69 }).frame).toBe(3);
  expect(chooseActorFrame({ ...run, distance: 1.7 }).frame).toBe(0);
  expect(chooseActorFrame({ ...run, hero: true, distance: 2.59 }).frame).toBe(7);
  expect(chooseActorFrame({ ...run, size: 76, distance: 1.7 }).frame).toBe(2);
  expect(chooseActorFrame({ ...run, elapsed: 100 })).toEqual(chooseActorFrame(run));
});
it("hits within 70ms after windup, holds death, and chooses crisp mip levels", () => {
  expect(chooseActorFrame({ ...idle, attackAge: 0 }).frame).toBe(1);
  expect(chooseActorFrame({ ...idle, attackAge: 0.069 }).frame).toBe(2);
  expect(chooseActorFrame({ ...idle, alive: false, deathAge: 0.44 }).frame).toBe(2);
  expect(chooseActorFrame({ ...idle, alive: false, deathAge: 0.45 }).frame).toBe(3);
  expect(chooseActorFrame({ ...idle, hero: true, alive: false, deathAge: 10 })).toEqual({ row: 4, frame: 3 });
  expect([63, 65, 100, 150, 200].map(sheetLevel)).toEqual([64, 96, 128, 192, 256]);
  expect(FOOT_OFFSET).toBe(5);
});

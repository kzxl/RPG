import { afterEach, expect, it, vi } from "vitest";
import { getAnimationFrame } from "../game/assetLoader";
import { chooseActorFrame, LONG_ACTION_SHEETS, sheetLevel, FOOT_OFFSET } from "../game/render/actorFrames";
import { EntityAnimator, sheetPose } from "../game/render/entityAnimator";
import { spritePickRect } from "../game/render/isoMath";

afterEach(() => vi.unstubAllGlobals());

const idle = { hero: false, alive: true, deathAge: 0, hitAge: 1, windup: false, attackAge: -1, castProgress: null, moving: false, distance: 0, size: 38, elapsed: 0, phase: 0 };
it("prioritizes death, hit, windup, attack, cast, movement, idle", () => {
  expect(chooseActorFrame({ ...idle, alive: false, deathAge: 1 })).toEqual({ row: 3, frame: 3 });
  expect(chooseActorFrame({ ...idle, hitAge: 0.05 })).toEqual({ row: 3, frame: 0 });
  expect(chooseActorFrame({ ...idle, hitAge: 0, windup: true })).toEqual({ row: 2, frame: 0 });
  expect(chooseActorFrame({ ...idle, hitAge: 0, windup: true, telegraphProgress: 0.64 })).toEqual({ row: 2, frame: 0 });
  expect(chooseActorFrame({ ...idle, hitAge: 0, windup: true, telegraphProgress: 0.65 })).toEqual({ row: 2, frame: 1 });
  expect(chooseActorFrame({ ...idle, hitAge: 0, attackAge: 0.05 })).toEqual({ row: 2, frame: 2 });
  expect(chooseActorFrame({ ...idle, hitAge: 0, attackAge: 0.14 })).toEqual({ row: 2, frame: 3 });
  expect(chooseActorFrame({ ...idle, hero: true, hitAge: 0, castProgress: 0.5 })).toEqual({ row: 3, frame: 1 });
  expect(chooseActorFrame({ ...idle, hero: true, basicCast: true, castProgress: 0.5 })).toEqual({ row: 2, frame: 1 });
  expect(chooseActorFrame({ ...idle, hero: true, attackAge: 0.05, skillRelease: false })).toEqual({ row: 2, frame: 2 });
  expect(chooseActorFrame({ ...idle, hero: true, attackAge: 0.05, skillRelease: true })).toEqual({ row: 3, frame: 2 });
  expect(chooseActorFrame({ ...idle, hero: true, attackAge: 0.14, skillRelease: false })).toEqual({ row: 2, frame: 3 });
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
it("maps 8-frame longAction wind-up, attack, and cast across every threshold", () => {
  expect(LONG_ACTION_SHEETS.has("HERO_ASHWALKER_MALE")).toBe(true);
  expect(LONG_ACTION_SHEETS.has("B01")).toBe(true);
  expect(LONG_ACTION_SHEETS.has("MON001")).toBe(false);

  // Monster wind-up boundaries: <0.2 -> 0, <0.45 -> 1, <0.92 -> 2, else 3; null/undefined -> 2
  const mWindup = { ...idle, windup: true, longAction: true };
  expect(chooseActorFrame(mWindup)).toEqual({ row: 2, frame: 2 });
  expect(chooseActorFrame({ ...mWindup, telegraphProgress: null })).toEqual({ row: 2, frame: 2 });
  expect(chooseActorFrame({ ...mWindup, telegraphProgress: 0.199 })).toEqual({ row: 2, frame: 0 });
  expect(chooseActorFrame({ ...mWindup, telegraphProgress: 0.2 })).toEqual({ row: 2, frame: 1 });
  expect(chooseActorFrame({ ...mWindup, telegraphProgress: 0.449 })).toEqual({ row: 2, frame: 1 });
  expect(chooseActorFrame({ ...mWindup, telegraphProgress: 0.45 })).toEqual({ row: 2, frame: 2 });
  expect(chooseActorFrame({ ...mWindup, telegraphProgress: 0.919 })).toEqual({ row: 2, frame: 2 });
  expect(chooseActorFrame({ ...mWindup, telegraphProgress: 0.92 })).toEqual({ row: 2, frame: 3 });

  // Monster attack boundaries: <0.035 -> 3, <0.14 -> 4 (HIT), <0.22 -> 5, <0.30 -> 6, else 7
  const mAtk = { ...idle, longAction: true };
  expect(chooseActorFrame({ ...mAtk, attackAge: 0 })).toEqual({ row: 2, frame: 3 });
  expect(chooseActorFrame({ ...mAtk, attackAge: 0.034 })).toEqual({ row: 2, frame: 3 });
  expect(chooseActorFrame({ ...mAtk, attackAge: 0.035 })).toEqual({ row: 2, frame: 4 });
  expect(chooseActorFrame({ ...mAtk, attackAge: 0.139 })).toEqual({ row: 2, frame: 4 });
  expect(chooseActorFrame({ ...mAtk, attackAge: 0.14 })).toEqual({ row: 2, frame: 5 });
  expect(chooseActorFrame({ ...mAtk, attackAge: 0.219 })).toEqual({ row: 2, frame: 5 });
  expect(chooseActorFrame({ ...mAtk, attackAge: 0.22 })).toEqual({ row: 2, frame: 6 });
  expect(chooseActorFrame({ ...mAtk, attackAge: 0.299 })).toEqual({ row: 2, frame: 6 });
  expect(chooseActorFrame({ ...mAtk, attackAge: 0.3 })).toEqual({ row: 2, frame: 7 });

  // Monster attackSeconds = 0.30 compresses recovery frames 5-7 into (0.14, 0.30) while keeping HIT at [0.035, 0.14)
  expect(chooseActorFrame({ ...mAtk, attackSeconds: 0.3, attackAge: 0.034 }).frame).toBe(3);
  expect(chooseActorFrame({ ...mAtk, attackSeconds: 0.3, attackAge: 0.035 }).frame).toBe(4);
  expect(chooseActorFrame({ ...mAtk, attackSeconds: 0.3, attackAge: 0.139 }).frame).toBe(4);
  expect(chooseActorFrame({ ...mAtk, attackSeconds: 0.3, attackAge: 0.14 }).frame).toBe(5);
  expect(chooseActorFrame({ ...mAtk, attackSeconds: 0.3, attackAge: 0.2 }).frame).toBe(6);
  expect(chooseActorFrame({ ...mAtk, attackSeconds: 0.3, attackAge: 0.25 }).frame).toBe(7);
  expect(chooseActorFrame({ ...mAtk, attackSeconds: 0.3, attackAge: 0.299 }).frame).toBe(7);

  // Hero attack/release boundaries (PLAYER_ATTACK_SECONDS = 0.34 keeps frame 7 at [0.30, 0.34))
  const hAtk = { ...idle, hero: true, longAction: true, attackSeconds: 0.34 };
  expect(chooseActorFrame({ ...hAtk, attackAge: 0, skillRelease: false })).toEqual({ row: 2, frame: 3 });
  expect(chooseActorFrame({ ...hAtk, attackAge: 0.034, skillRelease: true })).toEqual({ row: 3, frame: 3 });
  expect(chooseActorFrame({ ...hAtk, attackAge: 0.035, skillRelease: false })).toEqual({ row: 2, frame: 4 });
  expect(chooseActorFrame({ ...hAtk, attackAge: 0.139, skillRelease: true })).toEqual({ row: 3, frame: 4 });
  expect(chooseActorFrame({ ...hAtk, attackAge: 0.14, skillRelease: false })).toEqual({ row: 2, frame: 5 });
  expect(chooseActorFrame({ ...hAtk, attackAge: 0.219, skillRelease: true })).toEqual({ row: 3, frame: 5 });
  expect(chooseActorFrame({ ...hAtk, attackAge: 0.22, skillRelease: false })).toEqual({ row: 2, frame: 6 });
  expect(chooseActorFrame({ ...hAtk, attackAge: 0.299, skillRelease: true })).toEqual({ row: 3, frame: 6 });
  expect(chooseActorFrame({ ...hAtk, attackAge: 0.3, skillRelease: false })).toEqual({ row: 2, frame: 7 });
  expect(chooseActorFrame({ ...hAtk, attackAge: 0.339, skillRelease: true })).toEqual({ row: 3, frame: 7 });

  // Hero cast progress boundaries: <0.2 -> 0, <0.45 -> 1, <0.85 -> 2, else 3
  const hCast = { ...idle, hero: true, longAction: true };
  expect(chooseActorFrame({ ...hCast, castProgress: 0.199, basicCast: false })).toEqual({ row: 3, frame: 0 });
  expect(chooseActorFrame({ ...hCast, castProgress: 0.2, basicCast: false })).toEqual({ row: 3, frame: 1 });
  expect(chooseActorFrame({ ...hCast, castProgress: 0.449, basicCast: true })).toEqual({ row: 2, frame: 1 });
  expect(chooseActorFrame({ ...hCast, castProgress: 0.45, basicCast: true })).toEqual({ row: 2, frame: 2 });
  expect(chooseActorFrame({ ...hCast, castProgress: 0.849, basicCast: false })).toEqual({ row: 3, frame: 2 });
  expect(chooseActorFrame({ ...hCast, castProgress: 0.85, basicCast: true })).toEqual({ row: 2, frame: 3 });

  // LongAction drops procedural windup shake and attack lunge while preserving hit recoil
  const animator = new EntityAnimator();
  animator.beginFrame(0.016);
  const anim = animator.observe("b01", { x: 0, y: 0 }, 100, 0.016);
  anim.windup = true;
  anim.attackT = 0.5;
  anim.attackDir = { x: 1, y: 0 };
  const shortPose = sheetPose(anim, 0.1, 1, false);
  const longPose = sheetPose(anim, 0.1, 1, true);
  expect(shortPose.dx).not.toBe(0);
  expect(longPose.dx).toBe(0);
  expect(longPose.dy).toBe(0);
  anim.hitT = 1;
  anim.hitDir = { x: -1, y: 0 };
  expect(sheetPose(anim, 0.1, 1, true).dx).toBe(-4);
});
it("slices a 2048-wide monster sheet into 256px cells, scales mips by width, and clamps out-of-range frames", () => {
  const createdImgs: Array<{ src: string; naturalWidth: number; naturalHeight: number; onload: (() => void) | null; onerror: (() => void) | null }> = [];
  vi.stubGlobal("Image", class {
    src = "";
    naturalWidth = 2048;
    naturalHeight = 1024;
    onload: (() => void) | null = null;
    onerror: (() => void) | null = null;
    constructor() { createdImgs.push(this); }
  });
  const canvases: Array<{ width: number; height: number; drawImage: ReturnType<typeof vi.fn> }> = [];
  vi.stubGlobal("document", {
    createElement: () => {
      const drawImage = vi.fn();
      const c = {
        width: 0,
        height: 0,
        drawImage,
        getContext: () => ({
          imageSmoothingEnabled: false,
          imageSmoothingQuality: "",
          drawImage,
          getImageData: () => ({ data: new Uint8ClampedArray(c.width * c.height * 4) }),
        }),
      };
      canvases.push(c);
      return c;
    },
  });

  expect(getAnimationFrame("B01_WIDE_TEST", false, 256, 2, 0)).toBeNull();
  createdImgs[0].onload?.();

  // Full-res 256px cells across all 8 columns
  expect(getAnimationFrame("B01_WIDE_TEST", false, 256, 2, 0)?.src).toEqual([0, 512, 256, 256]);
  expect(getAnimationFrame("B01_WIDE_TEST", false, 256, 2, 4)?.src).toEqual([1024, 512, 256, 256]);
  expect(getAnimationFrame("B01_WIDE_TEST", false, 256, 2, 7)?.src).toEqual([1792, 512, 256, 256]);
  // Out-of-range frames clamp instead of returning undefined
  expect(getAnimationFrame("B01_WIDE_TEST", false, 256, 2, 99)?.src).toEqual([1792, 512, 256, 256]);
  expect(getAnimationFrame("B01_WIDE_TEST", false, 256, -1, -3)?.src).toEqual([0, 0, 256, 256]);

  // Mip level 96 (targetPx = 80) creates an 8*96 x 4*96 canvas
  const mip = getAnimationFrame("B01_WIDE_TEST", false, 80, 2, 7);
  expect(mip?.src).toEqual([672, 192, 96, 96]);
  const mipCanvas = canvases.find(c => c.width === 768 && c.height === 384);
  expect(mipCanvas).toBeDefined();
  expect(mipCanvas?.drawImage).toHaveBeenCalledWith(createdImgs[0], 0, 0, 768, 384);

  // Pick rect measures the 256x256 frame src, not the 2048x1024 sheet
  const idleFrame = getAnimationFrame("B01_WIDE_TEST", false, 256, 0, 0)!;
  const before = canvases.length;
  spritePickRect(idleFrame, { x: 0, y: 0, w: 100, h: 100 }, 1);
  const pickCanvas = canvases[before];
  expect(pickCanvas.width).toBe(256);
  expect(pickCanvas.height).toBe(256);
  expect(pickCanvas.drawImage).toHaveBeenCalledWith(createdImgs[0], 0, 0, 256, 256, 0, 0, 256, 256);

  // 1024-wide monster sheet still has 4 columns and clamps out-of-range frame 5 to col 3
  expect(getAnimationFrame("MON_NARROW_TEST", false, 256, 2, 0)).toBeNull();
  createdImgs[1].naturalWidth = 1024;
  createdImgs[1].naturalHeight = 1024;
  createdImgs[1].onload?.();
  expect(getAnimationFrame("MON_NARROW_TEST", false, 256, 2, 5)?.src).toEqual([768, 512, 256, 256]);
});

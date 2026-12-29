import { afterEach, describe, expect, it, vi } from "vitest";
import type { VisualPingDto } from "../api/types";
import { clearAssetLoaderCacheForTests, getPaintedFxSheet } from "../game/assetLoader";
import { projectGroundRadius } from "../game/render/isoMath";
import { DEFAULT_PAINTED_FX_SHEETS, getAllPaintedFxUrls, getPaintedFxEntry } from "../game/render/spriteSheetRegistry";
import {
  AREA_CONTRAST_PEAK_ALPHA,
  CHAOS_WAVE_HEIGHT_SCALE,
  COLD_AREA_CONTRAST_PEAK_ALPHA,
  DAMAGE_PUNCH_COLORS,
  DAMAGE_TYPE_FX_SHEET,
  GROUND_MARK_FADE_IN_RATIO,
  IMPACT_OVERSHOOT_PEAK,
  IMPACT_OVERSHOOT_SECONDS,
  IMPACT_PUNCH_SECONDS,
  ISO_GROUND_SQUASH,
  MAX_AREA_SHEETS_PER_CAST,
  MAX_SHEET_DRAWS_PER_FRAME,
  SkillVfxSystem,
  VORTEX_PAINTED_SQUASH,
  applyGroundPlanePoint,
  areaContrastAlpha,
  canDrawCastAreaSheet,
  chaosWaveCrestScale,
  computeGroundPlaneTransform,
  fireBurstAnchorY,
  getProcessedPaintedFxSheet,
  groundMarkPhase,
  hitBurstAlphaScale,
  impactOvershootScale,
  impactPunchAlpha,
  paintedCorridorCrestWidth,
  paintedRadiusDrawWidth,
  processPaintedFxPixels,
  radiusAlphaScale,
  selectPaintedFrame,
  sheetPixelTreatment,
} from "../game/skillVfx";

interface DrawCall {
  source: unknown;
  sx: number;
  sy: number;
  sw: number;
  sh: number;
  dx: number;
  dy: number;
  dw: number;
  dh: number;
  alpha: number;
  op: GlobalCompositeOperation;
}

function makeCanvasRecorder() {
  const draws: DrawCall[] = [];
  const fills: Array<{ alpha: number; op: GlobalCompositeOperation }> = [];
  const ellipses: Array<{ rx: number; ry: number; alpha: number }> = [];
  let alpha = 1;
  let op: GlobalCompositeOperation = "source-over";
  const ctx = {
    save: vi.fn(),
    restore: vi.fn(() => { alpha = 1; op = "source-over"; }),
    translate: vi.fn(),
    scale: vi.fn(),
    rotate: vi.fn(),
    beginPath: vi.fn(),
    closePath: vi.fn(),
    moveTo: vi.fn(),
    lineTo: vi.fn(),
    ellipse: vi.fn((_x: number, _y: number, rx: number, ry: number) => {
      ellipses.push({ rx, ry, alpha });
    }),
    fill: vi.fn(() => {
      fills.push({ alpha, op });
    }),
    stroke: vi.fn(),
    fillRect: vi.fn(),
    drawImage: vi.fn((...args: unknown[]) => {
      if (args.length === 9) {
        draws.push({
          source: args[0],
          sx: args[1] as number,
          sy: args[2] as number,
          sw: args[3] as number,
          sh: args[4] as number,
          dx: args[5] as number,
          dy: args[6] as number,
          dw: args[7] as number,
          dh: args[8] as number,
          alpha,
          op,
        });
      } else if (args.length === 5) {
        draws.push({
          source: args[0],
          sx: 0,
          sy: 0,
          sw: 0,
          sh: 0,
          dx: args[1] as number,
          dy: args[2] as number,
          dw: args[3] as number,
          dh: args[4] as number,
          alpha,
          op,
        });
      }
    }),
    createLinearGradient: vi.fn(() => ({ addColorStop: vi.fn() })),
    createRadialGradient: vi.fn(() => ({ addColorStop: vi.fn() })),
    get globalAlpha() { return alpha; },
    set globalAlpha(v: number) { alpha = v; },
    get globalCompositeOperation() { return op; },
    set globalCompositeOperation(v: GlobalCompositeOperation) { op = v; },
    fillStyle: "",
    strokeStyle: "",
    lineWidth: 1,
    lineCap: "butt",
    lineJoin: "miter",
  } as unknown as CanvasRenderingContext2D;
  return { ctx, draws, fills, ellipses };
}

function stubLoadedImages(failPredicate?: (src: string) => boolean) {
  class FakeImage {
    complete = true;
    naturalWidth = 1344;
    naturalHeight = 756;
    decoding = "async";
    onload: (() => void) | null = null;
    onerror: (() => void) | null = null;
    private _src = "";
    get src() { return this._src; }
    set src(val: string) {
      this._src = val;
      if (val.includes("MARK_")) {
        this.naturalWidth = 1024;
        this.naturalHeight = 1024;
      } else {
        this.naturalWidth = 1344;
        this.naturalHeight = 756;
      }
      if (failPredicate?.(val)) {
        this.complete = false;
        this.onerror?.();
      } else {
        this.complete = true;
        this.onload?.();
      }
    }
  }
  vi.stubGlobal("Image", FakeImage);
  vi.stubGlobal("document", {
    createElement: () => ({
      width: 64,
      height: 64,
      toDataURL: () => "data:image/webp;base64,AA==",
      getContext: () => ({
        imageSmoothingEnabled: true,
        imageSmoothingQuality: "high",
        createRadialGradient: () => ({ addColorStop: vi.fn() }),
        fillStyle: "",
        fillRect: vi.fn(),
        drawImage: vi.fn(),
      }),
    }),
  });
}

function makePing(overrides: Partial<VisualPingDto>): VisualPingDto {
  return {
    sequence: 1,
    skillId: "SKL002",
    damageType: "Cold",
    origin: { x: 0, y: 0 },
    center: { x: 4, y: 2 },
    radiusMeters: 3.5,
    remainingSeconds: 1,
    totalSeconds: 1,
    impactDelaySeconds: 0,
    hitTargetIds: ["mob-1"],
    hitPositions: [{ x: 4, y: 2 }],
    anyCritical: false,
    isBeneficial: true,
    ...overrides,
  };
}

describe("painted skill VFX pipeline", () => {
  afterEach(() => {
    clearAssetLoaderCacheForTests();
    vi.unstubAllGlobals();
  });

  it("selects neighbouring frames and smooth cross-fade weights for one-shot and looping 8-frame sheets", () => {
    const start = selectPaintedFrame(0, 8, false);
    expect(start).toEqual({ index0: 0, index1: 1, weight0: 1, weight1: 0 });

    const mid = selectPaintedFrame(0.5, 8, false);
    // 0.5 * 7 = 3.5 -> exact 50/50 blend between frames 3 and 4
    expect(mid.index0).toBe(3);
    expect(mid.index1).toBe(4);
    expect(mid.weight0).toBeCloseTo(0.5, 5);
    expect(mid.weight1).toBeCloseTo(0.5, 5);
    expect(mid.weight0 + mid.weight1).toBeCloseTo(1, 5);

    const end = selectPaintedFrame(1, 8, false);
    expect(end).toEqual({ index0: 7, index1: 7, weight0: 1, weight1: 0 });

    // Looping wraps from frame 7 back into frame 0
    const wrap = selectPaintedFrame(7.5 / 8, 8, true);
    expect(wrap.index0).toBe(7);
    expect(wrap.index1).toBe(0);
    expect(wrap.weight0).toBeCloseTo(0.5, 5);
    expect(wrap.weight1).toBeCloseTo(0.5, 5);
  });

  it("falls back cleanly to legacy geometry when a painted sheet is missing", () => {
    stubLoadedImages((src) => src.includes("FX_FROST_NOVA"));
    expect(getPaintedFxSheet("FX_FROST_NOVA")).toBeNull();

    const { ctx, fills, ellipses } = makeCanvasRecorder();
    const vfx = new SkillVfxSystem();
    vfx.ingest([makePing({ sequence: 101, skillId: "SKL002", damageType: "Cold", radiusMeters: 3.5 })]);
    vfx.update(0.1);
    vfx.draw(ctx);

    // Fallback IceNova draws its legacy translucent disc and frost rings at exact hit radius
    const expectedRx = projectGroundRadius(3.5, 32, 16).rx;
    expect(fills.length).toBeGreaterThan(0);
    expect(ellipses.some((e) => Math.abs(e.rx - expectedRx) < 1)).toBe(true);
  });

  it("scales painted IceNova and ChaosWave crests to match the true hit radius and corridor width", () => {
    stubLoadedImages();
    const frostEntry = getPaintedFxEntry("FX_FROST_NOVA")!;
    const chaosEntry = getPaintedFxEntry("FX_CHAOS_WAVE")!;

    // 1. IceNova: visible painted width = drawW * fillRatioX == 2 * projectGroundRadius(radius).rx
    const radiusMeters = 4.0;
    const expectedDiameterPx = 2 * projectGroundRadius(radiusMeters, 32, 16).rx;
    const novaDrawW = paintedRadiusDrawWidth(radiusMeters, frostEntry.fillRatioX);
    expect(novaDrawW * frostEntry.fillRatioX).toBeCloseTo(expectedDiameterPx, 4);

    const { ctx, draws, fills } = makeCanvasRecorder();
    const vfx = new SkillVfxSystem();
    vfx.ingest([makePing({ sequence: 201, skillId: "SKL002", damageType: "Cold", radiusMeters, hitIds: [], hitTargetIds: [], hitPositions: [] } as Partial<VisualPingDto>)]);
    vfx.update(0.18); // past 150ms soft edge, mid-animation cross-fade
    vfx.draw(ctx);

    // Drawn with "screen" blending (prevents additive white-out), cross-fading two frames, no filled polygon
    const sheetDraws = draws.filter((d) => d.sw > 0);
    expect(sheetDraws.length).toBeGreaterThanOrEqual(2);
    expect(sheetDraws.every((d) => d.op === "screen")).toBe(true);
    const novaDraw = sheetDraws.find((d) => Math.abs(d.dw - novaDrawW) < 0.5);
    expect(novaDraw).toBeDefined();
    expect(novaDraw!.dw * frostEntry.fillRatioX).toBeCloseTo(expectedDiameterPx, 2);
    // Large AoE (>3m) lowers alpha so monsters underneath stay readable
    expect(novaDraw!.alpha).toBeLessThan(0.8);
    expect(fills).toHaveLength(0);

    // 2. ChaosWave corridor: 3 overlapping crests grow from 0.8 to 1.25 along the corridor
    const widthMeters = 2.6;
    const expectedCorridorPx = 2 * projectGroundRadius(widthMeters * 0.5, 32, 16).rx;
    const singleCrestW = paintedCorridorCrestWidth(widthMeters, chaosEntry.fillRatioX, 3);
    const lowCrestW = paintedCorridorCrestWidth(widthMeters, chaosEntry.fillRatioX, 1);
    expect(lowCrestW * chaosEntry.fillRatioX).toBeCloseTo(expectedCorridorPx, 4);
    expect(singleCrestW * chaosEntry.fillRatioX).toBeCloseTo(expectedCorridorPx * 0.72, 4);
    expect(chaosWaveCrestScale(0)).toBeCloseTo(0.8, 5);
    expect(chaosWaveCrestScale(1)).toBeCloseTo(1.25, 5);

    const recEarly = makeCanvasRecorder();
    const recLate = makeCanvasRecorder();
    const vfx2 = new SkillVfxSystem();
    vfx2.ingest([makePing({
      sequence: 202,
      skillId: "SKL009",
      damageType: "Chaos",
      origin: { x: 0, y: 0 },
      center: { x: 8, y: 0 },
      rangeMeters: 8.5,
      lineWidthMeters: widthMeters,
      hitTargetIds: [],
      hitPositions: [],
    })]);
    vfx2.update(0.05);
    vfx2.draw(recEarly.ctx);
    vfx2.update(0.28);
    vfx2.draw(recLate.ctx);

    const chaosSources = new Set(getPaintedFxSheet("FX_CHAOS_WAVE")!.cells.map((c) => c.source));
    const earlyCrests = recEarly.draws.filter((d) => chaosSources.has(d.source as CanvasImageSource));
    const lateCrests = recLate.draws.filter((d) => chaosSources.has(d.source as CanvasImageSource));
    expect(earlyCrests.length).toBeGreaterThanOrEqual(3);
    expect(lateCrests.length).toBeGreaterThanOrEqual(3);
    // Crests grow along the corridor and stay within [0.8, 1.25] * singleCrestW
    const earlyMaxW = Math.max(...earlyCrests.map((d) => d.dw));
    const lateMaxW = Math.max(...lateCrests.map((d) => d.dw));
    expect(lateMaxW).toBeGreaterThan(earlyMaxW);
    expect(earlyMaxW).toBeGreaterThanOrEqual(singleCrestW * 0.79);
    expect(lateMaxW).toBeLessThanOrEqual(singleCrestW * 1.26);
    expect(recLate.fills).toHaveLength(0);
  });

  it("caps painted sheet draws at 60 per frame under heavy load and respects low VFX and screenShake settings", () => {
    stubLoadedImages();
    const vfx = new SkillVfxSystem();
    const skills = ["SKL001", "SKL002", "SKL003", "SKL004", "SKL005", "SKL006", "SKL007", "SKL008", "SKL009", "SKL010", "SKL011", "SKL012"];
    const pings: VisualPingDto[] = [];
    for (let i = 0; i < 30; i++) {
      pings.push(makePing({
        sequence: 300 + i,
        skillId: skills[i % skills.length],
        damageType: i % 2 === 0 ? "Fire" : "Chaos",
        origin: { x: i * 0.4, y: 0 },
        center: { x: i * 0.4 + 3, y: 2 },
        radiusMeters: 3.0,
        rangeMeters: 7.0,
        lineWidthMeters: 2.2,
        coneAngleDegrees: 60,
        impactDelaySeconds: 0,
        anyCritical: i % 3 === 0,
        hitTargetIds: [`m-${i}-a`, `m-${i}-b`],
        hitPositions: [{ x: i * 0.4 + 3, y: 2 }, { x: i * 0.4 + 3.5, y: 2.3 }],
      }));
    }
    vfx.ingest(pings);
    vfx.update(0.16, { vfxLevel: "high", screenShake: 1 });
    const recHigh = makeCanvasRecorder();
    vfx.draw(recHigh.ctx, { vfxLevel: "high", screenShake: 1 });
    expect(vfx.lastSheetDrawCount).toBeGreaterThan(0);
    expect(vfx.lastSheetDrawCount).toBeLessThanOrEqual(MAX_SHEET_DRAWS_PER_FRAME);

    // Low VFX: at most 1 sheet draw per cast and NO ground marks
    const lowVfx = new SkillVfxSystem();
    lowVfx.setSettings({ vfxLevel: "low", screenShake: 0 });
    lowVfx.ingest([
      makePing({ sequence: 401, skillId: "SKL004", damageType: "Acid", radiusMeters: 3.0, hitTargetIds: ["m1", "m2"], hitPositions: [{ x: 4, y: 2 }, { x: 4.5, y: 2 }] }),
      makePing({ sequence: 402, skillId: "SKL009", damageType: "Chaos", rangeMeters: 8, lineWidthMeters: 2.2 }),
    ]);
    lowVfx.update(0.12);
    expect(lowVfx.shake.x).toBe(0);
    expect(lowVfx.shake.y).toBe(0);
    const recLow = makeCanvasRecorder();
    lowVfx.draw(recLow.ctx);
    expect(lowVfx.lastSheetDrawCount).toBeLessThanOrEqual(2);
    // After active effects expire, low VFX has 0 lingering marks
    for (let i = 0; i < 30; i++) lowVfx.update(0.05);
    const recLowLater = makeCanvasRecorder();
    lowVfx.draw(recLowLater.ctx);
    expect(lowVfx.lastSheetDrawCount).toBe(0);
  });

  it("scales crits by 1.35x, spawns a second staggered FX_HIT, caps crit flash at 0.12 alpha, and maps monster damage types", () => {
    stubLoadedImages();
    const frostEntry = getPaintedFxEntry("FX_FROST_NOVA")!;
    const normalW = paintedRadiusDrawWidth(3.0, frostEntry.fillRatioX, 1);
    const critW = paintedRadiusDrawWidth(3.0, frostEntry.fillRatioX, 1.35);
    expect(critW / normalW).toBeCloseTo(1.35, 4);

    const vfx = new SkillVfxSystem();
    vfx.ingest([makePing({
      sequence: 501,
      skillId: "SKL002",
      damageType: "Cold",
      radiusMeters: 3.0,
      anyCritical: true,
      hitTargetIds: ["mob-crit"],
      hitPositions: [{ x: 4, y: 2 }],
    })]);
    vfx.update(0.02, { vfxLevel: "high", screenShake: 0.7 });
    const rec1 = makeCanvasRecorder();
    vfx.draw(rec1.ctx, { vfxLevel: "high", screenShake: 0.7 });

    // Crit nova sheet is scaled by 1.35x (plus initial 90ms impact overshoot at 20ms, settling to exact 1.35x after 90ms)
    const critAt20ms = critW * impactOvershootScale(0.02);
    expect(rec1.draws.some((d) => d.sw > 0 && Math.abs(d.dw - critAt20ms) < 0.5)).toBe(true);
    // Final draw pass is the brief crit flash, screen-blended and strictly capped at <= 0.12 alpha
    const critFlash = rec1.draws[rec1.draws.length - 1];
    expect(critFlash).toBeDefined();
    expect(critFlash.op).toBe("screen");
    expect(critFlash.alpha).toBeGreaterThan(0);
    expect(critFlash.alpha).toBeLessThanOrEqual(0.1201);

    // Step past 0.055s stagger (to 0.08s): second FX_HIT burst is active alongside the first
    vfx.update(0.06, { vfxLevel: "high", screenShake: 0.7 });
    const rec2 = makeCanvasRecorder();
    vfx.draw(rec2.ctx, { vfxLevel: "high", screenShake: 0.7 });
    const hitEntry = getPaintedFxEntry("FX_HIT")!;
    const hitBaseW = (68 * 1.35) / hitEntry.fillRatioX;
    const hitSecondW = (68 * 1.35 * 1.15) / hitEntry.fillRatioX;
    expect(rec2.draws.some((d) => Math.abs(d.dw - hitBaseW) < 1)).toBe(true);
    expect(rec2.draws.some((d) => Math.abs(d.dw - hitSecondW) < 1)).toBe(true);

    // Step past hitstop + 90ms overshoot (effect age > 0.10s): crit nova sheet settles back to exact 1.35x hit radius
    vfx.update(0.08, { vfxLevel: "high", screenShake: 0.7 });
    const recSettled = makeCanvasRecorder();
    vfx.draw(recSettled.ctx, { vfxLevel: "high", screenShake: 0.7 });
    expect(recSettled.draws.some((d) => d.sw > 0 && Math.abs(d.dw - critW) < 0.5)).toBe(true);

    // Every damage type maps to a registered painted sheet and preload list covers them
    for (const sheetId of Object.values(DAMAGE_TYPE_FX_SHEET)) {
      expect(DEFAULT_PAINTED_FX_SHEETS[sheetId]).toBeDefined();
    }
    const preloadUrls = getAllPaintedFxUrls();
    expect(preloadUrls).toContain("/assets/vfx/fx/FX_FIRE_BURST.webp");
    expect(preloadUrls).toContain("/assets/vfx/fx/MARK_FIRE.webp");
  });

  it("renders 20 simultaneous effects on high VFX within the 3 ms per-frame budget", () => {
    stubLoadedImages();
    const skills = ["SKL001", "SKL002", "SKL003", "SKL004", "SKL005", "SKL006", "SKL007", "SKL008", "SKL009", "SKL010", "SKL011", "SKL012", "BASIC_MELEE", "BASIC_ARROW", "BASIC_BOLT", "MONSTER_BURST"];
    const makeBatch = (seqOffset: number): VisualPingDto[] =>
      Array.from({ length: 20 }, (_, i) =>
        makePing({
          sequence: seqOffset + i,
          skillId: skills[i % skills.length],
          damageType: ["Fire", "Cold", "Lightning", "Acid", "Chaos", "Physical"][i % 6],
          origin: { x: (i % 5) * 2, y: Math.floor(i / 5) * 2 },
          center: { x: (i % 5) * 2 + 3, y: Math.floor(i / 5) * 2 + 1 },
          radiusMeters: 2.8,
          rangeMeters: 6.5,
          lineWidthMeters: 2.0,
          coneAngleDegrees: 60,
          impactDelaySeconds: i % 4 === 0 ? 0.1 : 0,
          anyCritical: i % 5 === 0,
          hitTargetIds: [`m-${i}`],
          hitPositions: [{ x: (i % 5) * 2 + 3, y: Math.floor(i / 5) * 2 + 1 }],
        }),
      );
    // Lightweight no-op Canvas2D context (avoids vi.fn spy-recording distortion in timing measurement)
    const noop = () => {};
    const fastCtx = {
      save: noop,
      restore: noop,
      translate: noop,
      scale: noop,
      rotate: noop,
      beginPath: noop,
      closePath: noop,
      moveTo: noop,
      lineTo: noop,
      ellipse: noop,
      fill: noop,
      stroke: noop,
      fillRect: noop,
      drawImage: noop,
      createLinearGradient: () => ({ addColorStop: noop }),
      createRadialGradient: () => ({ addColorStop: noop }),
      globalAlpha: 1,
      globalCompositeOperation: "source-over",
      fillStyle: "",
      strokeStyle: "",
      lineWidth: 1,
      lineCap: "butt",
      lineJoin: "miter",
    } as unknown as CanvasRenderingContext2D;

    const vfx = new SkillVfxSystem();
    const settings = { vfxLevel: "high" as const, screenShake: 0.7 };

    // Warm up JIT, cell/tint caches, glow sprites, and particle pools
    vfx.ingest(makeBatch(600));
    for (let w = 0; w < 20; w++) {
      vfx.update(1 / 60, settings);
      vfx.draw(fastCtx, settings);
    }

    // Best of 3 rounds, taking the median frame duration over 60 frames per round
    const framesPerRound = 60;
    const roundMedians: number[] = [];
    for (let round = 0; round < 3; round++) {
      const roundVfx = new SkillVfxSystem();
      roundVfx.ingest(makeBatch(1000 + round * 100));
      roundVfx.update(0.05, settings);
      roundVfx.draw(fastCtx, settings);

      const samples: number[] = new Array(framesPerRound);
      for (let f = 0; f < framesPerRound; f++) {
        const t0 = performance.now();
        roundVfx.update(1 / 60, settings);
        roundVfx.draw(fastCtx, settings);
        samples[f] = performance.now() - t0;
      }
      samples.sort((a, b) => a - b);
      roundMedians.push(samples[Math.floor(samples.length / 2)]);
      expect(roundVfx.lastSheetDrawCount).toBeLessThanOrEqual(MAX_SHEET_DRAWS_PER_FRAME);
    }

    const bestMedianMs = Math.min(...roundMedians);
    expect(bestMedianMs).toBeLessThan(3);
  });

  it("keeps rotated vortex ground-plane transform flat at every rotation angle (pure-function test)", () => {
    const R = 100;
    const angles = [0, Math.PI / 6, Math.PI / 4, Math.PI / 2, Math.PI, (3 * Math.PI) / 2];
    for (const rot of angles) {
      const t = computeGroundPlaneTransform(rot, VORTEX_PAINTED_SQUASH, ISO_GROUND_SQUASH);
      // Transform order: undo painted squash -> rotate -> squash onto 2:1 isometric ground
      expect(t.preScaleY).toBeCloseTo(1 / VORTEX_PAINTED_SQUASH, 5);
      expect(t.postScaleY).toBeCloseTo(ISO_GROUND_SQUASH, 5);

      let maxX = 0;
      let maxY = 0;
      for (let k = 0; k < 64; k++) {
        const theta = (k / 64) * Math.PI * 2;
        const lx = R * Math.cos(theta);
        const ly = R * VORTEX_PAINTED_SQUASH * Math.sin(theta);
        const out = applyGroundPlanePoint(lx, ly, t);
        maxX = Math.max(maxX, Math.abs(out.x));
        maxY = Math.max(maxY, Math.abs(out.y));
      }
      // Horizontal radius stays R and vertical radius stays 0.5*R (never stands up at 90 deg!)
      expect(maxX).toBeCloseTo(R, 0);
      expect(maxY).toBeCloseTo(R * ISO_GROUND_SQUASH, 0);
      expect(maxY / maxX).toBeCloseTo(ISO_GROUND_SQUASH, 2);
    }

    // Verify SKL010 draw applies post-scale (0.5), rotate, then pre-scale (1/0.68) in Canvas2D order
    stubLoadedImages();
    const ops: string[] = [];
    const rec = makeCanvasRecorder();
    const origScale = rec.ctx.scale;
    const origRotate = rec.ctx.rotate;
    rec.ctx.scale = vi.fn((sx: number, sy: number) => {
      ops.push(`scale(${sx.toFixed(2)},${sy.toFixed(2)})`);
      return origScale(sx, sy);
    });
    rec.ctx.rotate = vi.fn((a: number) => {
      ops.push(`rotate(${a.toFixed(2)})`);
      return origRotate(a);
    });
    const vfx = new SkillVfxSystem();
    vfx.ingest([makePing({ sequence: 701, skillId: "SKL010", damageType: "Chaos", radiusMeters: 3.0, hitTargetIds: [], hitPositions: [] })]);
    vfx.update(0.25);
    vfx.draw(rec.ctx);
    const scaleIdx = ops.findIndex((o) => o === "scale(1.00,0.50)");
    expect(scaleIdx).toBeGreaterThanOrEqual(0);
    expect(ops[scaleIdx + 1]).toMatch(/^rotate\(/);
    expect(ops[scaleIdx + 2]).toBe(`scale(1.00,${(1 / VORTEX_PAINTED_SQUASH).toFixed(2)})`);
  });

  it("enforces the per-cast area sheet limit (at most 3) and attenuates large AoEs and stacked FX_HIT (pure-function + runtime test)", () => {
    expect(MAX_AREA_SHEETS_PER_CAST).toBe(3);
    expect(canDrawCastAreaSheet(0, "high")).toBe(true);
    expect(canDrawCastAreaSheet(2, "high")).toBe(true);
    expect(canDrawCastAreaSheet(3, "high")).toBe(false);
    expect(canDrawCastAreaSheet(4, "medium")).toBe(false);
    expect(canDrawCastAreaSheet(0, "low")).toBe(true);
    expect(canDrawCastAreaSheet(1, "low")).toBe(false);

    // Radius attenuation (>3m, floor raised to 0.88) and stacked FX_HIT attenuation (5 at once)
    expect(radiusAlphaScale(2.5)).toBe(1);
    expect(radiusAlphaScale(3.0)).toBe(1);
    expect(radiusAlphaScale(4.5)).toBeLessThan(1);
    expect(radiusAlphaScale(4.5)).toBeGreaterThanOrEqual(0.88);
    expect(radiusAlphaScale(8.0)).toBeCloseTo(0.88, 5);
    expect(hitBurstAlphaScale(1)).toBe(1);
    expect(hitBurstAlphaScale(5)).toBeLessThan(0.5);

    // Runtime check: SKL004, SKL005, SKL008, SKL009 each draw at most 3 area sheets (<= 6 cross-fade draws) per cast
    stubLoadedImages();
    for (const [seq, skillId, damageType, step] of [
      [801, "SKL004", "Acid", 0.2],
      [802, "SKL005", "Fire", 0.35],
      [803, "SKL008", "Acid", 0.25],
      [804, "SKL009", "Chaos", 0.16],
    ] as const) {
      const vfx = new SkillVfxSystem();
      vfx.ingest([makePing({
        sequence: seq,
        skillId,
        damageType,
        radiusMeters: 4.0,
        rangeMeters: 7.5,
        lineWidthMeters: 2.2,
        coneAngleDegrees: 60,
        impactDelaySeconds: skillId === "SKL005" ? 0.1 : 0,
        hitTargetIds: [],
        hitPositions: [],
      })]);
      vfx.update(step, { vfxLevel: "high", screenShake: 0 });
      const rec = makeCanvasRecorder();
      vfx.draw(rec.ctx, { vfxLevel: "high", screenShake: 0 });
      // Each area sheet uses at most 2 cross-fade drawImage calls -> 3 sheets <= 6 draws
      expect(vfx.lastSheetDrawCount).toBeGreaterThan(0);
      expect(vfx.lastSheetDrawCount).toBeLessThanOrEqual(MAX_AREA_SHEETS_PER_CAST * 2);
      expect(rec.draws.filter((d) => d.sw > 0).every((d) => d.op === "screen")).toBe(true);
    }

    // 5 simultaneous FX_HIT bursts use screen blending and attenuated alpha
    const vfxHits = new SkillVfxSystem();
    const fivePts = Array.from({ length: 5 }, (_, i) => ({ x: 4 + i * 0.2, y: 2 }));
    vfxHits.ingest([makePing({
      sequence: 805,
      skillId: "SKL004",
      damageType: "Acid",
      radiusMeters: 4.0,
      hitTargetIds: ["m1", "m2", "m3", "m4", "m5"],
      hitPositions: fivePts,
    })]);
    vfxHits.update(0.11, { vfxLevel: "high", screenShake: 0 });
    const recHits = makeCanvasRecorder();
    vfxHits.draw(recHits.ctx, { vfxLevel: "high", screenShake: 0 });
    const hitEntry = getPaintedFxEntry("FX_HIT")!;
    const hitW = 68 / hitEntry.fillRatioX;
    const hitDraws = recHits.draws.filter((d) => d.sw > 0 && Math.abs(d.dw - hitW) < 1);
    expect(hitDraws.length).toBeGreaterThanOrEqual(5);
    expect(hitDraws.every((d) => d.op === "screen")).toBe(true);
    expect(Math.max(...hitDraws.map((d) => d.alpha))).toBeLessThan(0.45);
  });

  it("delays ground marks until 60% of impact time, aligns Fireball burst without dark smoke disc, and upgrades SKL012/BASIC_MELEE", () => {
    // Ground mark lifecycle: hidden < 60% impact, fades in hot, then cools to dark
    expect(GROUND_MARK_FADE_IN_RATIO).toBe(0.6);
    const early = groundMarkPhase(0.25, 0.5, 2.0);
    expect(early.visible).toBe(false);
    const hot = groundMarkPhase(0.42, 0.5, 2.0);
    expect(hot.visible).toBe(true);
    expect(hot.hotAlpha).toBeGreaterThan(hot.coolDarkAlpha);
    const cooled = groundMarkPhase(1.4, 0.5, 2.0);
    expect(cooled.visible).toBe(true);
    expect(cooled.coolDarkAlpha).toBeGreaterThan(cooled.hotAlpha);
    expect(groundMarkPhase(2.1, 0.5, 2.0).visible).toBe(false);

    // Fireball anchor alignment shifts early ignition frames up onto the hit point
    expect(fireBurstAnchorY(0, 0.5346)).toBeCloseTo(0.72, 3);
    expect(fireBurstAnchorY(3 / 7, 0.5346)).toBeCloseTo(0.5346, 4);

    stubLoadedImages();
    // SKL001 Fireball impact draws its dark contrast bed UNDER the sheet and emits no opaque smoke disc ON TOP of the explosion
    const vfxFire = new SkillVfxSystem();
    vfxFire.ingest([makePing({ sequence: 901, skillId: "SKL001", damageType: "Fire", impactDelaySeconds: 0.05, radiusMeters: 2.5, hitTargetIds: [], hitPositions: [] })]);
    vfxFire.update(0.08);
    const recFire = makeCanvasRecorder();
    vfxFire.draw(recFire.ctx);
    const firstSheetIdx = recFire.draws.findIndex((d) => d.sw > 0);
    expect(firstSheetIdx).toBeGreaterThan(0);
    const darkOnTopOfExplosion = recFire.draws.slice(firstSheetIdx + 1).filter((d) => d.sw === 0 && d.op === "source-over" && d.dw >= 30);
    expect(darkOnTopOfExplosion).toHaveLength(0);

    // SKL012 draws a straight thrust streak before burst and a ~25% larger slash on impact
    const vfxSunder = new SkillVfxSystem();
    vfxSunder.ingest([makePing({ sequence: 902, skillId: "SKL012", damageType: "Physical", origin: { x: 0, y: 0 }, center: { x: 3, y: 0 }, radiusMeters: 2.0, impactDelaySeconds: 0.1, hitTargetIds: [], hitPositions: [] })]);
    vfxSunder.update(0.05);
    const recPre = makeCanvasRecorder();
    vfxSunder.draw(recPre.ctx);
    expect((recPre.ctx.stroke as ReturnType<typeof vi.fn>).mock.calls.length).toBeGreaterThanOrEqual(3);

    vfxSunder.update(0.08);
    const recPost = makeCanvasRecorder();
    vfxSunder.draw(recPost.ctx);
    const slashEntry = getPaintedFxEntry("FX_SLASH")!;
    const expectedSunderSlashW = paintedRadiusDrawWidth(2.0 * 0.88, slashEntry.fillRatioX);
    expect(recPost.draws.some((d) => d.sw > 0 && Math.abs(d.dw - expectedSunderSlashW) < 1)).toBe(true);

    // BASIC_MELEE slash is ~25% larger (1.06x reach vs old 0.85x) with leading edge stroke
    const vfxMelee = new SkillVfxSystem();
    vfxMelee.ingest([makePing({ sequence: 903, skillId: "BASIC_MELEE", damageType: "Physical", origin: { x: 0, y: 0 }, center: { x: 1.5, y: 0 }, radiusMeters: 1.5, hitTargetIds: [], hitPositions: [] })]);
    vfxMelee.update(0.06);
    const recMelee = makeCanvasRecorder();
    vfxMelee.draw(recMelee.ctx);
    const expectedMeleeW = paintedRadiusDrawWidth(1.5 * 1.06, slashEntry.fillRatioX);
    expect(recMelee.draws.some((d) => d.sw > 0 && Math.abs(d.dw - expectedMeleeW) < 1)).toBe(true);
    expect((recMelee.ctx.stroke as ReturnType<typeof vi.fn>).mock.calls.length).toBeGreaterThanOrEqual(3);
  });

  it("draws a cached dark contrast ellipse under area sheets, adds 90ms impact overshoot + 80ms colour punch, and raises SKL009 crest height by 30%", () => {
    // 1. Pure-function contracts for contrast envelope, overshoot, and impact colour punch
    expect(AREA_CONTRAST_PEAK_ALPHA).toBeCloseTo(0.45, 3);
    expect(areaContrastAlpha(0.0, 0.72)).toBeGreaterThan(0.2);
    expect(areaContrastAlpha(0.18, 0.72)).toBeCloseTo(0.45, 3);
    // Contrast ellipse fades out before the ground mark cools (gone by 95% of impactDuration)
    expect(areaContrastAlpha(0.72 * 0.96, 0.72)).toBe(0);

    expect(IMPACT_OVERSHOOT_PEAK).toBeCloseTo(1.08, 4);
    expect(IMPACT_OVERSHOOT_SECONDS).toBeCloseTo(0.09, 4);
    expect(impactOvershootScale(0)).toBeCloseTo(1.08, 4);
    expect(impactOvershootScale(0.045)).toBeGreaterThan(1.0);
    expect(impactOvershootScale(0.045)).toBeLessThan(1.08);
    expect(impactOvershootScale(0.09)).toBe(1);
    expect(impactOvershootScale(0.25)).toBe(1);

    expect(IMPACT_PUNCH_SECONDS).toBeGreaterThanOrEqual(0.06);
    expect(IMPACT_PUNCH_SECONDS).toBeLessThanOrEqual(0.09);
    expect(impactPunchAlpha(0.01)).toBeGreaterThan(0.3);
    expect(impactPunchAlpha(0.06)).toBeGreaterThan(0);
    expect(impactPunchAlpha(0.09)).toBe(0);

    // 2. Runtime contrast ellipse under SKL002, SKL004, SKL006, SKL010: strictly before painted sheet, inside hit radius, zero per-frame gradients
    stubLoadedImages();
    const radius = 3.5;
    const { rx, ry } = projectGroundRadius(radius, 32, 16);
    for (const [seq, skillId, damageType, step] of [
      [1001, "SKL002", "Cold", 0.16],
      [1002, "SKL004", "Acid", 0.16],
      [1003, "SKL006", "Chaos", 0.16],
      [1004, "SKL010", "Chaos", 0.20],
    ] as const) {
      const vfx = new SkillVfxSystem();
      vfx.ingest([makePing({ sequence: seq, skillId, damageType, radiusMeters: radius, hitTargetIds: [], hitPositions: [] })]);
      vfx.update(step, { vfxLevel: "high", screenShake: 0 });
      const rec = makeCanvasRecorder();
      vfx.draw(rec.ctx, { vfxLevel: "high", screenShake: 0 });

      const firstSheetIdx = rec.draws.findIndex((d) => d.sw > 0);
      expect(firstSheetIdx).toBeGreaterThan(0);
      const underDark = rec.draws.slice(0, firstSheetIdx).filter((d) => d.sw === 0 && d.op === "source-over");
      expect(underDark).toHaveLength(1);
      const expectedPeak = damageType === "Cold" ? COLD_AREA_CONTRAST_PEAK_ALPHA : AREA_CONTRAST_PEAK_ALPHA;
      expect(underDark[0].alpha).toBeGreaterThan(expectedPeak - 0.1);
      expect(underDark[0].alpha).toBeLessThanOrEqual(expectedPeak + 0.01);
      expect(underDark[0].dw).toBeLessThanOrEqual(rx * 2 + 0.1);
      expect(underDark[0].dh).toBeLessThanOrEqual(ry * 2 + 0.1);
      expect((rec.ctx.createRadialGradient as ReturnType<typeof vi.fn>).mock.calls).toHaveLength(0);
    }

    // 3. SKL009 Chaos Wave crests are 30% taller (height only) while width matches the real corridor
    expect(CHAOS_WAVE_HEIGHT_SCALE).toBeCloseTo(1.3, 4);
    const chaosEntry = getPaintedFxEntry("FX_CHAOS_WAVE")!;
    const baseAspect = chaosEntry.frameHeight / chaosEntry.frameWidth;
    const widthMeters = 2.6;
    const vfxWave = new SkillVfxSystem();
    vfxWave.ingest([makePing({
      sequence: 1005,
      skillId: "SKL009",
      damageType: "Chaos",
      origin: { x: 0, y: 0 },
      center: { x: 8, y: 0 },
      rangeMeters: 8.5,
      lineWidthMeters: widthMeters,
      hitTargetIds: [],
      hitPositions: [],
    })]);
    vfxWave.update(0.20);
    const recWave = makeCanvasRecorder();
    vfxWave.draw(recWave.ctx);
    const chaosSources = new Set(getPaintedFxSheet("FX_CHAOS_WAVE")!.cells.map((c) => c.source));
    const crests = recWave.draws.filter((d) => chaosSources.has(d.source as CanvasImageSource));
    expect(crests.length).toBeGreaterThanOrEqual(3);
    for (const c of crests) {
      expect(c.dh / c.dw).toBeCloseTo(baseAspect * CHAOS_WAVE_HEIGHT_SCALE, 3);
    }
  });

  it("tints cold sheets to clear ice blue/cyan with white tips, compresses low-lum haze for cold & SKL010 once offscreen, and uses stronger cold contrast (0.55)", () => {
    expect(COLD_AREA_CONTRAST_PEAK_ALPHA).toBeCloseTo(0.55, 4);
    expect(sheetPixelTreatment("FX_FROST_NOVA")).toBe("cold");
    expect(sheetPixelTreatment("MARK_FROST")).toBe("cold");
    expect(sheetPixelTreatment("FX_VORTEX")).toBe("haze");
    expect(sheetPixelTreatment("FX_FIRE_BURST")).toBe("none");

    // Pure pixel transform: [haze 18% lum, haze 24% lum, grey-white midtone 55% lum, brightest tip 98% lum]
    const coldPixels = new Uint8ClampedArray([
      42, 46, 52, 255,
      54, 62, 68, 255,
      132, 140, 148, 255,
      246, 250, 252, 255,
    ]);
    processPaintedFxPixels(coldPixels, "cold");
    // Low-luminance haze (<25%) compressed to almost nothing
    expect(Math.max(coldPixels[0], coldPixels[1], coldPixels[2])).toBeLessThanOrEqual(2);
    expect(Math.max(coldPixels[4], coldPixels[5], coldPixels[6])).toBeLessThanOrEqual(22);
    // Midtone shifted from neutral grey-white to clear ice blue / cyan (low R, strong G & B)
    const [mr, mg, mb] = [coldPixels[8], coldPixels[9], coldPixels[10]];
    expect(mb).toBeGreaterThan(150);
    expect(mg).toBeGreaterThan(100);
    expect(mr).toBeLessThan(35);
    expect((mb - mr) / mb).toBeGreaterThan(0.75);
    // Brightest tip remains near white
    expect(coldPixels[12]).toBeGreaterThan(220);
    expect(coldPixels[13]).toBeGreaterThan(235);
    expect(coldPixels[14]).toBeGreaterThan(240);

    // SKL010 haze compression: compresses dim veil (<25% lum) while preserving vivid vortex arms
    const vortexPixels = new Uint8ClampedArray([
      28, 34, 48, 255,
      42, 52, 68, 255,
      90, 175, 225, 255,
    ]);
    processPaintedFxPixels(vortexPixels, "haze");
    expect(Math.max(vortexPixels[0], vortexPixels[1], vortexPixels[2])).toBeLessThanOrEqual(2);
    expect(Math.max(vortexPixels[4], vortexPixels[5], vortexPixels[6])).toBeLessThanOrEqual(14);
    expect(vortexPixels[8]).toBe(90);
    expect(vortexPixels[9]).toBe(175);
    expect(vortexPixels[10]).toBe(225);

    // Offscreen caching: builds tinted/haze-compressed cells ONCE, zero work on subsequent calls
    let getImageDataCalls = 0;
    let putImageDataCalls = 0;
    stubLoadedImages();
    vi.stubGlobal("document", {
      createElement: () => ({
        width: 64,
        height: 64,
        toDataURL: () => "data:image/webp;base64,AA==",
        getContext: () => ({
          imageSmoothingEnabled: true,
          imageSmoothingQuality: "high",
          createRadialGradient: () => ({ addColorStop: vi.fn() }),
          fillStyle: "",
          fillRect: vi.fn(),
          drawImage: vi.fn(),
          getImageData: (_x: number, _y: number, w: number, h: number) => {
            getImageDataCalls++;
            return { data: new Uint8ClampedArray(w * h * 4) };
          },
          putImageData: () => {
            putImageDataCalls++;
          },
        }),
      }),
    });

    const firstFrost = getProcessedPaintedFxSheet("FX_FROST_NOVA");
    expect(firstFrost).not.toBeNull();
    expect(getImageDataCalls).toBe(8);
    expect(putImageDataCalls).toBe(8);
    // Repeated lookups return the exact same cached object with zero extra offscreen reads/writes
    const secondFrost = getProcessedPaintedFxSheet("FX_FROST_NOVA");
    expect(secondFrost).toBe(firstFrost);
    expect(getImageDataCalls).toBe(8);
    expect(putImageDataCalls).toBe(8);

    const firstVortex = getProcessedPaintedFxSheet("FX_VORTEX");
    expect(firstVortex).not.toBeNull();
    expect(getImageDataCalls).toBe(16);
    expect(getProcessedPaintedFxSheet("FX_VORTEX")).toBe(firstVortex);
    expect(getImageDataCalls).toBe(16);
  });

  it("renders fewer (~14), thin (1-1.5px), tapered, gravity-curved, damage-coloured impact sparks with short bright heads for SKL002, SKL010, and SKL005", () => {
    stubLoadedImages();
    for (const [seq, skillId, damageType, delay, step] of [
      [1101, "SKL002", "Cold", 0, 0.08],
      [1102, "SKL010", "Chaos", 0, 0.66],
      [1103, "SKL005", "Fire", 0.1, 0.14],
    ] as const) {
      const strokes: Array<{ width: number; color: string; pts: Array<{ x: number; y: number }> }> = [];
      let currentPts: Array<{ x: number; y: number }> = [];
      const rec = makeCanvasRecorder();
      rec.ctx.beginPath = vi.fn(() => { currentPts = []; });
      rec.ctx.moveTo = vi.fn((x: number, y: number) => { currentPts.push({ x, y }); });
      rec.ctx.lineTo = vi.fn((x: number, y: number) => { currentPts.push({ x, y }); });
      rec.ctx.stroke = vi.fn(() => {
        strokes.push({
          width: rec.ctx.lineWidth,
          color: String(rec.ctx.strokeStyle),
          pts: currentPts.slice(),
        });
      });

      const vfx = new SkillVfxSystem();
      vfx.ingest([makePing({
        sequence: seq,
        skillId,
        damageType,
        radiusMeters: 3.5,
        impactDelaySeconds: delay,
        anyCritical: true,
        hitTargetIds: [],
        hitPositions: [],
      })]);
      // Step to impact frame so impact sparks are freshly active (past 150ms soft edge for SKL010)
      const dt = 0.02;
      for (let t = 0; t < step; t += dt) vfx.update(dt, { vfxLevel: "high", screenShake: 0 });
      vfx.draw(rec.ctx, { vfxLevel: "high", screenShake: 0 });

      // Filter spark strokes (exclude soft-edge ellipse strokes which have 0 moveTo/lineTo points)
      const sparkStrokes = strokes.filter((s) => s.pts.length >= 2);
      // 3 tapered strokes per spark -> ~14 sparks = ~42 strokes (plus SKL010 lingering swirl / SKL005 falling meteors excluded by lineWidth <= 1.6)
      const thinSparks = sparkStrokes.filter((s) => s.width <= 1.6);
      // Each spark emits 3 strokes (tail, body, head) -> SKL002 = ~42, SKL005 = ~54, SKL010 = ~60-75 with fading swirl
      expect(thinSparks.length).toBeGreaterThanOrEqual(30);
      const maxExpectedStrokes = skillId === "SKL002" ? 45 : skillId === "SKL005" ? 66 : 90;
      expect(thinSparks.length).toBeLessThanOrEqual(maxExpectedStrokes);
      // Tapered widths: thin tail (< 0.75px) up to thin head (<= 1.55px)
      expect(Math.min(...thinSparks.map((s) => s.width))).toBeLessThan(0.75);
      expect(Math.max(...thinSparks.map((s) => s.width))).toBeLessThanOrEqual(1.55);
      // Body strokes are coloured in the damage colour (not all white)
      const dmgColor = DAMAGE_PUNCH_COLORS[damageType];
      expect(thinSparks.some((s) => s.color === dmgColor)).toBe(true);
      // Mid-body segment uses 3 points (p1 -> p2 -> p3) showing slight gravity curvature
      const curvedBodies = thinSparks.filter((s) => s.pts.length === 3);
      expect(curvedBodies.length).toBeGreaterThanOrEqual(10);
      const hasCurvature = curvedBodies.some(({ pts }) => {
        const [a, b, c] = pts;
        const cross = Math.abs((b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x));
        return cross > 0.01;
      });
      expect(hasCurvature).toBe(true);
    }
  });
});

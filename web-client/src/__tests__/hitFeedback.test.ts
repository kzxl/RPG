import { describe, expect, it, vi } from "vitest";
import type { ActiveHazardDto, MonsterTickDto, VisualPingDto, WorldTickSnapshot } from "../api/types";
import { DEFAULT_GAME_SETTINGS } from "../game/gameSettings";
import { createRenderState } from "../game/isoRenderer";
import { chooseActorFrame } from "../game/render/actorFrames";
import { EntityAnimator, pendingImpacts } from "../game/render/entityAnimator";
import {
  computeMonsterTelegraph,
  hazardTelegraphProgress,
  renderEntityLayer,
  volatileDeathProgress,
} from "../game/render/entityLayer";
import { projectGroundRadius } from "../game/render/isoMath";
import type { Palette } from "../game/render/terrainLayer";
import { getCanvasTheme } from "../game/render/themeTokens";
import {
  SkillVfxSystem,
  acidSpraySectorPoints,
  capImpactTargets,
  chaosWaveCorridorCorners,
} from "../game/skillVfx";

function makeCanvasSpy() {
  const ellipses: Array<{ x: number; y: number; rx: number; ry: number; alpha: number }> = [];
  const lines: Array<{ x0: number; y0: number; x1: number; y1: number }> = [];
  let lastMove = { x: 0, y: 0 };
  let alpha = 1;
  const ctx = {
    save: vi.fn(),
    restore: vi.fn(() => { alpha = 1; }),
    translate: vi.fn(),
    scale: vi.fn(),
    rotate: vi.fn(),
    beginPath: vi.fn(),
    closePath: vi.fn(),
    moveTo: vi.fn((x: number, y: number) => { lastMove = { x, y }; }),
    lineTo: vi.fn((x: number, y: number) => { lines.push({ x0: lastMove.x, y0: lastMove.y, x1: x, y1: y }); lastMove = { x, y }; }),
    ellipse: vi.fn((x: number, y: number, rx: number, ry: number) => { ellipses.push({ x, y, rx, ry, alpha }); }),
    arc: vi.fn(),
    fill: vi.fn(),
    stroke: vi.fn(),
    strokeRect: vi.fn(),
    fillRect: vi.fn(),
    rect: vi.fn(),
    fillText: vi.fn(),
    drawImage: vi.fn(),
    measureText: vi.fn(() => ({ width: 20 })),
    setLineDash: vi.fn(),
    createLinearGradient: vi.fn(() => ({ addColorStop: vi.fn() })),
    createRadialGradient: vi.fn(() => ({ addColorStop: vi.fn() })),
    get globalAlpha() { return alpha; },
    set globalAlpha(v: number) { alpha = v; },
    globalCompositeOperation: "source-over",
    fillStyle: "",
    strokeStyle: "",
    lineWidth: 1,
    lineCap: "butt",
    lineJoin: "miter",
    font: "",
    textAlign: "left",
  } as unknown as CanvasRenderingContext2D;
  return { ctx, ellipses, lines };
}

describe("monster wind-up telegraph geometry and readability", () => {
  const baseMonster: MonsterTickDto = {
    id: "m1",
    templateId: "MON001",
    name: "Ash Thrall",
    kind: "NormalMonster",
    rarity: "Normal",
    level: 1,
    position: { x: 5, y: 5 },
    health: 100,
    maxHealth: 100,
    isImmuneToDamage: false,
    dotCount: 0,
    bossPhase: 0,
    telegraphSkillName: "Claw",
    telegraphRemainingSeconds: 0.1,
    telegraphTotalSeconds: 0.4,
    telegraphRadiusMeters: 2.4,
  };

  it("classifies melee (<4m) as ground circle and ranged (>=4m) as aim line + marker", () => {
    const melee = computeMonsterTelegraph(baseMonster, { x: 7, y: 5 });
    expect(melee.kind).toBe("circle");
    expect(melee.reachMeters).toBeCloseTo(2.4, 5);
    expect(melee.progress).toBeCloseTo(0.75, 5);
    expect(melee.inRange).toBe(true);

    const ranged = computeMonsterTelegraph({ ...baseMonster, telegraphRadiusMeters: 8.5 }, { x: 10, y: 5 });
    expect(ranged.kind).toBe("ranged");
    expect(ranged.reachMeters).toBeCloseTo(8.5, 5);
    expect(ranged.inRange).toBe(true);

    const outOfRange = computeMonsterTelegraph({ ...baseMonster, telegraphRadiusMeters: 8.5 }, { x: 20, y: 5 });
    expect(outOfRange.kind).toBe("ranged");
    expect(outOfRange.inRange).toBe(false);
  });

  it("uses stronger rim and fill alpha for elites and bosses than normal monsters", () => {
    const normal = computeMonsterTelegraph(baseMonster, { x: 6, y: 5 });
    const elite = computeMonsterTelegraph({ ...baseMonster, kind: "EliteMonster", rarity: "Rare" }, { x: 6, y: 5 });
    const boss = computeMonsterTelegraph({ ...baseMonster, kind: "Boss" }, { x: 6, y: 5 });
    expect(elite.rimAlpha).toBeGreaterThan(normal.rimAlpha);
    expect(elite.fillAlpha).toBeGreaterThan(normal.fillAlpha);
    expect(boss.rimAlpha).toBeGreaterThan(elite.rimAlpha);
    expect(boss.rimWidth).toBeGreaterThan(normal.rimWidth);
  });

  it("draws monster melee danger ellipse with exact projectGroundRadius and keeps hostile shapes visible on low VFX", () => {
    const { ctx, ellipses, lines } = makeCanvasSpy();
    const state = createRenderState();
    state.smoothPlayer = { x: 7, y: 5 };
    const halfW = 32;
    const halfH = 16;
    const w2s = (pt: { x: number; y: number }) => ({ x: 200 + (pt.x - pt.y) * halfW, y: 150 + (pt.x + pt.y) * halfH });
    const tick = {
      player: { id: "hero", name: "Hero", archetype: "VANGUARD", level: 1, position: { x: 7, y: 5 }, health: 100, maxHealth: 100, isAlive: true },
      monsters: [
        baseMonster,
        { ...baseMonster, id: "m2", position: { x: 2, y: 5 }, telegraphRadiusMeters: 9.0, telegraphRemainingSeconds: 0.2, telegraphTotalSeconds: 0.8 },
      ],
      visualPings: [
        { center: { x: 6, y: 6 }, radiusMeters: 3.6, damageType: "Fire", isBeneficial: false, remainingSeconds: 0.2, totalSeconds: 0.9, skillId: "VOLATILE_DEATH", sequence: 0 },
        { center: { x: 8, y: 8 }, radiusMeters: 3.6, damageType: "Fire", isBeneficial: false, remainingSeconds: 0.14, totalSeconds: 0.28, skillId: "VOLATILE_BURST", sequence: 0 },
      ],
      floatingNumbers: [],
      activeHazards: [],
    } as unknown as WorldTickSnapshot;

    vi.stubGlobal("Image", class { src = ""; onload: (() => void) | null = null; onerror: (() => void) | null = null; });
    try {
      renderEntityLayer(
        ctx, 400, 300, 0.016, 1, tick, state,
        { ...DEFAULT_GAME_SETTINGS, vfxLevel: "low" },
        { x: 5, y: 5 }, halfW, halfH,
        { mote: getCanvasTheme().textMuted } as Palette,
        [], undefined, w2s
      );
    } finally {
      vi.unstubAllGlobals();
    }

    const meleeProj = projectGroundRadius(2.4, halfW, halfH);
    const volatileProj = projectGroundRadius(3.6, halfW, halfH);
    expect(ellipses.some((e) => Math.abs(e.rx - meleeProj.rx) < 0.5 && Math.abs(e.ry - meleeProj.ry) < 0.5)).toBe(true);
    expect(ellipses.some((e) => Math.abs(e.rx - volatileProj.rx) < 0.5 && Math.abs(e.ry - volatileProj.ry) < 0.5)).toBe(true);
    // Ranged monster aim line drawn from m2 to hero
    const m2Screen = w2s({ x: 2, y: 5 });
    const heroScreen = w2s({ x: 7, y: 5 });
    expect(lines.some((l) => Math.abs(l.x0 - m2Screen.x) < 1 && Math.abs(l.x1 - heroScreen.x) < 1)).toBe(true);
  });
});

describe("volatile death progress and hazard sweep progress", () => {
  it("grows volatile warning progress from 0 toward 1 as detonation approaches", () => {
    expect(volatileDeathProgress(0.9, 0.9)).toBeCloseTo(0, 5);
    expect(volatileDeathProgress(0.45, 0.9)).toBeCloseTo(0.5, 5);
    expect(volatileDeathProgress(0.05, 0.9)).toBeGreaterThan(0.9);
  });

  it("uses phaseTotalSeconds and stable zoneIndex so duplicate hazardIds do not collide", () => {
    const hzA: ActiveHazardDto = {
      hazardId: "HZ_01", name: "Pyre", center: { x: 0, y: 0 }, radiusMeters: 3,
      damageType: "Fire", isTelegraphing: true, isActive: false,
      phaseRemainingSeconds: 0.3, phaseTotalSeconds: 0.6, zoneIndex: 0,
    };
    const hzB: ActiveHazardDto = {
      ...hzA, center: { x: 8, y: 8 },
      phaseRemainingSeconds: 0.15, phaseTotalSeconds: 0.6, zoneIndex: 1,
    };
    expect(hazardTelegraphProgress(hzA, 1, 0)).toBeCloseTo(0.5, 5);
    expect(hazardTelegraphProgress(hzB, 1, 1)).toBeCloseTo(0.75, 5);

    // Fallback when phaseTotalSeconds is omitted still separates zones by zoneIndex
    const legacyA: ActiveHazardDto = { ...hzA, phaseTotalSeconds: 0, phaseRemainingSeconds: 0.8, zoneIndex: 10 };
    const legacyB: ActiveHazardDto = { ...hzB, phaseTotalSeconds: 0, phaseRemainingSeconds: 0.4, zoneIndex: 11 };
    expect(hazardTelegraphProgress(legacyA, 1, 0)).toBeCloseTo(0, 5);
    expect(hazardTelegraphProgress(legacyB, 1, 1)).toBeCloseTo(0, 5);
    expect(hazardTelegraphProgress({ ...legacyB, phaseRemainingSeconds: 0.2 }, 1, 1)).toBeCloseTo(0.5, 5);
  });
});

describe("skill VFX geometry and short ground-pool duration", () => {
  it("builds Chaos Wave as a constant-width corridor matching true server length", () => {
    const corners = chaosWaveCorridorCorners({ x: 0, y: 0 }, { x: 4, y: 0 }, 8.5, 2.0);
    const startWidth = Math.hypot(corners.a1.x - corners.a0.x, corners.a1.y - corners.a0.y);
    const endWidth = Math.hypot(corners.b1.x - corners.b0.x, corners.b1.y - corners.b0.y);
    expect(startWidth).toBeCloseTo(2.0, 5);
    expect(endWidth).toBeCloseTo(2.0, 5);
    expect(corners.b0.x).toBeCloseTo(8.5, 5);
    expect(corners.a0.x).toBeCloseTo(-0.5, 5);
  });

  it("builds Acid Spray ground sector with true radius and cone angle", () => {
    const pts = acidSpraySectorPoints({ x: 1, y: 2 }, { x: 5, y: 2 }, 6.5, 60, 12);
    expect(pts.length).toBe(14); // origin + 13 arc points
    const firstArc = pts[1];
    const lastArc = pts[pts.length - 1];
    const r0 = Math.hypot(firstArc.x - 1, firstArc.y - 2);
    const r1 = Math.hypot(lastArc.x - 1, lastArc.y - 2);
    expect(r0).toBeCloseTo(6.5, 4);
    expect(r1).toBeCloseTo(6.5, 4);
    const angle0 = Math.atan2(firstArc.y - 2, firstArc.x - 1);
    const angle1 = Math.atan2(lastArc.y - 2, lastArc.x - 1);
    expect(((angle1 - angle0) * 180) / Math.PI).toBeCloseTo(60, 3);
  });

  it("caps multi-target hit effects at 6 and dissipates SKL004/SKL005 in ~0.6s after impact", () => {
    const eight = Array.from({ length: 8 }, (_, i) => ({ x: i, y: 0 }));
    expect(capImpactTargets(eight, { x: 99, y: 0 }, 6)).toHaveLength(6);
    expect(capImpactTargets([], { x: 99, y: 0 }, 6)).toEqual([{ x: 99, y: 0 }]);

    const vfx = new SkillVfxSystem();
    const mkPing = (seq: number, skillId: string, delay = 0): VisualPingDto => ({
      center: { x: 4, y: 4 },
      origin: { x: 0, y: 0 },
      radiusMeters: 4,
      damageType: skillId === "SKL004" ? "Acid" : "Fire",
      isBeneficial: true,
      remainingSeconds: 1,
      totalSeconds: 1,
      skillId,
      impactDelaySeconds: delay,
      sequence: seq,
    });
    vfx.ingest([mkPing(1, "SKL004", 0)]);
    for (let i = 0; i < 15; i++) vfx.update(0.05); // 0.75s elapsed -> PoisonCloud gone
    const lights: Array<{ x: number; y: number; radiusMeters: number; color: string; intensity: number }> = [];
    vfx.collectLightSources(lights);
    expect(lights).toHaveLength(0);

    const vfx2 = new SkillVfxSystem();
    vfx2.ingest([mkPing(2, "SKL005", 0.35)]);
    for (let i = 0; i < 24; i++) vfx2.update(0.05); // 1.2s total (~0.85s after first impact) -> Emberfall gone
    const lights2: Array<{ x: number; y: number; radiusMeters: number; color: string; intensity: number }> = [];
    vfx2.collectLightSources(lights2);
    expect(lights2).toHaveLength(0);
  });

  it("draws Fireball ring and Arcane Lash using effective radius and per-target effects capped at 6", () => {
    const { ctx, ellipses } = makeCanvasSpy();
    const hitPositions = Array.from({ length: 8 }, (_, i) => ({ x: 4 + i * 0.5, y: 2 }));
    const vfx = new SkillVfxSystem();
    vfx.ingest([
      {
        center: { x: 4, y: 2 },
        origin: { x: 0, y: 2 },
        radiusMeters: 5.5,
        damageType: "Fire",
        isBeneficial: true,
        remainingSeconds: 1,
        totalSeconds: 1,
        skillId: "SKL001",
        impactDelaySeconds: 0.1,
        hitPositions,
        anyCritical: true,
        sequence: 10,
      },
      {
        center: { x: 3, y: 2 },
        origin: { x: 0, y: 2 },
        radiusMeters: 4.2,
        damageType: "Chaos",
        isBeneficial: true,
        remainingSeconds: 1,
        totalSeconds: 1,
        skillId: "SKL006",
        impactDelaySeconds: 0,
        hitPositions,
        sequence: 11,
      },
    ]);
    vi.stubGlobal("ImageData", class { data: Uint8ClampedArray; constructor(public width: number, public height: number) { this.data = new Uint8ClampedArray(width * height * 4); } });
    vi.stubGlobal("document", {
      createElement: () => ({
        width: 0,
        height: 0,
        getContext: () => ({
          createRadialGradient: () => ({ addColorStop: vi.fn() }),
          createImageData: (w: number, h: number) => ({ data: new Uint8ClampedArray(w * h * 4) }),
          putImageData: vi.fn(),
          fillStyle: "",
          fillRect: vi.fn(),
        }),
      }),
    });
    try {
      // Step past Fireball flight (0.1s) into explosion ring expansion
      vfx.update(0.15);
      vfx.update(0.05);
      vfx.draw(ctx);
    } finally {
      vi.unstubAllGlobals();
    }
    const lashProj = projectGroundRadius(4.2, 32, 16);
    expect(ellipses.some((e) => Math.abs(e.rx - lashProj.rx) < 1 && Math.abs(e.ry - lashProj.ry) < 1)).toBe(true);
    // Fireball main ring radius is proportional to effective radius 5.5m (>> old hardcoded 2.15m)
    const oldHardcodedMaxRx = projectGroundRadius(3.01, 32, 16).rx;
    expect(ellipses.some((e) => e.rx > oldHardcodedMaxRx)).toBe(true);
  });
});

describe("delayed monster flinch and hit frame on projectile arrival", () => {
  it("defers flinch recoil and hit frame until pendingImpacts delay elapses", () => {
    const animator = new EntityAnimator();
    const pings: VisualPingDto[] = [{
      center: { x: 5, y: 5 },
      origin: { x: 0, y: 5 },
      radiusMeters: 2.6,
      damageType: "Fire",
      isBeneficial: true,
      remainingSeconds: 0.8,
      totalSeconds: 0.8,
      impactDelaySeconds: 0.3,
      hitTargetIds: ["mob-1"],
      sequence: 1,
    }];
    const pending = pendingImpacts(pings);
    expect(pending.get("mob-1")).toBeCloseTo(0.3, 5);

    animator.beginFrame(0.016);
    animator.observe("mob-1", { x: 5, y: 5 }, 100, 0.016, { focus: { x: 0, y: 5 } });

    // Cast frame: server health dropped immediately, but projectile takes 0.3s to arrive.
    animator.beginFrame(0.016);
    const onCast = animator.observe("mob-1", { x: 5, y: 5 }, 60, 0.016, { focus: { x: 0, y: 5 }, hitDelay: pending.get("mob-1") });
    expect(onCast.hitT).toBe(0);
    expect(chooseActorFrame({
      hero: false, alive: true, deathAge: 0, hitAge: (1 - onCast.hitT) * 0.24,
      windup: false, attackAge: -1, castProgress: null, moving: false, distance: 0, size: 38, elapsed: 0, phase: 0,
    }).row).toBe(0);

    // Mid-flight (0.15s): still no flinch.
    animator.beginFrame(0.15);
    const midFlight = animator.observe("mob-1", { x: 5, y: 5 }, 60, 0.15, { focus: { x: 0, y: 5 } });
    expect(midFlight.hitT).toBe(0);

    // Arrival (0.16s more -> 0.31s >= 0.3s): flinches and selects monster hit frame (row 3, frame 0).
    animator.beginFrame(0.16);
    const onArrival = animator.observe("mob-1", { x: 5, y: 5 }, 60, 0.16, { focus: { x: 0, y: 5 } });
    expect(onArrival.hitT).toBe(1);
    expect(chooseActorFrame({
      hero: false, alive: true, deathAge: 0, hitAge: (1 - onArrival.hitT) * 0.24,
      windup: false, attackAge: -1, castProgress: null, moving: false, distance: 0, size: 38, elapsed: 0, phase: 0,
    })).toEqual({ row: 3, frame: 0 });
  });
});

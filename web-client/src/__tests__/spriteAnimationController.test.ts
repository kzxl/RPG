import { describe, expect, it } from "vitest";
import { getHeroSheetUrl } from "../game/assetLoader";
import { resolveSpriteFrame } from "../game/render/spriteAnimationController";
import {
  getActiveSheetsManifest,
  getSheetEntry,
  getVfxSheetEntry,
} from "../game/render/spriteSheetRegistry";
import { SkillVfxSystem } from "../game/skillVfx";

describe("SpriteSheetRegistry & SpriteAnimationController", () => {
  it("exposes v2.0.0 metadata for all 5 hero sheets and VFX_COMBAT flipbook", () => {
    const manifest = getActiveSheetsManifest();
    expect(manifest.schemaVersion).toBe("2.0.0");

    for (const key of ["ASHWALKER_MALE", "ASHWALKER_FEMALE", "VANGUARD", "ASSASSIN", "ARCANIST", "B01", "B02", "MON004"]) {
      const entry = getSheetEntry(key);
      expect(entry).not.toBeNull();
      expect(entry!.cols).toBe(4);
      expect(entry!.rows).toBe(4);
      expect(entry!.frameWidth).toBe(256);
      expect(entry!.frameHeight).toBe(256);
      expect(entry!.animations.idle).toBeDefined();
      expect(entry!.animations.run).toBeDefined();
      expect(entry!.animations.attack).toBeDefined();
      expect(entry!.animations.cast).toBeDefined();
    }

    const vfx = getVfxSheetEntry("VFX_COMBAT");
    expect(vfx).not.toBeNull();
    expect(vfx!.blendMode).toBe("lighter");
    expect(Object.keys(vfx!.clips)).toEqual(
      expect.arrayContaining(["slash_arc", "fire_burst", "frost_shatter", "crit_impact"]),
    );
  });

  it("never falls back ASHWALKER_MALE hero sheet URL to ASSASSIN", () => {
    expect(getHeroSheetUrl("ASHWALKER_MALE")).toContain("HERO_ASHWALKER_MALE_SHEET.png");
    expect(getHeroSheetUrl("ASHWALKER_MALE")).not.toContain("ASSASSIN");
    expect(getHeroSheetUrl("ASHWALKER_FEMALE")).toContain("HERO_ASHWALKER_FEMALE_SHEET.png");
    expect(getHeroSheetUrl("VANGUARD")).toContain("HERO_VANGUARD_SHEET.png");
  });

  it("selects correct row and column for idle, run, attack, cast, windup, dead, and frozen", () => {
    const hero = getSheetEntry("VANGUARD")!;

    const idle = resolveSpriteFrame(hero, { isAlive: true, speed: 0, walkPhase: 0, elapsed: 0.4 });
    expect(idle.stateName).toBe("idle");
    expect(idle.row).toBe(0);
    expect(idle.bobAttenuation).toBeLessThan(1);

    const run = resolveSpriteFrame(hero, { isAlive: true, speed: 4, walkPhase: 1.5, elapsed: 1 });
    expect(run.stateName).toBe("run");
    expect(run.row).toBe(1);
    expect(run.col).toBe(3);

    const attack = resolveSpriteFrame(hero, { isAlive: true, speed: 0, walkPhase: 0, elapsed: 1, attackT: 0.45 });
    expect(attack.stateName).toBe("attack");
    expect(attack.row).toBe(2);
    expect(attack.col).toBe(2);

    const cast = resolveSpriteFrame(hero, {
      isAlive: true,
      speed: 0,
      walkPhase: 0,
      elapsed: 1,
      isCasting: true,
      castProgress: 0.78,
    });
    expect(cast.stateName).toBe("cast");
    expect(cast.row).toBe(3);
    expect(cast.col).toBe(3);

    const windup = resolveSpriteFrame(hero, {
      isAlive: true,
      speed: 0,
      walkPhase: 0,
      elapsed: 1,
      windup: true,
      telegraphProgress: 0.52,
    });
    expect(windup.stateName).toBe("windup");
    expect(windup.row).toBe(3);
    expect(windup.col).toBe(2);

    const dead = resolveSpriteFrame(hero, { isAlive: false, speed: 5, walkPhase: 3, elapsed: 2, attackT: 0.8 });
    expect(dead.stateName).toBe("dead");
    expect(dead.row).toBe(0);
    expect(dead.col).toBe(0);

    // Frozen slows playback drastically (elapsed 1.0 * 0.08 * 5fps = 0.4 -> frame 0)
    const frozen = resolveSpriteFrame(hero, { isAlive: true, isFrozen: true, speed: 0, walkPhase: 0, elapsed: 1.0 });
    expect(frozen.col).toBe(0);
  });

  it("handles SKL011 and SKL012 in SkillVfxSystem with dedicated effects and refined hitstop", () => {
    const vfx = new SkillVfxSystem();
    vfx.ingest([
      {
        sequence: 1,
        skillId: "SKL011",
        damageType: "Physical",
        origin: { x: 0, y: 0 },
        center: { x: 2, y: 0 },
        radiusMeters: 3,
        remainingSeconds: 0.4,
        totalSeconds: 0.4,
        hitTargetIds: ["m1"],
        hitPositions: [{ x: 2, y: 0 }],
        anyCritical: false,
        isBeneficial: false,
      },
      {
        sequence: 2,
        skillId: "SKL012",
        damageType: "Physical",
        origin: { x: 0, y: 0 },
        center: { x: 2.5, y: 0 },
        radiusMeters: 1.8,
        remainingSeconds: 0.5,
        totalSeconds: 0.5,
        hitTargetIds: ["m2"],
        hitPositions: [{ x: 2.5, y: 0 }],
        anyCritical: false,
        isBeneficial: false,
      },
    ]);

    // Step past impact delays without crashing (canvas not required for update)
    expect(() => {
      vfx.update(0.15);
      vfx.update(0.2);
    }).not.toThrow();

    // Verify SkillVfxSystem tracks hit flashes for both SKL011 and SKL012 targets
    const effects = (vfx as unknown as { effects: Array<{ constructor: { name: string } }> }).effects;
    const names = effects.map((e) => e.constructor.name);
    expect(names).toContain("IronCleave");
    expect(names).toContain("SunderingStrike");
    expect(names).not.toContain("GenericBurst");
  });
});

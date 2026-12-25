import { beforeEach, describe, expect, it } from "vitest";
import type { InventoryAndBuildSnapshot, QuestSnapshotDto } from "../api/types";
import { computeLoreMilestoneProgress, LORE_CODEX_MILESTONES } from "../components/BestiaryCodexPanel";
import gameViewSrc from "../components/GameView.tsx?raw";
import { BIOME_AUDIO_PROFILES, listBiomeAudioProfiles, resolveBiomeAudioProfile } from "../game/gameAudio";
import { ALL_BIOME_PROFILES } from "../game/render/biomeVisuals";
import { generateNoiseSamples, resolveCue } from "../game/soundEngine";
import {
  markChapterSeen,
  resolveChapterTrigger,
  unlockedChapterIds,
} from "../game/story/actChapters";
import { formatLoreUnlockHint, type LoreHintCatalog } from "../i18n/uiText";

function makeBuild(overrides: Partial<InventoryAndBuildSnapshot> = {}): InventoryAndBuildSnapshot {
  return {
    characterId: "char-w1d",
    level: 12,
    currentAreaId: "AR05",
    unlockedWaypointIds: ["AR01", "AR04"],
    clearedAreaIds: [],
    completedActIds: [],
    quests: [],
    ...overrides,
  } as unknown as InventoryAndBuildSnapshot;
}

function completedQuest(id: string): QuestSnapshotDto {
  return {
    id,
    actId: "ACT01",
    category: "Main",
    title: id,
    summary: "",
    status: "Completed",
    objectives: [],
    rewardXp: 0,
    rewardFlameDust: 0,
  };
}

describe("Wave 1D: 10-biome audio profiles", () => {
  it("maps every biome to a non-null, distinct footstep and ambience configuration", () => {
    expect(ALL_BIOME_PROFILES).toHaveLength(10);
    const footsteps = new Set<string>();
    const ambiences = new Set<string>();
    for (const biome of ALL_BIOME_PROFILES) {
      const profile = resolveBiomeAudioProfile(biome);
      expect(profile.biome).toBe(biome);
      expect(profile.footstep).toBeTruthy();
      expect(resolveCue(profile.footstep.cue)).not.toBeNull();
      expect(profile.footstep.rate).toBeGreaterThan(0);
      expect(profile.footstep.gain).toBeGreaterThan(0);
      expect(profile.ambience).toBeTruthy();
      expect(profile.ambience.id).toBe(biome);
      expect(profile.ambience.sample || profile.ambience.noise).toBeTruthy();
      footsteps.add(`${profile.footstep.family}|${profile.footstep.rate}|${profile.footstep.gain}`);
      ambiences.add(JSON.stringify({ sample: profile.ambience.sample, noise: profile.ambience.noise }));
    }
    expect(footsteps.size).toBe(10);
    expect(ambiences.size).toBe(10);
    expect(listBiomeAudioProfiles()).toHaveLength(10);
  });

  it("uses procedural beds for open-air biomes without a dedicated OGG and re-voices dungeon/vault elsewhere", () => {
    for (const biome of ["fields", "frost", "fen", "caldera", "chasm"] as const) {
      expect(BIOME_AUDIO_PROFILES[biome].ambience.noise, biome).not.toBeNull();
    }
    expect(BIOME_AUDIO_PROFILES.keep.ambience.sample?.file).toBe("dungeon");
    expect(BIOME_AUDIO_PROFILES.hub.ambience.sample?.file).toBe("vault");
    expect(BIOME_AUDIO_PROFILES.caldera.ambience.sample?.playbackRate).not.toBe(
      BIOME_AUDIO_PROFILES.crypt.ambience.sample?.playbackRate
    );
  });

  it("resolves by area id with the same precedence as visuals and falls back to fields", () => {
    expect(resolveBiomeAudioProfile("fields", "AR10").biome).toBe("frost");
    expect(resolveBiomeAudioProfile("fields", "AR13").biome).toBe("chasm");
    expect(resolveBiomeAudioProfile("unknown_tileset").biome).toBe("fields");
    expect(resolveBiomeAudioProfile(undefined).biome).toBe("fields");
  });

  it("generates deterministic, bounded procedural noise without an AudioContext", () => {
    for (const color of ["white", "pink", "brown"] as const) {
      const a = generateNoiseSamples(512, color, 7);
      const b = generateNoiseSamples(512, color, 7);
      expect(Array.from(a)).toEqual(Array.from(b));
      expect(a.every((v) => v >= -1 && v <= 1)).toBe(true);
      expect(a.some((v) => v !== 0)).toBe(true);
    }
  });
});

describe("Wave 1D: humanized lore unlock hints", () => {
  const catalog: LoreHintCatalog = {
    maps: [{ id: "AR02", name: "Sunken Crypt", nameKey: "loc.map.missing.name" }],
    monsters: [
      { id: "MON004", name: "Cinder Hound", nameKey: "loc.mon.missing.name" },
      { id: "B01", name: "The Warlord", nameKey: "loc.mon.missing_b01.name" },
    ],
    quests: [{ id: "QST_ACT1_02", title: "Embers at the Gate" }],
  };

  it("resolves EN hints from catalog names instead of raw ids", () => {
    const kill = formatLoreUnlockHint("en", { unlockEvent: "MonsterKilled", unlockRefId: "MON004" }, catalog);
    expect(kill).toBe("Defeat Cinder Hound");
    expect(kill).not.toContain("MON004");
    expect(formatLoreUnlockHint("en", { unlockEvent: "AreaEntered", unlockRefId: "AR02" }, catalog)).toBe(
      "Explore Sunken Crypt"
    );
    expect(formatLoreUnlockHint("en", { unlockEvent: "BossAggro", unlockRefId: "B01" }, catalog)).toBe(
      "Confront The Warlord"
    );
    expect(formatLoreUnlockHint("en", { unlockEvent: "Manual", unlockRefId: "QST_ACT1_02" }, catalog)).toBe(
      "Complete Embers at the Gate"
    );
  });

  it("resolves VI hints from catalog names", () => {
    expect(formatLoreUnlockHint("vi", { unlockEvent: "MonsterKilled", unlockRefId: "MON004" }, catalog)).toBe(
      "Hạ gục Cinder Hound"
    );
    expect(formatLoreUnlockHint("vi", { unlockEvent: "AreaEntered", unlockRefId: "AR02" }, catalog)).toBe(
      "Khám phá Sunken Crypt"
    );
    expect(formatLoreUnlockHint("vi", { unlockEvent: "BossAggro", unlockRefId: "B01" }, catalog)).toBe(
      "Đối mặt The Warlord"
    );
  });

  it("never leaks raw event/id syntax for unresolved references", () => {
    const hint = formatLoreUnlockHint("en", { unlockEvent: "MonsterKilled", unlockRefId: "MON999" }, catalog);
    expect(hint).not.toContain("MON999");
    expect(hint).not.toContain("MonsterKilled");
    expect(hint.length).toBeGreaterThan(5);
  });
});

describe("Wave 1D: lore codex milestone progress", () => {
  it("declares the canonical milestone ladder", () => {
    expect([...LORE_CODEX_MILESTONES]).toEqual([5, 10, 20, 25, 35, 50]);
  });

  it("handles 0, 5, 25 and 58 unlocked entries", () => {
    const zero = computeLoreMilestoneProgress(0);
    expect(zero.reached).toEqual([]);
    expect(zero.next).toBe(5);
    expect(zero.previous).toBe(0);
    expect(zero.segmentRatio).toBe(0);
    expect(zero.overallRatio).toBe(0);

    const five = computeLoreMilestoneProgress(5);
    expect(five.reached).toEqual([5]);
    expect(five.next).toBe(10);
    expect(five.previous).toBe(5);
    expect(five.segmentRatio).toBe(0);
    expect(five.overallRatio).toBeCloseTo(0.1);

    const twentyFive = computeLoreMilestoneProgress(25);
    expect(twentyFive.reached).toEqual([5, 10, 20, 25]);
    expect(twentyFive.next).toBe(35);
    expect(twentyFive.overallRatio).toBeCloseTo(0.5);

    const all = computeLoreMilestoneProgress(58);
    expect(all.reached).toEqual([5, 10, 20, 25, 35, 50]);
    expect(all.next).toBeNull();
    expect(all.segmentRatio).toBe(1);
    expect(all.overallRatio).toBe(1);
  });

  it("clamps invalid counts", () => {
    expect(computeLoreMilestoneProgress(-3).unlocked).toBe(0);
    expect(computeLoreMilestoneProgress(Number.NaN).next).toBe(5);
  });
});

describe("Wave 1D: immediate act chapter triggers", () => {
  const storage = new Map<string, string>();

  beforeEach(() => {
    storage.clear();
    Object.defineProperty(globalThis, "localStorage", {
      value: {
        getItem: (k: string) => storage.get(k) ?? null,
        setItem: (k: string, v: string) => {
          storage.set(k, v);
        },
        removeItem: (k: string) => {
          storage.delete(k);
        },
        clear: () => storage.clear(),
      },
      configurable: true,
    });
  });

  it("fires on quest completion without an areaId change", () => {
    const before = makeBuild();
    const after = makeBuild({ quests: [completedQuest("QST_ACT1_02")] });
    const chapter = resolveChapterTrigger({
      characterId: "char-w1d",
      areaId: "AR05",
      prevAreaId: "AR05",
      build: after,
      prevUnlockedIds: unlockedChapterIds(before),
    });
    expect(chapter?.id).toBe("ACT2");
  });

  it("fires on act-completion story flags and waypoint discovery without an areaId change", () => {
    const flagged = makeBuild({ completedActIds: ["ACT01", "ACT02"] });
    const viaFlag = resolveChapterTrigger({
      characterId: "char-w1d",
      areaId: "AR06",
      prevAreaId: "AR06",
      build: flagged,
      prevUnlockedIds: ["ACT2"],
    });
    expect(viaFlag?.id).toBe("ACT3");

    const viaWaypoint = resolveChapterTrigger({
      characterId: "char-w1d",
      areaId: "AR03",
      prevAreaId: "AR03",
      build: makeBuild({ unlockedWaypointIds: ["AR01", "AR04", "AR15", "AR16", "AR09"] }),
      prevUnlockedIds: ["ACT2", "ACT3"],
    });
    expect(viaWaypoint?.id).toBe("ENDGAME");
  });

  it("does not retrigger seen chapters or fire when nothing changed", () => {
    const after = makeBuild({ quests: [completedQuest("QST_ACT1_02")] });
    markChapterSeen("char-w1d", "ACT2");
    expect(
      resolveChapterTrigger({
        characterId: "char-w1d",
        areaId: "AR05",
        prevAreaId: "AR05",
        build: after,
        prevUnlockedIds: [],
      })
    ).toBeNull();

    const stable = makeBuild({ unlockedWaypointIds: ["AR01", "AR04", "AR15"] });
    storage.clear();
    expect(
      resolveChapterTrigger({
        characterId: "char-w1d",
        areaId: "AR05",
        prevAreaId: "AR05",
        build: stable,
        prevUnlockedIds: unlockedChapterIds(stable),
      })
    ).toBeNull();
  });

  it("still fires on area entry into a trigger area", () => {
    const build = makeBuild({ unlockedWaypointIds: ["AR01", "AR04", "AR15"] });
    expect(
      resolveChapterTrigger({
        characterId: "char-w1d",
        areaId: "AR15",
        prevAreaId: "AR04",
        build,
        prevUnlockedIds: unlockedChapterIds(build),
      })?.id
    ).toBe("ACT2");
  });

  it("keeps GameView wired to the progress-aware trigger and the inventory panel fix", () => {
    expect(gameViewSrc).toContain("resolveChapterTrigger(");
    expect(gameViewSrc).toContain("if (loadingVisible || activeChapter) return;");
    expect(gameViewSrc).not.toContain('setDrawer("inventory")');
    expect(gameViewSrc).toContain('openFromHub("inventory")');
  });
});

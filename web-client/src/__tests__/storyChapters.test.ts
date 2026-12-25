import { beforeEach, describe, expect, it } from "vitest";
import type { InventoryAndBuildSnapshot } from "../api/types";
import {
  findPendingChapterForArea,
  hasSeenChapter,
  isChapterUnlocked,
  markChapterSeen,
  STORY_CHAPTERS,
} from "../game/story/actChapters";
import {
  hasSeenAccountIntro,
  markAccountIntroSeen,
  markPrologueSeen,
  shouldShowFirstLoginIntro,
} from "../game/story/prologue";

function makeBuild(overrides: Partial<InventoryAndBuildSnapshot> = {}): InventoryAndBuildSnapshot {
  return {
    characterId: "char-story-1",
    archetype: "ASHWALKER_MALE",
    level: 10,
    unspentAttributePoints: 0,
    unspentPassivePoints: 0,
    totalPassivePointsEarned: 10,
    currentAreaId: "AR04",
    currentEndgameTier: 1,
    highestUnlockedEndgameTier: 1,
    unlockedWaypointIds: ["AR01", "AR04"],
    equipment: {},
    bag: [],
    overflow: [],
    currencies: {},
    components: {},
    allocatedPassiveIds: [],
    fishboneNodeRanks: {},
    unlockedSkillIds: [],
    unlockedSupportIds: [],
    skillBar: [],
    derivedStats: {} as InventoryAndBuildSnapshot["derivedStats"],
    quests: [],
    ...overrides,
  } as InventoryAndBuildSnapshot;
}

describe("story chapter cutscenes", () => {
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

  it("defines 4 canonical chapters with complete EN/VI copy and valid trigger areas", () => {
    expect(STORY_CHAPTERS.map((c) => c.id)).toEqual(["PROLOGUE", "ACT2", "ACT3", "ENDGAME"]);
    for (const chapter of STORY_CHAPTERS) {
      expect(chapter.title.en.length).toBeGreaterThan(4);
      expect(chapter.title.vi.length).toBeGreaterThan(4);
      expect(chapter.subtitle.en.length).toBeGreaterThan(4);
      expect(chapter.subtitle.vi.length).toBeGreaterThan(4);
      expect(chapter.triggerAreaIds.length).toBeGreaterThanOrEqual(1);
      expect(chapter.shots.length).toBeGreaterThanOrEqual(3);
      for (const shot of chapter.shots) {
        expect(shot.text.en.trim().length).toBeGreaterThan(10);
        expect(shot.text.vi.trim().length).toBeGreaterThan(10);
      }
    }
  });

  it("unlocks Act II, Act III, and Endgame chapters by regional waypoint or quest completion", () => {
    const fresh = makeBuild();
    expect(isChapterUnlocked(STORY_CHAPTERS[0], fresh)).toBe(true);
    expect(isChapterUnlocked(STORY_CHAPTERS[1], fresh)).toBe(false);
    expect(isChapterUnlocked(STORY_CHAPTERS[2], fresh)).toBe(false);
    expect(isChapterUnlocked(STORY_CHAPTERS[3], fresh)).toBe(false);

    const act2 = makeBuild({ unlockedWaypointIds: ["AR04", "AR15"] });
    expect(isChapterUnlocked(STORY_CHAPTERS[1], act2)).toBe(true);
    expect(findPendingChapterForArea("char-story-1", "AR15", act2)?.id).toBe("ACT2");

    markChapterSeen("char-story-1", "ACT2");
    expect(hasSeenChapter("char-story-1", "ACT2")).toBe(true);
    expect(findPendingChapterForArea("char-story-1", "AR15", act2)).toBeNull();

    const endgame = makeBuild({ unlockedWaypointIds: ["AR04", "AR15", "AR16", "AR09"] });
    expect(isChapterUnlocked(STORY_CHAPTERS[2], endgame)).toBe(true);
    expect(isChapterUnlocked(STORY_CHAPTERS[3], endgame)).toBe(true);
    expect(findPendingChapterForArea("char-story-1", "AR09", endgame)?.id).toBe("ENDGAME");
  });

  it("shows first-login intro only for brand-new accounts on a fresh Lv.1 AR01 character", () => {
    const freshParams = {
      userId: "user-new",
      characterId: "char-1",
      isFirstGameLogin: true,
      level: 1,
      experienceTotal: 0,
      currentAreaId: "AR01",
      clearedAreaCount: 0,
      unlockedWaypointCount: 1,
      allocatedPassiveCount: 0,
    };

    // Brand-new account & character -> show intro
    expect(hasSeenAccountIntro("user-new", "char-1")).toBe(false);
    expect(shouldShowFirstLoginIntro(freshParams)).toBe(true);

    // Once marked seen for the account, a second brand-new character must NOT replay it
    markAccountIntroSeen("user-new", "char-1");
    expect(hasSeenAccountIntro("user-new", "char-2")).toBe(true);
    expect(shouldShowFirstLoginIntro({ ...freshParams, characterId: "char-2" })).toBe(false);

    // Returning account (even with empty localStorage) -> do NOT show intro
    storage.clear();
    expect(shouldShowFirstLoginIntro({ ...freshParams, isFirstGameLogin: false })).toBe(false);

    // Progressed character (Lv.5, XP > 0, or outside AR01) -> do NOT show intro
    expect(shouldShowFirstLoginIntro({ ...freshParams, level: 5 })).toBe(false);
    expect(shouldShowFirstLoginIntro({ ...freshParams, experienceTotal: 100 })).toBe(false);
    expect(shouldShowFirstLoginIntro({ ...freshParams, currentAreaId: "AR02" })).toBe(false);
    expect(shouldShowFirstLoginIntro({ ...freshParams, clearedAreaCount: 1 })).toBe(false);
    expect(shouldShowFirstLoginIntro({ ...freshParams, unlockedWaypointCount: 2 })).toBe(false);
    expect(shouldShowFirstLoginIntro({ ...freshParams, allocatedPassiveCount: 1 })).toBe(false);

    // Legacy per-character seen flag also suppresses replay
    markPrologueSeen("char-legacy");
    expect(hasSeenAccountIntro("user-other", "char-legacy")).toBe(true);
    expect(
      shouldShowFirstLoginIntro({ ...freshParams, userId: "user-other", characterId: "char-legacy" })
    ).toBe(false);
  });
});

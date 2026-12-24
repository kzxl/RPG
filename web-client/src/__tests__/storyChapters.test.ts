import { beforeEach, describe, expect, it } from "vitest";
import type { InventoryAndBuildSnapshot } from "../api/types";
import {
  findPendingChapterForArea,
  hasSeenChapter,
  isChapterUnlocked,
  markChapterSeen,
  STORY_CHAPTERS,
} from "../game/story/actChapters";

const BANNED_IP_TERMS = [
  "wraeclast",
  "exile",
  "oriath",
  "malakor",
  "cairn",
  "monolith",
  "map device",
  "flame elementium",
];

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

  it("defines 4 canonical chapters with complete EN/VI copy and zero banned IP terms", () => {
    expect(STORY_CHAPTERS.map((c) => c.id)).toEqual(["PROLOGUE", "ACT2", "ACT3", "ENDGAME"]);
    for (const chapter of STORY_CHAPTERS) {
      expect(chapter.title.en.length).toBeGreaterThan(4);
      expect(chapter.title.vi.length).toBeGreaterThan(4);
      expect(chapter.shots.length).toBeGreaterThanOrEqual(3);
      for (const shot of chapter.shots) {
        expect(shot.text.en.trim().length).toBeGreaterThan(10);
        expect(shot.text.vi.trim().length).toBeGreaterThan(10);
        const combined = `${chapter.title.en} ${chapter.subtitle.en} ${shot.text.en}`.toLowerCase();
        for (const banned of BANNED_IP_TERMS) {
          expect(combined).not.toContain(banned);
        }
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
});

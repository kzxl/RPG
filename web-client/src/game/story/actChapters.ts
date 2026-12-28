import type { InventoryAndBuildSnapshot } from "../../api/types";
import type { UiLang } from "../../i18n/uiText";
import { hasSeenPrologue, markPrologueSeen, PROLOGUE, type CutsceneShot } from "./prologue";

export type StoryChapterId = "PROLOGUE" | "ACT2" | "ACT3" | "ENDGAME";

export interface StoryChapterDef {
  id: StoryChapterId;
  actCode: string;
  title: Record<UiLang, string>;
  subtitle: Record<UiLang, string>;
  triggerAreaIds: readonly string[];
  shots: CutsceneShot[];
}

const MAP = "/assets/ui/UI_WORLD_ATLAS_MAP.png";

export const ACT2_CHAPTER: StoryChapterDef = {
  id: "ACT2",
  actCode: "ACT02",
  title: {
    en: "Act II — Beneath the Waterline",
    vi: "Hồi II — Dưới Làn Hắc Thủy",
  },
  subtitle: {
    en: "The Bone Guard holds its rounds in black miasma.",
    vi: "Cốt Vệ vẫn tuần tra trong làn sương đen.",
  },
  triggerAreaIds: ["AR15", "AR02", "AR07"],
  shots: [
    {
      image: MAP,
      from: { x: 64, y: 38, scale: 1.65 },
      to: { x: 56, y: 44, scale: 2.05 },
      tint: "rgba(32, 62, 86, 0.24)",
      text: {
        en: "The Answering Flame fell silent inside Cinderwatch, yet the wagons had already turned east. Below the scorched fields, older water began to rise.",
        vi: "Ngọn Lửa Ứng Triệu đã tắt trong Pháo Đài Trấn Hỏa, nhưng đoàn xe tro vẫn lăn bánh về đông. Bên dưới cánh đồng cháy, dòng nước cổ bắt đầu dâng lên.",
      },
    },
    {
      image: MAP,
      from: { x: 46, y: 52, scale: 1.85 },
      to: { x: 44, y: 58, scale: 2.25 },
      tint: "rgba(22, 46, 62, 0.28)",
      text: {
        en: "Above the flooded stairs stands Ironwatch Camp. Every shift, Warden scouts chalk another mark on the stone where the black tide stops.",
        vi: "Phía trên bậc thang ngập nước là Doanh Trại Thiết Vệ. Mỗi ca gác, trinh sát Trấn Vệ Quân lại vạch thêm một đường phấn đánh dấu nơi thủy triều đen dừng lại.",
      },
    },
    {
      image: MAP,
      from: { x: 42, y: 62, scale: 2.05 },
      to: { x: 38, y: 66, scale: 2.45 },
      tint: "rgba(68, 36, 98, 0.22)",
      text: {
        en: "Down in the Sunken Crypt and Drowned Ossuary, Ilvara left her unfinished ledger — and a dead king still holds court in water up to his knees.",
        vi: "Dưới Hầm Mộ Trầm Luân và Cốt Điện Trầm Thủy, Ilvara bỏ lại trang sổ dang dở — còn vị vua đã chết vẫn thiết triều giữa làn nước đen ngập tới đầu gối.",
      },
    },
  ],
};

export const ACT3_CHAPTER: StoryChapterDef = {
  id: "ACT3",
  actCode: "ACT03",
  title: {
    en: "Act III — The Bound Gate",
    vi: "Hồi III — Cánh Cổng Phong Ấn",
  },
  subtitle: {
    en: "Behind humming wards, the Warlord keeps watch for an enemy that never came.",
    vi: "Sau những kết giới ngân vang, Chiến Vương vẫn canh chừng kẻ thù chưa từng tới.",
  },
  triggerAreaIds: ["AR16", "AR08", "AR03"],
  shots: [
    {
      image: MAP,
      from: { x: 34, y: 42, scale: 1.7 },
      to: { x: 38, y: 30, scale: 2.1 },
      tint: "rgba(42, 74, 112, 0.24)",
      text: {
        en: "Captain Rook's pen skipped an hour on the night the Veil tore. Only the iron gate above the Pass of Spears remembers both closure times.",
        vi: "Ngòi bút của Thống Lĩnh Rook đã bỏ trống một giờ vào đêm Bức Màn rách. Chỉ cánh cổng sắt trên Đèo Vạn Thương còn lưu cả hai thời khắc đóng cửa.",
      },
    },
    {
      image: MAP,
      from: { x: 48, y: 26, scale: 1.9 },
      to: { x: 52, y: 22, scale: 2.3 },
      tint: "rgba(64, 96, 134, 0.22)",
      text: {
        en: "Cut into the windbreak ridge, Frosthollow Haven lights its brass lanterns for couriers braving the high pass.",
        vi: "Khắc sâu vào sườn núi chắn gió, Hàn Cốc Trấn thắp những ngọn đèn đồng đón các giao liên vượt qua đèo cao.",
      },
    },
    {
      image: MAP,
      from: { x: 54, y: 18, scale: 2.15 },
      to: { x: 56, y: 16, scale: 2.55 },
      tint: "rgba(180, 92, 34, 0.24)",
      text: {
        en: "Beyond the spear-planted slope, the Keep's wards still hum. Draeven holds his post — waiting for relief that ended nineteen years ago.",
        vi: "Bên kia sườn dốc cắm đầy ngọn giáo, kết giới Chiến Vương Thành vẫn ngân vang. Draeven vẫn giữ vị trí — chờ đạo quân tiếp viện đã biến mất từ mười chín năm trước.",
      },
    },
  ],
};

export const ENDGAME_CHAPTER: StoryChapterDef = {
  id: "ENDGAME",
  actCode: "ENDGAME",
  title: {
    en: "Endgame — Chorus of the Breaches",
    vi: "Hậu Truyện — Hợp Xướng Vực Nứt",
  },
  subtitle: {
    en: "Four northern wounds answer the shattered shard as one.",
    vi: "Bốn vết thương phương bắc đồng thanh đáp lại mảnh vỡ vừa tan.",
  },
  triggerAreaIds: ["AR09", "AR10", "AR11", "AR12", "AR13", "AR14"],
  shots: [
    {
      image: MAP,
      from: { x: 56, y: 22, scale: 1.8 },
      to: { x: 64, y: 26, scale: 2.2 },
      tint: "rgba(210, 74, 24, 0.26)",
      text: {
        en: "When Draeven's shard broke, the Resonance Dial on Hearthfall square swung north. Six distant wounds answered before the bells fell still.",
        vi: "Khi mảnh vỡ của Draeven tan rã, Địa Bàn Cộng Hưởng giữa quảng trường Hearthfall lập tức quay về phương bắc. Sáu vết thương xa xôi đồng loạt hồi đáp trước khi tiếng chuông kịp dứt.",
      },
    },
    {
      image: MAP,
      from: { x: 30, y: 20, scale: 1.75 },
      to: { x: 70, y: 20, scale: 2.15 },
      tint: "rgba(92, 62, 168, 0.24)",
      text: {
        en: "Ashglass Caldera burns without fuel. Stillmere froze mid-splash, Roarcliff holds ungrounded lightning, Weeping Fen dissolves stone, and Deepmouth exhales warm dust.",
        vi: "Hỏa Khẩu Lưu Ly cháy không cần củi. Hồ Tử Tịch đóng băng giữa cơn sóng, Vách Lôi Hống giữ tia sét lơ lửng, Đầm Oán Khốc hòa tan đá, còn Thâm Uyên Khẩu phả ra bụi nóng.",
      },
    },
    {
      image: MAP,
      from: { x: 50, y: 14, scale: 2.1 },
      to: { x: 50, y: 12, scale: 1.55 },
      tint: "rgba(40, 32, 64, 0.28)",
      text: {
        en: "Past them all lies the Sundered Mile, where ten leagues folded into eleven steps — and the Endless Spire rises without a final floor.",
        vi: "Vượt qua tất cả là Đoạn Giới Lộ, nơi mười dặm gấp gọn trong mười một bước chân — cùng Tháp Vô Tận vươn lên không có tầng cuối.",
      },
    },
  ],
};

export const PROLOGUE_CHAPTER: StoryChapterDef = {
  id: "PROLOGUE",
  actCode: "ACT01",
  title: {
    en: "Act I — The Ashfall",
    vi: "Hồi I — Tro Tàn Giáng Thế",
  },
  subtitle: {
    en: "Nineteen years after the Veil tore, the furrows still smolder.",
    vi: "Mười chín năm sau khi Bức Màn rách, các luống đất vẫn âm ỉ khói.",
  },
  triggerAreaIds: ["AR01"],
  shots: PROLOGUE,
};

export const STORY_CHAPTERS: readonly StoryChapterDef[] = [
  PROLOGUE_CHAPTER,
  ACT2_CHAPTER,
  ACT3_CHAPTER,
  ENDGAME_CHAPTER,
];

const CHAPTER_SEEN_PREFIX = "ashwalker_chapter_seen_";

export function hasSeenChapter(characterId: string, chapterId: StoryChapterId): boolean {
  if (chapterId === "PROLOGUE") return hasSeenPrologue(characterId);
  try {
    return localStorage.getItem(`${CHAPTER_SEEN_PREFIX}${characterId}_${chapterId}`) === "1";
  } catch {
    return true;
  }
}

export function markChapterSeen(characterId: string, chapterId: StoryChapterId): void {
  if (chapterId === "PROLOGUE") {
    markPrologueSeen(characterId);
    return;
  }
  try {
    localStorage.setItem(`${CHAPTER_SEEN_PREFIX}${characterId}_${chapterId}`, "1");
  } catch {
    // Without storage the chapter simply replays next session.
  }
}

export function isChapterUnlocked(chapter: StoryChapterDef, build: InventoryAndBuildSnapshot): boolean {
  if (chapter.id === "PROLOGUE") return true;
  const completedQuests = new Set(
    (build.quests ?? []).filter((q) => q.status === "Completed").map((q) => q.id)
  );
  const waypoints = new Set(build.unlockedWaypointIds ?? []);
  // Act completion acts as the persistent story flag set.
  const completedActs = new Set(build.completedActIds ?? []);

  if (chapter.id === "ACT2") {
    return (
      completedQuests.has("QST_ACT1_02") || waypoints.has("AR15") || waypoints.has("AR02") || completedActs.has("ACT01")
    );
  }
  if (chapter.id === "ACT3") {
    return (
      completedQuests.has("QST_ACT2_01") || waypoints.has("AR16") || waypoints.has("AR08") || completedActs.has("ACT02")
    );
  }
  if (chapter.id === "ENDGAME") {
    return completedQuests.has("QST_ACT3_01") || waypoints.has("AR09") || completedActs.has("ACT03");
  }
  return false;
}

/** Non-prologue chapters unlocked by the given build (stable order). */
export function unlockedChapterIds(build: InventoryAndBuildSnapshot): StoryChapterId[] {
  return STORY_CHAPTERS.filter((c) => c.id !== "PROLOGUE" && isChapterUnlocked(c, build)).map((c) => c.id);
}

export interface ChapterTriggerInput {
  characterId: string;
  areaId: string;
  /** Area id observed on the previous evaluation. */
  prevAreaId: string;
  build: InventoryAndBuildSnapshot;
  /** Chapters already unlocked on the previous evaluation (baseline from the session's initial build). */
  prevUnlockedIds: readonly StoryChapterId[];
}

/**
 * Pure chapter trigger: fires on area entry (trigger-area match) OR immediately when quest completion,
 * act-completion flags, or waypoint discovery unlock a chapter mid-session. Seen chapters never retrigger.
 */
export function resolveChapterTrigger(input: ChapterTriggerInput): StoryChapterDef | null {
  const { characterId, areaId, prevAreaId, build, prevUnlockedIds } = input;
  if (areaId !== prevAreaId) {
    const byArea = findPendingChapterForArea(characterId, areaId, build);
    if (byArea) return byArea;
  }
  const before = new Set(prevUnlockedIds);
  for (const chapter of STORY_CHAPTERS) {
    if (chapter.id === "PROLOGUE" || before.has(chapter.id)) continue;
    if (!isChapterUnlocked(chapter, build)) continue;
    if (hasSeenChapter(characterId, chapter.id)) continue;
    return chapter;
  }
  return null;
}

export function findPendingChapterForArea(
  characterId: string,
  areaId: string,
  build: InventoryAndBuildSnapshot
): StoryChapterDef | null {
  for (const chapter of STORY_CHAPTERS) {
    if (chapter.id === "PROLOGUE") continue;
    if (!chapter.triggerAreaIds.includes(areaId)) continue;
    if (!isChapterUnlocked(chapter, build)) continue;
    if (hasSeenChapter(characterId, chapter.id)) continue;
    return chapter;
  }
  return null;
}

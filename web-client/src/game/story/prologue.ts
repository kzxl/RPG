import type { UiLang } from "../../i18n/uiText";

export interface CutsceneShot {
  /** Background image; panned/zoomed from `from` to `to` (CSS transform-origin %, scale). */
  image: string;
  from: { x: number; y: number; scale: number };
  to: { x: number; y: number; scale: number };
  tint?: string;
  text: Record<UiLang, string>;
}

const MAP = "/assets/ui/UI_WORLD_ATLAS_MAP.png";

/** Canon: docs/21_Narrative_Bible.md §3.2–3.3, §6.3, §7 Act 1. */
export const PROLOGUE: CutsceneShot[] = [
  {
    image: MAP,
    from: { x: 50, y: 50, scale: 1.05 },
    to: { x: 50, y: 45, scale: 1.25 },
    text: {
      en: "Before the Fall, the Veil held. Beyond it the planes burned quietly — felt, but never seen.",
      vi: "Trước Ngày Sụp Đổ, Bức Màn vẫn vững. Phía sau nó, các cõi âm thầm bùng cháy — cảm nhận được, nhưng chưa ai từng thấy.",
    },
  },
  {
    image: MAP,
    from: { x: 30, y: 25, scale: 1.6 },
    to: { x: 32, y: 30, scale: 2.1 },
    tint: "rgba(120, 60, 200, 0.18)",
    text: {
      en: "Nineteen years ago, the Argent Synod tried to tap the Veil for a ward to end the age. At midnight the ward inverted. The Veil did not close. It tore.",
      vi: "Mười chín năm trước, Bạch Ngân Thánh Hội tìm cách khai thác Bức Màn để dựng một kết giới chấm dứt thời đại. Đúng nửa đêm, kết giới đảo ngược. Bức Màn không khép lại. Nó rách toạc.",
    },
  },
  {
    image: MAP,
    from: { x: 70, y: 30, scale: 1.8 },
    to: { x: 68, y: 34, scale: 2.4 },
    tint: "rgba(220, 70, 20, 0.28)",
    text: {
      en: "Fire fell on the ridge and fused the fields to glass. Those who could not run fast enough rose again in the furrows.",
      vi: "Lửa trút xuống sườn núi, nung cánh đồng thành thủy tinh. Những ai không chạy kịp đã đứng dậy lần nữa giữa các luống cày.",
    },
  },
  {
    image: MAP,
    from: { x: 50, y: 15, scale: 2.2 },
    to: { x: 50, y: 18, scale: 2.7 },
    tint: "rgba(30, 40, 70, 0.3)",
    text: {
      en: "At the pass, the Warlord held the gate until dawn. The Keep has not opened since.",
      vi: "Tại con đèo, Chiến Vương giữ cổng đến tận bình minh. Từ đó đến nay, Chiến Vương Thành chưa một lần mở cửa.",
    },
  },
  {
    image: MAP,
    from: { x: 75, y: 55, scale: 1.9 },
    to: { x: 72, y: 52, scale: 2.3 },
    tint: "rgba(40, 140, 90, 0.16)",
    text: {
      en: "Now the Ashen Choir walks the glass and calls it holy. They are not defending the fields. They are harvesting them.",
      vi: "Giờ đây Thánh Ca Đoàn Tro Tàn bước trên thủy tinh và gọi nơi này là thánh địa. Chúng không bảo vệ cánh đồng. Chúng đang thu hoạch nó.",
    },
  },
  {
    image: MAP,
    from: { x: 25, y: 55, scale: 1.7 },
    to: { x: 25, y: 55, scale: 1.25 },
    text: {
      en: "It is the nineteenth year After Fall. Everyone else walks away from the ash. You walk toward it.",
      vi: "Năm thứ mười chín Sau Sụp Đổ. Mọi người đều quay lưng với tro tàn. Còn bạn, bước về phía nó.",
    },
  },
];

const SEEN_KEY = "ashwalker_prologue_seen_";
const USER_SEEN_KEY = "ashwalker_intro_seen_user_";

export function hasSeenPrologue(characterId: string): boolean {
  try {
    return localStorage.getItem(SEEN_KEY + characterId) === "1";
  } catch {
    return true;
  }
}

export function markPrologueSeen(characterId: string): void {
  try {
    localStorage.setItem(SEEN_KEY + characterId, "1");
  } catch {
    // Without storage the prologue simply replays next session.
  }
}

export function hasSeenAccountIntro(userId: string, characterId?: string): boolean {
  try {
    if (localStorage.getItem(USER_SEEN_KEY + userId) === "1") return true;
    if (characterId && localStorage.getItem(SEEN_KEY + characterId) === "1") return true;
    return false;
  } catch {
    return true;
  }
}

export function markAccountIntroSeen(userId: string, characterId?: string): void {
  try {
    localStorage.setItem(USER_SEEN_KEY + userId, "1");
    if (characterId) localStorage.setItem(SEEN_KEY + characterId, "1");
  } catch {
    // Storage unavailable; progress-based guard still prevents replay for returning players.
  }
}

export function shouldShowFirstLoginIntro(params: {
  userId: string;
  characterId: string;
  isFirstGameLogin: boolean;
  level: number;
  experienceTotal: number;
  currentAreaId: string;
  clearedAreaCount: number;
  unlockedWaypointCount: number;
  allocatedPassiveCount: number;
}): boolean {
  if (!params.isFirstGameLogin) return false;
  if (hasSeenAccountIntro(params.userId, params.characterId)) return false;
  return (
    params.level <= 1 &&
    params.experienceTotal <= 0 &&
    params.currentAreaId === "AR01" &&
    params.clearedAreaCount === 0 &&
    params.unlockedWaypointCount <= 1 &&
    params.allocatedPassiveCount === 0
  );
}

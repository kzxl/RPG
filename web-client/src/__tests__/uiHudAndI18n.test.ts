import { describe, expect, it } from "vitest";
import {
  CANONICAL_CRAFTING_CURRENCIES,
  CANONICAL_TRADE_CURRENCIES,
  isCraftingCurrency,
} from "../game/currencyDisplay";
import {
  formatReadableId,
  getArchetypeLabel,
  getAreaDisplayName,
  getRarityLabel,
  getSlotLabel,
  isSupportCompatibleWithSkill,
} from "../game/displayNames";
import { DEFAULT_KEYBINDINGS, resetGameSettings, updateGameSettings } from "../game/gameSettings";
import { deduplicateToast } from "../hooks/useGameHubSession";
import {
  BOSS_DISENGAGE_RADIUS_METERS,
  BOSS_NEAR_RADIUS_METERS,
  selectVisibleBoss,
} from "../components/hud/BossFrame";
import type { MonsterTickDto } from "../api/types";
import { UI_TEXT } from "../i18n/uiText";
import socialEconomySrc from "../components/SocialEconomyDrawer.tsx?raw";

describe("UI localization parity", () => {
  it("keeps identical non-empty keys across English and Vietnamese catalogs", () => {
    const enKeys = Object.keys(UI_TEXT.en).sort();
    const viKeys = Object.keys(UI_TEXT.vi).sort();
    expect(viKeys).toEqual(enKeys);
    for (const key of enKeys) {
      expect(UI_TEXT.en[key as keyof typeof UI_TEXT.en].trim().length).toBeGreaterThan(0);
      expect(UI_TEXT.vi[key as keyof typeof UI_TEXT.vi].trim().length).toBeGreaterThan(0);
    }
  });

  it("uses generic cancel label globally and dedicated cancelListing only for market listings", () => {
    expect(UI_TEXT.en.cancel).toBe("Cancel");
    expect(UI_TEXT.vi.cancel).toBe("Hủy");
    expect(UI_TEXT.en.cancelListing).toBe("Cancel Listing");
    expect(UI_TEXT.vi.cancelListing).toBe("Hủy bán");
    expect(socialEconomySrc).toContain('t(lang, "cancelListing")');
    expect(socialEconomySrc).not.toContain('t(lang, "cancel")');
  });

  it("localizes SocialEconomyDrawer aria labels and defines new UI copy", () => {
    expect(socialEconomySrc).not.toMatch(/aria-label\s*=\s*"[A-Za-z][^"]*"/);
    const keys: Array<keyof typeof UI_TEXT.en> = ["filterByRarity", "filterBySlot", "currencyLabel", "listingPriceAmount", "authUsernameHint", "authPasswordHint", "forgePreview", "forgeCost", "forgeOwned", "forgeTarget", "forgeOutcome", "forgeInsufficient", "forgeMasteryRequired", "quickScan", "deltaDamage", "deltaArmor", "deltaLife", "deltaLevelReq", "loadingRetry"];
    for (const key of keys) {
      expect(UI_TEXT.en[key].trim()).not.toBe("");
      expect(UI_TEXT.vi[key].trim()).not.toBe("");
    }
  });
});

describe("displayNames and support tag compatibility", () => {
  it("resolves friendly localized names and formats internal IDs", () => {
    expect(getArchetypeLabel("ASHWALKER_MALE", "en")).toBe("Male Ashwalker");
    expect(getArchetypeLabel("ASHWALKER_FEMALE", "vi")).toContain("Tro Hành");
    expect(getSlotLabel("MainHand", "vi")).toBe("Vũ khí chính");
    expect(getRarityLabel("Unique", "vi")).toBe("Độc bản");
    expect(getAreaDisplayName("AR03")).toBe("Warlord's Keep");
    expect(getAreaDisplayName("AR04")).toBe("Hearthfall Sanctuary");
    expect(getAreaDisplayName("AR05")).toBe("The Glass March");
    expect(getAreaDisplayName("AR06")).toBe("Cinderwatch Bastion");
    expect(getAreaDisplayName("AR09")).toBe("Ashglass Caldera");
    expect(getAreaDisplayName("AR10")).toBe("Stillmere");
    expect(getAreaDisplayName("AR14")).toBe("The Sundered Mile");
    expect(formatReadableId("LORE_HEARTHFALL_FOUNDING")).toBe("Hearthfall Founding");
  });

  it("validates support gem required and excluded tags against skills", () => {
    const spell = { tags: ["Spell", "Fire", "Projectile"] };
    const melee = { tags: ["Attack", "Melee"] };
    const projLens = { requiredTags: ["Projectile"], excludedTags: ["Melee"] };

    expect(isSupportCompatibleWithSkill(spell, projLens).compatible).toBe(true);
    expect(isSupportCompatibleWithSkill(melee, projLens).compatible).toBe(false);
    expect(isSupportCompatibleWithSkill(undefined, projLens).compatible).toBe(false);
  });
});

describe("8-slot gameSettings keybindings and RMB slot validation", () => {
  it("defines 8 skill slots plus town portal and clamps RMB slot to 1..8", () => {
    for (let i = 1; i <= 8; i++) {
      expect(DEFAULT_KEYBINDINGS[`skill${i}` as keyof typeof DEFAULT_KEYBINDINGS]).toBe(String(i));
    }
    expect(DEFAULT_KEYBINDINGS.townPortal).toBe("t");
    expect(DEFAULT_KEYBINDINGS.passives).toBe("p");
    expect(DEFAULT_KEYBINDINGS.skills).toBe("k");
    expect(DEFAULT_KEYBINDINGS.quests).toBe("l");

    resetGameSettings();
    const valid = updateGameSettings({ rmbSkillSlot: 7 });
    expect(valid.rmbSkillSlot).toBe(7);

    const invalid = updateGameSettings({ rmbSkillSlot: 99 as unknown as 1 });
    expect(invalid.rmbSkillSlot).toBe(1);
    resetGameSettings();
  });
});

describe("trade vs crafting currency filters", () => {
  it("includes Flame Crystal and Sovereign Core for trading but keeps crafting orbs strict", () => {
    const tradeIds = CANONICAL_TRADE_CURRENCIES.map((c) => c.canonicalId);
    const craftIds = CANONICAL_CRAFTING_CURRENCIES.map((c) => c.canonicalId);

    expect(tradeIds).toContain("CUR_FLAME_CRYSTAL");
    expect(tradeIds).toContain("CUR_SOVEREIGN_CORE");
    expect(craftIds).not.toContain("CUR_FLAME_CRYSTAL");
    expect(craftIds).not.toContain("CUR_SOVEREIGN_CORE");

    expect(isCraftingCurrency("CUR_SUNDERING_EMBER")).toBe(true);
    expect(isCraftingCurrency("CUR_FLAME_DUST")).toBe(false);
    expect(isCraftingCurrency("CUR_FLAME_CRYSTAL")).toBe(false);
  });
});

describe("toast deduplication", () => {
  it("suppresses empty and unchanged repeated status messages", () => {
    expect(deduplicateToast("Opened stash.", "Opened stash.")).toBeNull();
    expect(deduplicateToast("Opened stash.", "   ")).toBeNull();
    expect(deduplicateToast("Opened stash.", undefined)).toBeNull();
    expect(deduplicateToast("Opened stash.", "Level up!")).toBe("Level up!");
  });
});

describe("Package A Crucible, Spire, Codex & G1/G2 i18n keys", () => {
  it("defines non-empty en and vi translations for all new Package A features", () => {
    const requiredKeys: Array<keyof typeof UI_TEXT.en> = [
      "crucibleTitle",
      "materialMastery",
      "experimentBasin",
      "blueprintsLabel",
      "craftAction",
      "endlessSpire",
      "spireTab",
      "enterSpire",
      "nextFloor",
      "abandonSpire",
      "milestoneBoss",
      "spireSort",
      "codexTab",
      "bestiaryTab",
      "loreCodexTab",
      "bossVulnerable",
      "bossEnraged",
    ];
    for (const k of requiredKeys) {
      expect(UI_TEXT.en[k].trim().length).toBeGreaterThan(0);
      expect(UI_TEXT.vi[k].trim().length).toBeGreaterThan(0);
    }
  });
});

describe("BossFrame proximity focus", () => {
  const makeBoss = (overrides: Partial<MonsterTickDto> = {}): MonsterTickDto => ({
    id: "boss-1",
    templateId: "B01",
    name: "Ash Sovereign",
    kind: "Boss",
    level: 10,
    position: { x: 40, y: 0 },
    health: 1000,
    maxHealth: 1000,
    isImmuneToDamage: false,
    dotCount: 0,
    bossPhase: 1,
    aiState: "Idle",
    ...overrides,
  });

  it("hides idle boss when player is far away at map entrance", () => {
    const boss = makeBoss({ position: { x: 40, y: 0 } });
    expect(selectVisibleBoss([boss], { x: 0, y: 0 })).toBeNull();
  });

  it("shows boss when player enters near radius", () => {
    const boss = makeBoss({ position: { x: BOSS_NEAR_RADIUS_METERS, y: 0 } });
    expect(selectVisibleBoss([boss], { x: 0, y: 0 })?.id).toBe("boss-1");
  });

  it("keeps hysteresis while kiting between near and disengage radius, then hides beyond disengage", () => {
    const boss = makeBoss({ position: { x: BOSS_DISENGAGE_RADIUS_METERS - 2, y: 0 } });
    expect(selectVisibleBoss([boss], { x: 0, y: 0 }, "boss-1")?.id).toBe("boss-1");
    const farBoss = makeBoss({ position: { x: BOSS_DISENGAGE_RADIUS_METERS + 2, y: 0 } });
    expect(selectVisibleBoss([farBoss], { x: 0, y: 0 }, "boss-1")).toBeNull();
  });

  it("shows engaged or damaged boss within disengage radius and hides dead boss", () => {
    const engaged = makeBoss({ position: { x: BOSS_DISENGAGE_RADIUS_METERS - 1, y: 0 }, aiState: "Chasing" });
    expect(selectVisibleBoss([engaged], { x: 0, y: 0 })?.id).toBe("boss-1");

    const damaged = makeBoss({ position: { x: BOSS_DISENGAGE_RADIUS_METERS - 1, y: 0 }, health: 800 });
    expect(selectVisibleBoss([damaged], { x: 0, y: 0 })?.id).toBe("boss-1");

    const dead = makeBoss({ position: { x: 2, y: 0 }, health: 0 });
    expect(selectVisibleBoss([dead], { x: 0, y: 0 })).toBeNull();
  });
});

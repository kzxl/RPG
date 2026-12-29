import { renderToStaticMarkup } from "react-dom/server";
import { afterEach, describe, expect, it } from "vitest";
import type { InventoryAndBuildSnapshot } from "../api/types";
import { SocialEconomyDrawer } from "../components/SocialEconomyDrawer";
import gameViewSrc from "../components/GameView.tsx?raw";
import { mapNavigateScreenToDrawer } from "../hooks/useGameHubSession";
import { clearServerLocaleCache, hydrateServerLocale } from "../i18n/uiText";

function makeBuild(): InventoryAndBuildSnapshot {
  return {
    characterId: "char-1",
    characterName: "Ashwalker",
    archetype: "ASHWALKER_MALE",
    level: 5,
    unspentAttributePoints: 0,
    unspentPassivePoints: 0,
    totalPassivePointsEarned: 0,
    equipment: {},
    bagItems: [],
    overflowItems: [],
    currencyStash: { CUR_FLAME_CRYSTAL: 5 },
    componentStash: {},
    skillBar: [],
    unlockedSkillIds: [],
    unlockedSupportIds: [],
    allocatedPassiveIds: [],
    fishboneNodeRanks: {},
    derivedStats: {
      maxHealth: 100,
      maxMana: 80,
      maxEnergyShield: 0,
      armour: 10,
      evasion: 10,
      accuracy: 90,
      critChance: 5,
      critMultiplier: 150,
      blockChance: 0,
      strength: 10,
      dexterity: 10,
      intelligence: 10,
      resistances: {},
    },
    unlockedWaypointIds: ["AR04"],
    clearedAreaIds: [],
    completedActIds: [],
    currentAreaId: "AR04",
    currentEndgameTier: 1,
    highestTierUnlocked: 1,
    lastStatusToast: "Ready",
  };
}

describe("Shared chest and market navigation tab selection", () => {
  afterEach(() => {
    clearServerLocaleCache();
  });

  it("routes Stash to stash tab and Market to market tab with Vietnamese copy", () => {
    hydrateServerLocale("vi", {
      "loc.cur.cur_flame_crystal.name": "Tinh Thể Lửa",
      "loc.cur.cur_sovereign_core.name": "Đế Hỏa Tâm",
    });

    expect(mapNavigateScreenToDrawer("Stash")).toBe("stash");
    expect(mapNavigateScreenToDrawer("Market")).toBe("market");

    const stashHtml = renderToStaticMarkup(
      <SocialEconomyDrawer
        instanceId="inst-1"
        myUserId="user-1"
        build={makeBuild()}
        initialTab="stash"
        lang="vi"
        onBuildUpdated={() => {}}
        onClose={() => {}}
      />
    );
    expect(stashHtml).toMatch(/role="tab" aria-selected="true"[^>]*>[^<]*<svg[\s\S]*?<\/svg> Kho chung<\/button>/);
    expect(stashHtml).toMatch(/role="tab" aria-selected="false"[^>]*>[^<]*<svg[\s\S]*?<\/svg> Bảng xếp hạng<\/button>/);
    expect(stashHtml).toContain("Kho chung (0)");
    expect(stashHtml).toContain("Kho chung đang trống.");
    expect(stashHtml).not.toContain("Rương chung");

    const marketHtml = renderToStaticMarkup(
      <SocialEconomyDrawer
        instanceId="inst-1"
        myUserId="user-1"
        build={makeBuild()}
        initialTab="market"
        lang="vi"
        onBuildUpdated={() => {}}
        onClose={() => {}}
      />
    );
    expect(marketHtml).toMatch(/role="tab" aria-selected="true"[^>]*>[^<]*<svg[\s\S]*?<\/svg> Chợ người chơi<\/button>/);
    expect(marketHtml).toMatch(/role="tab" aria-selected="false"[^>]*>[^<]*<svg[\s\S]*?<\/svg> Kho chung<\/button>/);
    expect(marketHtml).toContain("Quy đổi Tinh Thể Lửa: 1.00 Tinh Thể Lửa");
    expect(marketHtml).not.toContain("Flame Crystal");
    expect(marketHtml).not.toContain(" FC");

    expect(gameViewSrc).toContain('if (screen === "stash")');
    expect(gameViewSrc).toContain('setEconomyTab("stash")');
    expect(gameViewSrc).toContain('if (screen === "market")');
    expect(gameViewSrc).toContain('setEconomyTab("market")');
    expect(gameViewSrc).toContain('setEconomyTab(screen === "Stash" ? "stash" : "market")');
    expect(gameViewSrc).toContain("initialTab={economyTab}");
    expect(gameViewSrc).toContain("onTabChange={setEconomyTab}");

    const tradeHtml = renderToStaticMarkup(
      <SocialEconomyDrawer
        instanceId="inst-1"
        myUserId="user-1"
        build={makeBuild()}
        initialTab="trade"
        lang="vi"
        onBuildUpdated={() => {}}
        onClose={() => {}}
      />
    );
    expect(tradeHtml).toContain("Giao thương Thương Trấn");
    expect(tradeHtml).toContain("Bảng Ủy Thác (Ký Quỹ)");
    expect((tradeHtml.match(/class="panel market-list-box"/g) ?? []).length).toBe(2);
    expect(tradeHtml).not.toContain('class="node-card"');
  });
});

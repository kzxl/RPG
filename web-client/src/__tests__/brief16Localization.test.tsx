import ts from "typescript";
import { afterEach, beforeAll, beforeEach, describe, expect, it } from "vitest";
import { renderToStaticMarkup } from "react-dom/server";
import { ApiError } from "../api/client";
import type {
  CatalogResponse,
  FloatingNumberDto,
  InventoryAndBuildSnapshot,
  MapInteractiveDto,
  NpcDto,
  TooltipLineDto,
} from "../api/types";
import { BestiaryCodexPanel } from "../components/BestiaryCodexPanel";
import { ItemTooltipCard } from "../components/hud/ItemTooltipCard";
import { TownNpcBar } from "../components/hud/TownNpcBar";
import { NpcDialogueModal } from "../components/NpcDialogueModal";
import { FishboneTreeGraph } from "../components/SkillTreeGraph";
import { WorldAtlasGraph } from "../components/WorldAtlasGraph";
import { getCurrencyDescription, getCurrencyDisplayName } from "../game/currencyDisplay";
import { getBranchBannerTitle } from "../game/passiveTree/passiveTreeLayout";
import {
  clearCanvasDisplayNameCaches,
  getCachedFloatingNumberText,
  getCachedInteractiveLabel,
  getCachedNpcCanvasLabel,
  getComponentDescription,
  getPassiveNodeDescription,
  getPassiveNodeName,
  getQuestStatusLabel,
} from "../game/displayNames";
import {
  clearServerLocaleCache,
  formatApiError,
  formatStatusToast,
  hydrateServerLocale,
  t,
  tServer,
} from "../i18n/uiText";

interface NodeFsLike {
  readdirSync: (path: URL) => string[];
  readFileSync: (path: URL, encoding: "utf8") => string;
  statSync: (path: URL) => { isDirectory: () => boolean };
}

let nodeFs: NodeFsLike;
let EN_LOCALE: Record<string, string> = {};
let VI_LOCALE: Record<string, string> = {};

function collectTsxFiles(dir: URL, prefix = ""): Array<{ rel: string; url: URL }> {
  return nodeFs.readdirSync(dir).flatMap((entry) => {
    const child = new URL(entry, dir);
    const rel = `${prefix}${entry}`;
    if (nodeFs.statSync(child).isDirectory()) {
      return collectTsxFiles(new URL(`${entry}/`, dir), `${rel}/`);
    }
    return entry.endsWith(".tsx") ? [{ rel, url: child }] : [];
  });
}

function stripHtml(html: string): string {
  return html
    .replace(/<[^>]+>/g, " ")
    .replace(/&amp;/g, "&")
    .replace(/&lt;/g, "<")
    .replace(/&gt;/g, ">")
    .replace(/&quot;/g, "\"")
    .replace(/&#x27;/g, "'");
}

const RAW_ID_RE = /\b(?:MAT_[A-Z0-9_]+|SKL\d{3}|MON\d{3}|ITM\d{3}|CMP\d{3}|CUR_[A-Z0-9_]+|BP_CMP\d{3}|LRE\d{3}|PNS\d{3}|FB_SKL\d{3}_[A-Z0-9]+|B0[1-6])\b|\(AR\d{2}\)/;

describe("Brief 16: complete Vietnamese localization & guards", () => {
  beforeAll(async () => {
    const fsSpec = "node:fs";
    nodeFs = (await import(/* @vite-ignore */ fsSpec)) as NodeFsLike;
    EN_LOCALE = JSON.parse(nodeFs.readFileSync(new URL("../../../data/locales/en.json", import.meta.url), "utf8"));
    VI_LOCALE = JSON.parse(nodeFs.readFileSync(new URL("../../../data/locales/vi.json", import.meta.url), "utf8"));
  });

  beforeEach(() => {
    clearServerLocaleCache();
    clearCanvasDisplayNameCaches();
    hydrateServerLocale("en", EN_LOCALE);
    hydrateServerLocale("vi", VI_LOCALE);
  });

  afterEach(() => {
    clearServerLocaleCache();
    clearCanvasDisplayNameCaches();
  });

  it("Guard: no new hard-coded English JSX text or player-facing attributes outside admin/perf", () => {
    const componentsDir = new URL("../components/", import.meta.url);
    const files = collectTsxFiles(componentsDir).filter(({ rel }) => {
      if (rel === "AdminConsoleScreen.tsx") return false;
      if (rel.startsWith("admin/")) return false;
      if (rel === "hud/PerfOverlay.tsx") return false;
      return true;
    });

    const allowTokens = new Set([
      "Ashwalker",
      "Online",
      "Lv",
      "HP",
      "MP",
      "ES",
      "XP",
      "DPS",
      "DMG",
      "FPS",
      "STR",
      "DEX",
      "INT",
      "EN",
      "VI",
      "OK",
      "mod",
    ]);
    const watchedAttrs = new Set(["aria-label", "placeholder", "title"]);
    const wordRe = /[A-Za-z]{2,}/g;
    const violations: string[] = [];

    for (const { rel, url } of files) {
      const content = nodeFs.readFileSync(url, "utf8");
      const sf = ts.createSourceFile(rel, content, ts.ScriptTarget.Latest, true, ts.ScriptKind.TSX);

      const visit = (node: ts.Node) => {
        if (ts.isJsxText(node)) {
          const text = node.getText(sf).trim();
          if (text) {
            const words = text.match(wordRe)?.filter((w) => !allowTokens.has(w)) ?? [];
            if (words.length > 0) {
              violations.push(`${rel}: JSX text "${text}"`);
            }
          }
        } else if (ts.isJsxAttribute(node)) {
          const attrName = node.name.getText(sf);
          if (watchedAttrs.has(attrName) && node.initializer && ts.isStringLiteral(node.initializer)) {
            const text = node.initializer.text.trim();
            const words = text.match(wordRe)?.filter((w) => !allowTokens.has(w)) ?? [];
            if (words.length > 0) {
              violations.push(`${rel}: ${attrName}="${text}"`);
            }
          }
        }
        ts.forEachChild(node, visit);
      };
      visit(sf);
    }

    expect(violations).toEqual([]);
  });

  it("ItemTooltipCard localizes structured lines, compare lines, gem socket (no SKL IDs), and falls back cleanly for legacy lines", () => {
    const affixLines: TooltipLineDto[] = [
      {
        text: "Damage: 24–38  ·  APS: 1.40  ·  Crit: 6.5%",
        colorHex: "#d6d1c7",
        modeLabel: "Base",
        section: "Base",
        messageKey: "tip.base.weapon",
        messageArgs: [{ value: "24" }, { value: "38" }, { value: "1.40" }, { value: "6.5" }],
      },
      {
        text: "Armour: 120  ·  Evasion: 45",
        colorHex: "#d6d1c7",
        modeLabel: "Base",
        section: "Base",
        messageKey: "tip.base.defense",
        messageArgs: [
          {
            value: "",
            items: [
              {
                messageKey: "tip.base.stat_pair",
                args: [
                  { value: "Armour", key: "loc.stat.armour" },
                  { value: "120" },
                ],
              },
              {
                messageKey: "tip.base.stat_pair",
                args: [
                  { value: "Evasion", key: "loc.stat.evasion" },
                  { value: "45" },
                ],
              },
            ],
          },
        ],
      },
      {
        text: "18% increased Critical Strike Chance",
        colorHex: "#5994ff",
        modeLabel: "PercentIncrease",
        section: "Explicit",
        messageKey: "tip.mod.increased",
        messageArgs: [
          { value: "18" },
          { value: "Critical Strike Chance", key: "loc.stat.crit_chance" },
        ],
      },
      {
        text: "[Gem Socket: Mutates Core Skills (SKL001/004/006)]",
        colorHex: "#e8c36a",
        modeLabel: "Component",
        section: "Component",
        messageKey: "tip.comp.gem_socket",
      },
      {
        text: "Legacy Saved Line +10 Strength",
        colorHex: "#5994ff",
        modeLabel: "Flat",
        section: "Explicit",
      },
    ];

    const compareLines: TooltipLineDto[] = [
      {
        text: "Weapon DPS: +12.5",
        colorHex: "#57d18c",
        modeLabel: "Compare",
        section: "Compare",
        messageKey: "tip.compare.weapon_dps",
        messageArgs: [{ value: "+12.5" }],
      },
    ];

    const item = {
      displayName: "Fang Dagger",
      baseItemId: "BASE004",
      rarity: "Rare",
      slot: "MainHand",
      itemClass: "Dagger",
      itemLevel: 18,
      requiredLevel: 12,
      affixLines,
      compareLines,
      nameParts: { baseNameKey: "loc.base.base004.name" },
    };

    const textVi = stripHtml(renderToStaticMarkup(<ItemTooltipCard item={item} lang="vi" playerLevel={20} />));
    expect(textVi).toContain("Sát thương: 24–38  ·  Tốc đánh: 1.40  ·  Chí mạng: 6.5%");
    expect(textVi).toContain("Giáp: 120  ·  Né tránh: 45");
    expect(textVi).toContain("Tăng 18% Tỷ lệ chí mạng");
    expect(textVi).toContain("[Ổ Ngọc: Biến đổi Kỹ năng Cốt lõi]");
    expect(textVi).toContain("Legacy Saved Line +10 Strength"); // old listing fallback
    expect(textVi).toContain("DPS Vũ khí: +12.5");
    expect(textVi).not.toMatch(RAW_ID_RE);

    const textEn = stripHtml(renderToStaticMarkup(<ItemTooltipCard item={item} lang="en" playerLevel={20} />));
    expect(textEn).toContain("Damage: 24–38  ·  APS: 1.40  ·  Crit: 6.5%");
    expect(textEn).toContain("Armour: 120  ·  Evasion: 45");
    expect(textEn).toContain("[Gem Socket: Mutates Core Skills]");
    expect(textEn).not.toMatch(RAW_ID_RE);
  });

  it("NPC modal, TownNpcBar, and canvas NPC labels localize rank/title/faction/lines while preserving personal names", () => {
    const npc: NpcDto = {
      id: "NPC_CORVIN",
      name: "High Cantor Corvin",
      nameKey: "loc.npc.npc_corvin.name",
      title: "Keeper of the Hearth",
      titleKey: "loc.npc.npc_corvin.title",
      faction: "Hearthfall",
      factionKey: "loc.faction.hearthfall.name",
      areaId: "AR04",
      worldX: 5,
      worldY: 5,
      role: "Lore",
      quickActionScreen: "Lore",
      spriteId: "NPC_CORVIN",
      lines: [
        {
          id: "L1",
          voiceCode: "V1",
          text: "English fallback line",
          textKey: "loc.npc.npc_corvin.line.l1",
        },
      ],
    };

    const modalVi = stripHtml(renderToStaticMarkup(<NpcDialogueModal npc={npc} lang="vi" onClose={() => {}} />));
    expect(modalVi).toContain(VI_LOCALE["loc.npc.npc_corvin.name"]);
    expect(modalVi).toContain("Corvin");
    expect(modalVi).toContain(VI_LOCALE["loc.npc.npc_corvin.title"]);
    expect(modalVi).not.toContain("High Cantor");

    const barVi = renderToStaticMarkup(
      <TownNpcBar areaId="AR04" isTown npcs={[npc]} lang="vi" onSelectNpc={() => {}} />
    );
    expect(barVi).toContain("Corvin");
    expect(barVi).toContain(VI_LOCALE["loc.npc.npc_corvin.name"]);

    const canvasVi = getCachedNpcCanvasLabel(npc, "vi");
    expect(canvasVi).toContain(VI_LOCALE["loc.npc.npc_corvin.name"]);
    expect(canvasVi).toContain("Nhật ký & Nhiệm vụ");
    expect(canvasVi).not.toContain("[Lore]");
  });

  it("BestiaryCodexPanel localizes monster kinds, intel, lore filters, locked hints (no raw IDs), acts, and achievements", () => {
    const catalog: CatalogResponse = {
      schemaVersion: "1",
      contentVersion: "1",
      skills: [],
      supports: [],
      passiveNodes: [],
      fishboneNodes: [],
      maps: [{ id: "AR04", name: "Hearthfall Sanctuary", nameKey: "loc.map.ar04.name", kind: "Town", recommendedLevel: 1, tileset: "sanctuary", bossId: null, isHub: true }],
      components: [],
      currencies: [],
      monsters: [{ id: "MON001", name: "Hollow Thrall", nameKey: "loc.mon.mon001.name", kind: "Trash", maxHealth: 100, baseDamage: 10, resistances: {} }],
      loreEntries: [
        {
          id: "LRE001",
          kind: "Area",
          name: "Hearthfall Entry",
          nameKey: "loc.lore.lre001.name",
          bodyKey: "loc.lore.lre001.body",
          introKey: "loc.lore.lre001.intro",
          unlockEvent: "enter_area",
          unlockRefId: "AR04",
          hidden: false,
        },
      ],
      achievements: [
        {
          id: "ACH001",
          name: "First Spark",
          nameKey: "loc.ach.ach001.name",
          description: "Desc",
          descriptionKey: "loc.ach.ach001.desc",
          category: "Campaign",
          hidden: false,
          rewardText: "Reward",
          rewardTextKey: "loc.ach.ach001.reward",
        },
      ],
      acts: [
        {
          id: "ACT01",
          order: 1,
          title: "Act I",
          titleKey: "loc.act.act01.title",
          flavor: "Flavor",
          flavorKey: "loc.act.act01.flavor",
          areaIds: ["AR01", "AR04"],
        },
      ],
    };

    const build: InventoryAndBuildSnapshot = {
      characterId: "c1",
      characterName: "Hero",
      archetype: "ASHWALKER_MALE",
      level: 5,
      unspentAttributePoints: 0,
      unspentPassivePoints: 0,
      totalPassivePointsEarned: 2,
      equipment: {},
      bagItems: [],
      overflowItems: [],
      currencyStash: {},
      componentStash: {},
      skillBar: [],
      unlockedSkillIds: [],
      unlockedSupportIds: [],
      allocatedPassiveIds: [],
      fishboneNodeRanks: {},
      derivedStats: {
        maxHealth: 100,
        maxMana: 50,
        maxEnergyShield: 0,
        strength: 10,
        dexterity: 10,
        intelligence: 10,
        accuracy: 100,
        evasion: 10,
        armour: 10,
        critChance: 5,
        critMultiplier: 1.5,
        blockChance: 0,
        resistances: {},
      },
      unlockedWaypointIds: ["AR04"],
      clearedAreaIds: [],
      completedActIds: [],
      currentAreaId: "AR04",
      currentEndgameTier: 1,
      highestTierUnlocked: 1,
      lastStatusToast: "Ready",
      bestiaryEntries: [{ monsterId: "MON001", killCount: 50, intelLevel: "Mastered", weaknessIntelUnlocked: true, tacticalIntelUnlocked: true }],
      unlockedLoreIds: [],
      unlockedAchievementIds: [],
    };

    const textVi = stripHtml(renderToStaticMarkup(<BestiaryCodexPanel lang="vi" build={build} catalog={catalog} />));
    expect(textVi).toContain("Thông Thạo");
    expect(textVi).toContain("Quái thường");
    expect(textVi).not.toContain("+5% inc / +2% more");
    expect(textVi).not.toMatch(RAW_ID_RE);
  });

  it("Fishbone, Passives, Components, Currencies, and Quest Statuses localize cleanly in VI and EN", () => {
    expect(getQuestStatusLabel("Locked", "vi")).toBe("Đã khóa");
    expect(getQuestStatusLabel("Locked", "en")).toBe("Locked");

    const fbTextVi = stripHtml(
      renderToStaticMarkup(
        <FishboneTreeGraph
          lang="vi"
          ranks={{}}
          busy={false}
          onRankUp={() => {}}
          onRefund={() => {}}
          nodes={[
            {
              id: "FB_SKL001_M1",
              coreSkillId: "SKL001",
              name: "Kindled Core",
              nameKey: "loc.fb.fb_skl001_m1.name",
              description: "EN desc",
              descriptionKey: "loc.fb.fb_skl001_m1.desc",
              lane: "CenterTrunk",
              columnIndex: 0,
              parentNodeId: "",
              exclusiveWithNodeId: "",
              maxRank: 3,
            },
          ]}
        />
      )
    );
    expect(fbTextVi).toContain(VI_LOCALE["loc.fb.fb_skl001_m1.name"]);
    expect(fbTextVi).toContain(VI_LOCALE["loc.fb.fb_skl001_m1.desc"]);

    expect(getPassiveNodeName({ id: "PNS001", name: "Fallback" }, "vi")).toBe(VI_LOCALE["loc.passive.pns001.name"]);
    expect(getPassiveNodeDescription({ id: "PNS001", description: "Fallback" }, "vi")).toBe(VI_LOCALE["loc.passive.pns001.desc"]);

    expect(getComponentDescription("CMP001", null, "vi")).toBe(VI_LOCALE["loc.cmp.cmp001.desc"]);
    expect(getCurrencyDisplayName("CUR_SUNDERING_EMBER", "vi")).toBe(VI_LOCALE["loc.cur.cur_sundering_ember.name"]);
    expect(getCurrencyDescription("CUR_SUNDERING_EMBER", "vi")).toBe(VI_LOCALE["loc.cur.cur_sundering_ember.desc"]);
  });

  it("formatApiError, formatStatusToast (recursive items), and canvas helpers localize errors, loot materials, interactives, and combat words", () => {
    clearServerLocaleCache();
    expect(formatApiError("vi", new ApiError("Invalid credentials.", 401, "err.auth.invalid_credentials"))).toBe(
      "Thông tin đăng nhập không chính xác."
    );
    expect(formatApiError("vi", new ApiError("Too many requests", 429))).toBe(
      "Bạn thao tác quá nhanh. Vui lòng đợi giây lát rồi thử lại."
    );
    expect(formatApiError("vi", new ApiError("Maintenance", 503))).toBe(
      "Máy chủ hiện đang đóng để bảo trì."
    );
    expect(formatApiError("vi", new Error("Chat rate limit exceeded."))).toBe(
      "Bạn gửi tin nhắn quá nhanh. Vui lòng đợi giây lát."
    );

    hydrateServerLocale("en", EN_LOCALE);
    hydrateServerLocale("vi", VI_LOCALE);

    const lootVi = formatStatusToast(
      "vi",
      {
        messageKey: "toast.loot.granted",
        args: [
          {
            value: "+1 Fallglass Dust",
            items: [
              {
                messageKey: "toast.loot.grant_entry",
                args: [
                  { value: "1" },
                  { value: "Fallglass Dust", key: "loc.mat.mat_fallglassdust.name" },
                ],
              },
            ],
          },
        ],
      },
      "Loot: +1 Fallglass Dust"
    );
    expect(lootVi).toBe(`Chiến lợi phẩm: +1 ${VI_LOCALE["loc.mat.mat_fallglassdust.name"]}`);
    expect(lootVi).not.toContain("MAT_");

    const shrine: MapInteractiveDto = {
      id: "SHRINE_1",
      kind: "DevotionShrine",
      position: { x: 1, y: 1 },
      displayName: "Corrupted Devotion Shrine [Click]",
      displayNameKey: "loc.world.devotion_shrine",
      isActivated: false,
      isCorruptedShrine: true,
      guardingWaveSpawned: false,
    };
    expect(getCachedInteractiveLabel(shrine, "vi")).toBe(VI_LOCALE["loc.world.devotion_shrine"]);

    const critFloat: FloatingNumberDto = {
      text: "CRIT 304!",
      position: { x: 0, y: 0 },
      isCritical: true,
      isDot: false,
      isImmune: false,
      remainingSeconds: 0.5,
      totalSeconds: 0.8,
      messageKey: "float.crit_dmg",
      args: [{ value: "304" }],
    };
    expect(getCachedFloatingNumberText(critFloat, "vi")).toBe("CHÍ MẠNG 304!");

    const dustFloat: FloatingNumberDto = {
      text: "+9 Dust",
      position: { x: 0, y: 0 },
      isCritical: false,
      isDot: false,
      isImmune: false,
      remainingSeconds: 0.5,
      totalSeconds: 0.8,
      messageKey: "float.flame_dust",
      args: [{ value: "9" }],
    };
    expect(getCachedFloatingNumberText(dustFloat, "vi")).toBe("+9 Bụi Lửa");
    expect(tServer("vi", "loc.dmg.acid")).toBe("Axit");
    expect(tServer("vi", "loc.skill.skl008.name")).toBe(VI_LOCALE["loc.skill.skl008.name"]);
    expect(tServer("vi", "tip.mod.more")).toBe("Khuếch đại {0}% {1}");
    expect(tServer("vi", "tip.mod.less")).toBe("Triệt giảm {0}% {1}");
  });

  it("ToastStack lives inside hud-top-center-stack and does not overlap bottom skill hover tooltip", () => {
    const css = nodeFs.readFileSync(new URL("../styles/hud/hud-widgets.css", import.meta.url), "utf8");
    expect(css).toContain(".hud-top-center-stack > .toast-stack");
    expect(css).toMatch(/\.hud-top-center-stack\s*>\s*\.toast-stack\s*\{[^}]*position:\s*static/s);
    const gameView = nodeFs.readFileSync(new URL("../components/GameView.tsx", import.meta.url), "utf8");
    expect(gameView).toMatch(/<div className="hud-top-center-stack">[\s\S]*?<ToastStack[\s\S]*?<\/div>/);
  });

  it("Brief 18: passive banners, EHP/More/Less wording, and all 16 VI map nodes fit without ellipsis truncation", () => {
    expect(getBranchBannerTitle("Attributes", "ASCENDANT MIGHT", "vi")).toBe("UY LỰC PHI THĂNG");
    expect(getBranchBannerTitle("Combat", "CRIMSON REAVER", "vi")).toBe("HUYẾT SÁT CUỒNG ĐỒ");
    expect(getBranchBannerTitle("DoT", "ELDRITCH PLAGUE", "vi")).toBe("TÀ DỊCH VIỄN CỔ");
    expect(getBranchBannerTitle("Utility", "BASTION OF IRON", "vi")).toBe("THIẾT LŨY BẤT DIỆT");

    expect(t("vi", "vitalEhp")).toBe("Sức trụ");
    expect(t("vi", "ehpShort")).toBe("Sức trụ");
    expect(t("vi", "statElementEhpLabel")).toBe("Sức trụ theo hệ");
    expect(t("vi", "intelBonusMastered")).toContain("Khuếch đại");

    const allMaps = Array.from({ length: 16 }, (_, idx) => {
      const id = `AR${String(idx + 1).padStart(2, "0")}`;
      return {
        id,
        name: id,
        nameKey: `loc.map.${id.toLowerCase()}.name`,
        kind: idx + 1 >= 9 && idx + 1 <= 14 ? "EndgameMap" : "Campaign",
        recommendedLevel: idx + 1,
        tileset: "fields",
        bossId: null,
        isHub: id === "AR04" || id === "AR15" || id === "AR16",
      };
    });

    const atlasHtml = renderToStaticMarkup(
      <WorldAtlasGraph
        maps={allMaps}
        selectedAreaId="AR04"
        currentAreaId="AR04"
        unlockedWaypointIds={allMaps.map((m) => m.id)}
        clearedAreaIds={[]}
        playerLevel={20}
        areaPopulation={{}}
        partyMembers={[]}
        filter="all"
        searchTerm=""
        lang="vi"
        onSelectArea={() => {}}
      />
    );
    expect(atlasHtml).not.toContain("…");
    for (const m of allMaps) {
      expect(atlasHtml).toContain(`aria-label="${VI_LOCALE[m.nameKey!]}`);
    }
  });
});

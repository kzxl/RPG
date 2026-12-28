import { renderToStaticMarkup } from "react-dom/server";
import { afterEach, beforeAll, describe, expect, it, vi } from "vitest";
import type {
  InventoryAndBuildSnapshot,
  MapTerrainSnapshot,
  MonsterTickDto,
  NpcDto,
  TooltipLineDto,
  WorldTickSnapshot,
} from "../api/types";
import { BossFrame } from "../components/hud/BossFrame";
import { HudTopBar } from "../components/hud/HudTopBar";
import { ItemTooltipCard } from "../components/hud/ItemTooltipCard";
import { TownNpcBar } from "../components/hud/TownNpcBar";
import { upsertToastItem } from "../components/GameView";
import { MapDrawer } from "../components/MapDrawer";
import { getImageUrlForAsset } from "../game/assetLoader";
import {
  getCurrencyIconId,
  hydrateCurrencyCatalog,
  resetCurrencyCatalogToDefaults,
} from "../game/currencyDisplay";
import {
  getAchievementCategoryLabel,
  getBiomeLabel,
  getBossChoreographyLabel,
  getDamageTypeLabel,
  getItemClassLabel,
  getLayoutLabel,
  getLoreKindLabel,
  getLoreUnlockHint,
  getMonsterKindLabel,
  getQuestStatusLabel,
  getRarityLabel,
  getResourceTypeLabel,
  getSkillTagLabel,
  getSlotLabel,
  isSupportCompatibleWithSkill,
} from "../game/displayNames";
import { DEFAULT_GAME_SETTINGS } from "../game/gameSettings";
import { createRenderState } from "../game/isoRenderer";
import { EMPTY_PERF_SNAPSHOT } from "../game/perfTelemetry";
import { ALL_BIOME_PROFILES } from "../game/render/biomeVisuals";
import { renderEntityLayer } from "../game/render/entityLayer";
import type { Palette } from "../game/render/terrainLayer";
import { deduplicateToast } from "../hooks/useGameHubSession";
import {
  clearServerLocaleCache,
  formatStatusToast,
  formatTrackedQuestObjective,
  hydrateServerLocale,
} from "../i18n/uiText";

interface NodeFsLike {
  readdirSync: (path: URL) => string[];
  readFileSync: (path: URL, encoding: "utf8") => string;
  existsSync: (path: URL) => boolean;
}

let nodeFs: NodeFsLike;
const REPO_ROOT_URL = new URL("../../../", import.meta.url);
const DATA_DIR_URL = new URL("data/", REPO_ROOT_URL);
const STYLES_DIR_URL = new URL("../styles/", import.meta.url);

function stripHtml(html: string): string {
  return html.replace(/<[^>]+>/g, " ").replace(/\s+/g, " ").trim();
}

function makeTerrain(overrides: Partial<MapTerrainSnapshot> = {}): MapTerrainSnapshot {
  return {
    areaId: "AR04",
    areaName: "Hearthfall Sanctuary",
    areaNameKey: "loc.map.ar04.name",
    tileset: "hub",
    areaSeed: 1,
    originX: 0,
    originY: 0,
    width: 10,
    height: 10,
    tilesBase64: "",
    activeCheckpoint: { x: 0, y: 0 },
    exitPortalPosition: null,
    nextExitAreaId: null,
    isExitUnlocked: false,
    effectiveMonsterLevel: 1,
    currentEndgameTier: 1,
    highestTierUnlocked: 1,
    activeMapModifiers: [],
    questObjective: "Return to Reeve Odvar Stenn",
    questObjectiveKey: null,
    interactives: [],
    channelId: "ch-01",
    channelName: "Hearthfall 1",
    isPrivateInstance: false,
    isTown: true,
    ...overrides,
  };
}

function makeTick(overrides: Partial<WorldTickSnapshot> = {}): WorldTickSnapshot {
  return {
    channelId: "ch-01",
    channelName: "Hearthfall 1",
    isPrivateInstance: false,
    otherPlayers: [],
    instanceId: "inst-1",
    characterId: "char-1",
    serverTick: 10,
    elapsedSeconds: 1,
    areaId: "AR04",
    areaSeed: 1,
    isBossDoorLocked: false,
    isExitUnlocked: false,
    player: {
      id: "char-1",
      name: "Ashwalker",
      archetype: "ASHWALKER_MALE",
      position: { x: 0, y: 0 },
      moveTarget: null,
      health: 100,
      maxHealth: 100,
      mana: 80,
      maxMana: 80,
      energyShield: 0,
      maxEnergyShield: 0,
      energy: 0,
      maxEnergy: 0,
      level: 3,
      experienceTotal: 200,
      currentLevelFloorXp: 100,
      nextLevelXp: 400,
      isAlive: true,
      inCombat: false,
      isStunned: false,
      isFrozen: false,
      unspentAttributePoints: 0,
      unspentPassivePoints: 0,
      skillCooldowns: {},
      flaskCooldowns: {},
    },
    monsters: [],
    groundLoot: [],
    floatingNumbers: [],
    visualPings: [],
    exploredBase64: null,
    recentAudioVfx: [],
    lastStatusToast: "Ready",
    interactives: [],
    trackedQuest: null,
    ...overrides,
  };
}

function makeBuild(): InventoryAndBuildSnapshot {
  return {
    characterId: "char-1",
    characterName: "Ashwalker",
    archetype: "ASHWALKER_MALE",
    level: 3,
    unspentAttributePoints: 0,
    unspentPassivePoints: 0,
    totalPassivePointsEarned: 0,
    equipment: {},
    bagItems: [],
    overflowItems: [],
    currencyStash: { CUR_FLAME_DUST: 50 },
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

describe("Brief 17 fixes", () => {
  beforeAll(async () => {
    const fsSpec = "node:fs";
    nodeFs = (await import(/* @vite-ignore */ fsSpec)) as NodeFsLike;
  });

  afterEach(() => {
    clearServerLocaleCache();
    resetCurrencyCatalogToDefaults();
  });

  it("Item 1: HUD tracker uses only tick.trackedQuest and shows fresh explore text (not stale terrain quest) when tick.trackedQuest is null", () => {
    hydrateServerLocale("vi", {
      "loc.map.ar04.name": "Thánh Địa Hearthfall",
      "loc.npc.npc_odvar.name": "Trấn Thủ Odvar Stenn",
    });

    // Even if a legacy terrain payload still carries a stale questObjective & old trackedQuest field
    const staleTerrain = {
      ...makeTerrain({
        areaId: "AR04",
        areaName: "Hearthfall Sanctuary",
        areaNameKey: "loc.map.ar04.name",
        questObjective: "Quay lại gặp Trấn Thủ Odvar Stenn",
        questObjectiveKey: null,
      }),
      trackedQuest: {
        questId: "QST_OLD",
        title: "Old Finished Quest",
        status: "ReadyToTurnIn",
        turnInNpcName: "Reeve Odvar Stenn",
        turnInNpcNameKey: "loc.npc.npc_odvar.name",
        objectiveSummary: "Return to Reeve Odvar Stenn",
        isReadyToTurnIn: true,
      },
    } as MapTerrainSnapshot;

    const liveTick = makeTick({ trackedQuest: null });

    const objective = formatTrackedQuestObjective(liveTick.trackedQuest, staleTerrain, "vi");
    expect(objective).toContain("THÁM HIỂM: Thánh Địa Hearthfall");
    expect(objective).not.toContain("Trấn Thủ Odvar Stenn");
    expect(objective).not.toContain("Return to");

    const html = stripHtml(
      renderToStaticMarkup(
        <HudTopBar
          instanceId="inst-1"
          lang="vi"
          connected
          terrain={staleTerrain}
          tick={liveTick}
          build={makeBuild()}
          settings={DEFAULT_GAME_SETTINGS}
          party={null}
          pendingInvites={[]}
          pingMs={15}
          perf={EMPTY_PERF_SNAPSHOT}
          perfCanvasRef={{ current: null }}
          onCyclePerfMode={() => {}}
          minimapExpanded={false}
          minimapRef={{ current: null }}
          onOpenChannels={() => {}}
          onOpenAtlas={() => {}}
          onOpenQuests={() => {}}
          onToggleMinimapExpand={() => {}}
          onPartyChanged={() => {}}
          onInviteResolved={() => {}}
          onWarped={() => {}}
          onToast={() => {}}
        />
      )
    );
    expect(html).toContain("THÁM HIỂM: Thánh Địa Hearthfall");
    expect(html).not.toContain("Quay lại gặp Trấn Thủ Odvar Stenn");
    expect(html).not.toContain("Old Finished Quest");
  });

  it("Item 2: deduplicates REST + tick pair for structured toasts in either order, while showing two real identical events later", () => {
    hydrateServerLocale("vi", {
      "toast.npc.spoke": "Đã trò chuyện với {0}.",
      "loc.npc.npc_odvar.name": "Trấn Thủ Odvar Stenn",
      "toast.quest.completed_xp": "Hoàn thành nhiệm vụ: {0} (+{1} XP)",
      "loc.qst.qst_prologue.title": "Ngọn Lửa Đầu Tiên",
    });

    const spokeStructured = {
      messageKey: "toast.npc.spoke",
      args: [{ value: "Reeve Odvar Stenn", key: "loc.npc.npc_odvar.name" }],
    };

    // Case A: REST arrives with pre-formatted VI text; tick arrives with raw EN text + structured
    const formattedVi = formatStatusToast("vi", spokeStructured, "Spoke with Reeve Odvar Stenn.");
    const step1 = upsertToastItem([], { id: 1, message: formattedVi, structured: spokeStructured, tone: "info" }, "vi");
    expect(step1.next).toHaveLength(1);

    const step2 = upsertToastItem(
      step1.next,
      { id: 2, message: "Spoke with Reeve Odvar Stenn.", structured: spokeStructured, tone: "info" },
      "vi"
    );
    expect(step2.next).toHaveLength(1);
    expect(step2.replacedIds).toEqual([1]);

    // Case B: Tick arrives first (raw EN), REST arrives second (pre-formatted VI)
    const rev1 = upsertToastItem(
      [],
      { id: 10, message: "Spoke with Reeve Odvar Stenn.", structured: spokeStructured, tone: "info" },
      "vi"
    );
    const rev2 = upsertToastItem(
      rev1.next,
      { id: 11, message: formattedVi, structured: null, tone: "info" },
      "vi"
    );
    expect(rev2.next).toHaveLength(1);
    expect(rev2.replacedIds).toEqual([10]);

    // Sequence-based deduplication suppresses repeat ticks from the same action,
    // but allows a second real identical event later when sequence increments.
    expect(deduplicateToast("Spoke with Reeve Odvar Stenn.", "Spoke with Reeve Odvar Stenn.", 5, 5)).toBeNull();
    expect(deduplicateToast("Spoke with Reeve Odvar Stenn.", "Spoke with Reeve Odvar Stenn.", 5, 6)).toBe(
      "Spoke with Reeve Odvar Stenn."
    );
  });

  it("Items 4 & 5: TownNpcBar clears the mana orb at 1366x768 & 1920x1080 and HUD area title does not truncate", () => {
    const hudCore = nodeFs.readFileSync(new URL("hud/hud-core.css", STYLES_DIR_URL), "utf8");
    const hudFrames = nodeFs.readFileSync(new URL("hud/hud-frames.css", STYLES_DIR_URL), "utf8");
    const hudWidgets = nodeFs.readFileSync(new URL("hud/hud-widgets.css", STYLES_DIR_URL), "utf8");
    const tokens = nodeFs.readFileSync(new URL("tokens.css", STYLES_DIR_URL), "utf8");

    // Token + dynamic clearance for .area-npc-bar
    expect(tokens).toMatch(/--hud-half-width\s*:/);
    const areaNpcBar = hudWidgets.match(/\.area-npc-bar\s*\{([^}]*)\}/)?.[1] ?? "";
    expect(areaNpcBar).toMatch(/max-width:\s*min\(312px,\s*calc\(50vw\s*-\s*var\(--hud-half-width,\s*405px\)\s*-\s*32px\)\)/);

    // At 1366px width: half viewport = 683px, hudHalf = 401px, right margin = 12px =>
    // area-npc-bar max-width = 683 - 401 - 32 = 250px => left edge = 1366 - 12 - 250 = 1104px > mana orb right (1088px)
    const hudHalf = 401;
    const orbBezelRight1366 = 1366 / 2 + hudHalf + 4;
    const panelMaxW1366 = Math.min(312, 1366 / 2 - hudHalf - 32);
    const panelLeft1366 = 1366 - 12 - panelMaxW1366;
    expect(panelLeft1366).toBeGreaterThan(orbBezelRight1366);

    const orbBezelRight1920 = 1920 / 2 + hudHalf + 4;
    const panelMaxW1920 = Math.min(312, 1920 / 2 - hudHalf - 32);
    const panelLeft1920 = 1920 - 12 - panelMaxW1920;
    expect(panelLeft1920).toBeGreaterThan(orbBezelRight1920 + 200);

    // Header wraps so long Vietnamese title & buttons fit at 1366x768
    const townHeader = hudWidgets.match(/\.town-npc-header\s*\{([^}]*)\}/)?.[1] ?? "";
    expect(townHeader).toMatch(/flex-wrap:\s*wrap/);

    // 5 NPC buttons with ! / ? markers render cleanly
    const fiveNpcs: NpcDto[] = Array.from({ length: 5 }, (_, i) => ({
      id: `NPC_${i}`,
      name: `Npc ${i}`,
      title: "Guide",
      role: "HubGuide",
      faction: "Hearthfall",
      areaId: "AR04",
      worldX: i,
      worldY: 0,
      spriteId: "NPC_ODVAR",
      lines: [],
    }));
    const markers = { NPC_0: "TurnIn", NPC_1: "Available", NPC_2: "TurnIn", NPC_3: "Available", NPC_4: "Available" };
    hydrateServerLocale("vi", { "loc.map.ar04.name": "Thánh Địa Hearthfall" });
    const townHtml = renderToStaticMarkup(
      <TownNpcBar
        areaId="AR04"
        isTown
        npcs={fiveNpcs}
        npcQuestMarkers={markers}
        lang="vi"
        onSelectNpc={() => {}}
        onUseWellspring={() => {}}
        onOpenAtlas={() => {}}
      />
    );
    expect(townHtml).toContain("Thánh Địa Hearthfall");
    expect((townHtml.match(/town-quest-marker/g) ?? []).length).toBe(5);

    // Item 5: HUD left stack widened and .hud-area-name allows wrapping (no ellipsis truncation)
    const leftStack = hudCore.match(/\.hud-left-stack\s*\{([^}]*)\}/)?.[1] ?? "";
    const widthMatch = leftStack.match(/width:\s*(\d+)px/);
    expect(Number(widthMatch?.[1] ?? 0)).toBeGreaterThanOrEqual(300);
    const areaNameCss = hudFrames.match(/\.hud-area-name\s*\{([^}]*)\}/)?.[1] ?? "";
    expect(areaNameCss).not.toMatch(/text-overflow:\s*ellipsis/);
    expect(areaNameCss).not.toMatch(/white-space:\s*nowrap/);
  });

  it("Item 6: monster name plate and wind-up skill name are stacked without vertical overlap", () => {
    const prevImage = (globalThis as { Image?: unknown }).Image;
    class StubImage {
      src = "";
      decoding = "async";
      complete = false;
      naturalWidth = 0;
      naturalHeight = 0;
    }
    (globalThis as { Image?: unknown }).Image = StubImage;

    try {
      hydrateServerLocale("vi", {
        "loc.mon.mon001.name": "Xác Nô Vô Hồn",
        "loc.skill.skl_claw.name": "Vuốt Xác Nô",
      });

      const drawnTexts: Array<{ text: string; x: number; y: number }> = [];
      const ctx = {
        save: vi.fn(),
        restore: vi.fn(),
        translate: vi.fn(),
        scale: vi.fn(),
        rotate: vi.fn(),
        beginPath: vi.fn(),
        closePath: vi.fn(),
        moveTo: vi.fn(),
        lineTo: vi.fn(),
        arc: vi.fn(),
        ellipse: vi.fn(),
        fill: vi.fn(),
        stroke: vi.fn(),
        fillRect: vi.fn(),
        strokeRect: vi.fn(),
        setLineDash: vi.fn(),
        drawImage: vi.fn(),
        measureText: (txt: string) => ({ width: txt.length * 6 }),
        fillText: (text: string, x: number, y: number) => {
          drawnTexts.push({ text, x, y });
        },
        font: "",
        fillStyle: "",
        strokeStyle: "",
        lineWidth: 1,
        globalAlpha: 1,
        textAlign: "center",
      } as unknown as CanvasRenderingContext2D;

      const monster: MonsterTickDto = {
        id: "m-elite-1",
        templateId: "MON001",
        name: "Hollow Thrall",
        nameKey: "loc.mon.mon001.name",
        kind: "EliteMonster",
        rarity: "Rare",
        level: 5,
        position: { x: 2, y: 2 },
        health: 80,
        maxHealth: 100,
        isImmuneToDamage: false,
        bossPhase: 1,
        dotCount: 0,
        telegraphSkillName: "Hollow Claw",
        telegraphSkillNameKey: "loc.skill.skl_claw.name",
        telegraphRemainingSeconds: 0.4,
        telegraphTotalSeconds: 1.0,
      };

      const tick = makeTick({ areaId: "AR01", monsters: [monster] });
      const terrain = makeTerrain({ areaId: "AR01", isTown: false, tileset: "fields" });
      const state = createRenderState();
      state.smoothPlayer = { x: 0, y: 0 };
      state.smoothMonsters.set(monster.id, monster.position);

      const pal = {} as Palette;
      renderEntityLayer(
        ctx,
        800,
        600,
        0.016,
        1,
        tick,
        state,
        DEFAULT_GAME_SETTINGS,
        { x: 0, y: 0 },
        32,
        16,
        pal,
        [],
        undefined,
        (pt) => ({ x: 400 + pt.x * 20, y: 300 + pt.y * 10 }),
        terrain,
        false,
        "vi"
      );

      const nameDraw = drawnTexts.find((d) => d.text === "Xác Nô Vô Hồn");
      const castDraw = drawnTexts.find((d) => d.text === "Vuốt Xác Nô");
      expect(nameDraw).toBeDefined();
      expect(castDraw).toBeDefined();
      // Wind-up skill name must be stacked cleanly above the monster name plate (at least 18px higher to clear text + cast bar)
      expect(castDraw!.y).toBeLessThanOrEqual(nameDraw!.y - 18);
    } finally {
      (globalThis as { Image?: unknown }).Image = prevImage;
    }
  });

  it("Item 7: ItemTooltipCard renders compare lines once with normal padding (no duplicate quick-scan strip)", () => {
    hydrateServerLocale("vi", {
      "loc.base.base004.name": "Chủy Thủ Nanh Thú",
      "tip.compare.weapon_dps": "DPS Vũ khí: {0}",
    });

    const compareLines: TooltipLineDto[] = [
      {
        text: "Weapon DPS: +8.5",
        colorHex: "#22c55e",
        modeLabel: "Compare",
        section: "Compare",
        messageKey: "tip.compare.weapon_dps",
        messageArgs: [{ value: "+8.5" }],
      },
    ];

    const html = renderToStaticMarkup(
      <ItemTooltipCard
        item={{
          displayName: "Fang Dagger",
          baseItemId: "BASE004",
          rarity: "Rare",
          slot: "MainHand",
          itemClass: "Dagger",
          itemLevel: 10,
          requiredLevel: 5,
          affixLines: [],
          compareLines,
          nameParts: { baseNameKey: "loc.base.base004.name" },
        }}
        lang="vi"
        playerLevel={10}
      />
    );

    expect(html).not.toContain("tooltip-quick-scan");
    expect(html).toContain("tooltip-card-compare");
    expect((html.match(/DPS Vũ khí: \+8\.5/g) ?? []).length).toBe(1);
  });

  it("Items 8 & 10: every catalog biome, enum, and boss choreography state translates cleanly without raw fallback", () => {
    const readJsonFiles = <T,>(dirName: string): Array<{ file: string; data: T }> => {
      const dirUrl = new URL(`${dirName}/`, DATA_DIR_URL);
      return nodeFs
        .readdirSync(dirUrl)
        .filter((f) => f.endsWith(".json"))
        .map((file) => ({
          file,
          data: JSON.parse(nodeFs.readFileSync(new URL(file, dirUrl), "utf8")) as T,
        }));
    };

    // 1. Every map tileset & layout in data/Maps/*.json + every BiomeProfileKey
    const maps = readJsonFiles<{ tileset: string; layout: string }>("Maps");
    expect(maps.length).toBeGreaterThan(0);
    for (const { file, data: m } of maps) {
      expect(getBiomeLabel(m.tileset, "vi"), `tileset ${m.tileset} in ${file}`).not.toBe(m.tileset);
      expect(getBiomeLabel(m.tileset, "en"), `tileset ${m.tileset} in ${file}`).not.toBe(m.tileset);
      expect(getLayoutLabel(m.layout, "vi"), `layout ${m.layout} in ${file}`).not.toBe(m.layout);
      if (m.layout !== "Linear" && m.layout !== "Hub" && m.layout !== "Crossroads") {
        expect(getLayoutLabel(m.layout, "en"), `layout ${m.layout} in ${file}`).not.toBe(m.layout);
      }
    }
    expect(getLayoutLabel("Linear", "vi")).toBe("Độc Đạo");
    expect(getLayoutLabel("Rooms", "vi")).toBe("Liên Thất");
    expect(getLayoutLabel("Hub", "vi")).toBe("Trung Tâm");
    expect(getLayoutLabel("ArenaSingle", "vi")).toBe("Đấu Trường");
    expect(getLayoutLabel("Crossroads", "vi")).toBe("Ngã Tư");
    expect(getLayoutLabel("CourtyardGrid", "vi")).toBe("Sân Viện");
    expect(getLayoutLabel("CanyonSplit", "vi")).toBe("Hẻm Vực");
    expect(getLayoutLabel("SpiralDescent", "vi")).toBe("Xoắn Ốc Giáng");
    expect(getLayoutLabel("Rooms", "en")).toBe("Chambers");
    expect(getLayoutLabel("ArenaSingle", "en")).toBe("Arena");
    expect(getLayoutLabel("CourtyardGrid", "en")).toBe("Courtyards");
    expect(getLayoutLabel("CanyonSplit", "en")).toBe("Split Canyon");
    expect(getLayoutLabel("SpiralDescent", "en")).toBe("Spiral Descent");
    for (const biome of ALL_BIOME_PROFILES) {
      expect(getBiomeLabel(biome, "vi"), `biome ${biome}`).not.toBe(biome);
    }

    const mapHtml = renderToStaticMarkup(
      <MapDrawer
        instanceId="inst-1"
        build={{
          characterId: "char-1",
          characterName: "Ashwalker",
          archetype: "ASHWALKER_MALE",
          level: 10,
          unspentAttributePoints: 0,
          unspentPassivePoints: 0,
          totalPassivePointsEarned: 0,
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
          unlockedWaypointIds: ["AR04", "AR05", "AR09"],
          clearedAreaIds: [],
          completedActIds: [],
          currentAreaId: "AR05",
          currentEndgameTier: 1,
          highestTierUnlocked: 1,
          lastStatusToast: "",
        }}
        catalog={{
          schemaVersion: "1",
          contentVersion: "1",
          skills: [],
          supports: [],
          passiveNodes: [],
          fishboneNodes: [],
          monsters: [],
          maps: [
            {
              id: "AR05",
              name: "The Glass March",
              kind: "Campaign",
              recommendedLevel: 4,
              tileset: "fields",
              layout: "CanyonSplit",
              bossId: null,
              exits: ["AR04"],
            },
          ],
          components: [],
          currencies: [],
        }}
        onWorldUpdated={() => {}}
        onClose={() => {}}
        lang="vi"
      />
    );
    expect(mapHtml).toContain("Địa thế: Hẻm Vực");
    expect(mapHtml).not.toContain("CanyonSplit");
    expect(mapHtml).toContain('<span class="badge">Kinh Tế Thế Giới</span>');
    expect(mapHtml).not.toContain("Phân hệ");
    expect(mapHtml).not.toContain("badge-warn");

    // 2. Every monster kind in data/Monsters/*.json
    for (const { data: mon } of readJsonFiles<{ kind: string }>("Monsters")) {
      const viKind = getMonsterKindLabel(mon.kind, "vi");
      if (mon.kind === "Boss") expect(viKind).toBe("Boss");
      else expect(viKind).not.toBe(mon.kind);
      if (mon.kind === "EliteMonster") expect(viKind).toBe("Tinh anh");
    }

    // 3. Every achievement category in data/Achievements/*.json
    for (const { data: ach } of readJsonFiles<{ category: string }>("Achievements")) {
      expect(getAchievementCategoryLabel(ach.category, "vi"), `ach.category ${ach.category}`).not.toBe(ach.category);
    }

    // 4. Every lore kind and unlockEvent in data/Lore/*.json
    for (const { data: lore } of readJsonFiles<{ kind: string; unlockEvent: string; unlockRefId: string }>("Lore")) {
      if (lore.kind === "Boss") expect(getLoreKindLabel(lore.kind, "vi")).toBe("Boss");
      else expect(getLoreKindLabel(lore.kind, "vi"), `lore.kind ${lore.kind}`).not.toBe(lore.kind);
      const hint = getLoreUnlockHint(lore.unlockEvent, lore.unlockRefId, null, "vi");
      expect(hint).not.toBe(lore.unlockEvent);
      expect(hint.length).toBeGreaterThan(0);
    }

    // 5. Every item slot & itemClass in data/BaseItems/*.json
    for (const { data: it } of readJsonFiles<{ slot: string; itemClass: string }>("BaseItems")) {
      expect(getSlotLabel(it.slot, "vi"), `slot ${it.slot}`).not.toBe(it.slot);
      expect(getItemClassLabel(it.itemClass, "vi"), `itemClass ${it.itemClass}`).not.toBe(it.itemClass);
    }

    // 6. Rarity, DamageType, ResourceType, QuestStatus, Skill Tags
    for (const r of ["Common", "Magic", "Rare", "Unique"]) expect(getRarityLabel(r, "vi")).not.toBe(r);
    for (const d of ["Physical", "Fire", "Cold", "Lightning", "Acid", "Chaos"]) expect(getDamageTypeLabel(d, "vi")).not.toBe(d);
    expect(getResourceTypeLabel("Mana", "vi")).toBe("Mana");
    for (const rt of ["Energy", "Life"]) expect(getResourceTypeLabel(rt, "vi")).not.toBe(rt);
    for (const qs of ["Locked", "Available", "Active", "InProgress", "ReadyToTurnIn", "Completed"]) {
      expect(getQuestStatusLabel(qs, "vi")).not.toBe(qs);
    }
    for (const tag of ["All", "Area", "Attack", "DoT", "Melee", "Projectile", "Single Target", "Spell", "Summon", "Fire", "Cold", "Lightning", "Acid", "Chaos"]) {
      expect(getSkillTagLabel(tag, "vi")).not.toBe(tag);
    }
    const incompat = isSupportCompatibleWithSkill({ tags: ["Summon"] }, { requiredTags: [], excludedTags: ["Summon"] }, "vi");
    expect(incompat.compatible).toBe(false);
    expect(incompat.reason).toContain("Triệu hồi");
    expect(incompat.reason).not.toContain("Summon");

    // 7. BossChoreographyState never renders raw in BossFrame
    for (const st of ["Telegraphing", "TransitionChannel", "Vulnerable", "Enraged", "Defeated", "Combat"]) {
      expect(getBossChoreographyLabel(st, "vi")).not.toBe(st);
    }
    const bossHtml = stripHtml(
      renderToStaticMarkup(
        <BossFrame
          lang="vi"
          boss={{
            id: "b1",
            templateId: "B01",
            name: "The Warlord",
            kind: "Boss",
            level: 10,
            position: { x: 0, y: 0 },
            health: 500,
            maxHealth: 1000,
            isImmuneToDamage: false,
            bossPhase: 2,
            dotCount: 0,
            bossChoreographyState: "TransitionChannel",
          }}
        />
      )
    );
    expect(bossHtml).toContain("Chuyển giai đoạn");
    expect(bossHtml).not.toContain("TransitionChannel");
  });

  it("Item 9: CUR_FLAME_DUST resolves to existing FlameDust icon even after catalog hydration", () => {
    hydrateCurrencyCatalog([
      {
        id: "CUR_FLAME_DUST",
        displayName: "Flame Dust",
        iconId: "CUR_FLAME_DUST",
        isCraftingOrb: false,
        burnFeePercent: 3,
        subunitValue: 1,
      },
      {
        id: "CUR_FLAME_CRYSTAL",
        displayName: "Flame Crystal",
        iconId: "FlameCrystal",
        isCraftingOrb: false,
        burnFeePercent: 3,
        subunitValue: 100,
      },
    ]);

    expect(getCurrencyIconId("CUR_FLAME_DUST")).toBe("FlameDust");
    expect(getImageUrlForAsset("currency", getCurrencyIconId("CUR_FLAME_DUST"))).toBe(
      "/assets/icons/currencies/FlameDust.png"
    );
    expect(nodeFs.existsSync(new URL("assets/icons/currencies/FlameDust.png", REPO_ROOT_URL))).toBe(true);
  });
});

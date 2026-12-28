import { afterEach, describe, expect, it, vi } from "vitest";
import { renderToStaticMarkup } from "react-dom/server";
import type {
  CatalogResponse,
  InventoryAndBuildSnapshot,
  ItemNamePartsDto,
  ItemSummaryDto,
  MapTerrainSnapshot,
  MonsterTickDto,
  WorldTickSnapshot,
} from "../api/types";
import { BossFrame } from "../components/hud/BossFrame";
import { HudTopBar } from "../components/hud/HudTopBar";
import { ItemTooltipCard } from "../components/hud/ItemTooltipCard";
import { TargetFrame } from "../components/hud/TargetFrame";
import { InventoryDrawer, matchesBagItemSearch } from "../components/InventoryDrawer";
import { WorldAtlasGraph } from "../components/WorldAtlasGraph";
import { getCurrencyDisplayName } from "../game/currencyDisplay";
import {
  clearCanvasDisplayNameCaches,
  formatItemDisplayName,
  getAreaDisplayName,
  getCachedItemDisplayName,
  getCachedMonsterCanvasLabel,
  getComponentDisplayName,
  getMonsterDisplayName,
} from "../game/displayNames";
import { DEFAULT_GAME_SETTINGS } from "../game/gameSettings";
import { createRenderState } from "../game/isoRenderer";
import { EMPTY_PERF_SNAPSHOT } from "../game/perfTelemetry";
import { renderEntityLayer } from "../game/render/entityLayer";
import { renderLootLayer } from "../game/render/lootLayer";
import { flushWorldLabels } from "../game/render/worldLabels";
import type { Palette } from "../game/render/terrainLayer";
import {
  clearServerLocaleCache,
  formatStatusToast,
  hydrateServerLocale,
} from "../i18n/uiText";

const EN_TABLE: Record<string, string> = {
  "loc.base.base004.name": "Fang Dagger",
  "loc.base.base003.name": "Warden Shortsword",
  "loc.afx.afx_acid_dmg.name": "Caustic",
  "loc.afx.afx_acid_res.name": "of Antidote",
  "loc.afx.afx_flat_phys.name": "Jagged",
  "loc.afx.afx_crit_chance.name": "of Precision",
  "loc.uni.uni004.name": "Hound-Tooth Dirk",
  "loc.uni.uni004.flavor": "Cut from a fang that kept growing after its owner died in the ash.",
  "loc.mi.mi001.name": "Warlord's Cleaver",
  "loc.mi.mi001.flavor": "Carved from obsidian iron carried by The Warlord's personal guard.",
  "loc.mon.b01.name": "The Warlord",
  "loc.mon.mon001.name": "Hollow Thrall",
  "loc.mm.mm01.name": "Armored",
  "loc.mm.mm15.name": "Shatterproof",
  "rare.ember_volatile": "Ember Volatile",
  "rare.counterplay.retreat_before_death": "Retreat before death detonation.",
  "loc.ste.ste001.name": "Ignite",
  "loc.map.ar01.name": "Ashen Fields",
  "loc.map.ar04.name": "Hearthfall Sanctuary",
  "loc.mpd.mpd12.name": "Relic Surge",
  "loc.cur.cur_sundering_ember.name": "Sundering Ember",
  "loc.cmp.cmp001.name": "Cinder Flint",
};

const VI_TABLE: Record<string, string> = {
  "loc.base.base004.name": "Chủy Thủ Nanh Thú",
  "loc.base.base003.name": "Đoản Kiếm Trấn Vệ",
  "loc.afx.afx_acid_dmg.name": "Thực Cốt",
  "loc.afx.afx_acid_res.name": "của Kháng Độc",
  "loc.afx.afx_flat_phys.name": "Lệ Nhận",
  "loc.afx.afx_crit_chance.name": "của Tử Huyệt",
  "loc.uni.uni004.name": "Chủy Thủ Nanh Khuyển",
  "loc.uni.uni004.flavor": "Đẽo từ chiếc nanh vẫn mọc dài sau khi chủ nhân gục trong tro.",
  "loc.mi.mi001.name": "Đại Đao Chiến Vương",
  "loc.mi.mi001.flavor": "Đúc từ hắc thiết do đội cận vệ của Chiến Vương mang theo.",
  "loc.mon.b01.name": "Chiến Vương",
  "loc.mon.mon001.name": "Xác Nô Vô Hồn",
  "loc.mm.mm01.name": "Bọc Giáp",
  "loc.mm.mm15.name": "Kim Cang Bất Hoại",
  "rare.ember_volatile": "Than Hồng Bạo Liệt",
  "rare.counterplay.retreat_before_death": "Lùi lại trước vụ nổ khi quái chết.",
  "loc.ste.ste001.name": "Thiêu Đốt",
  "loc.map.ar01.name": "Hoang Nguyên Tro Tàn",
  "loc.map.ar04.name": "Thánh Địa Hearthfall",
  "loc.mpd.mpd12.name": "Di Vật Triều Dâng",
  "loc.cur.cur_sundering_ember.name": "Than Phá Giải",
  "loc.cmp.cmp001.name": "Hỏa Thạch Tro Tàn",
};

const sampleCatalog: CatalogResponse = {
  schemaVersion: "1.0",
  contentVersion: "1.0",
  skills: [],
  supports: [],
  passiveNodes: [],
  fishboneNodes: [],
  maps: [
    {
      id: "AR01",
      name: "Ashen Fields",
      nameKey: "loc.map.ar01.name",
      kind: "Campaign",
      recommendedLevel: 1,
      tileset: "fields",
      bossId: null,
      exits: ["AR04"],
      atlasX: 64,
      atlasY: 100,
    },
    {
      id: "AR04",
      name: "Hearthfall Sanctuary",
      nameKey: "loc.map.ar04.name",
      kind: "Campaign",
      recommendedLevel: 1,
      tileset: "hub",
      bossId: null,
      exits: ["AR01"],
      isHub: true,
      atlasX: 198,
      atlasY: 215,
    },
  ],
  components: [
    {
      id: "CMP001",
      name: "Cinder Flint",
      nameKey: "loc.cmp.cmp001.name",
      applicableSlots: ["MainHand"],
      description: "Adds Fire damage.",
    },
  ],
  currencies: ["Transmutation", "Chaos"],
  canonicalCurrencies: [],
};

const sampleRareParts: ItemNamePartsDto = {
  baseNameKey: "loc.base.base004.name",
  topPrefixNameKey: "loc.afx.afx_acid_dmg.name",
  topSuffixNameKey: "loc.afx.afx_acid_res.name",
};

const sampleItem: ItemSummaryDto = {
  instanceId: "item-1",
  baseItemId: "BASE004",
  uniqueId: null,
  displayName: "Caustic Fang Dagger of Antidote",
  slot: "MainHand",
  itemClass: "Dagger",
  rarity: "Rare",
  itemLevel: 18,
  width: 1,
  height: 2,
  gridX: 0,
  gridY: 0,
  attachedComponentId: "CMP001",
  monsterInfrequentId: null,
  requiredLevel: 10,
  affixLines: [
    {
      text: "+12 to Acid Damage",
      colorHex: "#ede7db",
      modeLabel: "Added",
      section: "Explicit",
      affixSlot: "Prefix",
      affixName: "loc.afx.afx_acid_dmg.name",
      tier: 1,
      scope: "Global",
    },
    {
      text: "Component: Cinder Flint",
      colorHex: "#34d399",
      modeLabel: "",
      section: "Component",
      affixSlot: "Component",
    },
  ],
  compareLines: [],
  nameParts: sampleRareParts,
};

afterEach(() => {
  clearServerLocaleCache();
  clearCanvasDisplayNameCaches();
});

describe("Brief 15 localization — items, monsters, maps, currencies, components", () => {
  it("composes item names in VI (base+prefix+suffix) and EN (prefix+base+suffix), incl. Unique & MI, with DisplayName fallback", () => {
    hydrateServerLocale("en", EN_TABLE);
    hydrateServerLocale("vi", VI_TABLE);

    // Rare: EN prefix + base + suffix; VI base + prefix + suffix
    expect(formatItemDisplayName("en", sampleRareParts, "Caustic Fang Dagger of Antidote")).toBe(
      "Caustic Fang Dagger of Antidote"
    );
    expect(formatItemDisplayName("vi", sampleRareParts, "Caustic Fang Dagger of Antidote")).toBe(
      "Chủy Thủ Nanh Thú Thực Cốt của Kháng Độc"
    );

    // Unique
    const uniqueParts: ItemNamePartsDto = {
      baseNameKey: "loc.base.base004.name",
      uniqueNameKey: "loc.uni.uni004.name",
      uniqueFlavorKey: "loc.uni.uni004.flavor",
    };
    expect(formatItemDisplayName("en", uniqueParts, "Hound-Tooth Dirk")).toBe("Hound-Tooth Dirk");
    expect(formatItemDisplayName("vi", uniqueParts, "Hound-Tooth Dirk")).toBe("Chủy Thủ Nanh Khuyển");

    // MI freshly dropped ([MI] Name (generated))
    const miDroppedParts: ItemNamePartsDto = {
      baseNameKey: "loc.base.base003.name",
      topPrefixNameKey: "loc.afx.afx_flat_phys.name",
      topSuffixNameKey: "loc.afx.afx_crit_chance.name",
      hasMiPrefix: true,
      miNameKey: "loc.mi.mi001.name",
      miNameFallback: "Warlord's Cleaver",
      miFlavorKey: "loc.mi.mi001.flavor",
    };
    expect(
      formatItemDisplayName("en", miDroppedParts, "[MI] Warlord's Cleaver (Jagged Warden Shortsword of Precision)")
    ).toBe("[MI] Warlord's Cleaver (Jagged Warden Shortsword of Precision)");
    expect(
      formatItemDisplayName("vi", miDroppedParts, "[MI] Warlord's Cleaver (Jagged Warden Shortsword of Precision)")
    ).toBe("[MI] Đại Đao Chiến Vương (Đoản Kiếm Trấn Vệ Lệ Nhận của Tử Huyệt)");

    // MI after orb crafting ([MI] generated)
    const miCraftedParts: ItemNamePartsDto = {
      baseNameKey: "loc.base.base003.name",
      topPrefixNameKey: "loc.afx.afx_flat_phys.name",
      topSuffixNameKey: "loc.afx.afx_crit_chance.name",
      hasMiPrefix: true,
    };
    expect(formatItemDisplayName("en", miCraftedParts, "[MI] Jagged Warden Shortsword of Precision")).toBe(
      "[MI] Jagged Warden Shortsword of Precision"
    );
    expect(formatItemDisplayName("vi", miCraftedParts, "[MI] Jagged Warden Shortsword of Precision")).toBe(
      "[MI] Đoản Kiếm Trấn Vệ Lệ Nhận của Tử Huyệt"
    );

    // Missing parts fallback to original DisplayName
    expect(formatItemDisplayName("vi", null, "Legacy English Item")).toBe("Legacy English Item");
    expect(
      formatItemDisplayName(
        "vi",
        { baseNameKey: "loc.base.missing.name", topPrefixNameKey: "loc.afx.afx_acid_dmg.name" },
        "Fallback Sword"
      )
    ).toBe("Fallback Sword");
    expect(
      formatItemDisplayName(
        "vi",
        { baseNameKey: "loc.base.base004.name", topSuffixNameKey: "loc.afx.missing.name" },
        "Fallback Dagger"
      )
    ).toBe("Fallback Dagger");
  });

  it("renders localized tooltips, monsters, boss/target frames, HUD map title & mods, and structured toasts; switches on toggle", () => {
    hydrateServerLocale("en", EN_TABLE);
    hydrateServerLocale("vi", VI_TABLE);

    // Tooltip title, subtitle, affix name, component name
    const tipVi = renderToStaticMarkup(
      <ItemTooltipCard item={sampleItem} lang="vi" catalog={sampleCatalog} detailed />
    );
    expect(tipVi).toContain("Chủy Thủ Nanh Thú Thực Cốt của Kháng Độc");
    expect(tipVi).toContain("Dao găm");
    expect(tipVi).toContain("Thực Cốt");
    expect(tipVi).toContain("Hỏa Thạch Tro Tàn");

    const tipEn = renderToStaticMarkup(
      <ItemTooltipCard item={sampleItem} lang="en" catalog={sampleCatalog} detailed />
    );
    expect(tipEn).toContain("Caustic Fang Dagger of Antidote");
    expect(tipEn).toContain("Cinder Flint");

    // BossFrame & TargetFrame in VI vs EN
    const boss: MonsterTickDto = {
      id: "boss-1",
      templateId: "B01",
      name: "The Warlord",
      nameKey: "loc.mon.b01.name",
      kind: "Boss",
      level: 24,
      position: { x: 0, y: 0 },
      health: 500,
      maxHealth: 1000,
      isImmuneToDamage: false,
      dotCount: 1,
      bossPhase: 2,
      activeStatuses: [
        {
          statusId: "STE001",
          name: "Ignite",
          nameKey: "loc.ste.ste001.name",
          category: "DoT",
          damageType: "Fire",
          remainingSeconds: 3,
          durationSeconds: 4,
        },
      ],
    };
    const bossVi = renderToStaticMarkup(<BossFrame lang="vi" boss={boss} />);
    expect(bossVi).toContain("Chiến Vương");
    expect(bossVi).toContain("Thiêu Đốt");
    const bossEn = renderToStaticMarkup(<BossFrame lang="en" boss={boss} />);
    expect(bossEn).toContain("The Warlord");

    const elite: MonsterTickDto = {
      id: "mob-1",
      templateId: "MON001",
      name: "Hollow Thrall",
      nameKey: "loc.mon.mon001.name",
      kind: "EliteMonster",
      rarity: "Rare",
      level: 10,
      position: { x: 2, y: 2 },
      health: 80,
      maxHealth: 100,
      isImmuneToDamage: false,
      dotCount: 0,
      bossPhase: 0,
      affixNames: ["Armored", "Shatterproof"],
      affixNameKeys: ["loc.mm.mm01.name", "loc.mm.mm15.name"],
      rarePackNameKey: "rare.ember_volatile",
      rarePackCounterplayKey: "rare.counterplay.retreat_before_death",
      activeStatuses: boss.activeStatuses,
    };
    const targetVi = renderToStaticMarkup(<TargetFrame lang="vi" target={elite} />);
    expect(targetVi).toContain("Xác Nô Vô Hồn");
    expect(targetVi).toContain("Bọc Giáp");
    expect(targetVi).toContain("Kim Cang Bất Hoại");
    expect(targetVi).toContain("Than Hồng Bạo Liệt");
    expect(targetVi).toContain("Lùi lại trước vụ nổ khi quái chết.");
    expect(targetVi).toContain("Thiêu Đốt");

    // HudTopBar map name & map modifiers
    const terrain: MapTerrainSnapshot = {
      areaId: "AR01",
      areaName: "Ashen Fields",
      areaNameKey: "loc.map.ar01.name",
      tileset: "fields",
      areaSeed: 1,
      originX: 0,
      originY: 0,
      width: 4,
      height: 4,
      tilesBase64: "",
      activeCheckpoint: { x: 1, y: 1 },
      exitPortalPosition: null,
      nextExitAreaId: "AR04",
      nextExitAreaNameKey: "loc.map.ar04.name",
      isExitUnlocked: true,
      effectiveMonsterLevel: 12,
      currentEndgameTier: 1,
      highestTierUnlocked: 1,
      activeMapModifiers: ["Relic Surge"],
      activeMapModifierKeys: ["loc.mpd.mpd12.name"],
      questObjective: "Explore",
      questObjectiveKey: "quest.explore_complete",
      interactives: [],
      channelId: "ch-1",
      channelName: "Hearthfall-1",
      isPrivateInstance: false,
    };
    const tick: WorldTickSnapshot = {
      instanceId: "inst-1",
      characterId: "char-1",
      serverTick: 1,
      elapsedSeconds: 1,
      areaId: "AR01",
      areaSeed: 1,
      isBossDoorLocked: false,
      isExitUnlocked: true,
      channelId: "ch-1",
      channelName: "Hearthfall-1",
      isPrivateInstance: false,
      otherPlayers: [],
      player: {
        id: "char-1",
        name: "Ash",
        archetype: "ASHWALKER_MALE",
        level: 12,
        experienceTotal: 0,
        currentLevelFloorXp: 0,
        nextLevelXp: 100,
        position: { x: 1, y: 1 },
        moveTarget: null,
        health: 100,
        maxHealth: 100,
        mana: 50,
        maxMana: 50,
        energyShield: 0,
        maxEnergyShield: 0,
        isAlive: true,
        inCombat: false,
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
      lastStatusToast: "",
      interactives: [],
    };
    const build: InventoryAndBuildSnapshot = {
      characterId: "char-1",
      characterName: "Ash",
      archetype: "ASHWALKER_MALE",
      level: 12,
      unspentAttributePoints: 0,
      unspentPassivePoints: 0,
      totalPassivePointsEarned: 0,
      equipment: {},
      bagItems: [sampleItem],
      overflowItems: [],
      currencyStash: { CUR_SUNDERING_EMBER: 3 },
      componentStash: { CMP001: 2 },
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
        critMultiplier: 150,
        blockChance: 0,
        resistances: {},
      },
      unlockedWaypointIds: ["AR01", "AR04"],
      clearedAreaIds: [],
      completedActIds: [],
      currentAreaId: "AR01",
      currentEndgameTier: 1,
      highestTierUnlocked: 1,
      lastStatusToast: "",
    };

    const hudVi = renderToStaticMarkup(
      <HudTopBar
        instanceId="inst-1"
        lang="vi"
        connected
        terrain={terrain}
        tick={tick}
        build={build}
        catalog={sampleCatalog}
        settings={DEFAULT_GAME_SETTINGS}
        party={null}
        pendingInvites={[]}
        pingMs={12}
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
    );
    expect(hudVi).toContain("Hoang Nguyên Tro Tàn");
    expect(hudVi).toContain("Di Vật Triều Dâng");
    expect(hudVi).toContain("+1 Biến số");

    // Currencies & Components
    expect(getCurrencyDisplayName("CUR_SUNDERING_EMBER", "vi")).toBe("Than Phá Giải");
    expect(getCurrencyDisplayName("Chaos", "vi")).toBe("Than Phá Giải");
    expect(getCurrencyDisplayName("CUR_SUNDERING_EMBER", "en")).toBe("Sundering Ember");
    expect(getComponentDisplayName("CMP001", sampleCatalog, "vi")).toBe("Hỏa Thạch Tro Tàn");
    expect(getAreaDisplayName("AR04", sampleCatalog, "vi")).toBe("Thánh Địa Hearthfall");
    expect(getMonsterDisplayName(boss, "vi")).toBe("Chiến Vương");

    // Structured toasts: map entered, loot pickup, moving to pickup, orb craft, component socket
    expect(
      formatStatusToast(
        "vi",
        { messageKey: "toast.map.entered", args: [{ value: "Ashen Fields", key: "loc.map.ar01.name" }, { value: "12" }] },
        "Entered Ashen Fields (Lv.12)"
      )
    ).toBe("Đã vào Hoang Nguyên Tro Tàn (Cấp 12)");

    expect(
      formatStatusToast(
        "vi",
        { messageKey: "toast.loot.picked_up", args: [{ value: sampleItem.displayName, itemNameParts: sampleRareParts }] },
        "Picked up Caustic Fang Dagger of Antidote"
      )
    ).toBe("Đã nhặt Chủy Thủ Nanh Thú Thực Cốt của Kháng Độc");

    expect(
      formatStatusToast(
        "vi",
        {
          messageKey: "toast.craft.applied_orb",
          args: [
            { value: "Sundering Ember", key: "loc.cur.cur_sundering_ember.name" },
            { value: sampleItem.displayName, itemNameParts: sampleRareParts },
            { value: "Rare", key: "toast.rarity.rare" },
          ],
        },
        "Applied Sundering Ember -> Caustic Fang Dagger of Antidote [Rare]."
      )
    ).toBe("Đã dùng Than Phá Giải -> Chủy Thủ Nanh Thú Thực Cốt của Kháng Độc [Hiếm].");

    expect(
      formatStatusToast(
        "vi",
        {
          messageKey: "toast.craft.socketed",
          args: [
            { value: "Cinder Flint", key: "loc.cmp.cmp001.name" },
            { value: sampleItem.displayName, itemNameParts: sampleRareParts },
          ],
        },
        "Socketed Cinder Flint into Caustic Fang Dagger of Antidote."
      )
    ).toBe("Đã khảm Hỏa Thạch Tro Tàn vào Chủy Thủ Nanh Thú Thực Cốt của Kháng Độc.");
  });

  it("caches canvas loot & monster labels per id+lang and renders localized text on canvas", () => {
    hydrateServerLocale("en", EN_TABLE);
    hydrateServerLocale("vi", VI_TABLE);

    expect(getCachedItemDisplayName("loot-1", "vi", sampleRareParts, sampleItem.displayName)).toBe(
      "Chủy Thủ Nanh Thú Thực Cốt của Kháng Độc"
    );
    expect(getCachedItemDisplayName("loot-1", "en", sampleRareParts, sampleItem.displayName)).toBe(
      "Caustic Fang Dagger of Antidote"
    );

    const boss = {
      id: "boss-1",
      templateId: "B01",
      name: "The Warlord",
      nameKey: "loc.mon.b01.name",
      bossPhase: 2,
    };
    expect(getCachedMonsterCanvasLabel(boss, true, "vi")).toBe("Chiến Vương (P2)");
    expect(getCachedMonsterCanvasLabel(boss, true, "en")).toBe("The Warlord (P2)");

    // Verify renderLootLayer + flushWorldLabels draws the localized Vietnamese label
    const fillTextCalls: string[] = [];
    const mockCtx = {
      save: vi.fn(),
      restore: vi.fn(),
      translate: vi.fn(),
      rotate: vi.fn(),
      scale: vi.fn(),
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
      drawImage: vi.fn(),
      createLinearGradient: vi.fn(() => ({ addColorStop: vi.fn() })),
      createRadialGradient: vi.fn(() => ({ addColorStop: vi.fn() })),
      measureText: vi.fn((text: string) => ({ width: text.length * 6 })),
      fillText: vi.fn((text: string) => {
        fillTextCalls.push(text);
      }),
      font: "",
      fillStyle: "",
      strokeStyle: "",
      lineWidth: 1,
      globalAlpha: 1,
      textAlign: "left",
    } as unknown as CanvasRenderingContext2D;

    const state = createRenderState();
    const tick = {
      player: { id: "p1", position: { x: 0, y: 0 }, isAlive: true },
      monsters: [
        {
          id: "boss-1",
          templateId: "B01",
          name: "The Warlord",
          nameKey: "loc.mon.b01.name",
          kind: "Boss",
          level: 24,
          position: { x: 1, y: 1 },
          health: 500,
          maxHealth: 1000,
          isImmuneToDamage: false,
          dotCount: 0,
          bossPhase: 2,
        },
      ],
      groundLoot: [
        {
          itemInstanceId: "loot-1",
          displayName: sampleItem.displayName,
          baseItemId: "BASE004",
          uniqueId: null,
          rarity: "Rare",
          position: { x: 1, y: 0 },
          nameParts: sampleRareParts,
        },
      ],
      floatingNumbers: [],
      visualPings: [],
      interactives: [],
    } as unknown as WorldTickSnapshot;

    // Advance loot drop past settle duration (stub offscreen canvas & Image for Node test env)
    const prevDoc = globalThis.document;
    const prevImage = globalThis.Image;
    (globalThis as unknown as { document?: unknown }).document = {
      createElement: () => ({ width: 0, height: 0, getContext: () => mockCtx }),
    };
    (globalThis as unknown as { Image?: unknown }).Image = class MockImage {
      decoding = "";
      src = "";
      complete = false;
      naturalWidth = 0;
    };
    try {
      renderLootLayer(mockCtx, tick, state, DEFAULT_GAME_SETTINGS, { x: 0, y: 0 }, (pt) => ({ x: 400 + pt.x * 20, y: 300 + pt.y * 20 }), 1.2, "vi");
      renderLootLayer(mockCtx, tick, state, DEFAULT_GAME_SETTINGS, { x: 0, y: 0 }, (pt) => ({ x: 400 + pt.x * 20, y: 300 + pt.y * 20 }), 0.1, "vi");
      renderEntityLayer(
        mockCtx,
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
        { bg: "#000", floor: "#111", floorAlt: "#222", wall: "#333", water: "#444" } as unknown as Palette,
        [],
        undefined,
        (pt) => ({ x: 400 + pt.x * 20, y: 300 + pt.y * 20 }),
        undefined,
        false,
        "vi"
      );
      flushWorldLabels(state);
    } finally {
      (globalThis as unknown as { document?: unknown }).document = prevDoc;
      (globalThis as unknown as { Image?: unknown }).Image = prevImage;
    }

    expect(fillTextCalls).toContain("Chủy Thủ Nanh Thú Thực Cốt của Kháng Độc");
    expect(fillTextCalls).toContain("Chiến Vương (P2)");
  });

  it("matches World Atlas search and bag items in both shown VI and English names", () => {
    hydrateServerLocale("en", EN_TABLE);
    hydrateServerLocale("vi", VI_TABLE);

    // Atlas search matches VI shown name AND English name
    const atlasViSearch = renderToStaticMarkup(
      <WorldAtlasGraph
        maps={sampleCatalog.maps}
        selectedAreaId="AR01"
        currentAreaId="AR01"
        unlockedWaypointIds={["AR01", "AR04"]}
        clearedAreaIds={[]}
        playerLevel={10}
        areaPopulation={{}}
        partyMembers={[]}
        filter="all"
        searchTerm="Tro Tàn"
        lang="vi"
        onSelectArea={() => {}}
      />
    );
    expect(atlasViSearch).toContain("Hoang Nguyên");
    // AR01 should not be dimmed while AR04 is dimmed
    expect(atlasViSearch).toMatch(/class="atlas-node-hit"[^>]*aria-label="Hoang Nguyên Tro Tàn/);
    expect(atlasViSearch).toMatch(/class="atlas-node-hit dimmed"[^>]*aria-label="Thánh Địa Hearthfall/);

    const atlasEnSearchInViMode = renderToStaticMarkup(
      <WorldAtlasGraph
        maps={sampleCatalog.maps}
        selectedAreaId="AR01"
        currentAreaId="AR01"
        unlockedWaypointIds={["AR01", "AR04"]}
        clearedAreaIds={[]}
        playerLevel={10}
        areaPopulation={{}}
        partyMembers={[]}
        filter="all"
        searchTerm="Ashen Fields"
        lang="vi"
        onSelectArea={() => {}}
      />
    );
    expect(atlasEnSearchInViMode).toMatch(/class="atlas-node-hit"[^>]*aria-label="Hoang Nguyên Tro Tàn/);

    // Bag renders localized Vietnamese item name, currency name, and title attribute
    const build: InventoryAndBuildSnapshot = {
      characterId: "char-1",
      characterName: "Ash",
      archetype: "ASHWALKER_MALE",
      level: 20,
      unspentAttributePoints: 0,
      unspentPassivePoints: 0,
      totalPassivePointsEarned: 0,
      equipment: { MainHand: sampleItem },
      bagItems: [sampleItem],
      overflowItems: [],
      currencyStash: { CUR_SUNDERING_EMBER: 2 },
      componentStash: { CMP001: 1 },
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
        critMultiplier: 150,
        blockChance: 0,
        resistances: {},
      },
      unlockedWaypointIds: ["AR01"],
      clearedAreaIds: [],
      completedActIds: [],
      currentAreaId: "AR01",
      currentEndgameTier: 1,
      highestTierUnlocked: 1,
      lastStatusToast: "",
    };

    const invVi = renderToStaticMarkup(
      <InventoryDrawer
        instanceId="inst-1"
        build={build}
        catalog={sampleCatalog}
        lang="vi"
        onBuildUpdated={() => {}}
        onClose={() => {}}
      />
    );
    expect(invVi).toContain('title="Chủy Thủ Nanh Thú Thực Cốt của Kháng Độc"');
    expect(invVi).toContain("Than Phá Giải");

    // Verify real bag search predicate matches both VI shown name and EN displayName, and switches on toggle
    expect(matchesBagItemSearch(sampleItem, "Chủy Thủ Nanh Thú", "vi")).toBe(true);
    expect(matchesBagItemSearch(sampleItem, "Kháng Độc", "vi")).toBe(true);
    expect(matchesBagItemSearch(sampleItem, "Fang Dagger", "vi")).toBe(true);
    expect(matchesBagItemSearch(sampleItem, "Antidote", "vi")).toBe(true);
    expect(matchesBagItemSearch(sampleItem, "Dao găm", "vi")).toBe(true);
    expect(matchesBagItemSearch(sampleItem, "nonexistent", "vi")).toBe(false);
    expect(matchesBagItemSearch(sampleItem, "Caustic", "en")).toBe(true);
    expect(matchesBagItemSearch(sampleItem, "Chủy Thủ", "en")).toBe(false);
  });
});

import { afterEach, describe, expect, it, vi } from "vitest";
import { renderToStaticMarkup } from "react-dom/server";
import type {
  CatalogResponse,
  InventoryAndBuildSnapshot,
  MapTerrainSnapshot,
  MonsterTickDto,
  NpcDto,
  WorldTickSnapshot,
} from "../api/types";
import { BossFrame } from "../components/hud/BossFrame";
import { HudActionBar } from "../components/hud/HudActionBar";
import { HudTopBar } from "../components/hud/HudTopBar";
import { ToastStack } from "../components/hud/ToastStack";
import { CharacterDrawer } from "../components/CharacterDrawer";
import { CharacterStatsTab } from "../components/CharacterStatsTab";
import { NpcDialogueModal } from "../components/NpcDialogueModal";
import { SkillBarCustomizer } from "../components/SkillTreeGraph";
import {
  getSkillDescription,
  getSkillDisplayName,
  getSupportDisplayName,
} from "../game/displayNames";
import { DEFAULT_GAME_SETTINGS } from "../game/gameSettings";
import { createRenderState } from "../game/isoRenderer";
import { EMPTY_PERF_SNAPSHOT } from "../game/perfTelemetry";
import { renderEntityLayer } from "../game/render/entityLayer";
import type { Palette } from "../game/render/terrainLayer";
import { deduplicateToast } from "../hooks/useGameHubSession";
import {
  clearServerLocaleCache,
  formatStatusToast,
  formatTrackedQuestObjective,
  formatTrackedQuestTitle,
  hydrateServerLocale,
  subscribeServerLocale,
  type UiLang,
} from "../i18n/uiText";

const VI_TABLE: Record<string, string> = {
  "loc.skill.basic_melee.name": "Công Kích",
  "loc.skill.ms_thrall_claw.name": "Vuốt Xác Nô",
  "loc.skill.b01_cleave.name": "Chiến Vương Trảm",
  "loc.skill.skl001.name": "Hỏa Cầu",
  "loc.skill.skl001.desc": "Phóng quả cầu than hồng nén chặt phát nổ khi va chạm và thiêu đốt kẻ địch.",
  "loc.support.sup001.name": "Tăng Sát Thương",
  "loc.support.sup001.desc": "+20% Sát thương cho kỹ năng được liên kết.",
  "loc.qst.qst_prologue_01.title": "Mở Đầu: Hoang Nguyên Tro Tàn",
  "loc.qst.qst_prologue_01.summary": "Băng qua Hoang Nguyên Tro Tàn âm ỉ và tới Thánh Địa Hearthfall.",
  "loc.qst.obj.obj_pro_cache": "Mở Rương Tiếp Tế Lữ Hành",
};

const EN_TABLE: Record<string, string> = {
  "loc.skill.basic_melee.name": "Strike",
  "loc.skill.ms_thrall_claw.name": "Thrall Claw",
  "loc.skill.b01_cleave.name": "Warlord's Cleave",
  "loc.skill.skl001.name": "Fireball",
  "loc.skill.skl001.desc": "Launches a condensed ember orb that explodes on impact and ignites enemies.",
  "loc.support.sup001.name": "Increased Damage",
  "loc.support.sup001.desc": "+20% increased Damage on any linked skill.",
  "loc.qst.qst_prologue_01.title": "Prologue: Ashen Fields",
  "loc.qst.qst_prologue_01.summary": "Cross the smoldering Ashen Fields and reach Hearthfall Sanctuary.",
  "loc.qst.obj.obj_pro_cache": "Open the Wayfarer Supply Cache",
};

const sampleCatalog: CatalogResponse = {
  schemaVersion: "1.0",
  contentVersion: "1.0",
  skills: [
    {
      id: "SKL001",
      name: "Fireball",
      nameKey: "loc.skill.skl001.name",
      description: "Launches a condensed ember orb.",
      descriptionKey: "loc.skill.skl001.desc",
      damageType: "Fire",
      resourceCost: 12,
      cooldown: 1.2,
      areaOfEffect: 2.2,
      tags: ["Spell", "Fire", "Projectile"],
      requiredLevel: 1,
    },
  ],
  supports: [
    {
      id: "SUP001",
      name: "Increased Damage",
      nameKey: "loc.support.sup001.name",
      descriptionKey: "loc.support.sup001.desc",
      requiredTags: [],
      excludedTags: [],
    },
  ],
  passiveNodes: [],
  fishboneNodes: [],
  maps: [],
  components: [],
  currencies: [],
};

function makeBuild(): InventoryAndBuildSnapshot {
  return {
    characterId: "char-1",
    characterName: "Ashwalker",
    archetype: "ARCANIST",
    level: 5,
    unspentAttributePoints: 0,
    unspentPassivePoints: 0,
    totalPassivePointsEarned: 5,
    equipment: {},
    bagItems: [],
    overflowItems: [],
    currencyStash: {},
    componentStash: {},
    skillBar: [
      {
        slotIndex: 1,
        skillId: "SKL001",
        skillName: "Fireball",
        skillNameKey: "loc.skill.skl001.name",
        supportIds: ["SUP001"],
        manaCost: 12,
        cooldownSeconds: 1.2,
        estimatedDps: 85,
        damageType: "Fire",
        resourceType: "Mana",
      },
    ],
    unlockedSkillIds: ["SKL001"],
    unlockedSupportIds: ["SUP001"],
    allocatedPassiveIds: [],
    fishboneNodeRanks: {},
    derivedStats: {
      maxHealth: 200,
      maxMana: 100,
      maxEnergyShield: 50,
      strength: 10,
      dexterity: 10,
      intelligence: 20,
      accuracy: 100,
      evasion: 50,
      armour: 40,
      critChance: 5,
      critMultiplier: 1.5,
      blockChance: 0,
      resistances: {},
    },
    unlockedWaypointIds: ["AR01"],
    clearedAreaIds: [],
    completedActIds: [],
    currentAreaId: "AR01",
    currentEndgameTier: 1,
    highestTierUnlocked: 1,
    lastStatusToast: "Ready",
    quests: [
      {
        id: "QST_PROLOGUE_01",
        actId: "ACT01",
        category: "Main",
        title: "Prologue: Ashen Fields",
        titleKey: "loc.qst.qst_prologue_01.title",
        summary: "Cross the smoldering Ashen Fields and reach Hearthfall Sanctuary.",
        summaryKey: "loc.qst.qst_prologue_01.summary",
        status: "Active",
        giverNpcId: "NPC_ODVAR",
        turnInNpcId: "NPC_ODVAR",
        targetAreaId: "AR01",
        objectives: [
          {
            id: "OBJ_PRO_CACHE",
            description: "Open the Wayfarer Supply Cache",
            descriptionKey: "loc.qst.obj.obj_pro_cache",
            currentCount: 0,
            requiredCount: 1,
            optional: false,
            completed: false,
          },
        ],
        rewardXp: 150,
        rewardFlameDust: 50,
      },
    ],
  };
}

function makeTerrain(overrides: Partial<MapTerrainSnapshot> = {}): MapTerrainSnapshot {
  return {
    channelId: "ch-01",
    channelName: "Hearth-1",
    isPrivateInstance: false,
    areaId: "AR01",
    areaName: "Ashen Fields",
    tileset: "fields",
    areaSeed: 1,
    originX: 0,
    originY: 0,
    width: 10,
    height: 10,
    tilesBase64: "",
    activeCheckpoint: { x: 2, y: 2 },
    exitPortalPosition: null,
    nextExitAreaId: null,
    isExitUnlocked: false,
    effectiveMonsterLevel: 1,
    currentEndgameTier: 1,
    highestTierUnlocked: 1,
    activeMapModifiers: [],
    questObjective: "EXPLORE: AR01",
    interactives: [],
    ...overrides,
  };
}

function makeTick(overrides: Partial<WorldTickSnapshot> = {}): WorldTickSnapshot {
  return {
    channelId: "ch-01",
    channelName: "Hearth-1",
    isPrivateInstance: false,
    otherPlayers: [],
    instanceId: "inst-1",
    characterId: "char-1",
    serverTick: 10,
    elapsedSeconds: 2,
    areaId: "AR01",
    areaSeed: 1,
    isBossDoorLocked: false,
    isExitUnlocked: false,
    player: {
      id: "char-1",
      name: "Ashwalker",
      archetype: "ARCANIST",
      level: 5,
      experienceTotal: 0,
      currentLevelFloorXp: 0,
      nextLevelXp: 100,
      position: { x: 2, y: 2 },
      moveTarget: null,
      health: 200,
      maxHealth: 200,
      mana: 100,
      maxMana: 100,
      energyShield: 50,
      maxEnergyShield: 50,
      isAlive: true,
      inCombat: false,
      unspentAttributePoints: 0,
      unspentPassivePoints: 0,
      skillCooldowns: {},
      flaskCooldowns: {},
      activeCast: {
        skillId: "SKL001",
        skillName: "Fireball",
        skillNameKey: "loc.skill.skl001.name",
        elapsedSeconds: 0.25,
        totalSeconds: 0.5,
        targetPosition: { x: 4, y: 4 },
      },
    },
    monsters: [],
    groundLoot: [],
    floatingNumbers: [],
    visualPings: [],
    exploredBase64: null,
    recentAudioVfx: [],
    lastStatusToast: "Cast Fireball",
    lastStatusToastStructured: {
      messageKey: "toast.skill.cast",
      args: [{ value: "Fireball", key: "loc.skill.skl001.name" }],
    },
    interactives: [],
    trackedQuest: {
      questId: "QST_PROLOGUE_01",
      title: "Prologue: Ashen Fields",
      titleKey: "loc.qst.qst_prologue_01.title",
      status: "Active",
      targetAreaId: "AR01",
      turnInNpcName: "Reeve Odvar",
      objectiveSummary: "Open the Wayfarer Supply Cache (0/1)",
      objectiveKey: "loc.qst.obj.obj_pro_cache",
      objectiveCurrentCount: 0,
      objectiveRequiredCount: 1,
      isReadyToTurnIn: false,
      summaryKey: "loc.qst.qst_prologue_01.summary",
    },
    ...overrides,
  };
}

function makeCanvasSpy() {
  const texts: string[] = [];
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
    ellipse: vi.fn(),
    arc: vi.fn(),
    fill: vi.fn(),
    stroke: vi.fn(),
    strokeRect: vi.fn(),
    fillRect: vi.fn(),
    rect: vi.fn(),
    fillText: vi.fn((text: string) => {
      texts.push(text);
    }),
    drawImage: vi.fn(),
    measureText: vi.fn(() => ({ width: 48 })),
    setLineDash: vi.fn(),
    createLinearGradient: vi.fn(() => ({ addColorStop: vi.fn() })),
    createRadialGradient: vi.fn(() => ({ addColorStop: vi.fn() })),
    globalAlpha: 1,
    globalCompositeOperation: "source-over",
    fillStyle: "",
    strokeStyle: "",
    lineWidth: 1,
    lineCap: "butt",
    lineJoin: "miter",
    font: "",
    textAlign: "left",
  } as unknown as CanvasRenderingContext2D;
  return { ctx, texts };
}

afterEach(() => {
  clearServerLocaleCache();
});

describe("Brief 14: Vietnamese skill names, quest text, canvas wind-up labels and structured toasts", () => {
  it("renders HUD quest tracker in VI with counter and Ready-to-turn-in wording, and falls back to EN when key is missing", () => {
    hydrateServerLocale("en", EN_TABLE);
    hydrateServerLocale("vi", VI_TABLE);

    const tick = makeTick();
    const terrain = makeTerrain();
    const build = makeBuild();

    const htmlVi = renderToStaticMarkup(
      <HudTopBar
        instanceId="inst-1"
        lang="vi"
        connected
        terrain={terrain}
        tick={tick}
        build={build}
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
    expect(htmlVi).toContain(VI_TABLE["loc.qst.qst_prologue_01.title"]);
    expect(htmlVi).toContain(`${VI_TABLE["loc.qst.obj.obj_pro_cache"]} (0/1)`);

    // Ready to turn in: "Return to {npc}" and "Ready to turn in"
    expect(
      formatTrackedQuestObjective(
        {
          ...tick.trackedQuest!,
          status: "ReadyToTurnIn",
          isReadyToTurnIn: true,
          turnInNpcName: "Reeve Odvar",
        },
        terrain,
        "vi"
      )
    ).toBe("Quay lại gặp Reeve Odvar");
    expect(
      formatTrackedQuestObjective(
        {
          ...tick.trackedQuest!,
          status: "ReadyToTurnIn",
          isReadyToTurnIn: true,
          turnInNpcName: null,
        },
        terrain,
        "vi"
      )
    ).toBe("Sẵn sàng trả nhiệm vụ");

    // Missing key falls back to English text
    expect(
      formatTrackedQuestTitle(
        {
          ...tick.trackedQuest!,
          titleKey: "loc.qst.missing_key.title",
          title: "Fallback Quest Title",
        },
        "vi"
      )
    ).toBe("Fallback Quest Title");

    // Explore fallback from terrain payload
    expect(
      formatTrackedQuestObjective(
        null,
        makeTerrain({ questObjectiveKey: "quest.explore_complete" }),
        "vi"
      )
    ).toContain("THÁM HIỂM:");
  });

  it("renders canvas monster wind-up label and boss cast bar in VI, falls back to EN when missing, and switches immediately on lang toggle", () => {
    hydrateServerLocale("en", EN_TABLE);
    hydrateServerLocale("vi", VI_TABLE);

    const monster: MonsterTickDto = {
      id: "m1",
      templateId: "MON001",
      name: "Hollow Thrall",
      kind: "NormalMonster",
      rarity: "Normal",
      level: 1,
      position: { x: 4, y: 4 },
      health: 80,
      maxHealth: 100,
      isImmuneToDamage: false,
      dotCount: 0,
      bossPhase: 0,
      telegraphSkillName: "Strike",
      telegraphSkillNameKey: "loc.skill.basic_melee.name",
      telegraphRemainingSeconds: 0.25,
      telegraphTotalSeconds: 0.45,
      telegraphRadiusMeters: 2.0,
    };

    const tick = makeTick({ monsters: [monster] });
    const terrain = makeTerrain();
    const pal: Palette = { bg: "#000", floor: "#111", floorAlt: "#222", wall: "#333", accent: "#444", mote: "#555" };
    const w2s = (pt: { x: number; y: number }) => ({ x: 200 + pt.x * 20, y: 200 + pt.y * 20 });

    const viSpy = makeCanvasSpy();
    const enSpy = makeCanvasSpy();
    const missingSpy = makeCanvasSpy();
    const missingTick = makeTick({
      monsters: [{ ...monster, telegraphSkillName: "Void Slash", telegraphSkillNameKey: "loc.skill.missing.name" }],
    });
    vi.stubGlobal(
      "Image",
      class {
        decoding = "";
        src = "";
        complete = false;
        naturalWidth = 0;
        naturalHeight = 0;
        onload: (() => void) | null = null;
        onerror: (() => void) | null = null;
      }
    );
    try {
      renderEntityLayer(viSpy.ctx, 800, 600, 0.016, 1, tick, createRenderState(), DEFAULT_GAME_SETTINGS, { x: 2, y: 2 }, 32, 16, pal, [], undefined, w2s, terrain, false, "vi");
      renderEntityLayer(enSpy.ctx, 800, 600, 0.016, 1, tick, createRenderState(), DEFAULT_GAME_SETTINGS, { x: 2, y: 2 }, 32, 16, pal, [], undefined, w2s, terrain, false, "en");
      renderEntityLayer(missingSpy.ctx, 800, 600, 0.016, 1, missingTick, createRenderState(), DEFAULT_GAME_SETTINGS, { x: 2, y: 2 }, 32, 16, pal, [], undefined, w2s, terrain, false, "vi");
    } finally {
      vi.unstubAllGlobals();
    }
    expect(viSpy.texts).toContain(VI_TABLE["loc.skill.basic_melee.name"]);
    expect(enSpy.texts).toContain("Strike");
    expect(missingSpy.texts).toContain("Void Slash");

    // Boss cast bar switches immediately between VI and EN
    const boss: MonsterTickDto = {
      ...monster,
      id: "b1",
      templateId: "B01",
      name: "The Warlord",
      kind: "Boss",
      bossPhase: 1,
      bossMaxPhases: 3,
      telegraphSkillName: "Warlord's Cleave",
      telegraphSkillNameKey: "loc.skill.b01_cleave.name",
    };
    const bossVi = renderToStaticMarkup(<BossFrame lang="vi" boss={boss} />);
    const bossEn = renderToStaticMarkup(<BossFrame lang="en" boss={boss} />);
    expect(bossVi).toContain(`Đang tung: ${VI_TABLE["loc.skill.b01_cleave.name"]}`);
    expect(bossEn).toContain("Casting: Warlord&#x27;s Cleave");
  });

  it("renders structured skill/quest toasts in VI with EN fallback and preserves deduplication", () => {
    hydrateServerLocale("en", EN_TABLE);
    hydrateServerLocale("vi", VI_TABLE);

    expect(
      formatStatusToast(
        "vi",
        { messageKey: "toast.skill.cast", args: [{ value: "Fireball", key: "loc.skill.skl001.name" }] },
        "Cast Fireball"
      )
    ).toBe("Đã tung Hỏa Cầu");

    expect(
      formatStatusToast(
        "vi",
        {
          messageKey: "toast.skill.failed",
          args: [
            { value: "Fireball", key: "loc.skill.skl001.name" },
            { value: "OnCooldown", key: "toast.skill.fail.on_cooldown" },
          ],
        },
        "Fireball: OnCooldown"
      )
    ).toBe("Hỏa Cầu: Đang hồi chiêu");

    expect(
      formatStatusToast(
        "vi",
        {
          messageKey: "toast.quest.completed_xp",
          args: [
            { value: "Prologue: Ashen Fields", key: "loc.qst.qst_prologue_01.title" },
            { value: "150" },
          ],
        },
        "Completed quest: Prologue: Ashen Fields (+150 XP)"
      )
    ).toBe(`Hoàn thành nhiệm vụ: ${VI_TABLE["loc.qst.qst_prologue_01.title"]} (+150 XP)`);

    // Missing arg key falls back to English arg value
    expect(
      formatStatusToast(
        "vi",
        { messageKey: "toast.skill.cast", args: [{ value: "Arcane Spark", key: "loc.skill.missing.name" }] },
        "Cast Arcane Spark"
      )
    ).toBe("Đã tung Arcane Spark");

    // Plain toast (null structured) renders raw fallback
    expect(formatStatusToast("vi", null, "Plain message")).toBe("Plain message");

    // ToastStack switches visible toast immediately when lang toggles (non-suppressed toast)
    const toasts = [
      {
        id: 1,
        message: "Fireball: OnCooldown",
        structured: {
          messageKey: "toast.skill.failed",
          args: [
            { value: "Fireball", key: "loc.skill.skl001.name" },
            { value: "OnCooldown", key: "toast.skill.fail.on_cooldown" },
          ],
        },
        tone: "warn" as const,
      },
    ];
    expect(renderToStaticMarkup(<ToastStack toasts={toasts} lang="vi" onDismiss={() => {}} />)).toContain("Hỏa Cầu: Đang hồi chiêu");
    expect(renderToStaticMarkup(<ToastStack toasts={toasts} lang="en" onDismiss={() => {}} />)).toContain("Fireball: On cooldown");

    // Deduplication keeps working on raw status toast string
    expect(deduplicateToast("Cast Fireball", "Cast Fireball")).toBeNull();
    expect(deduplicateToast("Cast Fireball", "Fireball: OnCooldown")).toBe("Fireball: OnCooldown");
  });

  it("localizes HudActionBar, player cast bar, CharacterStatsTab, SkillTreeGraph, CharacterDrawer quests, NpcDialogueModal and displayNames, and notifies subscribers on hydrate", () => {
    const onLocaleUpdate = vi.fn();
    const unsub = subscribeServerLocale(onLocaleUpdate);
    hydrateServerLocale("en", EN_TABLE);
    hydrateServerLocale("vi", VI_TABLE);
    expect(onLocaleUpdate).toHaveBeenCalledTimes(2);
    unsub();

    expect(getSkillDisplayName("SKL001", sampleCatalog, "vi")).toBe("Hỏa Cầu");
    expect(getSkillDescription("SKL001", sampleCatalog, "vi")).toContain("Phóng quả cầu than hồng");
    expect(getSupportDisplayName("SUP001", sampleCatalog, "vi")).toBe("Tăng Sát Thương");

    const build = makeBuild();
    const tick = makeTick();

    const renderActionBar = (lang: UiLang) =>
      renderToStaticMarkup(
        <HudActionBar
          lang={lang}
          areaId="AR01"
          player={tick.player}
          build={build}
          catalog={sampleCatalog}
          settings={DEFAULT_GAME_SETTINGS}
          drawer={null}
          pendingPayoutCount={0}
          onToggleDrawer={() => {}}
          onExit={() => {}}
          onCastSkill={() => {}}
          onUseFlask={() => {}}
          onTownPortal={() => {}}
          onHoverSkillRange={() => {}}
          onOpenContextMenu={() => {}}
        />
      );
    expect(renderActionBar("vi")).toContain('aria-label="Hỏa Cầu"');
    expect(renderActionBar("vi")).toContain("Đang tung: Hỏa Cầu");
    expect(renderActionBar("en")).toContain('aria-label="Fireball"');
    expect(renderActionBar("en")).toContain("Casting: Fireball");

    const statsVi = renderToStaticMarkup(
      <CharacterStatsTab build={build} livePlayer={tick.player} busy={false} lang="vi" onApplyAttributes={async () => {}} />
    );
    expect(statsVi).toContain("Hỏa Cầu");

    const customizerVi = renderToStaticMarkup(
      <SkillBarCustomizer
        instanceId="inst-1"
        build={build}
        catalog={sampleCatalog}
        busy={false}
        lang="vi"
        onBuildUpdated={() => {}}
        onError={() => {}}
      />
    );
    expect(customizerVi).toContain("Hỏa Cầu");
    expect(customizerVi).toContain("Phóng quả cầu than hồng");
    expect(customizerVi).toContain("Tăng Sát Thương");

    const journalVi = renderToStaticMarkup(
      <CharacterDrawer
        instanceId="inst-1"
        build={build}
        catalog={sampleCatalog}
        livePlayer={tick.player}
        lang="vi"
        initialTab="quests"
        onBuildUpdated={() => {}}
        onClose={() => {}}
      />
    );
    expect(journalVi).toContain(VI_TABLE["loc.qst.qst_prologue_01.title"]);
    expect(journalVi).toContain(VI_TABLE["loc.qst.qst_prologue_01.summary"]);
    expect(journalVi).toContain(VI_TABLE["loc.qst.obj.obj_pro_cache"]);

    const npc: NpcDto = {
      id: "NPC_ODVAR",
      name: "Reeve Odvar",
      title: "Hearthfall Reeve",
      faction: "Hearthfall",
      areaId: "AR04",
      worldX: 0,
      worldY: 0,
      role: "Quest",
      spriteId: "NPC_ODVAR",
      lines: [{ id: "L1", voiceCode: "V1", text: "Hold the lamp." }],
    };
    const modalVi = renderToStaticMarkup(
      <NpcDialogueModal npc={npc} instanceId="inst-1" build={build} lang="vi" onClose={() => {}} />
    );
    expect(modalVi).toContain(VI_TABLE["loc.qst.qst_prologue_01.title"]);
    expect(modalVi).toContain(VI_TABLE["loc.qst.obj.obj_pro_cache"]);
  });
});

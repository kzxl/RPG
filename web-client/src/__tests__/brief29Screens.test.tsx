import { renderToStaticMarkup } from "react-dom/server";
import { beforeAll, describe, expect, it } from "vitest";
import {
  FallbackImage,
  fallbackImageReducer,
  getAreaVistaSources,
  getHeroSplashSources,
  LOBBY_BG_SOURCES,
  WORLD_MAP_SOURCES,
} from "../components/FallbackImage";
import { LoadingScreen, resolveVistaAreaIdFromHint } from "../components/LoadingScreen";
import { MapDrawer } from "../components/MapDrawer";
import { ToastStack, shouldShowToast, type ToastItem } from "../components/hud/ToastStack";
import {
  ATLAS_LABEL_LAYOUT,
  ATLAS_NODE_POSITIONS,
  WorldAtlasGraph,
  buildAtlasEdges,
  findAtlasRoute,
  findDirectionalAtlasTarget,
} from "../components/WorldAtlasGraph";
import { hydrateServerLocale } from "../i18n/uiText";

interface NodeFsLike {
  readFileSync: (path: URL, encoding: "utf8") => string;
}

let EN_LOCALE: Record<string, string> = {};
let VI_LOCALE: Record<string, string> = {};

function makeAll16Maps() {
  return Array.from({ length: 16 }, (_, idx) => {
    const num = idx + 1;
    const id = `AR${String(num).padStart(2, "0")}`;
    return {
      id,
      name: EN_LOCALE[`loc.map.${id.toLowerCase()}.name`] ?? id,
      nameKey: `loc.map.${id.toLowerCase()}.name`,
      kind: num >= 9 && num <= 14 ? "EndgameMap" : num === 2 || num === 7 ? "Dungeon" : "Campaign",
      recommendedLevel: num * 2,
      tileset: num === 4 || num === 15 || num === 16 ? "hub" : num === 6 || num === 9 ? "caldera" : "fields",
      bossId: num === 1 || num === 4 || num === 15 || num === 16 ? null : `B0${(num % 6) + 1}`,
      isHub: id === "AR04" || id === "AR15" || id === "AR16",
      isPinnacle: id === "AR14",
    };
  });
}

describe("Brief 29: character lobby, world map, travel, and toast filter", () => {
  beforeAll(async () => {
    const fsSpec = "node:fs";
    const fs = (await import(/* @vite-ignore */ fsSpec)) as NodeFsLike;
    EN_LOCALE = JSON.parse(fs.readFileSync(new URL("../../../data/locale_en.json", import.meta.url), "utf8"));
    VI_LOCALE = JSON.parse(fs.readFileSync(new URL("../../../data/locale_vi.json", import.meta.url), "utf8"));
  });

  it("makes all 16 areas reachable by keyboard (Tab buttons + directional arrow keys)", () => {
    hydrateServerLocale("en", EN_LOCALE);
    hydrateServerLocale("vi", VI_LOCALE);
    const all16 = makeAll16Maps();

    const html = renderToStaticMarkup(
      <WorldAtlasGraph
        maps={all16}
        selectedAreaId="AR04"
        currentAreaId="AR04"
        unlockedWaypointIds={all16.filter((m) => m.id !== "AR14").map((m) => m.id)}
        clearedAreaIds={["AR02"]}
        playerLevel={12}
        areaPopulation={{ AR04: 5 }}
        partyMembers={[]}
        filter="all"
        searchTerm=""
        lang="en"
        questTargetAreaIds={["AR06"]}
        onSelectArea={() => {}}
      />
    );

    const buttonMatches = html.match(/<button type="button" class="atlas-node-hit(?:\s+[^"]*)?"[^>]*>/g) ?? [];
    expect(buttonMatches).toHaveLength(16);
    for (const tag of buttonMatches) {
      expect(tag).not.toContain("disabled");
      expect(tag).not.toContain('tabindex="-1"');
      expect(tag).toContain("aria-label=");
    }
    // Painted-place nodes use diegetic state overlays & compact seals (no hiding medallions)
    expect(html).not.toContain("atlas-medallion-ring");
    expect(html).toContain("atlas-ground-ring");
    expect(html).toContain("atlas-current-pulse");
    expect(html).toContain("atlas-place-veil");
    expect(html).toContain("atlas-state-seal");
    expect(html).toContain("atlas-place-label");

    // Verify canonical painted landmark centres from Brief 31
    expect(ATLAS_NODE_POSITIONS.AR01).toEqual({ x: 9, y: 80 });
    expect(ATLAS_NODE_POSITIONS.AR02).toEqual({ x: 12.5, y: 26 });
    expect(ATLAS_NODE_POSITIONS.AR06).toEqual({ x: 30.5, y: 33 });
    expect(ATLAS_NODE_POSITIONS.AR14).toEqual({ x: 92, y: 86 });
    expect(ATLAS_NODE_POSITIONS.AR16).toEqual({ x: 69, y: 36 });

    // BFS over directional arrow keys starting from AR04 reaches all 16 areas
    const areaIds = all16.map((m) => m.id);
    const visited = new Set<string>(["AR04"]);
    const queue = ["AR04"];
    const keys = ["ArrowUp", "ArrowDown", "ArrowLeft", "ArrowRight"] as const;
    while (queue.length > 0) {
      const curr = queue.shift()!;
      for (const key of keys) {
        const next = findDirectionalAtlasTarget(ATLAS_NODE_POSITIONS, areaIds, curr, key);
        if (next && !visited.has(next)) {
          visited.add(next);
          queue.push(next);
        }
      }
    }
    expect(visited.size).toBe(16);
    for (const id of areaIds) {
      expect(visited.has(id), `Area ${id} must be reachable by arrow keys`).toBe(true);
    }

    // Shortest atlas route resolves from current area to distant pinnacle area
    const edges = buildAtlasEdges(all16);
    const route = findAtlasRoute(edges, "AR01", "AR14");
    expect(route[0]).toBe("AR01");
    expect(route[route.length - 1]).toBe("AR14");
    expect(route.length).toBeGreaterThanOrEqual(3);
  });

  it("keeps all 16 painted-place labels non-overlapping and unclipped at 1366x768 and 1920x1080 in EN and VI", () => {
    const all16 = makeAll16Maps();
    const viewports = [
      { name: "1366x768", mapW: 932, mapH: 524, fontPx: 10.5, labelH: 26 },
      { name: "1920x1080", mapW: 1320, mapH: 742, fontPx: 12, labelH: 28 },
    ];
    const locales = [
      { lang: "en", table: EN_LOCALE },
      { lang: "vi", table: VI_LOCALE },
    ];

    for (const vp of viewports) {
      for (const loc of locales) {
        const boxes = all16.map((m) => {
          const pos = ATLAS_NODE_POSITIONS[m.id];
          const layout = ATLAS_LABEL_LAYOUT[m.id] ?? { placement: "bottom", align: "center" };
          const label = loc.table[m.nameKey] ?? m.name;
          const cx = (pos.x / 100) * vp.mapW;
          const cy = (pos.y / 100) * vp.mapH;
          const hitHalfW = 0.055 * vp.mapW;
          const hitHalfH = 0.07 * vp.mapH;
          // 19px state seal + 5px gap + localized name width + 20px strip horizontal fade padding
          const labelW = 19 + 5 + label.length * vp.fontPx * 0.6 + 20;
          const left =
            layout.align === "left"
              ? cx - hitHalfW
              : layout.align === "right"
                ? cx + hitHalfW - labelW
                : cx - labelW / 2;
          const right = left + labelW;
          const top = layout.placement === "top" ? cy - hitHalfH - 1 - vp.labelH : cy + hitHalfH + 1;
          const bottom = top + vp.labelH;
          return { id: m.id, left, right, top, bottom };
        });

        // Include bottom-left Legend toggle so no area label overlaps it either
        const legendBox = { id: "LEGEND", left: 12, right: 108, top: vp.mapH - 40, bottom: vp.mapH - 12 };

        for (const box of boxes) {
          expect(box.left, `${vp.name} ${loc.lang} ${box.id} left`).toBeGreaterThanOrEqual(0);
          expect(box.right, `${vp.name} ${loc.lang} ${box.id} right`).toBeLessThanOrEqual(vp.mapW);
          expect(box.top, `${vp.name} ${loc.lang} ${box.id} top`).toBeGreaterThanOrEqual(0);
          expect(box.bottom, `${vp.name} ${loc.lang} ${box.id} bottom`).toBeLessThanOrEqual(vp.mapH);
          const hitsLegend =
            box.left < legendBox.right &&
            box.right > legendBox.left &&
            box.top < legendBox.bottom &&
            box.bottom > legendBox.top;
          expect(hitsLegend, `${vp.name} ${loc.lang}: ${box.id} overlaps Legend`).toBe(false);
        }

        for (let i = 0; i < boxes.length; i++) {
          for (let j = i + 1; j < boxes.length; j++) {
            const a = boxes[i];
            const b = boxes[j];
            const overlaps = a.left < b.right && a.right > b.left && a.top < b.bottom && a.bottom > b.top;
            expect(overlaps, `${vp.name} ${loc.lang}: ${a.id} overlaps ${b.id}`).toBe(false);
          }
        }
      }
    }
  });

  it("falls back cleanly when new lobby, hero splash, world map, or vista pictures are missing", () => {
    const all16 = makeAll16Maps();

    expect(LOBBY_BG_SOURCES[0]).toBe("/assets/ui/LOBBY_BG.webp");
    expect(LOBBY_BG_SOURCES.length).toBeGreaterThanOrEqual(2);

    expect(WORLD_MAP_SOURCES[0]).toBe("/assets/ui/WORLD_MAP.webp");
    expect(WORLD_MAP_SOURCES.length).toBeGreaterThanOrEqual(2);

    const heroes = ["ASHWALKER_MALE", "ASHWALKER_FEMALE", "ASSASSIN", "VANGUARD", "ARCANIST"] as const;
    for (const id of heroes) {
      const sources = getHeroSplashSources(id);
      expect(sources[0]).toBe(`/assets/ui/SPLASH_HERO_${id}.webp`);
      expect(sources[1]).toBe(`/assets/sprites/combatants/HERO_${id}.png`);
    }

    for (const m of all16) {
      const vistaSources = getAreaVistaSources(m.id, m.tileset);
      expect(vistaSources[0]).toBe(`/assets/ui/vistas/${m.id}.webp`);
      expect(vistaSources.some((u) => u.startsWith("/assets/biomes/ground_"))).toBe(true);
    }

    // FallbackImage renders primary source initially
    const sources = getHeroSplashSources("VANGUARD");
    const initialHtml = renderToStaticMarkup(
      <FallbackImage sources={sources} className="lobby-hero-splash" fallbackClassName="is-portrait-fallback" alt="Vanguard" />
    );
    expect(initialHtml).toContain('src="/assets/ui/SPLASH_HERO_VANGUARD.webp"');
    expect(initialHtml).toContain('data-fallback-index="0"');
    expect(initialHtml).not.toContain("is-portrait-fallback");

    // On missing primary picture, reducer advances cleanly to the existing portrait fallback, then exhausts safely
    const key = sources.join("|");
    let state = { sourcesKey: key, index: 0 };
    state = fallbackImageReducer(state, { type: "error" });
    expect(sources[state.index]).toBe("/assets/sprites/combatants/HERO_VANGUARD.png");

    state = fallbackImageReducer(state, { type: "error" });
    expect(sources[state.index]).toBeUndefined();

    // Switching hero resets fallback index back to 0
    const nextSources = getHeroSplashSources("ARCANIST");
    state = fallbackImageReducer(state, { type: "reset", sourcesKey: nextSources.join("|") });
    expect(state.index).toBe(0);
    expect(nextSources[state.index]).toBe("/assets/ui/SPLASH_HERO_ARCANIST.webp");

    // Empty source list renders nothing cleanly
    expect(renderToStaticMarkup(<FallbackImage sources={[]} alt="" />)).toBe("");

    // LoadingScreen uses area vista and displays area title during travel
    const loadingHtml = renderToStaticMarkup(
      <LoadingScreen
        overlay
        lang="en"
        progress={null}
        label="Entering the world..."
        vistaAreaId="AR06"
        vistaTileset="caldera"
        areaTitle="Cinderwatch Bastion"
        travelEyebrow="Traveling to"
      />
    );
    expect(loadingHtml).toContain('src="/assets/ui/vistas/AR06.webp"');
    expect(loadingHtml).toContain("Cinderwatch Bastion");
    expect(loadingHtml).toContain("Traveling to");

    // LoadingScreen resolves target area vista from localized stageHint when vistaAreaId is omitted
    expect(resolveVistaAreaIdFromHint("Cinderwatch Bastion", "en")).toBe("AR06");
    expect(resolveVistaAreaIdFromHint("Pháo Đài Trấn Hỏa", "vi")).toBe("AR06");
    const hintLoadingHtml = renderToStaticMarkup(
      <LoadingScreen
        overlay
        lang="vi"
        progress={0.6}
        label="Đang kết nối..."
        stageHint="Pháo Đài Trấn Hỏa"
      />
    );
    expect(hintLoadingHtml).toContain('src="/assets/ui/vistas/AR06.webp"');
    expect(hintLoadingHtml).toContain("has-vista");
  });

  it("renders full-screen MapDrawer with vista header, danger, boss, conditions, first-clear reward, and travel actions", () => {
    hydrateServerLocale("en", EN_LOCALE);
    const all16 = makeAll16Maps();

    const html = renderToStaticMarkup(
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
          unlockedWaypointIds: ["AR04", "AR06"],
          clearedAreaIds: [],
          completedActIds: [],
          currentAreaId: "AR06",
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
          maps: all16,
          components: [],
          currencies: [],
        }}
        onWorldUpdated={() => {}}
        onClose={() => {}}
        lang="en"
      />
    );

    expect(html).toContain("atlas-fullscreen-backdrop");
    expect(html).toContain("/assets/ui/WORLD_MAP.webp");
    expect(html).toContain("/assets/ui/vistas/AR06.webp");
    expect(html).toContain("Danger");
    expect(html).toContain("Conditions");
    expect(html).toContain("First-Clear Reward");
    expect(html).toContain("Travel (Shared)");
    expect(html).toContain("New Private Instance");
    expect(html).toContain("Legend");
  });

  it("filters out toast.skill.cast while preserving all other toasts", () => {
    hydrateServerLocale("en", EN_LOCALE);
    hydrateServerLocale("vi", VI_LOCALE);

    const castToast: ToastItem = {
      id: 1,
      message: "Cast Fireball",
      structured: { messageKey: "toast.skill.cast", args: [{ value: "Fireball", key: "loc.skill.skl001.name" }] },
      tone: "info",
    };
    const lootToast: ToastItem = {
      id: 2,
      message: "Picked up Flame Dust",
      structured: { messageKey: "toast.loot.picked_up", args: [{ value: "Flame Dust" }] },
      tone: "success",
    };
    const failToast: ToastItem = {
      id: 3,
      message: "Fireball: OnCooldown",
      structured: {
        messageKey: "toast.skill.failed",
        args: [
          { value: "Fireball", key: "loc.skill.skl001.name" },
          { value: "OnCooldown", key: "toast.skill.fail.on_cooldown" },
        ],
      },
      tone: "warn",
    };
    const plainToast: ToastItem = {
      id: 4,
      message: "Party invite accepted.",
      structured: null,
      tone: "info",
    };

    expect(shouldShowToast(castToast)).toBe(false);
    expect(shouldShowToast(lootToast)).toBe(true);
    expect(shouldShowToast(failToast)).toBe(true);
    expect(shouldShowToast(plainToast)).toBe(true);

    // Only cast toast -> ToastStack renders nothing at all
    expect(renderToStaticMarkup(<ToastStack toasts={[castToast]} lang="en" onDismiss={() => {}} />)).toBe("");
    expect(renderToStaticMarkup(<ToastStack toasts={[castToast]} lang="vi" onDismiss={() => {}} />)).toBe("");

    // Mixed toasts -> cast toast hidden, all 3 other toasts fill the 3 slots
    const mixedHtml = renderToStaticMarkup(
      <ToastStack toasts={[castToast, lootToast, failToast, plainToast]} lang="en" onDismiss={() => {}} />
    );
    expect(mixedHtml).not.toContain("Cast Fireball");
    expect(mixedHtml).toContain("Flame Dust");
    expect(mixedHtml).toContain("Fireball: On cooldown");
    expect(mixedHtml).toContain("Party invite accepted.");
  });
});

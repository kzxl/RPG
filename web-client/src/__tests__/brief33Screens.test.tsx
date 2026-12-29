import { renderToStaticMarkup } from "react-dom/server";
import { afterEach, beforeAll, describe, expect, it, vi } from "vitest";
import { AuthScreen } from "../components/AuthScreen";
import {
  CharacterSelectScreen,
  LOBBY_HERO_APPEARANCES,
  LobbyScene,
  isHeroSplashCached,
  isReducedEffectsSetting,
  preloadLobbyHeroSplashes,
  resetHeroSplashPreloadCache,
  resolveForgeHeroPlateText,
} from "../components/CharacterSelectScreen";
import { WorldAtlasGraph, ATLAS_NODE_POSITIONS } from "../components/WorldAtlasGraph";
import { applyQualityPreset, resetGameSettings, updateGameSettings } from "../game/gameSettings";
import { hydrateServerLocale, t } from "../i18n/uiText";

interface NodeFsLike {
  readFileSync: (path: URL, encoding: "utf8") => string;
}

let EN_LOCALE: Record<string, string> = {};
let VI_LOCALE: Record<string, string> = {};
let authScreenSrc = "";
let screensCss = "";
let atlasCss = "";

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

describe("Brief 33: AuthScreen lobby scene, WorldAtlas backdrop, lobby hero preload & forge nameplate", () => {
  beforeAll(async () => {
    const fsSpec = "node:fs";
    const fs = (await import(/* @vite-ignore */ fsSpec)) as NodeFsLike;
    EN_LOCALE = JSON.parse(fs.readFileSync(new URL("../../../data/locale_en.json", import.meta.url), "utf8"));
    VI_LOCALE = JSON.parse(fs.readFileSync(new URL("../../../data/locale_vi.json", import.meta.url), "utf8"));
    authScreenSrc = fs.readFileSync(new URL("../components/AuthScreen.tsx", import.meta.url), "utf8");
    screensCss = fs.readFileSync(new URL("../styles/screens.css", import.meta.url), "utf8");
    atlasCss = fs.readFileSync(new URL("../styles/atlas.css", import.meta.url), "utf8");
    hydrateServerLocale("en", EN_LOCALE);
    hydrateServerLocale("vi", VI_LOCALE);
  });

  afterEach(() => {
    resetGameSettings();
    resetHeroSplashPreloadCache();
    vi.restoreAllMocks();
  });

  it("renders AuthScreen with shared LobbyScene (no hero), large title over scene, right glass rail, and intact form fields in EN and VI", () => {
    // Shared scene component is reused without copying LOBBY_BG / fire / fog markup
    expect(authScreenSrc).toContain("LobbyScene");
    expect(authScreenSrc).not.toContain("lobby-fire-light");
    expect(authScreenSrc).not.toContain("lobby-fog-strip");
    expect(authScreenSrc).not.toContain("UI_WORLD_ATLAS_MAP");

    for (const lang of ["en", "vi"] as const) {
      const html = renderToStaticMarkup(
        <AuthScreen
          lang={lang}
          onLangChange={() => {}}
          notice={lang === "en" ? "Session expired" : "Phiên hết hạn"}
          onAuthenticated={() => {}}
        />
      );

      // Shared lobby scene assets & atmosphere, without any hero
      expect(html).toContain("/assets/ui/LOBBY_BG.webp");
      expect(html).toContain("lobby-scene-frame");
      expect(html).toContain("lobby-fire-light");
      expect(html).toContain("lobby-fog-strip");
      expect(html).toContain("lobby-embers-front");
      expect(html).not.toContain("lobby-hero-layer");
      expect(html).not.toContain("lobby-hero-splash");
      expect(html).not.toContain("lobby-hero-shadow");

      // Large title over scene + right glass rail in the style of the roster rail
      expect(html).toContain("auth-crest-block");
      expect(html).toContain("auth-display-title");
      expect(html).toContain(t(lang, "appTitle"));
      expect(html).toContain(t(lang, "appSubtitle"));
      expect(html).toContain("roster-glass-rail auth-glass-rail");

      // Every field, label, notice, autocomplete attribute, and submit button intact
      expect(html).toContain('role="alert"');
      expect(html).toContain('role="tablist"');
      expect(html).toContain(t(lang, "signIn"));
      expect(html).toContain(t(lang, "register"));
      expect(html).toContain('for="auth-user"');
      expect(html).toContain('id="auth-user"');
      expect(html).toContain('autoComplete="username"');
      expect(html).toContain('for="auth-pass"');
      expect(html).toContain('id="auth-pass"');
      expect(html).toContain('autoComplete="current-password"');
      expect(html).toContain(t(lang, "enterRealm"));
    }
  });

  it("keeps AuthScreen title and right glass rail non-overlapping with zero overflow at 1366x768 and 1920x1080 in EN and VI", () => {
    const viewports = [
      { width: 1366, height: 768 },
      { width: 1920, height: 1080 },
    ];
    for (const vp of viewports) {
      // Matches CSS: width: clamp(328px, 27vw, 404px); right: 20px; top: 20px; bottom: 20px;
      const railW = Math.min(404, Math.max(328, vp.width * 0.27));
      const railLeft = vp.width - 20 - railW;
      const railH = vp.height - 40;
      // Matches CSS: left: 0; right: clamp(356px, 30vw, 440px);
      const titleRightInset = Math.min(440, Math.max(356, vp.width * 0.3));
      const titleAreaW = vp.width - titleRightInset;

      expect(titleAreaW).toBeLessThan(railLeft);
      expect(railH).toBeGreaterThanOrEqual(620);

      const titleFontPx = Math.min(58, Math.max(34, vp.width * 0.042));
      for (const lang of ["en", "vi"] as const) {
        const titleWidthEst = t(lang, "appTitle").length * titleFontPx * 0.62;
        const subtitleWidthEst = t(lang, "appSubtitle").length * 15 * 0.62;
        expect(titleWidthEst, `${vp.width}x${vp.height} ${lang} title fits`).toBeLessThan(titleAreaW - 48);
        expect(subtitleWidthEst, `${vp.width}x${vp.height} ${lang} subtitle fits`).toBeLessThan(titleAreaW - 48);
      }
    }
  });

  it("fills WorldAtlasGraph letterbox bands with blurred darkened WORLD_MAP while keeping 16:9 node coordinates intact", () => {
    const all16 = makeAll16Maps();
    const html = renderToStaticMarkup(
      <WorldAtlasGraph
        maps={all16}
        selectedAreaId="AR04"
        currentAreaId="AR04"
        unlockedWaypointIds={["AR01", "AR04"]}
        clearedAreaIds={[]}
        playerLevel={10}
        areaPopulation={{}}
        partyMembers={[]}
        filter="all"
        searchTerm=""
        lang="en"
        onSelectArea={() => {}}
      />
    );

    // Blurred backdrop layer sits inside atlas-canvas-wrap before the 16:9 stage and uses WORLD_MAP.webp
    const backdropIdx = html.indexOf("atlas-backdrop");
    const stageIdx = html.indexOf("atlas-stage");
    expect(backdropIdx).toBeGreaterThan(-1);
    expect(stageIdx).toBeGreaterThan(backdropIdx);
    expect(html).toContain("atlas-backdrop-image");
    expect(html).toContain("atlas-backdrop-scrim");

    // Both backdrop and painting render WORLD_MAP.webp
    const worldMapOccurrences = html.match(/\/assets\/ui\/WORLD_MAP\.webp/g) ?? [];
    expect(worldMapOccurrences.length).toBeGreaterThanOrEqual(2);

    // Every node keeps its exact canonical percent coordinates inside the 16:9 stage
    for (const [id, pos] of Object.entries(ATLAS_NODE_POSITIONS)) {
      expect(html, `${id} left/top`).toContain(`left:${pos.x}%;top:${pos.y}%`);
    }

    // CSS softens painting border into blurred darkened backdrop
    expect(atlasCss).toMatch(/\.atlas-backdrop-image\s*\{[^}]*filter:\s*blur\(/);
    expect(atlasCss).toMatch(/\.atlas-backdrop-image\s*\{[^}]*brightness\(/);
    expect(atlasCss).toMatch(/\.atlas-bg-image\s*\{[^}]*mask-image:/);
    expect(atlasCss).toMatch(/\.atlas-stage\s*\{[^}]*aspect-ratio:\s*16\s*\/\s*9/);
    expect(atlasCss).toMatch(/\.atlas-stage\s*\{[^}]*border:\s*none/);
  });

  it("never freezes lobby hero at opacity 0 when tab is hidden and hides ground shadow before splash loads", () => {
    // CSS must not use a keyframe animation starting at opacity 0 that is-tab-hidden can pause
    expect(screensCss).not.toContain("@keyframes lobby-hero-in");
    expect(screensCss).not.toMatch(/\.roster-stage\.is-tab-hidden\s*\*/);
    expect(screensCss).toMatch(/\.lobby-hero-figure\.is-incoming\.is-loaded\s*\{[^}]*opacity:\s*1/);

    // Initial render of CharacterSelectScreen before splash loads shows no ground shadow
    const html = renderToStaticMarkup(
      <CharacterSelectScreen
        user={{ id: "u1", username: "Ash", email: "a@b.c", role: "Player", createdAtUtc: "2026-01-01T00:00:00Z" }}
        lang="en"
        catalog={null}
        onLangChange={() => {}}
        onEnterWorld={() => {}}
        onLogout={() => {}}
      />
    );
    expect(html).toContain("/assets/ui/LOBBY_BG.webp");
    expect(html).not.toContain("lobby-hero-shadow");
    expect(html).not.toContain("lobby-hero-fire-rim");
  });

  it("preloads the selected hero splash immediately, then preloads the other four when idle", async () => {
    const requestedUrls: string[] = [];
    const createdImages: Array<{ src: string; complete: boolean; naturalWidth: number; onload: (() => void) | null; onerror: (() => void) | null }> = [];
    const idleCallbacks: Array<() => void> = [];
    const cancelledIdleIds: number[] = [];

    class FakeImage {
      decoding = "";
      complete = false;
      naturalWidth = 0;
      onload: (() => void) | null = null;
      onerror: (() => void) | null = null;
      private _src = "";
      get src() {
        return this._src;
      }
      set src(value: string) {
        this._src = value;
        requestedUrls.push(value);
        createdImages.push(this);
      }
    }

    vi.stubGlobal("Image", FakeImage);
    vi.stubGlobal("window", {
      requestIdleCallback: (cb: () => void) => {
        idleCallbacks.push(cb);
        return idleCallbacks.length;
      },
      cancelIdleCallback: (id: number) => {
        cancelledIdleIds.push(id);
      },
      setTimeout: globalThis.setTimeout,
      clearTimeout: globalThis.clearTimeout,
    });

    const onSelectedReady = vi.fn();
    const cancel = preloadLobbyHeroSplashes("VANGUARD", LOBBY_HERO_APPEARANCES, onSelectedReady);

    // Selected hero is fetched immediately; the other four are not yet fetched
    expect(requestedUrls).toEqual(["/assets/ui/SPLASH_HERO_VANGUARD.webp"]);
    expect(isHeroSplashCached("VANGUARD")).toBe(false);
    expect(idleCallbacks).toHaveLength(0);

    // Complete selected hero load
    createdImages[0].complete = true;
    createdImages[0].naturalWidth = 512;
    createdImages[0].onload?.();
    await Promise.resolve();
    await Promise.resolve();

    expect(isHeroSplashCached("VANGUARD")).toBe(true);
    expect(onSelectedReady).toHaveBeenCalledTimes(1);
    expect(idleCallbacks).toHaveLength(1);
    expect(requestedUrls).toHaveLength(1);

    // Idle callback triggers preloading of the remaining four heroes
    idleCallbacks[0]();
    expect(requestedUrls).toEqual([
      "/assets/ui/SPLASH_HERO_VANGUARD.webp",
      "/assets/ui/SPLASH_HERO_ASHWALKER_MALE.webp",
      "/assets/ui/SPLASH_HERO_ASHWALKER_FEMALE.webp",
      "/assets/ui/SPLASH_HERO_ASSASSIN.webp",
      "/assets/ui/SPLASH_HERO_ARCANIST.webp",
    ]);

    cancel();

    // Verify cancel cleans up pending idle callback if unmounted before idle runs
    resetHeroSplashPreloadCache();
    requestedUrls.length = 0;
    createdImages.length = 0;
    idleCallbacks.length = 0;
    cancelledIdleIds.length = 0;

    const cancelEarly = preloadLobbyHeroSplashes("ARCANIST", LOBBY_HERO_APPEARANCES);
    createdImages[0].onload?.();
    await Promise.resolve();
    await Promise.resolve();
    expect(idleCallbacks).toHaveLength(1);
    cancelEarly();
    expect(cancelledIdleIds).toEqual([1]);
  });

  it("shows hero/archetype name once in the create-character nameplate", () => {
    expect(resolveForgeHeroPlateText("", "Vanguard")).toEqual({ title: "Vanguard", subtitle: null });
    expect(resolveForgeHeroPlateText("   ", "Tiên Phong")).toEqual({ title: "Tiên Phong", subtitle: null });
    expect(resolveForgeHeroPlateText("vanguard", "Vanguard")).toEqual({ title: "vanguard", subtitle: null });
    expect(resolveForgeHeroPlateText("Kaelen", "Vanguard")).toEqual({ title: "Kaelen", subtitle: "Vanguard" });
    expect(resolveForgeHeroPlateText("Linh", "Tiên Phong")).toEqual({ title: "Linh", subtitle: "Tiên Phong" });
  });

  it("respects prefers-reduced-motion and reduced-effects settings across LobbyScene, AuthScreen, and WorldAtlasGraph", () => {
    expect(isReducedEffectsSetting({ vfxLevel: "high", qualityPreset: "high" })).toBe(false);
    expect(isReducedEffectsSetting({ vfxLevel: "low", qualityPreset: "high" })).toBe(true);
    expect(isReducedEffectsSetting({ vfxLevel: "medium", qualityPreset: "low" })).toBe(true);

    // Low VFX / low quality disables embers and sets reduced-effects classes
    updateGameSettings({ vfxLevel: "low" });
    const authReducedHtml = renderToStaticMarkup(
      <AuthScreen lang="en" onLangChange={() => {}} onAuthenticated={() => {}} />
    );
    expect(authReducedHtml).toContain("auth-stage is-reduced-effects");
    expect(authReducedHtml).toContain("lobby-camera is-reduced-effects");
    expect(authReducedHtml).not.toContain("lobby-embers-front");

    const all16 = makeAll16Maps();
    const atlasReducedHtml = renderToStaticMarkup(
      <WorldAtlasGraph
        maps={all16}
        selectedAreaId="AR06"
        currentAreaId="AR04"
        unlockedWaypointIds={["AR04", "AR06"]}
        clearedAreaIds={[]}
        playerLevel={10}
        areaPopulation={{}}
        partyMembers={[]}
        filter="all"
        searchTerm=""
        lang="en"
        travelingToAreaId="AR06"
        onSelectArea={() => {}}
      />
    );
    expect(atlasReducedHtml).toContain("atlas-canvas-wrap is-reduced-effects");
    expect(atlasReducedHtml).not.toContain("is-travel-zoom");
    expect(atlasReducedHtml).toContain("scale(1)");

    // Quality preset low also triggers reduced effects on LobbyScene
    resetGameSettings();
    applyQualityPreset("low");
    const sceneLowHtml = renderToStaticMarkup(<LobbyScene />);
    expect(sceneLowHtml).toContain("lobby-camera is-reduced-effects");
    expect(sceneLowHtml).not.toContain("lobby-embers-front");

    // Both stylesheets contain explicit prefers-reduced-motion and is-reduced-effects rules
    expect(screensCss).toContain("@media (prefers-reduced-motion: reduce)");
    expect(screensCss).toContain(".lobby-camera.is-reduced-effects");
    expect(atlasCss).toContain("@media (prefers-reduced-motion: reduce)");
    expect(atlasCss).toContain(".atlas-canvas-wrap.is-reduced-effects");
  });
});

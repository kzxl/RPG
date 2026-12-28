import { useCallback, useEffect, useMemo, useRef, useState, type FormEvent, type ReactNode } from "react";
import { Globe, LogOut, Play, Plus, RefreshCw, Shield, Trash2 } from "lucide-react";
import { api } from "../api/client";
import type { CatalogResponse, ChannelSummaryDto, CharacterSummaryDto, EnterWorldResponse, UserProfileDto } from "../api/types";
import { getHeroPortraitUrl } from "../game/assetLoader";
import { getArchetypeLabel, getAreaDisplayName } from "../game/displayNames";
import { getGameSettings, subscribeGameSettings, type GameSettings } from "../game/gameSettings";
import { formatApiError, setSavedLang, t, type UiLang } from "../i18n/uiText";
import { FallbackImage, getHeroSplashSources, LOBBY_BG_SOURCES, normalizeHeroSplashId } from "./FallbackImage";
import { CrestIcon, OrnateDivider } from "./GameIcons";
import { ConfirmModal } from "./hud/ConfirmModal";
import { LoadingScreen, setPendingLoadingVista } from "./LoadingScreen";

interface Props {
  user: UserProfileDto;
  lang: UiLang;
  catalog: CatalogResponse | null;
  onLangChange: (lang: UiLang) => void;
  onEnterWorld: (session: EnterWorldResponse, isFirstGameLogin: boolean) => void;
  onOpenAdmin?: () => void;
  onLogout: () => void;
}

export const LOBBY_HERO_APPEARANCES = ["ASHWALKER_MALE", "ASHWALKER_FEMALE", "VANGUARD", "ASSASSIN", "ARCANIST"] as const;
const ENTER_PUSHIN_MS = 600;
const ENTER_REDUCED_MS = 220;
const CROSSFADE_MS = 340;
const IDLE_PRELOAD_TIMEOUT_MS = 1500;
const IDLE_PRELOAD_FALLBACK_MS = 220;

const preloadedSplashUrls = new Set<string>();
const inflightSplashPreloads = new Map<string, Promise<boolean>>();

export function resetHeroSplashPreloadCache(): void {
  preloadedSplashUrls.clear();
  inflightSplashPreloads.clear();
}

export function markHeroSplashLoaded(url: string): void {
  if (url) preloadedSplashUrls.add(url);
}

export function isHeroSplashCached(archetype: string): boolean {
  if (!archetype) return false;
  return getHeroSplashSources(archetype).some((url) => preloadedSplashUrls.has(url));
}

export function preloadImageUrl(url: string): Promise<boolean> {
  if (!url) return Promise.resolve(false);
  if (preloadedSplashUrls.has(url)) return Promise.resolve(true);
  if (typeof Image === "undefined") return Promise.resolve(false);
  const existing = inflightSplashPreloads.get(url);
  if (existing) return existing;

  const promise = new Promise<boolean>((resolve) => {
    const img = new Image();
    img.decoding = "async";
    const finish = (ok: boolean) => {
      if (ok) {
        preloadedSplashUrls.add(url);
      } else {
        inflightSplashPreloads.delete(url);
      }
      resolve(ok);
    };
    img.onload = () => finish(true);
    img.onerror = () => finish(false);
    img.src = url;
    if (img.complete && img.naturalWidth > 0) {
      finish(true);
    }
  });
  inflightSplashPreloads.set(url, promise);
  return promise;
}

export async function preloadHeroSplash(archetype: string): Promise<boolean> {
  const sources = getHeroSplashSources(archetype);
  for (const url of sources) {
    if (await preloadImageUrl(url)) return true;
  }
  return false;
}

type IdleCallbackWindow = Window & {
  requestIdleCallback?: (cb: () => void, opts?: { timeout: number }) => number;
  cancelIdleCallback?: (handle: number) => void;
};

/** Preload the selected hero splash immediately, then preload the remaining four when idle. */
export function preloadLobbyHeroSplashes(
  selectedArchetype: string,
  allArchetypes: readonly string[] = LOBBY_HERO_APPEARANCES,
  onSelectedReady?: () => void
): () => void {
  if (!selectedArchetype) return () => {};
  const selectedId = normalizeHeroSplashId(selectedArchetype);
  const others = allArchetypes.filter((id) => normalizeHeroSplashId(id) !== selectedId);
  let cancelled = false;
  let idleHandle: number | null = null;
  let timeoutHandle: number | null = null;

  const scheduleOthers = () => {
    if (cancelled || others.length === 0 || typeof window === "undefined") return;
    const startOthers = () => {
      if (cancelled) return;
      for (const id of others) {
        void preloadHeroSplash(id);
      }
    };
    const win = window as IdleCallbackWindow;
    if (typeof win.requestIdleCallback === "function") {
      idleHandle = win.requestIdleCallback(startOthers, { timeout: IDLE_PRELOAD_TIMEOUT_MS });
    } else {
      timeoutHandle = window.setTimeout(startOthers, IDLE_PRELOAD_FALLBACK_MS);
    }
  };

  void preloadHeroSplash(selectedId).then((ok) => {
    if (cancelled) return;
    if (ok) onSelectedReady?.();
    scheduleOthers();
  });

  return () => {
    cancelled = true;
    if (typeof window === "undefined") return;
    const win = window as IdleCallbackWindow;
    if (idleHandle !== null && typeof win.cancelIdleCallback === "function") {
      win.cancelIdleCallback(idleHandle);
    }
    if (timeoutHandle !== null) {
      window.clearTimeout(timeoutHandle);
    }
  };
}

export function isReducedEffectsSetting(settings: Pick<GameSettings, "vfxLevel" | "qualityPreset">): boolean {
  return settings.vfxLevel === "low" || settings.qualityPreset === "low";
}

function readPrefersReducedMotion(): boolean {
  return typeof window !== "undefined" && typeof window.matchMedia === "function"
    ? window.matchMedia("(prefers-reduced-motion: reduce)").matches
    : false;
}

export function usePrefersReducedMotion(): boolean {
  const [reduced, setReduced] = useState(readPrefersReducedMotion);
  useEffect(() => {
    if (typeof window === "undefined" || typeof window.matchMedia !== "function") return;
    const mq = window.matchMedia("(prefers-reduced-motion: reduce)");
    setReduced(mq.matches);
    const onChange = (e: MediaQueryListEvent) => setReduced(e.matches);
    if (typeof mq.addEventListener === "function") {
      mq.addEventListener("change", onChange);
      return () => mq.removeEventListener("change", onChange);
    }
    return undefined;
  }, []);
  return reduced;
}

export function useReducedEffects(): boolean {
  const [reduced, setReduced] = useState(() => isReducedEffectsSetting(getGameSettings()));
  useEffect(() => {
    setReduced(isReducedEffectsSetting(getGameSettings()));
    return subscribeGameSettings((next) => setReduced(isReducedEffectsSetting(next)));
  }, []);
  return reduced;
}

export interface LobbySceneProps {
  children?: ReactNode;
  className?: string;
}

/** Shared fullscreen 16:9 sanctuary scene (LOBBY_BG, brazier fire light, fog, vignette, rising embers). */
export function LobbyScene({ children, className }: LobbySceneProps) {
  const reducedMotion = usePrefersReducedMotion();
  const reducedEffects = useReducedEffects();
  const [tabHidden, setTabHidden] = useState(
    () => typeof document !== "undefined" && document.visibilityState === "hidden"
  );
  const cameraRef = useRef<HTMLDivElement | null>(null);
  const parallaxRafRef = useRef<number | null>(null);

  useEffect(() => {
    if (typeof document === "undefined") return;
    const onVisibility = () => setTabHidden(document.visibilityState === "hidden");
    document.addEventListener("visibilitychange", onVisibility);
    return () => document.removeEventListener("visibilitychange", onVisibility);
  }, []);

  useEffect(() => {
    const el = cameraRef.current;
    if (!el || tabHidden || reducedMotion || reducedEffects) {
      el?.style.setProperty("--px", "0");
      el?.style.setProperty("--py", "0");
      return;
    }

    let nextX = 0;
    let nextY = 0;
    const flush = () => {
      parallaxRafRef.current = null;
      el.style.setProperty("--px", nextX.toFixed(4));
      el.style.setProperty("--py", nextY.toFixed(4));
    };
    const onPointerMove = (e: PointerEvent) => {
      const w = Math.max(1, window.innerWidth);
      const h = Math.max(1, window.innerHeight);
      nextX = Math.max(-1, Math.min(1, (e.clientX / w - 0.5) * 2));
      nextY = Math.max(-1, Math.min(1, (e.clientY / h - 0.5) * 2));
      if (parallaxRafRef.current === null) {
        parallaxRafRef.current = window.requestAnimationFrame(flush);
      }
    };
    const onPointerLeave = () => {
      nextX = 0;
      nextY = 0;
      if (parallaxRafRef.current === null) {
        parallaxRafRef.current = window.requestAnimationFrame(flush);
      }
    };

    window.addEventListener("pointermove", onPointerMove, { passive: true });
    window.addEventListener("pointerleave", onPointerLeave);
    return () => {
      window.removeEventListener("pointermove", onPointerMove);
      window.removeEventListener("pointerleave", onPointerLeave);
      if (parallaxRafRef.current !== null) {
        window.cancelAnimationFrame(parallaxRafRef.current);
        parallaxRafRef.current = null;
      }
    };
  }, [tabHidden, reducedMotion, reducedEffects]);

  const frontEmbers = useMemo(
    () =>
      Array.from({ length: 20 }, (_, i) => ({
        left: `${(i * 31 + 5) % 96}%`,
        delay: `${-((i * 1.45) % 9)}s`,
        duration: `${7.5 + ((i * 2.7) % 5.5)}s`,
        size: `${2 + (i % 3)}px`,
      })),
    []
  );

  return (
    <div
      ref={cameraRef}
      className={[
        "lobby-camera",
        tabHidden ? "is-tab-hidden" : "",
        reducedEffects ? "is-reduced-effects" : "",
        className ?? "",
      ]
        .filter(Boolean)
        .join(" ")}
    >
      <div className="lobby-scene-frame">
        <div className="lobby-bg-layer" aria-hidden="true">
          <FallbackImage
            className="lobby-bg-art"
            fallbackClassName="is-map-fallback"
            sources={LOBBY_BG_SOURCES}
            alt=""
            aria-hidden="true"
          />
        </div>
        {/* Brazier fire flicker light pinned to picture x 18%, y 57% */}
        <div className="lobby-fire-light" aria-hidden="true" />
        <div className="lobby-fog-strip" aria-hidden="true" />
        {children}
      </div>

      <div className="lobby-vignette" aria-hidden="true" />

      {/* Foreground Rising Embers (omitted under reduced motion / reduced effects) */}
      {!reducedMotion && !reducedEffects && (
        <div className="lobby-embers-front" aria-hidden="true">
          {frontEmbers.map((e, i) => (
            <span
              key={i}
              style={{
                left: e.left,
                animationDelay: e.delay,
                animationDuration: e.duration,
                width: e.size,
                height: e.size,
              }}
            />
          ))}
        </div>
      )}
    </div>
  );
}

/** Resolve forge nameplate title & optional subtitle so hero/archetype name is never duplicated. */
export function resolveForgeHeroPlateText(name: string, archetypeLabel: string): { title: string; subtitle: string | null } {
  const trimmed = name.trim();
  if (!trimmed) {
    return { title: archetypeLabel, subtitle: null };
  }
  const sameAsArchetype = trimmed.toLowerCase() === archetypeLabel.toLowerCase();
  return {
    title: trimmed,
    subtitle: sameAsArchetype ? null : archetypeLabel,
  };
}

export function CharacterSelectScreen({
  user,
  lang,
  catalog,
  onLangChange,
  onEnterWorld,
  onOpenAdmin,
  onLogout,
}: Props) {
  const reducedMotion = usePrefersReducedMotion();
  const reducedEffects = useReducedEffects();
  const [characters, setCharacters] = useState<CharacterSummaryDto[]>([]);
  const [channels, setChannels] = useState<ChannelSummaryDto[]>([]);
  const [selectedChannelId, setSelectedChannelId] = useState("");
  const [selectedCharId, setSelectedCharId] = useState<string | null>(null);
  const [createMode, setCreateMode] = useState(false);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [busyId, setBusyId] = useState<string | null>(null);
  const [enterPhase, setEnterPhase] = useState<"idle" | "push-in" | "loading">("idle");
  const [, setSplashVersion] = useState(0);

  const [name, setName] = useState("");
  const [archetype, setArchetype] = useState<string>("ASHWALKER_MALE");
  const [sandbox, setSandbox] = useState(false);
  const [creating, setCreating] = useState(false);
  const [createError, setCreateError] = useState<string | null>(null);
  const [pendingDelete, setPendingDelete] = useState<CharacterSummaryDto | null>(null);

  const mountedRef = useRef(true);

  useEffect(() => {
    mountedRef.current = true;
    return () => {
      mountedRef.current = false;
    };
  }, []);

  const loadCharacters = useCallback(async (preferCharId?: string) => {
    setLoading(true);
    setError(null);
    try {
      const [list, realms] = await Promise.all([api.listCharacters(), api.listChannels()]);
      if (!mountedRef.current) return;
      const nextSelected =
        (preferCharId ? list.find((c) => c.id === preferCharId) : undefined) ??
        list[0] ??
        null;
      if (nextSelected?.archetype) {
        void preloadHeroSplash(nextSelected.archetype).then((ok) => {
          if (ok && mountedRef.current) setSplashVersion((v) => v + 1);
        });
      }
      setCharacters(list);
      setChannels(realms);
      setSelectedChannelId((current) =>
        current && realms.some((c) => c.id === current && c.loadStatus !== "Full")
          ? current
          : realms.find((c) => c.loadStatus !== "Full")?.id ?? ""
      );
      setSelectedCharId((current) => {
        if (preferCharId && list.some((c) => c.id === preferCharId)) return preferCharId;
        if (current && list.some((c) => c.id === current)) return current;
        return list[0]?.id ?? null;
      });
      if (list.length === 0) {
        setCreateMode(true);
      }
    } catch (err) {
      if (!mountedRef.current) return;
      setError(formatApiError(lang, err, "errLoadCharacters"));
    } finally {
      if (mountedRef.current) setLoading(false);
    }
  }, [lang]);

  useEffect(() => {
    void loadCharacters();
  }, [loadCharacters]);

  const selectedChar = characters.find((c) => c.id === selectedCharId) ?? characters[0] ?? null;
  const showForge = !loading && (createMode || characters.length === 0);
  const activeHeroKey = showForge ? `forge:${archetype}` : selectedChar ? `char:${selectedChar.id}:${selectedChar.archetype}` : "";
  const activeHeroArchetype = showForge ? archetype : selectedChar?.archetype ?? "";

  // Preload the selected hero splash immediately, then the other four when idle.
  useEffect(() => {
    if (!activeHeroArchetype) return;
    return preloadLobbyHeroSplashes(activeHeroArchetype, LOBBY_HERO_APPEARANCES, () => {
      if (mountedRef.current) setSplashVersion((v) => v + 1);
    });
  }, [activeHeroArchetype]);

  // Cross-fade state when switching characters or create-form appearances.
  const [displayedHero, setDisplayedHero] = useState<{ key: string; archetype: string } | null>(null);
  const [outgoingHero, setOutgoingHero] = useState<{ key: string; archetype: string } | null>(null);

  useEffect(() => {
    if (!activeHeroKey || !activeHeroArchetype) {
      setDisplayedHero(null);
      setOutgoingHero(null);
      return;
    }
    setDisplayedHero((prev) => {
      if (prev && prev.key !== activeHeroKey && isHeroSplashCached(prev.archetype)) {
        setOutgoingHero(prev);
      }
      return { key: activeHeroKey, archetype: activeHeroArchetype };
    });
  }, [activeHeroKey, activeHeroArchetype]);

  const displayedHeroLoaded = Boolean(displayedHero && isHeroSplashCached(displayedHero.archetype));
  const outgoingHeroLoaded = Boolean(outgoingHero && isHeroSplashCached(outgoingHero.archetype));
  const hasVisibleHero = displayedHeroLoaded || outgoingHeroLoaded;

  useEffect(() => {
    if (!outgoingHero) return;
    if (!displayedHeroLoaded) return;
    const delay = reducedMotion || reducedEffects ? 0 : CROSSFADE_MS;
    const id = window.setTimeout(() => setOutgoingHero(null), delay);
    return () => window.clearTimeout(id);
  }, [outgoingHero, displayedHeroLoaded, reducedMotion, reducedEffects]);

  const handleHeroSplashLoaded = useCallback((src: string) => {
    markHeroSplashLoaded(src);
    if (mountedRef.current) setSplashVersion((v) => v + 1);
  }, []);

  async function handleCreate(e: FormEvent) {
    e.preventDefault();
    setCreateError(null);
    setCreating(true);
    try {
      const created = await api.createCharacter(name.trim(), archetype, sandbox);
      setName("");
      setCreateMode(false);
      await loadCharacters(created?.id);
    } catch (err) {
      setCreateError(formatApiError(lang, err, "errCreateCharacter"));
    } finally {
      setCreating(false);
    }
  }

  async function handlePlay(charId: string) {
    if (enterPhase !== "idle") return;
    setSelectedCharId(charId);
    setBusyId(charId);
    setError(null);
    setEnterPhase("push-in");

    const charObj = characters.find((c) => c.id === charId);
    const areaMap = catalog?.maps.find((m) => m.id === charObj?.currentAreaId);
    setPendingLoadingVista(charObj?.currentAreaId, areaMap?.tileset);

    const pushMs = reducedMotion || reducedEffects ? ENTER_REDUCED_MS : ENTER_PUSHIN_MS;
    const isFirstGameLogin = !characters.some(
      (c) => c.playtimeSeconds > 0 || c.level > 1 || c.currentAreaId !== "AR01"
    );

    const pushDone = new Promise<void>((resolve) => {
      window.setTimeout(resolve, pushMs);
    });
    const enterPromise = api.enterWorld(charId, selectedChannelId || undefined);

    let apiSettled = false;
    enterPromise.then(
      () => {
        apiSettled = true;
      },
      () => {
        apiSettled = true;
      }
    );

    void pushDone.then(() => {
      if (mountedRef.current && !apiSettled) {
        setEnterPhase("loading");
      }
    });

    try {
      const [entered] = await Promise.all([enterPromise, pushDone]);
      if (!mountedRef.current) return;
      setPendingLoadingVista(
        entered.mapTerrain?.areaId ?? charObj?.currentAreaId,
        entered.mapTerrain?.tileset ?? areaMap?.tileset
      );
      setEnterPhase("loading");
      onEnterWorld(entered, isFirstGameLogin);
    } catch (err) {
      if (!mountedRef.current) return;
      setEnterPhase("idle");
      setError(formatApiError(lang, err, "errEnterWorld"));
    } finally {
      if (mountedRef.current) setBusyId(null);
    }
  }

  async function confirmDelete(char: CharacterSummaryDto) {
    setPendingDelete(null);
    setBusyId(char.id);
    setError(null);
    try {
      await api.deleteCharacter(char.id);
      await loadCharacters();
    } catch (err) {
      setError(formatApiError(lang, err, "errDeleteCharacter"));
    } finally {
      setBusyId(null);
    }
  }

  const pickLang = (next: UiLang) => {
    setSavedLang(next);
    onLangChange(next);
  };

  const selectedChannel = channels.find((c) => c.id === selectedChannelId) ?? channels[0] ?? null;
  const selectedChannelLoadClass = selectedChannel ? `load-${selectedChannel.loadStatus.toLowerCase()}` : "";
  const activeHeroSources = useMemo(
    () => (displayedHero ? getHeroSplashSources(displayedHero.archetype) : []),
    [displayedHero]
  );
  const outgoingHeroSources = useMemo(
    () => (outgoingHero ? getHeroSplashSources(outgoingHero.archetype) : []),
    [outgoingHero]
  );
  const selectedAreaMap = useMemo(
    () => catalog?.maps.find((m) => m.id === selectedChar?.currentAreaId) ?? null,
    [catalog?.maps, selectedChar?.currentAreaId]
  );
  const forgePlate = useMemo(
    () => resolveForgeHeroPlateText(name, getArchetypeLabel(archetype, lang)),
    [name, archetype, lang]
  );

  return (
    <div
      className={[
        "roster-stage",
        reducedEffects ? "is-reduced-effects" : "",
        enterPhase !== "idle" ? "is-entering" : "",
      ]
        .filter(Boolean)
        .join(" ")}
    >
      {/* Fullscreen Parallax Lobby Stage — hero & fire pinned to the 16:9 picture */}
      <LobbyScene>
        {/* Hero standing on the stone platform at picture x 40%, y 74% (beside the brazier) */}
        <div className="lobby-hero-layer" aria-hidden="true">
          <div className="lobby-hero-anchor">
            {hasVisibleHero && (
              <>
                <div className="lobby-hero-shadow" />
                <div className="lobby-hero-fire-rim" />
              </>
            )}
            {outgoingHero && outgoingHeroSources.length > 0 && (
              <div
                key={`out-${outgoingHero.key}`}
                className={`lobby-hero-figure is-outgoing ${displayedHeroLoaded ? "is-fading-out" : ""}`}
              >
                <FallbackImage
                  className="lobby-hero-splash"
                  fallbackClassName="is-portrait-fallback"
                  sources={outgoingHeroSources}
                  alt=""
                  aria-hidden="true"
                />
              </div>
            )}
            {displayedHero && activeHeroSources.length > 0 && (
              <div
                key={`in-${displayedHero.key}`}
                className={`lobby-hero-figure is-incoming ${displayedHeroLoaded ? "is-loaded" : "is-loading"}`}
              >
                <FallbackImage
                  className="lobby-hero-splash"
                  fallbackClassName="is-portrait-fallback"
                  sources={activeHeroSources}
                  loading="eager"
                  onLoaded={handleHeroSplashLoaded}
                  onAllFailed={() => setOutgoingHero(null)}
                  alt={getArchetypeLabel(displayedHero.archetype, lang)}
                />
              </div>
            )}
          </div>
        </div>
      </LobbyScene>

      <div className="lobby-enter-fade" aria-hidden="true" />

      {/* Slim Forged Top Bar with Compact Channel Select */}
      <header className="roster-topbar">
        <div className="roster-topbar-brand">
          <CrestIcon size={22} className="roster-topbar-crest" />
          <div>
            <h1 className="roster-topbar-title">{t(lang, "characterRoster")}</h1>
            <div className="roster-topbar-user">
              {t(lang, "signedInAs")} {user.username}
            </div>
          </div>
        </div>

        <div className="roster-topbar-actions">
          {channels.length > 0 && (
            <label className="topbar-channel-select-wrap">
              <span className={`realm-dot ${selectedChannelLoadClass}`} aria-hidden="true" />
              <span className="topbar-channel-label">{t(lang, "channel")}</span>
              <select
                className="input topbar-channel-select tabular"
                aria-label={t(lang, "realmChannels")}
                value={selectedChannelId}
                onChange={(e) => setSelectedChannelId(e.target.value)}
              >
                {channels.map((channel) => (
                  <option
                    key={channel.id}
                    value={channel.id}
                    disabled={channel.loadStatus === "Full"}
                  >
                    {channel.code} · {channel.name} ({channel.onlinePlayers}/{channel.maxPlayers})
                  </option>
                ))}
              </select>
            </label>
          )}

          <div className="filter-pills" aria-label={t(lang, "language")}>
            <Globe size={13} color="var(--text-muted)" />
            <button
              type="button"
              className={`filter-pill ${lang === "en" ? "active" : ""}`}
              onClick={() => pickLang("en")}
            >
              EN
            </button>
            <button
              type="button"
              className={`filter-pill ${lang === "vi" ? "active" : ""}`}
              onClick={() => pickLang("vi")}
            >
              VI
            </button>
          </div>
          {onOpenAdmin && user.role === "Admin" && (
            <button type="button" className="btn btn-sm" onClick={onOpenAdmin}>
              <Shield size={14} /> {t(lang, "adminOps")}
            </button>
          )}
          <button type="button" className="btn btn-sm" onClick={() => void loadCharacters()}>
            <RefreshCw size={14} /> {t(lang, "refresh")}
          </button>
          <button type="button" className="btn btn-sm" onClick={onLogout}>
            <LogOut size={14} /> {t(lang, "signOut")}
          </button>
        </div>
      </header>

      {/* Main Overlay: Hero Name/Play under platform + Slim Glass Panel on Right */}
      <main className="lobby-ui-layer">
        <section className="lobby-hero-plate" aria-label={t(lang, "hero")}>
          {!loading && !showForge && selectedChar && (
            <div className="hero-stage-info">
              <h2 className="hero-stage-name">{selectedChar.name}</h2>
              <div className="hero-stage-meta tabular">
                Lv.{selectedChar.level} · {getArchetypeLabel(selectedChar.archetype, lang)} ·{" "}
                {getAreaDisplayName(selectedChar.currentAreaId, catalog, lang)}
              </div>
              <div className="hero-stage-actions">
                <button
                  type="button"
                  className="btn btn-primary hero-play-btn"
                  disabled={busyId === selectedChar.id || enterPhase !== "idle"}
                  onClick={() => void handlePlay(selectedChar.id)}
                >
                  <Play size={16} />
                  {busyId === selectedChar.id || enterPhase !== "idle"
                    ? t(lang, "entering")
                    : t(lang, "play")}
                </button>
              </div>
            </div>
          )}

          {!loading && showForge && (
            <div className="hero-stage-info">
              <h2 className="hero-stage-name">{forgePlate.title}</h2>
              {forgePlate.subtitle && (
                <div className="hero-stage-meta">{forgePlate.subtitle}</div>
              )}
            </div>
          )}
        </section>

        {/* Right Slim Glass Panel (Character Roster or Create Form) */}
        <aside className={`roster-glass-rail ${showForge ? "is-forge" : ""}`}>
          {showForge ? (
            <form className="lobby-forge-form" onSubmit={handleCreate}>
              <div className="roster-rail-head">
                <h2 className="roster-rail-title">{t(lang, "createCharacter")}</h2>
              </div>
              <OrnateDivider />

              <div>
                <label className="field-label" htmlFor="char-name">
                  {t(lang, "characterName")}
                </label>
                <input
                  id="char-name"
                  className="input"
                  type="text"
                  value={name}
                  onChange={(e) => setName(e.target.value)}
                  minLength={2}
                  maxLength={24}
                  required
                  placeholder={t(lang, "charNamePlaceholder")}
                />
              </div>

              <div>
                <span className="field-label">{t(lang, "appearanceLabel")}</span>
                <div className="forge-medallions" role="group" aria-label={t(lang, "appearanceLabel")}>
                  {LOBBY_HERO_APPEARANCES.map((id) => (
                    <button
                      key={id}
                      type="button"
                      aria-pressed={archetype === id}
                      className={`forge-medallion ${archetype === id ? "active" : ""}`}
                      onClick={() => setArchetype(id)}
                    >
                      <img
                        className="forge-medallion-img"
                        src={getHeroPortraitUrl(id)}
                        alt={getArchetypeLabel(id, lang)}
                        decoding="async"
                      />
                      <span className="forge-medallion-label">{getArchetypeLabel(id, lang)}</span>
                    </button>
                  ))}
                </div>
                <div className="muted tiny-label forge-hint">{t(lang, "appearanceHint")}</div>
              </div>

              <label className="inline-icon-row checkbox-row">
                <input
                  type="checkbox"
                  checked={sandbox}
                  onChange={(e) => setSandbox(e.target.checked)}
                />
                <span>{t(lang, "sandboxStart")}</span>
              </label>

              {createError && (
                <div className="error-banner" role="alert">
                  {createError}
                </div>
              )}

              <div className="forge-form-actions">
                {characters.length > 0 && (
                  <button
                    type="button"
                    className="btn"
                    onClick={() => {
                      setCreateMode(false);
                      setCreateError(null);
                    }}
                  >
                    {t(lang, "cancel")}
                  </button>
                )}
                <button className="btn btn-primary forge-submit-btn" type="submit" disabled={creating}>
                  <Plus size={15} /> {t(lang, "createCharacter")}
                </button>
              </div>
            </form>
          ) : (
            <>
              <div className="roster-rail-head">
                <h2 className="roster-rail-title">{t(lang, "yourCharacters")}</h2>
                {!loading && characters.length > 0 && (
                  <span className="badge tabular">{characters.length}</span>
                )}
              </div>

              {error && (
                <div className="error-banner drawer-section-head" role="alert">
                  <span>{error}</span>
                  <button type="button" className="btn btn-sm" onClick={() => void loadCharacters()}>
                    {t(lang, "retry")}
                  </button>
                </div>
              )}

              <div className="roster-rail-list">
                {loading ? (
                  <>
                    <div className="skeleton-row" />
                    <div className="skeleton-row" />
                    <div className="skeleton-row" />
                  </>
                ) : characters.length === 0 ? (
                  <div className="roster-stage-empty">{t(lang, "noCharactersYet")}</div>
                ) : (
                  characters.map((c) => {
                    const isActive = selectedChar?.id === c.id;
                    return (
                      <div
                        key={c.id}
                        className={`roster-char-card ${isActive ? "active" : ""}`}
                        onDoubleClick={() => void handlePlay(c.id)}
                      >
                        <button
                          type="button"
                          className="roster-char-select"
                          aria-pressed={isActive}
                          onClick={() => {
                            setSelectedCharId(c.id);
                            setCreateMode(false);
                            setCreateError(null);
                          }}
                        >
                          <span className="roster-char-emblem">
                            <img
                              className="roster-char-avatar"
                              src={getHeroPortraitUrl(c.archetype)}
                              alt={getArchetypeLabel(c.archetype, lang)}
                              decoding="async"
                            />
                          </span>
                          <div className="roster-char-info">
                            <div className="roster-char-name">{c.name}</div>
                            <div className="roster-char-meta tabular">
                              Lv.{c.level} {getArchetypeLabel(c.archetype, lang)} ·{" "}
                              {getAreaDisplayName(c.currentAreaId, catalog, lang)}
                            </div>
                          </div>
                        </button>
                        <button
                          type="button"
                          className="roster-delete-btn"
                          disabled={busyId === c.id || enterPhase !== "idle"}
                          aria-label={`${t(lang, "deleteCharTitle")} ${c.name}`}
                          title={t(lang, "deleteCharTitle")}
                          onClick={() => setPendingDelete(c)}
                        >
                          <Trash2 size={13} />
                        </button>
                      </div>
                    );
                  })
                )}
              </div>

              <div className="roster-rail-footer">
                <button
                  type="button"
                  className="btn btn-primary roster-create-cta"
                  disabled={enterPhase !== "idle"}
                  onClick={() => {
                    setCreateMode(true);
                    setCreateError(null);
                  }}
                >
                  <Plus size={15} /> {t(lang, "createCharacter")}
                </button>
              </div>
            </>
          )}
        </aside>
      </main>

      {pendingDelete && (
        <ConfirmModal
          lang={lang}
          danger
          title={t(lang, "deleteCharTitle")}
          message={`${t(lang, "deleteCharMsg")} ${pendingDelete.name}?`}
          confirmLabel={t(lang, "deleteCharTitle")}
          onCancel={() => setPendingDelete(null)}
          onConfirm={() => void confirmDelete(pendingDelete)}
        />
      )}

      {enterPhase === "loading" && (
        <LoadingScreen
          overlay
          lang={lang}
          progress={0}
          label={t(lang, "loadingConnecting")}
          vistaAreaId={selectedChar?.currentAreaId}
          vistaTileset={selectedAreaMap?.tileset}
          areaTitle={
            selectedChar ? getAreaDisplayName(selectedChar.currentAreaId, catalog, lang) : undefined
          }
          stageHint={
            selectedChar ? getAreaDisplayName(selectedChar.currentAreaId, catalog, lang) : undefined
          }
        />
      )}
    </div>
  );
}

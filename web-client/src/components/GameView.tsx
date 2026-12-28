import { planInteraction, type PendingInteraction } from "../game/interaction";
import { useCallback, useEffect, useRef, useState } from "react";
import { api } from "../api/client";
import type {
  ActionWorldResponse,
  CatalogResponse,
  ChannelChatMessageDto,
  EnterWorldResponse,
  InventoryAndBuildSnapshot,
  LiveEventDto,
  MonsterTickDto,
  NpcDto,
  PartyDto,
  PartyInviteDto,
  StatusToastDto,
  SwitchChannelResponse,
  TrackedQuestSummaryDto,
} from "../api/types";
import { BASIC_ATTACK_SLOT, DEFAULT_BASIC_ATTACK_RANGE, planBasicAttack } from "../game/basicAttack";
import { hydrateCurrencyCatalog } from "../game/currencyDisplay";
import { getAreaDisplayName, getMonsterDisplayName } from "../game/displayNames";
import { cyclePerfOverlayMode, getGameSettings, persistGameSettings, subscribeGameSettings, updateGameSettings, type GameSettings } from "../game/gameSettings";
import { playSfx } from "../game/soundEngine";
import {
  markChapterSeen,
  PROLOGUE_CHAPTER,
  resolveChapterTrigger,
  unlockedChapterIds,
  type StoryChapterDef,
  type StoryChapterId,
} from "../game/story/actChapters";
import { markAccountIntroSeen, shouldShowFirstLoginIntro } from "../game/story/prologue";
import { preloadWorld } from "../game/worldPreload";
import { LoadingScreen } from "./LoadingScreen";
import { StoryCutscene } from "./StoryCutscene";
import {
  createRenderState,
  getCameraCenter,
  pickAt,
  screenToWorld,
} from "../game/isoRenderer";
import { useGameHubSession, type HubNavigateScreen } from "../hooks/useGameHubSession";
import { useGameLoop } from "../hooks/useGameLoop";
import { formatApiError, formatStatusToast, getSavedLang, hydrateServerLocale, subscribeServerLocale, t, tServer, type UiLang } from "../i18n/uiText";
import { OPEN_ATLAS_AREA_EVENT } from "./BestiaryCodexPanel";
import { CharacterDrawer } from "./CharacterDrawer";
import { ContextMenu, type ContextMenuState } from "./ContextMenu";
import { CrucibleDrawer } from "./CrucibleDrawer";
import { DeathSkullIcon, OrnateDivider } from "./GameIcons";
import { InventoryDrawer } from "./InventoryDrawer";
import { MapDrawer } from "./MapDrawer";
import { NpcDialogueModal } from "./NpcDialogueModal";
import { SettingsDrawer } from "./SettingsDrawer";
import { SocialEconomyDrawer, type EconomyTab } from "./SocialEconomyDrawer";
import { AreaEventBanner, type AreaBannerEvent } from "./hud/AreaEventBanner";
import { BossFrame, selectVisibleBoss } from "./hud/BossFrame";
import { ChatWidget } from "./hud/ChatWidget";
import { HudActionBar, type DrawerKind } from "./hud/HudActionBar";
import { HudTopBar } from "./hud/HudTopBar";
import { LiveEventBanner, type SystemAnnouncementBanner } from "./hud/LiveEventBanner";
import { SpireBanner } from "./hud/SpireBanner";
import { TargetFrame } from "./hud/TargetFrame";
import { ToastStack, type ToastItem, type ToastTone } from "./hud/ToastStack";
import { TownNpcBar } from "./hud/TownNpcBar";

interface Props {
  initialSession: EnterWorldResponse;
  userId: string;
  catalog: CatalogResponse | null;
  isFirstGameLogin?: boolean;
  onExitToRoster: () => void;
}

const MAX_TOASTS = 4;
const TOAST_TTL_MS = 4500;
const MIN_LOADING_MS = 1200;
const LOAD_TIMEOUT_MS = 15000;

export interface BuildRefreshCursor {
  areaId: string;
  trackedQuestKey: string;
}

export function getTrackedQuestRefreshKey(quest: TrackedQuestSummaryDto | null | undefined): string {
  if (!quest) return "";
  return `${quest.questId}|${quest.status}|${quest.isReadyToTurnIn ? "1" : "0"}`;
}

export function consumeBuildRefreshTrigger(
  cursor: BuildRefreshCursor,
  areaId: string,
  trackedQuestKey: string
): boolean {
  const changed = cursor.areaId !== areaId || cursor.trackedQuestKey !== trackedQuestKey;
  cursor.areaId = areaId;
  cursor.trackedQuestKey = trackedQuestKey;
  return changed;
}

export function upsertToastItem(
  prev: readonly ToastItem[],
  incoming: ToastItem,
  lang: UiLang,
  maxToasts = MAX_TOASTS
): { next: ToastItem[]; replacedIds: number[] } {
  const incomingKey = formatStatusToast(lang, incoming.structured, incoming.message).trim();
  const replacedIds: number[] = [];
  const deduped = prev.filter((item) => {
    const sameRaw = item.message === incoming.message;
    const sameRendered = formatStatusToast(lang, item.structured, item.message).trim() === incomingKey;
    if (sameRaw || sameRendered) {
      replacedIds.push(item.id);
      return false;
    }
    return true;
  });
  return {
    next: [...deduped, incoming].slice(-maxToasts),
    replacedIds,
  };
}

export function GameView({ initialSession, userId, catalog, isFirstGameLogin = false, onExitToRoster }: Props) {
  const instanceId = initialSession.instanceId;
  const [build, setBuild] = useState<InventoryAndBuildSnapshot>(initialSession.build);
  const [drawer, setDrawer] = useState<DrawerKind>(null);
  const [toasts, setToasts] = useState<ToastItem[]>([]);
  const [chat, setChat] = useState<ChannelChatMessageDto[]>(initialSession.recentChat ?? []);
  const [chatOpen, setChatOpen] = useState(false);
  const [unreadChat, setUnreadChat] = useState(0);
  const [inventoryOpen, setInventoryOpen] = useState(false);
  const [pendingPayoutCount, setPendingPayoutCount] = useState(0);
  const [respawnBusy, setRespawnBusy] = useState<"checkpoint" | "town" | null>(null);
  const [mapTab, setMapTab] = useState<"atlas" | "channels" | "spire">("atlas");
  const [charTab, setCharTab] = useState<"stats" | "passives" | "fishbone" | "skills" | "quests" | "codex">("stats");
  const [economyTab, setEconomyTab] = useState<EconomyTab>("market");
  const [lang, setLang] = useState<UiLang>(() => getSavedLang());
  const [, setLocaleRevision] = useState(0);
  const [settings, setSettings] = useState<GameSettings>(() => getGameSettings());
  const [ctxMenu, setCtxMenu] = useState<ContextMenuState | null>(null);
  const [party, setParty] = useState<PartyDto | null>(null);
  const [pendingInvites, setPendingInvites] = useState<PartyInviteDto[]>([]);
  const [areaNpcs, setAreaNpcs] = useState<NpcDto[]>([]);
  const [activeNpc, setActiveNpc] = useState<NpcDto | null>(null);
  const [cursorMode, setCursorMode] = useState<"crosshair" | "pointer" | "grab" | "talk">("crosshair");
  const [minimapExpanded, setMinimapExpanded] = useState(false);
  const [liveEvent, setLiveEvent] = useState<LiveEventDto | null>(null);
  const [announcement, setAnnouncement] = useState<SystemAnnouncementBanner | null>(null);
  const [evictedReason, setEvictedReason] = useState<string | null>(null);
  const [targetId, setTargetId] = useState<string | null>(null);
  const [isGamePaused, setIsGamePaused] = useState(false);

  const npcsRef = useRef<NpcDto[]>([]);
  const npcMarkersRef = useRef<Record<string, string> | undefined>(build.npcQuestMarkers);
  const langRef = useRef<UiLang>(lang);
  langRef.current = lang;
  const chatOpenRef = useRef(false);
  const drawerRef = useRef<DrawerKind>(drawer);
  const inventoryOpenRef = useRef(inventoryOpen);
  const activeNpcRef = useRef<NpcDto | null>(activeNpc);
  const ctxMenuRef = useRef<ContextMenuState | null>(ctxMenu);
  const minimapExpandedRef = useRef(minimapExpanded);
  const isDraggingMoveRef = useRef(false);
  const lastDragMoveMsRef = useRef(0);
  const pendingInteractionRef = useRef<PendingInteraction | null>(null);
  const basicAttackRef = useRef<{ targetId: string; held: boolean; standStill: boolean; lastSendMs: number; lastChaseMs: number } | null>(null);
  const settingsRef = useRef<GameSettings>(settings);
  const canvasRef = useRef<HTMLCanvasElement | null>(null);
  const minimapRef = useRef<HTMLCanvasElement | null>(null);
  const perfCanvasRef = useRef<HTMLCanvasElement | null>(null);
  const renderStateRef = useRef(createRenderState());
  const toastIdRef = useRef(1);
  const toastTimersRef = useRef<Map<number, number>>(new Map());

  drawerRef.current = drawer;
  inventoryOpenRef.current = inventoryOpen;
  activeNpcRef.current = activeNpc;
  ctxMenuRef.current = ctxMenu;
  minimapExpandedRef.current = minimapExpanded;

  const dismissToast = useCallback((id: number) => {
    const timer = toastTimersRef.current.get(id);
    if (timer !== undefined) {
      window.clearTimeout(timer);
      toastTimersRef.current.delete(id);
    }
    setToasts((prev) => prev.filter((item) => item.id !== id));
  }, []);

  const pushToast = useCallback((message: string, tone: ToastTone = "info", structured?: StatusToastDto | null) => {
    const clean = message.trim();
    if (!clean) return;
    const id = toastIdRef.current++;
    setToasts((prev) => {
      const { next, replacedIds } = upsertToastItem(
        prev,
        { id, message: clean, structured: structured ?? null, tone },
        langRef.current,
        MAX_TOASTS
      );
      for (const oldId of replacedIds) {
        const oldTimer = toastTimersRef.current.get(oldId);
        if (oldTimer !== undefined) {
          window.clearTimeout(oldTimer);
          toastTimersRef.current.delete(oldId);
        }
      }
      return next;
    });
    const timer = window.setTimeout(() => {
      toastTimersRef.current.delete(id);
      setToasts((prev) => prev.filter((item) => item.id !== id));
    }, TOAST_TTL_MS);
    toastTimersRef.current.set(id, timer);
  }, []);

  useEffect(() => {
    if (initialSession.worldTick.lastStatusToast) {
      pushToast(
        initialSession.worldTick.lastStatusToast,
        "info",
        initialSession.worldTick.lastStatusToastStructured
      );
    }
    const timers = toastTimersRef.current;
    return () => {
      for (const timer of timers.values()) window.clearTimeout(timer);
      timers.clear();
    };
  }, [initialSession.worldTick.lastStatusToast, initialSession.worldTick.lastStatusToastStructured, pushToast]);

  useEffect(() => subscribeServerLocale(() => setLocaleRevision((v) => v + 1)), []);

  useEffect(() => {
    npcMarkersRef.current = build.npcQuestMarkers;
  }, [build.npcQuestMarkers]);

  const prevDrawerRef = useRef<DrawerKind>(null);
  const prevInvOpenRef = useRef(false);
  useEffect(() => {
    const prev = prevDrawerRef.current;
    prevDrawerRef.current = drawer;
    if (drawer === prev) return;
    if (drawer) playSfx("UI_OPEN");
    else if (!inventoryOpenRef.current) playSfx("UI_CLOSE");
  }, [drawer]);

  useEffect(() => {
    const prev = prevInvOpenRef.current;
    prevInvOpenRef.current = inventoryOpen;
    if (inventoryOpen === prev) return;
    if (inventoryOpen) playSfx("UI_INVENTORY");
    else if (!drawerRef.current) playSfx("UI_CLOSE");
  }, [inventoryOpen]);

  useEffect(() => {
    settingsRef.current = settings;
  }, [settings]);

  useEffect(
    () =>
      subscribeGameSettings((next) => {
        settingsRef.current = next;
        setSettings(next);
      }),
    []
  );

  // Wheel zoom updates runtime settings immediately; localStorage persistence is debounced.
  const zoomPersistTimerRef = useRef<number | null>(null);
  useEffect(
    () => () => {
      if (zoomPersistTimerRef.current !== null) {
        window.clearTimeout(zoomPersistTimerRef.current);
        zoomPersistTimerRef.current = null;
        persistGameSettings();
      }
    },
    []
  );

  useEffect(() => {
    hydrateCurrencyCatalog(catalog?.canonicalCurrencies);
  }, [catalog]);

  useEffect(() => {
    let cancelled = false;
    void api
      .getLocale(lang)
      .then((res) => {
        if (!cancelled && res?.entries) hydrateServerLocale(lang, res.entries);
      })
      .catch(() => {});
    return () => {
      cancelled = true;
    };
  }, [lang]);

  useEffect(() => {
    void api.listPendingPayouts().then((items) => setPendingPayoutCount(items.length)).catch(() => {});
    void api
      .getMyParty(instanceId)
      .then((st) => {
        setParty(st.party);
        setPendingInvites(st.pendingInvites ?? []);
      })
      .catch(() => {});
  }, [instanceId]);

  const closeDrawer = useCallback(() => setDrawer(null), []);
  const closeInventory = useCallback(() => setInventoryOpen(false), []);
  const closeAllWindows = useCallback(() => {
    setDrawer(null);
    setInventoryOpen(false);
  }, []);
  const closeEconomyDrawer = useCallback(() => {
    setDrawer(null);
    void api.listPendingPayouts().then((items) => setPendingPayoutCount(items.length)).catch(() => {});
  }, []);
  const closeNpc = useCallback(() => setActiveNpc(null), []);

  // Locked lore "View on Atlas" (Codex lives inside CharacterDrawer, so it broadcasts instead of prop-drilling).
  useEffect(() => {
    const onOpenAtlasArea = () => {
      setMapTab("atlas");
      setDrawer("map");
    };
    window.addEventListener(OPEN_ATLAS_AREA_EVENT, onOpenAtlasArea);
    return () => window.removeEventListener(OPEN_ATLAS_AREA_EVENT, onOpenAtlasArea);
  }, []);
  const closeCtxMenu = useCallback(() => setCtxMenu(null), []);

  const refreshBuild = useCallback(async () => {
    try {
      const state = await api.getInstanceState(instanceId);
      setBuild(state.build);
    } catch {
      // ignore transient poll failures
    }
  }, [instanceId]);

  const openFromHub = useCallback((screen: HubNavigateScreen) => {
    const isWide = typeof window === "undefined" || window.innerWidth >= 1140;
    if (screen === "inventory") {
      setInventoryOpen(true);
      setDrawer((prev) => (prev === "map" || prev === "settings" || !isWide ? null : prev));
    } else if (screen === "quests") {
      if (!isWide) setInventoryOpen(false);
      setCharTab("quests");
      setDrawer("character");
    } else if (screen === "character") {
      if (!isWide) setInventoryOpen(false);
      setCharTab("stats");
      setDrawer("character");
    } else if (screen === "stash") {
      if (!isWide) setInventoryOpen(false);
      setEconomyTab("stash");
      setDrawer("economy");
    } else if (screen === "market") {
      if (!isWide) setInventoryOpen(false);
      setEconomyTab("market");
      setDrawer("economy");
    } else if (screen === "crucible") {
      if (!isWide) setInventoryOpen(false);
      setDrawer("crucible");
    } else {
      if (!isWide) setInventoryOpen(false);
      setDrawer(screen);
    }
  }, []);

  const [loadProgress, setLoadProgress] = useState(0);
  const [assetsReady, setAssetsReady] = useState(false);
  const [loadingVisible, setLoadingVisible] = useState(true);
  const [activeChapter, setActiveChapter] = useState<StoryChapterDef | null>(() =>
    shouldShowFirstLoginIntro({
      userId,
      characterId: initialSession.worldTick.characterId,
      isFirstGameLogin,
      level: initialSession.build.level,
      experienceTotal: initialSession.worldTick.player.experienceTotal,
      currentAreaId: initialSession.build.currentAreaId,
      clearedAreaCount: (initialSession.build.clearedAreaIds ?? []).length,
      unlockedWaypointCount: (initialSession.build.unlockedWaypointIds ?? []).length,
      allocatedPassiveCount: (initialSession.build.allocatedPassiveIds ?? []).length,
    })
      ? PROLOGUE_CHAPTER
      : null
  );
  const chapterAreaIdRef = useRef(initialSession.mapTerrain.areaId);
  const chapterUnlockedRef = useRef<readonly StoryChapterId[]>(unlockedChapterIds(initialSession.build));
  const loadingOpaqueRef = useRef(true);

  const { terrain, setTerrain, tick, setTick, connected, hubRef, terrainRef, tickRef, acknowledgeToast } = useGameHubSession({
    instanceId,
    initialSession,
    lang,
    chatOpenRef,
    suspendUiTicksRef: loadingOpaqueRef,
    onRefreshBuild: refreshBuild,
    onOpenDrawer: openFromHub,
    onToast: pushToast,
    onChatReceived: (message) => {
      setChat((old) => [...old.filter((m) => m.id !== message.id), message].slice(-60));
      if (!chatOpenRef.current) setUnreadChat((count) => count + 1);
    },
    onPartyUpdated: (nextParty) => {
      setParty(nextParty);
      if (nextParty) {
        setPendingInvites((prev) => prev.filter((i) => i.partyId !== nextParty.partyId));
      }
    },
    onPartyInvite: (invite) => {
      setPendingInvites((prev) => [...prev.filter((i) => i.inviteId !== invite.inviteId), invite]);
      pushToast(`${invite.fromName} ${t(lang, "invitedYou")}.`, "info");
    },
    onLiveEventUpdated: (ev) => {
      setLiveEvent(ev.isActive ? ev : null);
    },
    onSystemAnnouncement: (msg) => {
      setAnnouncement(msg);
    },
    onPayoutReceived: () => {
      setPendingPayoutCount((c) => c + 1);
    },
    onInstanceEvicted: (reason) => {
      setEvictedReason(reason || t(lang, "instanceEvicted"));
    },
  });

  const isLoadingOpaque = loadingVisible && !(assetsReady && connected);
  loadingOpaqueRef.current = isLoadingOpaque;
  useEffect(() => {
    let cancelled = false;
    const sleep = (ms: number) => new Promise((r) => window.setTimeout(r, ms));
    const started = performance.now();
    let lastReported = -1;
    let lastReportAt = 0;
    const reportProgress = (p: number) => {
      if (cancelled) return;
      const now = performance.now();
      if (p >= 1 || p - lastReported >= 0.04 || now - lastReportAt >= 80) {
        lastReported = p;
        lastReportAt = now;
        setLoadProgress(p);
      }
    };
    void Promise.race([preloadWorld(initialSession, reportProgress), sleep(LOAD_TIMEOUT_MS)])
      .then(() => sleep(Math.max(0, MIN_LOADING_MS - (performance.now() - started))))
      .then(() => {
        if (!cancelled) {
          setLoadProgress(1);
          setAssetsReady(true);
        }
      });
    return () => {
      cancelled = true;
    };
  }, [initialSession]);

  useEffect(() => {
    if (!isLoadingOpaque) {
      setTick(tickRef.current);
    }
  }, [isLoadingOpaque, setTick, tickRef]);

  const { pingMs, perf } = useGameLoop({
    canvasRef,
    minimapRef,
    perfCanvasRef,
    hubRef,
    terrainRef,
    tickRef,
    renderStateRef,
    settingsRef,
    npcsRef,
    npcMarkersRef,
    langRef,
    pausedRef: loadingOpaqueRef,
  });

  useEffect(() => {
    let cancelled = false;
    if (drawer === "character" && connected) {
      isDraggingMoveRef.current = false;
      void hubRef.current?.setPaused(true).then((active) => {
        if (!cancelled) setIsGamePaused(active);
      });
    } else {
      setIsGamePaused(false);
      if (connected) void hubRef.current?.setPaused(false);
    }
    return () => {
      cancelled = true;
    };
  }, [drawer, connected, hubRef]);

  useEffect(() => {
    return () => {
      void hubRef.current?.setPaused(false);
    };
  }, [hubRef]);

  useEffect(() => {
    let cancelled = false;
    setActiveNpc(null);
    void api
      .listNpcs(terrain.areaId)
      .then((list) => {
        if (cancelled) return;
        npcsRef.current = list;
        setAreaNpcs(list);
      })
      .catch(() => {
        if (cancelled) return;
        npcsRef.current = [];
        setAreaNpcs([]);
      });
    return () => {
      cancelled = true;
    };
  }, [terrain.areaId]);

  useEffect(() => {
    if (!activeChapter || loadingVisible) return;
    if (activeChapter.id === "PROLOGUE") {
      markAccountIntroSeen(userId, initialSession.worldTick.characterId);
    } else {
      markChapterSeen(initialSession.worldTick.characterId, activeChapter.id);
    }
  }, [activeChapter, initialSession.worldTick.characterId, loadingVisible, userId]);

  useEffect(() => {
    if (loadingVisible || activeChapter) return;
    const pending = resolveChapterTrigger({
      characterId: initialSession.worldTick.characterId,
      areaId: terrain.areaId,
      prevAreaId: chapterAreaIdRef.current,
      build,
      prevUnlockedIds: chapterUnlockedRef.current,
    });
    chapterAreaIdRef.current = terrain.areaId;
    chapterUnlockedRef.current = unlockedChapterIds(build);
    if (pending) {
      setActiveChapter(pending);
    }
  }, [activeChapter, build, initialSession.worldTick.characterId, loadingVisible, terrain.areaId]);

  const handleTownPortal = useCallback(() => {
    const curTerrain = terrainRef.current;
    const curTick = tickRef.current;
    const hasReturn = Boolean(curTick.player.townReturnAreaId ?? build.townReturnAreaId);
    if (curTerrain.isTown || ["AR04", "AR15", "AR16"].includes(curTerrain.areaId)) {
      if (hasReturn) hubRef.current?.returnFromHubPortal();
    } else {
      hubRef.current?.returnToHub();
    }
  }, [build.townReturnAreaId, hubRef, terrainRef, tickRef]);

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Alt") renderStateRef.current.altHeld = true;
      if (e.isComposing || e.keyCode === 229) return;
      const tag = (e.target as HTMLElement | null)?.tagName;
      if (tag === "INPUT" || tag === "TEXTAREA" || tag === "SELECT") return;

      const kb = settingsRef.current.keybindings;
      const key = e.key === " " ? " " : e.key.toLowerCase();

      if (key === "f1") {
        e.preventDefault();
        updateGameSettings({ perfOverlayMode: cyclePerfOverlayMode(settingsRef.current.perfOverlayMode) });
        return;
      }

      // Single-layer Escape close priority
      if (key === "escape") {
        if (ctxMenuRef.current) {
          setCtxMenu(null);
        } else if (activeNpcRef.current) {
          setActiveNpc(null);
        } else if (inventoryOpenRef.current) {
          setInventoryOpen(false);
        } else if (drawerRef.current) {
          setDrawer(null);
        } else if (chatOpenRef.current) {
          chatOpenRef.current = false;
          setChatOpen(false);
        } else if (minimapExpandedRef.current) {
          setMinimapExpanded(false);
        }
        return;
      }

      const isWide = typeof window === "undefined" || window.innerWidth >= 1140;

      if (key === kb.bag) {
        void refreshBuild();
        setInventoryOpen((prev) => {
          const next = !prev;
          if (next) {
            setDrawer((d) => (d === "map" || d === "settings" || !isWide ? null : d));
          }
          return next;
        });
        return;
      }
      if (key === kb.hero) {
        void refreshBuild();
        if (!isWide) setInventoryOpen(false);
        setCharTab("stats");
        setDrawer((prev) => (prev === "character" ? null : "character"));
        return;
      }
      if (key === kb.passives) {
        void refreshBuild();
        if (!isWide) setInventoryOpen(false);
        setCharTab("passives");
        setDrawer("character");
        return;
      }
      if (key === kb.skills) {
        void refreshBuild();
        if (!isWide) setInventoryOpen(false);
        setCharTab("skills");
        setDrawer("character");
        return;
      }
      if (key === kb.quests) {
        void refreshBuild();
        if (!isWide) setInventoryOpen(false);
        setCharTab("quests");
        setDrawer("character");
        return;
      }
      if (key === kb.map) {
        e.preventDefault();
        void refreshBuild();
        setInventoryOpen(false);
        setMapTab("atlas");
        setDrawer((prev) => (prev === "map" ? null : "map"));
        return;
      }
      if (key === kb.toggleMap) {
        e.preventDefault();
        setMinimapExpanded((v) => !v);
        return;
      }
      if (key === kb.market) {
        void refreshBuild();
        if (!isWide) setInventoryOpen(false);
        setEconomyTab("market");
        setDrawer((prev) => (prev === "economy" ? null : "economy"));
        return;
      }

      // Block combat hotkeys when a modal, drawer, NPC dialog, or death overlay is active
      if (drawerRef.current || inventoryOpenRef.current || activeNpcRef.current || !tickRef.current.player.isAlive) {
        return;
      }

      if (key === kb.townPortal) {
        if (!e.repeat) handleTownPortal();
      } else if (key === kb.quickLoot) {
        if (!e.repeat) hubRef.current?.quickInteract("Common");
      } else if (key === kb.forceMove) {
        e.preventDefault();
        const target = renderStateRef.current.hoverWorld;
        if (target) hubRef.current?.forceMove(target.x, target.y);
      } else if (key === kb.flaskLife) {
        if (!e.repeat) hubRef.current?.useFlask("Life");
      } else if (key === kb.flaskMana) {
        if (!e.repeat) hubRef.current?.useFlask("Mana");
      } else {
        const slotKeys = [kb.skill1, kb.skill2, kb.skill3, kb.skill4, kb.skill5, kb.skill6, kb.skill7, kb.skill8];
        const idx = slotKeys.indexOf(key);
        if (idx >= 0 && !e.repeat) {
          const target = renderStateRef.current.hoverWorld;
          const selected = renderStateRef.current.selectedTargetId ?? renderStateRef.current.hoveredTargetId;
          if (selected) {
            pendingInteractionRef.current = null;
            hubRef.current?.castSkillOnTarget(idx + 1, selected, target?.x ?? null, target?.y ?? null, e.shiftKey);
          } else {
            pendingInteractionRef.current = null;
            hubRef.current?.castSkillWithOptions(idx + 1, target?.x ?? null, target?.y ?? null, e.shiftKey);
          }
        }
      }
    };
    const onKeyUp = (e: KeyboardEvent) => {
      if (e.key === "Alt") renderStateRef.current.altHeld = false;
    };
    const onBlur = () => {
      renderStateRef.current.altHeld = false;
    };
    window.addEventListener("keydown", onKeyDown);
    window.addEventListener("keyup", onKeyUp);
    window.addEventListener("blur", onBlur);
    return () => {
      window.removeEventListener("keydown", onKeyDown);
      window.removeEventListener("keyup", onKeyUp);
      window.removeEventListener("blur", onBlur);
    };
  }, [handleTownPortal, hubRef, refreshBuild, tickRef]);

  const toggleChat = useCallback(() => {
    setChatOpen((open) => {
      const next = !open;
      chatOpenRef.current = next;
      if (next) setUnreadChat(0);
      return next;
    });
  }, []);

  const closeChat = useCallback(() => {
    chatOpenRef.current = false;
    setChatOpen(false);
  }, []);

  // The camera follows the hero, so a still cursor keeps pointing at new ground while LMB is held.
  useEffect(() => {
    const id = window.setInterval(() => {
      const sp = renderStateRef.current.pointerScreen;
      const canvas = canvasRef.current;
      if (!isDraggingMoveRef.current || !settingsRef.current.holdLmbMove || !sp || !canvas) return;
      if (performance.now() - lastDragMoveMsRef.current < 85) return;
      const rect = canvas.getBoundingClientRect();
      const w = pointerToWorld(rect.left + sp.x, rect.top + sp.y);
      if (!w) return;
      lastDragMoveMsRef.current = performance.now();
      hubRef.current?.moveTo(w.x, w.y);
    }, 45);
    return () => window.clearInterval(id);
  }, []);

  const executeInteraction = useCallback((p: PendingInteraction) => {
    if (tickRef.current.player.moveTarget) hubRef.current?.stopAction();
    if (p.kind === "loot") hubRef.current?.pickupLoot(p.id);
    if (p.kind === "interactive") hubRef.current?.interactObject(p.id);
    if (p.kind === "portal") {
      if (p.id.startsWith("exit:") && p.id.length > 5) {
        const destAreaId = p.id.slice(5);
        void api
          .travelWaypoint(instanceId, destAreaId)
          .then((res) => handleWorldUpdatedRef.current(res))
          .catch((err: unknown) => pushToast(formatApiError(langRef.current, err, "errActionFailed"), "error"));
      } else {
        hubRef.current?.useExitPortal();
      }
    }
    if (p.kind === "npc") setActiveNpc(npcsRef.current.find(n => n.id === p.id) ?? null);
  }, [hubRef, instanceId, pushToast, tickRef]);

  const startInteraction = useCallback((kind: PendingInteraction["kind"], id: string, position: { x: number; y: number }) => {
    const tick = tickRef.current;
    basicAttackRef.current = null;
    isDraggingMoveRef.current = false;
    const next: PendingInteraction = { kind, id, position, areaId: tick.areaId, areaSeed: tick.areaSeed };
    const plan = planInteraction(next, tick.player.position, tick.player.isAlive, tick.areaId, tick.areaSeed, true);
    if (plan === "act") {
      pendingInteractionRef.current = null;
      executeInteraction(next);
      return;
    }
    if (plan === "walk") {
      hubRef.current?.moveTo(position.x, position.y);
      next.orderRevision = hubRef.current?.orderRevision;
      next.startedAtMs = performance.now();
      next.lastPosition = { x: tick.player.position.x, y: tick.player.position.y };
      next.moveObserved = false;
      pendingInteractionRef.current = next;
    }
  }, [executeInteraction, hubRef, tickRef]);

  useEffect(() => {
    const id = window.setInterval(() => {
      const p = pendingInteractionRef.current;
      const tick = tickRef.current;
      if (activeNpcRef.current && (!tick.player.isAlive || activeNpcRef.current.areaId !== tick.areaId || Math.hypot(tick.player.position.x - activeNpcRef.current.worldX, tick.player.position.y - activeNpcRef.current.worldY) > 3)) setActiveNpc(null);
      if (!p) return;
      const available = p.kind === "loot" ? tick.groundLoot.some(l => l.itemInstanceId === p.id)
        : p.kind === "npc" ? npcsRef.current.some(n => n.id === p.id)
        : p.kind === "portal" ? (p.id === "exit" ? !!terrainRef.current?.exitPortalPosition : !!terrainRef.current?.exitPortalPositions?.[p.id.replace(/^exit:/, "")])
        : tick.interactives.some(o => o.id === p.id && !o.isActivated) || (tick.breakables ?? []).some(b => b.id === p.id && !b.isBroken);
      const plan = planInteraction(
        p,
        tick.player.position,
        tick.player.isAlive,
        tick.areaId,
        tick.areaSeed,
        available,
        hubRef.current?.orderRevision,
        tick.player.moveTarget ?? null,
        performance.now()
      );
      if (plan === "walk") return;
      pendingInteractionRef.current = null;
      if (plan === "cancel") return;
      executeInteraction(p);
    }, 45);
    return () => window.clearInterval(id);
  }, [executeInteraction, hubRef, terrainRef, tickRef]);

  // Basic attack: walk into weapon range of the locked target, then swing on the server's cadence while LMB is held.
  useEffect(() => {
    const id = window.setInterval(() => {
      const atk = basicAttackRef.current;
      if (!atk) return;
      const tick = tickRef.current;
      const target = tick.monsters.find((m) => m.id === atk.targetId && m.health > 0);
      if (!target || !tick.player.isAlive) {
        basicAttackRef.current = null;
        return;
      }
      const now = performance.now();
      const range = tick.player.basicAttackRangeMeters ?? DEFAULT_BASIC_ATTACK_RANGE;
      const cooldown = tick.player.skillCooldowns[String(BASIC_ATTACK_SLOT)] ?? 0;
      const plan = planBasicAttack(tick.player.position, target.position, range, cooldown, atk.standStill);
      if (plan === "chase") {
        if (now - atk.lastChaseMs < 150) return;
        atk.lastChaseMs = now;
        hubRef.current?.moveTo(target.position.x, target.position.y);
        return;
      }
      if (plan === "wait") {
        if (atk.standStill && !atk.held) basicAttackRef.current = null;
        return;
      }
      if (now - atk.lastSendMs < 150) return;
      if (tick.player.moveTarget) hubRef.current?.stopAction();
      atk.lastSendMs = now;
      pendingInteractionRef.current = null;
      hubRef.current?.castSkillOnTarget(BASIC_ATTACK_SLOT, target.id, target.position.x, target.position.y, true);
      if (!atk.held) basicAttackRef.current = null;
    }, 45);
    return () => window.clearInterval(id);
  }, []);

  function pointerToWorld(clientX: number, clientY: number) {
    const canvas = canvasRef.current;
    if (!canvas) return null;
    const rect = canvas.getBoundingClientRect();
    const cam = getCameraCenter(renderStateRef.current, tickRef.current);
    const cfg = settingsRef.current;
    const shake = renderStateRef.current.pickOffset;
    return screenToWorld(clientX - rect.left - shake.x, clientY - rect.top - shake.y, cam, rect.width, rect.height, renderStateRef.current.smoothZoom ?? cfg.cameraZoom, cfg.isoPitch);
  }

  function estimateSkillRangeMeters(skillId: string | undefined): number {
    const def = skillId ? catalog?.skills.find((s) => s.id === skillId) : undefined;
    if (!def) return 11.5;
    if (typeof def.rangeMeters === "number" && def.rangeMeters > 0) return def.rangeMeters;
    if (def.tags.some((tag) => tag.toLowerCase() === "melee")) return 3.5;
    if (def.tags.some((tag) => tag.toLowerCase() === "cone" || tag.toLowerCase() === "line")) return 6.5;
    return 11.5;
  }

  async function handleExit() {
    await hubRef.current?.disconnect();
    onExitToRoster();
  }

  const handleBuildUpdated = useCallback((next: InventoryAndBuildSnapshot, msg: string) => {
    setBuild(next);
    acknowledgeToast(next.lastStatusToast, next.lastStatusToastSequence);
    pushToast(msg, "info", next.lastStatusToastStructured);
  }, [acknowledgeToast, pushToast]);

  function handleWorldUpdated(res: ActionWorldResponse) {
    terrainRef.current = res.mapTerrain;
    tickRef.current = res.worldTick;
    setTerrain(res.mapTerrain);
    setTick(res.worldTick);
    setBuild(res.build);
    acknowledgeToast(
      res.worldTick.lastStatusToast || res.build.lastStatusToast || res.message,
      res.worldTick.lastStatusToastSequence ?? res.build.lastStatusToastSequence
    );
    pushToast(
      res.message,
      "info",
      res.messageStructured ?? res.worldTick.lastStatusToastStructured ?? res.build.lastStatusToastStructured
    );
  }
  const handleWorldUpdatedRef = useRef(handleWorldUpdated);
  handleWorldUpdatedRef.current = handleWorldUpdated;

  async function handleRespawnCheckpoint() {
    if (respawnBusy) return;
    setRespawnBusy("checkpoint");
    try {
      const res = await api.respawn(instanceId);
      handleWorldUpdated(res);
    } catch (err) {
      pushToast(formatApiError(lang, err, "respawnCheckpoint"), "error");
    } finally {
      setRespawnBusy(null);
    }
  }

  async function handleRespawnInTown() {
    if (respawnBusy) return;
    setRespawnBusy("town");
    try {
      const res = await api.respawnInTown(instanceId);
      handleWorldUpdated(res);
    } catch (err) {
      pushToast(formatApiError(lang, err, "respawnTown"), "error");
    } finally {
      setRespawnBusy(null);
    }
  }

  async function handleChannelSwitched(res: SwitchChannelResponse) {
    await hubRef.current?.syncChannelGroup();
    terrainRef.current = res.mapTerrain;
    tickRef.current = res.worldTick;
    setTerrain(res.mapTerrain);
    setTick(res.worldTick);
    setBuild(res.build);
    setChat(res.recentChat.slice(-60));
    acknowledgeToast(
      res.worldTick.lastStatusToast || res.build.lastStatusToast || res.message,
      res.worldTick.lastStatusToastSequence ?? res.build.lastStatusToastSequence
    );
    pushToast(res.message, "info", res.messageStructured);
  }

  const prevAchIdsRef = useRef<Set<string>>(new Set(initialSession.build.unlockedAchievementIds ?? []));
  useEffect(() => {
    const currentIds = build.unlockedAchievementIds ?? [];
    for (const achId of currentIds) {
      if (!prevAchIdsRef.current.has(achId)) {
        prevAchIdsRef.current.add(achId);
        const ach = catalog?.achievements?.find((a) => a.id === achId);
        const achTitle = ach
          ? tServer(lang, ach.nameKey, ach.name)
          : tServer(lang, `loc.ach.${achId.toLowerCase()}.name`, achId);
        pushToast(
          t(lang, "achievementUnlocked").replace("{0}", achTitle),
          "success"
        );
      }
    }
  }, [build.unlockedAchievementIds, catalog?.achievements, lang, pushToast]);

  const visibleBossIdRef = useRef<string | null>(null);
  const bannerSeqRef = useRef(0);
  const bannerTimerRef = useRef<number | null>(null);
  const trackedQuestKey = getTrackedQuestRefreshKey(tick.trackedQuest);
  const buildRefreshCursorRef = useRef<BuildRefreshCursor>({
    areaId: terrain.areaId,
    trackedQuestKey,
  });
  const prevLevelRef = useRef(tick.player.level);
  const trackedBossRef = useRef<{ id: string; templateId: string; name: string; nameKey?: string | null; alive: boolean } | null>(null);
  const [areaBanner, setAreaBanner] = useState<AreaBannerEvent | null>(null);

  useEffect(() => () => {
    if (bannerTimerRef.current !== null) window.clearTimeout(bannerTimerRef.current);
  }, []);

  useEffect(() => {
    const triggerBanner = (kind: AreaBannerEvent["kind"], title: string, subtitle?: string) => {
      bannerSeqRef.current += 1;
      setAreaBanner({ id: bannerSeqRef.current, kind, title, subtitle });
      if (bannerTimerRef.current !== null) window.clearTimeout(bannerTimerRef.current);
      bannerTimerRef.current = window.setTimeout(() => {
        bannerTimerRef.current = null;
        setAreaBanner(null);
      }, 2600);
    };

    const areaChanged = buildRefreshCursorRef.current.areaId !== terrain.areaId;
    if (consumeBuildRefreshTrigger(buildRefreshCursorRef.current, terrain.areaId, trackedQuestKey)) {
      void refreshBuild();
    }

    if (areaChanged) {
      trackedBossRef.current = null;
      const areaTitle = getAreaDisplayName(terrain.areaId, catalog, lang, terrain.areaNameKey, terrain.areaName);
      triggerBanner("zone", areaTitle, `Lv.${terrain.effectiveMonsterLevel}`);
    } else if (tick.player.level > prevLevelRef.current) {
      prevLevelRef.current = tick.player.level;
      triggerBanner("levelup", t(lang, "levelUpBanner"), `Lv.${tick.player.level}`);
    } else {
      prevLevelRef.current = tick.player.level;
      const aliveBoss = tick.monsters.find((m) => m.kind === "Boss" && m.health > 0);
      if (aliveBoss && ((aliveBoss.aiState ?? "Idle") !== "Idle" || aliveBoss.health < aliveBoss.maxHealth)) {
        trackedBossRef.current = {
          id: aliveBoss.id,
          templateId: aliveBoss.templateId,
          name: aliveBoss.name,
          nameKey: aliveBoss.nameKey,
          alive: true,
        };
      } else if (trackedBossRef.current?.alive) {
        const trackedBoss = trackedBossRef.current;
        const stillAlive = tick.monsters.some((m) => m.id === trackedBoss.id && m.health > 0);
        if (!stillAlive) {
          trackedBossRef.current = null;
          triggerBanner(
            "boss-slain",
            t(lang, "bossSlainBanner"),
            getMonsterDisplayName(trackedBoss, lang)
          );
        }
      }
    }
  }, [catalog, lang, refreshBuild, terrain.areaId, terrain.areaName, terrain.areaNameKey, terrain.effectiveMonsterLevel, tick.monsters, tick.player.level, trackedQuestKey]);

  const p = tick.player;
  const lowHp = p.isAlive && p.maxHealth > 0 && p.health / p.maxHealth <= 0.25;
  const visibleBoss = selectVisibleBoss(tick.monsters, p.position, visibleBossIdRef.current, targetId);
  visibleBossIdRef.current = visibleBoss?.id ?? null;
  const targetMonster: MonsterTickDto | null =
    tick.monsters.find((m) => m.id === targetId && m.health > 0 && m.kind !== "Boss") ?? null;
  const unlockedWaypoints = build.unlockedWaypointIds ?? [];
  const respawnTownId =
    (build.lastTownAreaId && unlockedWaypoints.includes(build.lastTownAreaId) ? build.lastTownAreaId : null) ??
    (["AR16", "AR15", "AR04"].find((id) => unlockedWaypoints.includes(id)) ?? null);
  const respawnTownMap = respawnTownId ? catalog?.maps.find((m) => m.id === respawnTownId) : undefined;
  const respawnTownName = respawnTownMap
    ? tServer(lang, respawnTownMap.nameKey ?? respawnTownMap.name, respawnTownMap.name)
    : respawnTownId;

  renderStateRef.current.onHoverChange = hit => {
    const state = renderStateRef.current;
    if (!state.selectedTargetId) {
      const id = hit?.kind === "monster" ? hit.id : null;
      setTargetId(prev => prev === id ? prev : id);
    }
    const next = hit?.kind === "npc" ? "talk" : hit?.kind === "monster" ? "grab" : hit ? "pointer" : "crosshair";
    setCursorMode(prev => prev === next ? prev : next);
  };

  return (
    <div className="game-root" style={{ "--hud-scale": settings.hudScale } as React.CSSProperties}>
      <canvas
        ref={canvasRef}
        className={`arena-canvas cursor-${cursorMode}`}
        onPointerDown={(e) => {
          if (e.button !== 0 || !tickRef.current.player.isAlive) return;
          const rect = e.currentTarget.getBoundingClientRect();
          const sx = e.clientX - rect.left;
          const sy = e.clientY - rect.top;
          const state = renderStateRef.current;
          pendingInteractionRef.current = null;
          basicAttackRef.current = null;
          const hit = pickAt(state, sx, sy);
          if (hit) {
            isDraggingMoveRef.current = false;
            if (hit.kind !== "monster") {
              const tick = tickRef.current;
              const npc = npcsRef.current.find(n => n.id === hit.id);
              const portalPos = hit.kind === "portal"
                ? (hit.id === "exit"
                  ? terrainRef.current?.exitPortalPosition
                  : terrainRef.current?.exitPortalPositions?.[hit.id.replace(/^exit:/, "")])
                : null;
              const position = hit.kind === "loot" ? tick.groundLoot.find(l => l.itemInstanceId === hit.id)?.position
                : hit.kind === "npc" && npc ? { x: npc.worldX, y: npc.worldY }
                : hit.kind === "portal" ? portalPos
                : tick.interactives.find(o => o.id === hit.id)?.position ?? tick.breakables?.find(b => b.id === hit.id)?.position;
              if (position) startInteraction(hit.kind, hit.id, position);
            }
            if (hit.kind === "monster") {
              state.selectedTargetId = hit.id;
              setTargetId(hit.id);
              basicAttackRef.current = { targetId: hit.id, held: true, standStill: e.shiftKey, lastSendMs: 0, lastChaseMs: 0 };
            }
            return;
          }
          const w = pointerToWorld(e.clientX, e.clientY);
          if (w) {
            basicAttackRef.current = null;
            if (e.shiftKey) {
              isDraggingMoveRef.current = false;
              pendingInteractionRef.current = null;
              hubRef.current?.castSkillWithOptions(1, w.x, w.y, true);
              return;
            }
            // Ground move
            state.selectedTargetId = null;
            setTargetId(null);
            isDraggingMoveRef.current = settingsRef.current.holdLmbMove;
            lastDragMoveMsRef.current = performance.now();
            hubRef.current?.moveTo(w.x, w.y);
          }
        }}
        onPointerMove={(e) => {
          const rect = e.currentTarget.getBoundingClientRect();
          const sx = e.clientX - rect.left;
          const sy = e.clientY - rect.top;
          const state = renderStateRef.current;
          state.pointerScreen = { x: sx, y: sy };
          const w = pointerToWorld(e.clientX, e.clientY);
          state.hoverWorld = w;

          if (isDraggingMoveRef.current && settingsRef.current.holdLmbMove && w && performance.now() - lastDragMoveMsRef.current >= 85) {
            lastDragMoveMsRef.current = performance.now();
            hubRef.current?.moveTo(w.x, w.y);
          }
        }}
        onPointerUp={() => {
          isDraggingMoveRef.current = false;
          if (basicAttackRef.current) basicAttackRef.current.held = false;
        }}
        onPointerLeave={() => {
          isDraggingMoveRef.current = false;
          if (basicAttackRef.current) basicAttackRef.current.held = false;
          const state = renderStateRef.current;
          state.pointerScreen = null;
          state.hoverWorld = null;
          state.hoveredPick = null;
          state.hoveredTargetId = null;
          setCursorMode("crosshair");
        }}
        onWheel={(e) => {
          if (settingsRef.current.lockCameraZoom) return;
          const delta = e.deltaY > 0 ? -0.06 : 0.06;
          updateGameSettings({ cameraZoom: Math.round((settingsRef.current.cameraZoom + delta) * 100) / 100 }, { persist: false });
          if (zoomPersistTimerRef.current !== null) window.clearTimeout(zoomPersistTimerRef.current);
          zoomPersistTimerRef.current = window.setTimeout(() => {
            zoomPersistTimerRef.current = null;
            persistGameSettings();
          }, 250);
        }}
        onContextMenu={(e) => {
          e.preventDefault();
          basicAttackRef.current = null;
          const w = pointerToWorld(e.clientX, e.clientY);
          const rect = e.currentTarget.getBoundingClientRect();
          const hit = pickAt(renderStateRef.current, e.clientX - rect.left, e.clientY - rect.top);
          const m = hit?.kind === "monster" ? tickRef.current.monsters.find(m => m.id === hit.id) : null;
          if (m) {
            renderStateRef.current.selectedTargetId = m.id;
            setTargetId(m.id);
            pendingInteractionRef.current = null;
            hubRef.current?.castSkillOnTarget(settingsRef.current.rmbSkillSlot, m.id, m.position.x, m.position.y, e.shiftKey);
          } else {
            pendingInteractionRef.current = null;
            hubRef.current?.castSkillWithOptions(settingsRef.current.rmbSkillSlot, w?.x ?? null, w?.y ?? null, e.shiftKey);
          }
        }}
      />

      {lowHp && <div className="low-hp-vignette" aria-hidden="true" />}

      <HudTopBar
        instanceId={instanceId}
        lang={lang}
        connected={connected}
        terrain={terrain}
        tick={tick}
        build={build}
        catalog={catalog}
        settings={settings}
        party={party}
        pendingInvites={pendingInvites}
        pingMs={pingMs}
        perf={perf}
        perfCanvasRef={perfCanvasRef}
        onCyclePerfMode={() => updateGameSettings({ perfOverlayMode: cyclePerfOverlayMode(settingsRef.current.perfOverlayMode) })}
        minimapExpanded={minimapExpanded}
        minimapRef={minimapRef}
        onOpenChannels={() => { setMapTab("channels"); setDrawer("map"); }}
        onOpenAtlas={() => { void refreshBuild(); setMapTab("atlas"); setDrawer("map"); }}
        onOpenQuests={() => { void refreshBuild(); setCharTab("quests"); setDrawer("character"); }}
        onToggleMinimapExpand={() => setMinimapExpanded((v) => !v)}
        onPartyChanged={(next) => setParty(next)}
        onInviteResolved={(id) => setPendingInvites((prev) => prev.filter((i) => i.inviteId !== id))}
        onWarped={(res) => void handleChannelSwitched(res)}
        onToast={(msg) => pushToast(msg, "info")}
      />

      <LiveEventBanner
        lang={lang}
        liveEvent={liveEvent}
        announcement={announcement}
        onDismissAnnouncement={() => setAnnouncement(null)}
      />

      <AreaEventBanner event={areaBanner} />

      <div className="hud-top-center-stack">
        <SpireBanner
          instanceId={instanceId}
          lang={lang}
          floor={tick.spireFloor}
          aliveMonsters={tick.monsters.filter((m) => m.health > 0).length}
          onWorldUpdated={handleWorldUpdated}
          onToast={pushToast}
        />
        <BossFrame lang={lang} boss={visibleBoss} />
        <TargetFrame lang={lang} target={targetMonster} />
        <ToastStack toasts={toasts} lang={lang} onDismiss={dismissToast} />
      </div>

      <ChatWidget
        lang={lang}
        areaId={terrain.areaId}
        hasParty={party !== null}
        messages={chat}
        open={chatOpen}
        unreadCount={unreadChat}
        onToggle={toggleChat}
        onClose={closeChat}
        onSend={(msg, scope) => hubRef.current?.sendChat(msg, scope) ?? Promise.resolve()}
        onToast={pushToast}
      />

      <HudActionBar
        lang={lang}
        areaId={terrain.areaId}
        player={p}
        build={build}
        catalog={catalog}
        settings={settings}
        drawer={drawer}
        inventoryOpen={inventoryOpen}
        pendingPayoutCount={pendingPayoutCount}
        onToggleDrawer={(kind, nextCharTab) => {
          const isWide = typeof window === "undefined" || window.innerWidth >= 1140;
          if (kind !== "settings") void refreshBuild();
          if (kind === "inventory") {
            setInventoryOpen((prev) => {
              const next = !prev;
              if (next) {
                setDrawer((d) => (d === "map" || d === "settings" || !isWide ? null : d));
              }
              return next;
            });
            return;
          }
          if (kind === "map" || kind === "settings" || !isWide) {
            setInventoryOpen(false);
          }
          if (nextCharTab) {
            setCharTab(nextCharTab);
            setDrawer(kind);
          } else {
            if (kind === "economy") setEconomyTab("market");
            setDrawer((prev) => (prev === kind ? null : kind));
          }
        }}
        onExit={() => void handleExit()}
        onCastSkill={(slotIndex) => {
          const target = renderStateRef.current.hoverWorld;
          const selected = renderStateRef.current.selectedTargetId;
          if (selected) {
            pendingInteractionRef.current = null;
            hubRef.current?.castSkillOnTarget(slotIndex, selected, target?.x ?? null, target?.y ?? null, false);
          } else {
            pendingInteractionRef.current = null;
            hubRef.current?.castSkillWithOptions(slotIndex, target?.x ?? null, target?.y ?? null, false);
          }
        }}
        onUseFlask={(kind) => hubRef.current?.useFlask(kind)}
        onTownPortal={handleTownPortal}
        onHoverSkillRange={(skillId) => {
          renderStateRef.current.hoveredRangeMeters = skillId ? estimateSkillRangeMeters(skillId) : null;
        }}
        onOpenContextMenu={setCtxMenu}
      />

      {(drawer !== null || inventoryOpen) && (
        <div className="window-scrim" onClick={closeAllWindows} aria-hidden="true" />
      )}

      {inventoryOpen && (
        <InventoryDrawer
          instanceId={instanceId}
          build={build}
          lang={lang}
          catalog={catalog}
          dock="right"
          dualMode={drawer === "character" || drawer === "economy" || drawer === "crucible"}
          onBuildUpdated={handleBuildUpdated}
          onClose={closeInventory}
        />
      )}
      {drawer === "character" && (
        <CharacterDrawer
          instanceId={instanceId}
          build={build}
          lang={lang}
          initialTab={charTab}
          catalog={catalog}
          livePlayer={tick.player}
          isPaused={isGamePaused}
          dock="left"
          dualMode={inventoryOpen}
          onBuildUpdated={handleBuildUpdated}
          onReplayChapter={(chapter) => {
            setDrawer(null);
            setInventoryOpen(false);
            setActiveChapter(chapter);
          }}
          onClose={closeDrawer}
        />
      )}
      {drawer === "map" && (
        <MapDrawer
          instanceId={instanceId}
          build={build}
          lang={lang}
          catalog={catalog}
          party={party}
          onWarped={() => void refreshBuild()}
          onWorldUpdated={handleWorldUpdated}
          initialTab={mapTab}
          currentChannelId={terrain.channelId}
          onChannelSwitched={handleChannelSwitched}
          onClose={closeDrawer}
        />
      )}
      {drawer === "economy" && (
        <SocialEconomyDrawer
          instanceId={instanceId}
          myUserId={userId}
          build={build}
          catalog={catalog}
          initialTab={economyTab}
          onTabChange={setEconomyTab}
          lang={lang}
          dock="left"
          dualMode={inventoryOpen}
          onBuildUpdated={handleBuildUpdated}
          onClose={closeEconomyDrawer}
        />
      )}
      {drawer === "crucible" && (
        <CrucibleDrawer
          instanceId={instanceId}
          build={build}
          lang={lang}
          catalog={catalog}
          dock="left"
          dualMode={inventoryOpen}
          onBuildUpdated={handleBuildUpdated}
          onClose={closeDrawer}
        />
      )}
      {drawer === "settings" && (
        <SettingsDrawer lang={lang} onLangChange={setLang} onClose={closeDrawer} />
      )}

      {!p.isAlive && (
        <div className="death-overlay" role="dialog" aria-modal="true" aria-labelledby="death-modal-title">
          <div className="panel-ornate death-card">
            <DeathSkullIcon size={56} className="death-icon" />
            <h2 id="death-modal-title" className="death-title">{t(lang, "youHaveFallen")}</h2>
            <OrnateDivider className="death-divider" />
            <p className="muted death-subtitle">{t(lang, "fallenSubtitle")}</p>
            <div className="death-actions">
              <button
                type="button"
                className="btn btn-primary death-respawn-btn death-action-btn"
                disabled={respawnBusy !== null}
                onClick={() => void handleRespawnCheckpoint()}
              >
                <span className="death-action-label">
                  {respawnBusy === "checkpoint" ? t(lang, "respawning") : t(lang, "respawnCheckpoint")}
                </span>
                <span className="death-action-meta">{t(lang, "respawnCheckpointHint")}</span>
              </button>
              <button
                type="button"
                className="btn death-respawn-btn death-action-btn"
                disabled={respawnBusy !== null || !respawnTownId}
                onClick={() => void handleRespawnInTown()}
              >
                <span className="death-action-label">
                  {respawnBusy === "town" ? t(lang, "respawning") : t(lang, "respawnTown")}
                </span>
                <span className="death-action-meta">
                  {respawnTownName
                    ? `${respawnTownName} • ${t(lang, "respawnTownHint")}`
                    : t(lang, "respawnTownLocked")}
                </span>
              </button>
            </div>
          </div>
        </div>
      )}

      {evictedReason && (
        <div className="death-overlay">
          <div className="panel-ornate death-card">
            <h2 className="death-title">{t(lang, "instanceEvicted")}</h2>
            <p className="muted death-subtitle">{evictedReason}</p>
            <button type="button" className="btn btn-primary" onClick={() => void handleExit()}>
              {t(lang, "returnToRoster")}
            </button>
          </div>
        </div>
      )}

      {activeNpc && (
        <NpcDialogueModal
          npc={activeNpc}
          instanceId={instanceId}
          build={build}
          lang={lang}
          onBuildUpdated={handleBuildUpdated}
          onClose={closeNpc}
          onWellspringRest={
            terrain.isTown || ["AR04", "AR15", "AR16"].includes(terrain.areaId)
              ? () => hubRef.current?.interactObject(`${terrain.areaId}_WELL`)
              : undefined
          }
          onQuickAction={(screen) => {
            if (screen === "Map") {
              setMapTab("atlas");
              setDrawer("map");
            } else if (screen === "Market" || screen === "Stash") {
              void refreshBuild();
              setEconomyTab(screen === "Stash" ? "stash" : "market");
              setDrawer("economy");
            } else if (screen === "Inventory") {
              void refreshBuild();
              // Inventory is a separate right-docked panel, not a center drawer.
              openFromHub("inventory");
            } else if (screen === "Crucible") {
              void refreshBuild();
              setDrawer("crucible");
            } else {
              void refreshBuild();
              setCharTab(screen === "Lore" ? "codex" : "stats");
              setDrawer("character");
            }
          }}
        />
      )}

      <TownNpcBar
        areaId={terrain.areaId}
        isTown={Boolean(terrain.isTown || ["AR04", "AR15", "AR16"].includes(terrain.areaId))}
        npcs={areaNpcs}
        npcQuestMarkers={build.npcQuestMarkers}
        catalog={catalog}
        lang={lang}
        onSelectNpc={(npc) => startInteraction("npc", npc.id, { x: npc.worldX, y: npc.worldY })}
        onUseWellspring={() => hubRef.current?.interactObject(`${terrain.areaId}_WELL`)}
        onOpenAtlas={() => {
          setMapTab("atlas");
          setDrawer("map");
        }}
      />

      <ContextMenu menu={ctxMenu} onClose={closeCtxMenu} />

      {activeChapter && !loadingVisible && (
        <StoryCutscene
          key={activeChapter.id}
          shots={activeChapter.shots}
          lang={lang}
          title={
            activeChapter.id === "PROLOGUE"
              ? tServer(lang, "loc.act.act01.title", activeChapter.title[lang])
              : activeChapter.title[lang]
          }
          subtitle={
            activeChapter.id === "PROLOGUE"
              ? tServer(lang, "loc.act.act01.flavor", activeChapter.subtitle[lang])
              : activeChapter.subtitle[lang]
          }
          onDone={() => {
            if (activeChapter.id === "PROLOGUE") {
              markAccountIntroSeen(userId, initialSession.worldTick.characterId);
            } else {
              markChapterSeen(initialSession.worldTick.characterId, activeChapter.id);
            }
            setActiveChapter(null);
          }}
        />
      )}

      {loadingVisible && (
        <LoadingScreen
          overlay
          lang={lang}
          progress={assetsReady ? (connected ? 1 : 0.95) : loadProgress * 0.9}
          label={t(lang, assetsReady ? "loadingConnecting" : "loadingAssets")}
          stageHint={getAreaDisplayName(terrain.areaId, catalog, lang, terrain.areaNameKey, terrain.areaName)}
          done={assetsReady && connected}
          onHidden={() => setLoadingVisible(false)}
        />
      )}
    </div>
  );
}

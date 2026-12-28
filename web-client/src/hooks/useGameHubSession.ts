import { observeConnectionAttempt } from "./connectionAttempt";
import { useCallback, useEffect, useRef, useState } from "react";
import { GameHubClient } from "../api/gameHub";
import type {
  ChannelChatMessageDto,
  EnterWorldResponse,
  HubFeedbackDto,
  LiveEventDto,
  MapTerrainSnapshot,
  PartyDto,
  PartyInviteDto,
  PendingPayoutDto,
  PlayerTickDto,
  StatusToastDto,
  WorldTickSnapshot,
} from "../api/types";
import { playAudioEventsDelta, playSfx } from "../game/soundEngine";
import { formatApiError, formatStatusToast, formatTemplate, t, type UiLang } from "../i18n/uiText";

export type HubNavigateScreen = "inventory" | "map" | "stash" | "market" | "character" | "quests" | "crucible";

export function mapNavigateScreenToDrawer(screen: string): HubNavigateScreen | null {
  if (screen === "Inventory") return "inventory";
  if (screen === "Crucible") return "crucible";
  if (screen === "Map") return "map";
  if (screen === "Stash") return "stash";
  if (screen === "Market") return "market";
  if (screen === "Character") return "character";
  if (screen === "Lore") return "quests";
  return null;
}

interface Options {
  instanceId: string;
  initialSession: EnterWorldResponse;
  lang?: UiLang;
  chatOpenRef: React.MutableRefObject<boolean>;
  suspendUiTicksRef?: React.MutableRefObject<boolean>;
  onRefreshBuild: () => Promise<void>;
  onOpenDrawer: (drawer: HubNavigateScreen) => void;
  onToast: (
    message: string,
    tone?: "info" | "success" | "warn" | "payout" | "error",
    structured?: StatusToastDto | null
  ) => void;
  onChatReceived: (message: ChannelChatMessageDto) => void;
  onPartyUpdated: (party: PartyDto | null) => void;
  onPartyInvite: (invite: PartyInviteDto) => void;
  onLiveEventUpdated?: (event: LiveEventDto) => void;
  onSystemAnnouncement?: (msg: { title: string; message: string; sentAtUtc?: string }) => void;
  onPayoutReceived?: (payout: PendingPayoutDto) => void;
  onInstanceEvicted?: (reason: string) => void;
}

export function deduplicateToast(
  prevToast: string,
  nextToast: string | undefined,
  prevSeq?: number,
  nextSeq?: number
): string | null {
  if (!nextToast || !nextToast.trim()) return null;
  if (typeof nextSeq === "number" && nextSeq > 0 && typeof prevSeq === "number") {
    if (nextSeq <= prevSeq) return null;
    return nextToast;
  }
  if (nextToast === prevToast) return null;
  return nextToast;
}

/** Minimum gap between non-urgent HUD commits. */
const HUD_COMMIT_MIN_INTERVAL_MS = 115;
/** Safety heartbeat: commit at least this often so HUD state never goes stale. */
const HUD_COMMIT_HEARTBEAT_MS = 400;

function cooldownsDiffer(a: Record<string, number> | undefined, b: Record<string, number> | undefined): boolean {
  if (a === b) return false;
  if (!a || !b) return true;
  for (const key in a) {
    const nb = b[key];
    // Quantize to 0.1s so sub-frame float drift does not force commits.
    if (nb === undefined || Math.ceil(a[key] * 10) !== Math.ceil(nb * 10)) return true;
  }
  for (const key in b) {
    if (!(key in a)) return true;
  }
  return false;
}

function flasksDiffer(a: PlayerTickDto["flasks"], b: PlayerTickDto["flasks"]): boolean {
  if (a === b) return false;
  if (!a || !b) return true;
  for (const key in a) {
    const fa = a[key];
    const fb = b[key];
    if (!fb || fa.currentCharges !== fb.currentCharges || fa.maxCharges !== fb.maxCharges ||
      Math.ceil(fa.cooldownRemainingSeconds * 10) !== Math.ceil(fb.cooldownRemainingSeconds * 10)) return true;
  }
  for (const key in b) {
    if (!(key in a)) return true;
  }
  return false;
}

/**
 * Allocation-free check for tick changes that affect React-rendered HUD/overlay state.
 * Canvas rendering reads `tickRef` directly, so purely positional/VFX changes do not need a React commit.
 */
export function hasHudRelevantTickChange(prev: WorldTickSnapshot, next: WorldTickSnapshot): boolean {
  if (prev === next) return false;
  const a = prev.player;
  const b = next.player;
  if (
    a.health !== b.health || a.maxHealth !== b.maxHealth ||
    a.mana !== b.mana || a.maxMana !== b.maxMana ||
    a.energyShield !== b.energyShield || a.maxEnergyShield !== b.maxEnergyShield ||
    a.energy !== b.energy || a.maxEnergy !== b.maxEnergy ||
    a.experienceTotal !== b.experienceTotal || a.level !== b.level ||
    a.isAlive !== b.isAlive || a.inCombat !== b.inCombat ||
    a.isStunned !== b.isStunned || a.isFrozen !== b.isFrozen ||
    a.unspentAttributePoints !== b.unspentAttributePoints || a.unspentPassivePoints !== b.unspentPassivePoints ||
    (a.activeCast?.skillId ?? "") !== (b.activeCast?.skillId ?? "") ||
    (a.activeCast?.skillNameKey ?? "") !== (b.activeCast?.skillNameKey ?? "") ||
    Math.floor((a.activeCast?.elapsedSeconds ?? 0) * 10) !== Math.floor((b.activeCast?.elapsedSeconds ?? 0) * 10) ||
    (a.activeStatuses?.length ?? 0) !== (b.activeStatuses?.length ?? 0) ||
    Math.floor(a.position.x) !== Math.floor(b.position.x) || Math.floor(a.position.y) !== Math.floor(b.position.y)
  ) return true;
  if (cooldownsDiffer(a.skillCooldowns, b.skillCooldowns)) return true;
  if (cooldownsDiffer(a.flaskCooldowns, b.flaskCooldowns)) return true;
  if (flasksDiffer(a.flasks, b.flasks)) return true;

  if (
    prev.areaSeed !== next.areaSeed || prev.areaId !== next.areaId ||
    prev.isExitUnlocked !== next.isExitUnlocked || prev.isBossDoorLocked !== next.isBossDoorLocked ||
    (prev.groundLoot?.length ?? 0) !== (next.groundLoot?.length ?? 0) ||
    (prev.interactives?.length ?? 0) !== (next.interactives?.length ?? 0) ||
    (prev.otherPlayers?.length ?? 0) !== (next.otherPlayers?.length ?? 0) ||
    prev.monsters.length !== next.monsters.length
  ) return true;

  const qa = prev.trackedQuest;
  const qb = next.trackedQuest;
  if ((qa?.questId ?? "") !== (qb?.questId ?? "") || (qa?.status ?? "") !== (qb?.status ?? "") ||
    (qa?.objectiveSummary ?? "") !== (qb?.objectiveSummary ?? "") ||
    (qa?.objectiveKey ?? "") !== (qb?.objectiveKey ?? "") ||
    (qa?.objectiveCurrentCount ?? -1) !== (qb?.objectiveCurrentCount ?? -1) ||
    (qa?.isReadyToTurnIn ?? false) !== (qb?.isReadyToTurnIn ?? false)) return true;

  const sa = prev.spireFloor;
  const sb = next.spireFloor;
  if ((sa?.floorNumber ?? -1) !== (sb?.floorNumber ?? -1) || (sa?.isCleared ?? false) !== (sb?.isCleared ?? false)) return true;

  const ia = prev.interactives;
  const ib = next.interactives;
  if (ia && ib) {
    for (let i = 0; i < ia.length; i++) {
      if (ia[i].isActivated !== ib[i].isActivated) return true;
    }
  }

  // Monster arrays have equal length here; compare per index (covers boss HP/phase and the targeted-monster frame).
  for (let i = 0; i < prev.monsters.length; i++) {
    const ma = prev.monsters[i];
    const mb = next.monsters[i];
    if (ma.id !== mb.id || ma.health !== mb.health || ma.maxHealth !== mb.maxHealth) return true;
    if (mb.kind === "Boss" && (
      ma.bossPhase !== mb.bossPhase ||
      ma.bossIsEnraged !== mb.bossIsEnraged ||
      ma.bossIsVulnerable !== mb.bossIsVulnerable ||
      (ma.telegraphSkillName ?? "") !== (mb.telegraphSkillName ?? "") ||
      (ma.telegraphSkillNameKey ?? "") !== (mb.telegraphSkillNameKey ?? "")
    )) return true;
  }
  return false;
}

export function useGameHubSession({
  instanceId,
  initialSession,
  lang = "en",
  chatOpenRef,
  suspendUiTicksRef,
  onRefreshBuild,
  onOpenDrawer,
  onToast,
  onChatReceived,
  onPartyUpdated,
  onPartyInvite,
  onLiveEventUpdated,
  onSystemAnnouncement,
  onPayoutReceived,
  onInstanceEvicted,
}: Options) {
  const [terrain, setTerrain] = useState<MapTerrainSnapshot>(initialSession.mapTerrain);
  const [tick, setTick] = useState<WorldTickSnapshot>(initialSession.worldTick);
  const [connected, setConnected] = useState(false);

  const hubRef = useRef<GameHubClient | null>(null);
  const terrainRef = useRef<MapTerrainSnapshot>(initialSession.mapTerrain);
  const tickRef = useRef<WorldTickSnapshot>(initialSession.worldTick);
  const lastCommittedTickRef = useRef<WorldTickSnapshot>(initialSession.worldTick);
  const prevAudioRef = useRef<string[]>(initialSession.worldTick.recentAudioVfx ?? []);
  const lastAudioSeqRef = useRef<number>(
    (initialSession.worldTick.audioVfxEvents ?? []).reduce((max, ev) => Math.max(max, ev.sequence), 0)
  );
  const lastToastRef = useRef<string>(initialSession.worldTick.lastStatusToast ?? "");
  const lastToastSeqRef = useRef<number>(initialSession.worldTick.lastStatusToastSequence ?? 0);
  const lastBuildVersionRef = useRef<number>(initialSession.worldTick.player.buildVersion ?? 0);
  const buildRefreshTimerRef = useRef<number | null>(null);
  const lastUiCommitMsRef = useRef(0);

  const acknowledgeToast = useCallback((rawToast?: string | null, seq?: number | null) => {
    if (rawToast && rawToast.trim()) {
      lastToastRef.current = rawToast;
    }
    if (typeof seq === "number" && seq > lastToastSeqRef.current) {
      lastToastSeqRef.current = seq;
    }
  }, []);

  const callbacksRef = useRef({
    lang,
    chatOpenRef,
    onRefreshBuild,
    onOpenDrawer,
    onToast,
    onChatReceived,
    onPartyUpdated,
    onPartyInvite,
    onLiveEventUpdated,
    onSystemAnnouncement,
    onPayoutReceived,
    onInstanceEvicted,
  });
  callbacksRef.current = {
    lang,
    chatOpenRef,
    onRefreshBuild,
    onOpenDrawer,
    onToast,
    onChatReceived,
    onPartyUpdated,
    onPartyInvite,
    onLiveEventUpdated,
    onSystemAnnouncement,
    onPayoutReceived,
    onInstanceEvicted,
  };

  useEffect(() => {
    terrainRef.current = terrain;
  }, [terrain]);

  useEffect(() => {
    const scheduleBuildRefresh = () => {
      if (buildRefreshTimerRef.current !== null) return;
      buildRefreshTimerRef.current = window.setTimeout(() => {
        buildRefreshTimerRef.current = null;
        void callbacksRef.current.onRefreshBuild();
      }, 220);
    };

    const hub = new GameHubClient();
    hubRef.current = hub;
    const attempt = observeConnectionAttempt(hub
      .connect(instanceId, {
        onMapTerrain: (snap) => {
          terrainRef.current = snap;
          setTerrain(snap);
        },
        onWorldTick: (snap) => {
          if (snap.audioVfxEvents && snap.audioVfxEvents.length > 0) {
            let maxSeq = lastAudioSeqRef.current;
            for (const ev of snap.audioVfxEvents) {
              if (ev.sequence > lastAudioSeqRef.current) {
                playSfx(ev.key);
                if (ev.sequence > maxSeq) maxSeq = ev.sequence;
              }
            }
            lastAudioSeqRef.current = maxSeq;
          } else {
            playAudioEventsDelta(prevAudioRef.current, snap.recentAudioVfx ?? []);
          }
          prevAudioRef.current = snap.recentAudioVfx ?? [];
          tickRef.current = snap;

          const nextBuildVer = snap.player.buildVersion ?? 0;
          if (nextBuildVer > lastBuildVersionRef.current) {
            lastBuildVersionRef.current = nextBuildVer;
            scheduleBuildRefresh();
          }

          const freshToast = deduplicateToast(
            lastToastRef.current,
            snap.lastStatusToast,
            lastToastSeqRef.current,
            snap.lastStatusToastSequence
          );
          if (freshToast) {
            lastToastRef.current = freshToast;
            if (typeof snap.lastStatusToastSequence === "number" && snap.lastStatusToastSequence > lastToastSeqRef.current) {
              lastToastSeqRef.current = snap.lastStatusToastSequence;
            }
            callbacksRef.current.onToast(freshToast, "info", snap.lastStatusToastStructured);
          }

          if (suspendUiTicksRef?.current) {
            return;
          }

          const prev = lastCommittedTickRef.current;
          const prevBoss = prev.monsters.some((m) => m.kind === "Boss" && m.health > 0);
          const nextBoss = snap.monsters.some((m) => m.kind === "Boss" && m.health > 0);
          const urgent =
            prev.player.isAlive !== snap.player.isAlive ||
            Math.ceil(prev.player.respawnGraceRemainingSeconds ?? 0) !==
              Math.ceil(snap.player.respawnGraceRemainingSeconds ?? 0) ||
            prev.areaSeed !== snap.areaSeed ||
            prev.player.level !== snap.player.level ||
            (prev.otherPlayers?.length ?? 0) !== (snap.otherPlayers?.length ?? 0) ||
            prevBoss !== nextBoss ||
            (prev.trackedQuest?.questId ?? "") !== (snap.trackedQuest?.questId ?? "");

          const now = performance.now();
          const sinceCommit = now - lastUiCommitMsRef.current;
          if (
            urgent ||
            sinceCommit >= HUD_COMMIT_HEARTBEAT_MS ||
            (sinceCommit >= HUD_COMMIT_MIN_INTERVAL_MS && hasHudRelevantTickChange(prev, snap))
          ) {
            lastUiCommitMsRef.current = now;
            lastCommittedTickRef.current = snap;
            setTick(snap);
          }
        },
        onNavigateScreen: (screen) => {
          void callbacksRef.current.onRefreshBuild();
          const target = mapNavigateScreenToDrawer(screen);
          if (target) callbacksRef.current.onOpenDrawer(target);
        },
        onConnectionChanged: setConnected,
        onChatMessage: (message) => {
          callbacksRef.current.onChatReceived(message);
        },
        onPartyUpdated: (nextParty) => {
          callbacksRef.current.onPartyUpdated(nextParty);
        },
        onPartyInvite: (invite) => {
          callbacksRef.current.onPartyInvite(invite);
        },
        onLiveEventUpdated: (ev) => {
          callbacksRef.current.onLiveEventUpdated?.(ev);
          const curLang = callbacksRef.current.lang;
          const pct = Math.round((ev.modifierValue - 1) * 100);
          const msg = ev.isActive
            ? formatTemplate(t(curLang, "liveEventActive"), ev.title, String(Math.max(0, pct)))
            : formatTemplate(t(curLang, "liveEventEnded"), ev.title);
          callbacksRef.current.onToast(msg, "info");
        },
        onSystemAnnouncement: (msg) => {
          callbacksRef.current.onSystemAnnouncement?.(msg);
          callbacksRef.current.onToast(`${msg.title}: ${msg.message}`, "warn");
        },
        onPayoutReceived: (payout) => {
          callbacksRef.current.onPayoutReceived?.(payout);
          const curLang = callbacksRef.current.lang;
          const desc = formatStatusToast(curLang, payout.sourceStructured, payout.sourceDescription);
          callbacksRef.current.onToast(`${desc} (+${payout.amount})`, "payout");
        },
        onHubFeedback: (fb: HubFeedbackDto) => {
          const curLang = callbacksRef.current.lang;
          const tone = fb.code === "RATE_LIMITED" ? "warn" : "error";
          const msg = fb.messageKey
            ? formatStatusToast(curLang, { messageKey: fb.messageKey }, fb.message)
            : formatApiError(curLang, { message: fb.message }, "errActionRejected");
          callbacksRef.current.onToast(msg, tone, fb.messageKey ? { messageKey: fb.messageKey } : null);
        },
        onReconnected: () => {
          void callbacksRef.current.onRefreshBuild();
          callbacksRef.current.onToast(t(callbacksRef.current.lang, "reconnectedWorldInstance"), "success");
        },
        onInstanceEvicted: (reason) => {
          callbacksRef.current.onInstanceEvicted?.(reason);
          callbacksRef.current.onToast(reason, "error");
        },
      }), () => {
        callbacksRef.current.onToast(t(callbacksRef.current.lang, "wsConnectionFailed"), "warn");
        setConnected(false);
      });

    return () => {
      attempt.abort();
      if (buildRefreshTimerRef.current !== null) {
        window.clearTimeout(buildRefreshTimerRef.current);
        buildRefreshTimerRef.current = null;
      }
      void hub.disconnect();
      hubRef.current = null;
    };
  }, [instanceId]);

  return {
    terrain,
    setTerrain,
    tick,
    setTick,
    connected,
    hubRef,
    terrainRef,
    tickRef,
    acknowledgeToast,
  };
}

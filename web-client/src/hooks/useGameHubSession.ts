import { useEffect, useRef, useState } from "react";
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
  WorldTickSnapshot,
} from "../api/types";
import { playAudioEventsDelta, playSfx } from "../game/soundEngine";

export type HubNavigateScreen = "inventory" | "map" | "economy" | "character" | "quests" | "crucible";

interface Options {
  instanceId: string;
  initialSession: EnterWorldResponse;
  chatOpenRef: React.MutableRefObject<boolean>;
  suspendUiTicksRef?: React.MutableRefObject<boolean>;
  onRefreshBuild: () => Promise<void>;
  onOpenDrawer: (drawer: HubNavigateScreen) => void;
  onToast: (message: string, tone?: "info" | "success" | "warn" | "payout" | "error") => void;
  onChatReceived: (message: ChannelChatMessageDto) => void;
  onPartyUpdated: (party: PartyDto | null) => void;
  onPartyInvite: (invite: PartyInviteDto) => void;
  onLiveEventUpdated?: (event: LiveEventDto) => void;
  onSystemAnnouncement?: (msg: { title: string; message: string; sentAtUtc?: string }) => void;
  onPayoutReceived?: (payout: PendingPayoutDto) => void;
  onInstanceEvicted?: (reason: string) => void;
}

export function deduplicateToast(prevToast: string, nextToast: string | undefined): string | null {
  if (!nextToast || !nextToast.trim()) return null;
  if (nextToast === prevToast) return null;
  return nextToast;
}

export function useGameHubSession({
  instanceId,
  initialSession,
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
  const lastBuildVersionRef = useRef<number>(initialSession.worldTick.player.buildVersion ?? 0);
  const buildRefreshTimerRef = useRef<number | null>(null);
  const lastUiCommitMsRef = useRef(0);

  const callbacksRef = useRef({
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
    void hub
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

          const freshToast = deduplicateToast(lastToastRef.current, snap.lastStatusToast);
          if (freshToast) {
            lastToastRef.current = freshToast;
            callbacksRef.current.onToast(freshToast, "info");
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

          if (urgent || performance.now() - lastUiCommitMsRef.current >= 95) {
            lastUiCommitMsRef.current = performance.now();
            lastCommittedTickRef.current = snap;
            setTick(snap);
          }
        },
        onNavigateScreen: (screen) => {
          void callbacksRef.current.onRefreshBuild();
          if (screen === "Inventory") {
            callbacksRef.current.onOpenDrawer("inventory");
          } else if (screen === "Crucible") {
            callbacksRef.current.onOpenDrawer("crucible");
          } else if (screen === "Map") {
            callbacksRef.current.onOpenDrawer("map");
          } else if (screen === "Stash" || screen === "Market") {
            callbacksRef.current.onOpenDrawer("economy");
          } else if (screen === "Character") {
            callbacksRef.current.onOpenDrawer("character");
          } else if (screen === "Lore") {
            callbacksRef.current.onOpenDrawer("quests");
          }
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
          callbacksRef.current.onToast(`${ev.title} ${ev.isActive ? "active" : "ended"}.`, "info");
        },
        onSystemAnnouncement: (msg) => {
          callbacksRef.current.onSystemAnnouncement?.(msg);
          callbacksRef.current.onToast(`${msg.title}: ${msg.message}`, "warn");
        },
        onPayoutReceived: (payout) => {
          callbacksRef.current.onPayoutReceived?.(payout);
          callbacksRef.current.onToast(`${payout.sourceDescription} (+${payout.amount})`, "payout");
        },
        onHubFeedback: (fb: HubFeedbackDto) => {
          const tone = fb.code === "RATE_LIMITED" ? "warn" : "error";
          callbacksRef.current.onToast(fb.message, tone);
        },
        onReconnected: () => {
          void callbacksRef.current.onRefreshBuild();
          callbacksRef.current.onToast("Reconnected to world instance.", "success");
        },
        onInstanceEvicted: (reason) => {
          callbacksRef.current.onInstanceEvicted?.(reason);
          callbacksRef.current.onToast(reason, "error");
        },
      })
      .catch(() => {
        callbacksRef.current.onToast("WebSocket connection failed. Retrying...", "warn");
        setConnected(false);
      });

    return () => {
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
  };
}

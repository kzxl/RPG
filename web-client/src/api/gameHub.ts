import * as signalR from "@microsoft/signalr";
import { getAccessToken, getValidAccessToken } from "./client";
import type {
  ChannelChatMessageDto,
  HubFeedbackDto,
  LiveEventDto,
  MapTerrainSnapshot,
  PartyDto,
  PartyInviteDto,
  PendingPayoutDto,
  WorldTickSnapshot,
} from "./types";

export interface GameHubHandlers {
  onMapTerrain: (snap: MapTerrainSnapshot) => void;
  onWorldTick: (snap: WorldTickSnapshot) => void;
  onNavigateScreen: (screen: string) => void;
  onConnectionChanged: (connected: boolean) => void;
  onChatMessage: (message: ChannelChatMessageDto) => void;
  onPartyUpdated?: (party: PartyDto | null) => void;
  onPartyInvite?: (invite: PartyInviteDto) => void;
  onLiveEventUpdated?: (event: LiveEventDto) => void;
  onSystemAnnouncement?: (msg: { title: string; message: string; sentAtUtc?: string }) => void;
  onPayoutReceived?: (payout: PendingPayoutDto) => void;
  onHubFeedback?: (feedback: HubFeedbackDto) => void;
  onReconnected?: () => void;
  onInstanceEvicted?: (reason: string) => void;
}

export class GameHubClient {
  private connection: signalR.HubConnection | null = null;
  private instanceId: string | null = null;
  private handlers: GameHubHandlers | null = null;
  private connectGen = 0;
  private disposed = false;
  private pingTimer: number | null = null;
  public lastPingMs = 0;

  async connect(instanceId: string, handlers: GameHubHandlers): Promise<void> {
    const gen = ++this.connectGen;
    this.disposed = false;
    this.instanceId = instanceId;
    this.handlers = handlers;

    const connection = new signalR.HubConnectionBuilder()
      .withUrl("/hubs/game", {
        accessTokenFactory: async () => (await getValidAccessToken()) ?? getAccessToken() ?? "",
      })
      .withAutomaticReconnect([0, 2000, 5000, 10000, 20000])
      .configureLogging(signalR.LogLevel.Warning)
      .build();

    connection.on("MapTerrain", handlers.onMapTerrain);
    connection.on("WorldTick", handlers.onWorldTick);
    connection.on("NavigateScreen", handlers.onNavigateScreen);
    connection.on("ChatMessage", handlers.onChatMessage);
    connection.on("PartyUpdated", (party: PartyDto | null) => handlers.onPartyUpdated?.(party));
    connection.on("PartyInvite", (invite: PartyInviteDto) => handlers.onPartyInvite?.(invite));
    connection.on("LiveEventUpdated", (ev: LiveEventDto) => handlers.onLiveEventUpdated?.(ev));
    connection.on("SystemAnnouncement", (msg: { title: string; message: string; sentAtUtc?: string }) =>
      handlers.onSystemAnnouncement?.(msg)
    );
    connection.on("PayoutReceived", (payout: PendingPayoutDto) => handlers.onPayoutReceived?.(payout));
    connection.on("HubFeedback", (fb: HubFeedbackDto) => handlers.onHubFeedback?.(fb));

    connection.onreconnecting(() => {
      if (this.disposed || this.connectGen !== gen) return;
      handlers.onConnectionChanged(false);
    });
    connection.onreconnected(async () => {
      if (this.disposed || this.connectGen !== gen) return;
      if (this.instanceId) {
        try {
          await connection.invoke("JoinInstance", this.instanceId);
          handlers.onConnectionChanged(true);
          handlers.onReconnected?.();
        } catch (err) {
          handlers.onConnectionChanged(false);
          const msg = err instanceof Error ? err.message : "Instance expired.";
          if (/not found|expired/i.test(msg)) {
            handlers.onInstanceEvicted?.(msg);
          }
        }
      }
    });
    connection.onclose(() => {
      this.stopPingLoop();
      if (this.disposed || this.connectGen !== gen) return;
      handlers.onConnectionChanged(false);
    });

    this.connection = connection;
    await connection.start();
    if (this.disposed || this.connectGen !== gen) {
      await connection.stop().catch(() => {});
      return;
    }
    await connection.invoke("JoinInstance", instanceId);
    if (this.disposed || this.connectGen !== gen) {
      await connection.invoke("LeaveInstance", instanceId).catch(() => {});
      await connection.stop().catch(() => {});
      return;
    }
    handlers.onConnectionChanged(true);
    this.startPingLoop();
  }

  private startPingLoop(): void {
    this.stopPingLoop();
    if (typeof window === "undefined") return;
    void this.ping();
    this.pingTimer = window.setInterval(() => {
      void this.ping();
    }, 5000);
  }

  private stopPingLoop(): void {
    if (this.pingTimer !== null && typeof window !== "undefined") {
      window.clearInterval(this.pingTimer);
      this.pingTimer = null;
    }
  }

  private isConnected(): boolean {
    return Boolean(this.connection && this.instanceId && this.connection.state === signalR.HubConnectionState.Connected);
  }

  private reportError(method: string, err: unknown): void {
    const msg = err instanceof Error ? err.message : "Action rejected.";
    if (/unauthorized/i.test(msg)) return;
    this.handlers?.onHubFeedback?.({ code: "HUB_ERROR", message: msg, method });
  }

  async ping(): Promise<number> {
    if (!this.isConnected()) return 0;
    const sent = Math.round(performance.now());
    try {
      const echoed = await this.connection!.invoke<number>("Ping", sent);
      const rtt = Math.max(0, Math.round(performance.now() - (typeof echoed === "number" ? echoed : sent)));
      this.lastPingMs = rtt;
      return rtt;
    } catch {
      return this.lastPingMs;
    }
  }

  moveTo(x: number, y: number): void {
    if (!this.isConnected()) return;
    void this.connection!.invoke("MoveTo", this.instanceId, x, y).catch((err) => this.reportError("MoveTo", err));
  }

  forceMove(x: number, y: number): void {
    if (!this.isConnected()) return;
    void this.connection!.invoke("ForceMove", this.instanceId, x, y).catch((err) => this.reportError("ForceMove", err));
  }

  pickupLoot(itemInstanceId: string): void {
    if (!this.isConnected()) return;
    void this.connection!.invoke("PickupLoot", this.instanceId, itemInstanceId).catch((err) =>
      this.reportError("PickupLoot", err)
    );
  }

  interactObject(interactiveId: string): void {
    if (!this.isConnected()) return;
    void this.connection!.invoke("InteractObject", this.instanceId, interactiveId).catch((err) =>
      this.reportError("InteractObject", err)
    );
  }

  useExitPortal(): void {
    if (!this.isConnected()) return;
    void this.connection!.invoke("UseExitPortal", this.instanceId).catch((err) =>
      this.reportError("UseExitPortal", err)
    );
  }

  returnToHub(): void {
    if (!this.isConnected()) return;
    void this.connection!.invoke("ReturnToHub", this.instanceId).catch((err) => this.reportError("ReturnToHub", err));
  }

  returnFromHubPortal(): void {
    if (!this.isConnected()) return;
    void this.connection!.invoke("ReturnFromHubPortal", this.instanceId).catch((err) =>
      this.reportError("ReturnFromHubPortal", err)
    );
  }

  async setPaused(paused: boolean): Promise<boolean> {
    if (!this.isConnected()) return false;
    try {
      const result = await this.connection!.invoke<boolean>("SetPaused", this.instanceId, paused);
      return Boolean(result);
    } catch {
      return false;
    }
  }

  stopAction(): void {
    if (!this.isConnected()) return;
    void this.connection!.invoke("StopAction", this.instanceId).catch(() => {});
  }

  quickInteract(minLootRarity: "Common" | "Magic" | "Rare" | "Unique" = "Common", lootFilterMode?: string): void {
    if (!this.isConnected()) return;
    void this.connection!.invoke("QuickInteract", this.instanceId, minLootRarity, lootFilterMode ?? null).catch((err) =>
      this.reportError("QuickInteract", err)
    );
  }

  async syncChannelGroup(): Promise<void> {
    if (!this.isConnected()) return;
    await this.connection!.invoke("SyncChannelGroup", this.instanceId);
  }

  async sendChat(message: string, scope: "Channel" | "Area" | "Party"): Promise<void> {
    if (!this.isConnected()) return;
    try {
      await this.connection!.invoke("SendChat", this.instanceId, message, scope);
    } catch (err) {
      this.reportError("SendChat", err);
      throw err;
    }
  }

  castSkill(slotIndex: number, targetX: number | null, targetY: number | null): void {
    if (!this.isConnected()) return;
    void this.connection!.invoke("CastSkill", this.instanceId, slotIndex, targetX, targetY).catch((err) =>
      this.reportError("CastSkill", err)
    );
  }

  castSkillWithOptions(slotIndex: number, targetX: number | null, targetY: number | null, standStill: boolean): void {
    if (!this.isConnected()) return;
    void this.connection!.invoke("CastSkillWithOptions", this.instanceId, slotIndex, targetX, targetY, standStill).catch(
      (err) => this.reportError("CastSkillWithOptions", err)
    );
  }

  castSkillOnTarget(
    slotIndex: number,
    targetMonsterId: string | null,
    targetX: number | null,
    targetY: number | null,
    standStill = false
  ): void {
    if (!this.isConnected()) return;
    void this.connection!.invoke(
      "CastSkillOnTarget",
      this.instanceId,
      slotIndex,
      targetMonsterId,
      targetX,
      targetY,
      standStill
    ).catch((err) => this.reportError("CastSkillOnTarget", err));
  }

  useFlask(flaskName: string): void {
    if (!this.isConnected()) return;
    void this.connection!.invoke("UseFlask", this.instanceId, flaskName).catch((err) =>
      this.reportError("UseFlask", err)
    );
  }

  respawn(): void {
    if (!this.isConnected()) return;
    void this.connection!.invoke("Respawn", this.instanceId).catch((err) => this.reportError("Respawn", err));
  }

  async disconnect(): Promise<void> {
    this.disposed = true;
    this.connectGen++;
    this.stopPingLoop();
    const conn = this.connection;
    const instId = this.instanceId;
    this.connection = null;
    this.instanceId = null;
    this.handlers = null;
    if (!conn) return;
    try {
      if (instId && conn.state === signalR.HubConnectionState.Connected) {
        await conn.invoke("LeaveInstance", instId);
      }
    } catch {
      // ignore disconnect errors
    }
    try {
      await conn.stop();
    } catch {
      // ignore
    }
  }
}

import { beforeEach, describe, expect, it, vi } from "vitest";

const invokeMock = vi.fn().mockResolvedValue(undefined);
const startMock = vi.fn().mockResolvedValue(undefined);
const stopMock = vi.fn().mockResolvedValue(undefined);
const handlersMap = new Map<string, (...args: unknown[]) => void>();
let capturedAccessTokenFactory: (() => Promise<string>) | null = null;
let capturedKeepAliveMs: number | null = null;
let capturedServerTimeoutMs: number | null = null;
let connectionState = "Connected";

vi.mock("@microsoft/signalr", () => ({
  HubConnectionState: { Connected: "Connected", Disconnected: "Disconnected" },
  LogLevel: { Warning: 3 },
  HubConnectionBuilder: class {
    withUrl(_url: string, opts: { accessTokenFactory: () => Promise<string> }) {
      capturedAccessTokenFactory = opts.accessTokenFactory;
      return this;
    }
    withKeepAliveInterval(ms: number) { capturedKeepAliveMs = ms; return this; }
    withServerTimeout(ms: number) { capturedServerTimeoutMs = ms; return this; }
    withAutomaticReconnect() { return this; }
    configureLogging() { return this; }
    build() {
      return {
        get state() { return connectionState; },
        on: (name: string, fn: (...args: unknown[]) => void) => { handlersMap.set(name, fn); },
        onreconnecting: vi.fn(),
        onreconnected: vi.fn(),
        onclose: vi.fn(),
        start: startMock,
        stop: stopMock,
        invoke: invokeMock,
      };
    }
  },
}));

vi.mock("../api/client", () => ({
  getAccessToken: () => "fallback-tok",
  getValidAccessToken: vi.fn().mockResolvedValue("fresh-tok"),
}));

import { GameHubClient } from "../api/gameHub";

describe("GameHubClient", () => {
  beforeEach(() => {
    invokeMock.mockClear();
    startMock.mockClear();
    stopMock.mockClear();
    handlersMap.clear();
    capturedAccessTokenFactory = null;
    capturedKeepAliveMs = null;
    capturedServerTimeoutMs = null;
    connectionState = "Connected";
  });

  const noopHandlers = {
    onMapTerrain: vi.fn(),
    onWorldTick: vi.fn(),
    onNavigateScreen: vi.fn(),
    onConnectionChanged: vi.fn(),
    onChatMessage: vi.fn(),
  };

  it("uses async valid token factory and passes lootFilterMode to QuickInteract", async () => {
    const client = new GameHubClient();
    await client.connect("inst-1", noopHandlers);

    expect(await capturedAccessTokenFactory?.()).toBe("fresh-tok");
    expect(invokeMock).toHaveBeenCalledWith("JoinInstance", "inst-1");

    client.quickInteract("Rare", "currency");
    expect(invokeMock).toHaveBeenCalledWith("QuickInteract", "inst-1", "Rare", "currency");
  });

  it("stops stale connection immediately when disposed mid-start (StrictMode guard)", async () => {
    let resolveStart!: () => void;
    startMock.mockImplementationOnce(() => new Promise<void>((res) => { resolveStart = res; }));

    const client = new GameHubClient();
    const connectPromise = client.connect("inst-strict", noopHandlers);
    await client.disconnect();
    resolveStart();
    await connectPromise;

    expect(stopMock).toHaveBeenCalled();
    expect(invokeMock).not.toHaveBeenCalledWith("JoinInstance", "inst-strict");
  });

  it("invokes SetPaused and returns server pause acknowledgement", async () => {
    invokeMock.mockImplementationOnce(async () => undefined); // JoinInstance
    invokeMock.mockImplementationOnce(async () => true); // SetPaused
    const client = new GameHubClient();
    await client.connect("inst-pause", noopHandlers);

    const active = await client.setPaused(true);
    expect(active).toBe(true);
    expect(invokeMock).toHaveBeenCalledWith("SetPaused", "inst-pause", true);
  });

  it("configures 15s keepalive / 90s timeout and sends WorldTick-driven keepalive pings when timers are throttled", async () => {
    const nowSpy = vi.spyOn(Date, "now");
    nowSpy.mockReturnValue(1_000);
    try {
      const client = new GameHubClient();
      await client.connect("inst-keepalive", noopHandlers);

      expect(capturedKeepAliveMs).toBe(15_000);
      expect(capturedServerTimeoutMs).toBe(90_000);

      invokeMock.mockClear();
      const onWorldTick = handlersMap.get("WorldTick");
      expect(onWorldTick).toBeTypeOf("function");

      // Within 10s of initial connection/ping -> no extra Ping from WorldTick
      nowSpy.mockReturnValue(5_000);
      onWorldTick!({ areaId: "AR01" });
      expect(invokeMock).not.toHaveBeenCalledWith("Ping", expect.any(Number));

      // After >=10s without timer ping (e.g. background-tab timer throttling) -> WorldTick triggers a Ping
      nowSpy.mockReturnValue(12_000);
      onWorldTick!({ areaId: "AR01" });
      expect(invokeMock).toHaveBeenCalledWith("Ping", expect.any(Number));
      expect(noopHandlers.onWorldTick).toHaveBeenCalledTimes(2);
    } finally {
      nowSpy.mockRestore();
    }
  });
});

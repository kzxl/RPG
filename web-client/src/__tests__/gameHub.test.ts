import { beforeEach, describe, expect, it, vi } from "vitest";

const invokeMock = vi.fn().mockResolvedValue(undefined);
const startMock = vi.fn().mockResolvedValue(undefined);
const stopMock = vi.fn().mockResolvedValue(undefined);
const handlersMap = new Map<string, (...args: unknown[]) => void>();
let capturedAccessTokenFactory: (() => Promise<string>) | null = null;
let connectionState = "Connected";

vi.mock("@microsoft/signalr", () => ({
  HubConnectionState: { Connected: "Connected", Disconnected: "Disconnected" },
  LogLevel: { Warning: 3 },
  HubConnectionBuilder: class {
    withUrl(_url: string, opts: { accessTokenFactory: () => Promise<string> }) {
      capturedAccessTokenFactory = opts.accessTokenFactory;
      return this;
    }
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
});

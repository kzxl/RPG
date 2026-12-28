import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

function createStorage() {
  const map = new Map<string, string>();
  return {
    getItem: (k: string) => map.get(k) ?? null,
    setItem: (k: string, v: string) => void map.set(k, v),
    removeItem: (k: string) => void map.delete(k),
    clear: () => map.clear(),
  };
}

describe("gameSettings", () => {
  beforeEach(() => {
    vi.resetModules();
    vi.stubGlobal("localStorage", createStorage());
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("persists updates, clamps ranges, and notifies subscribers", async () => {
    const mod = await import("../game/gameSettings");
    const seen: number[] = [];
    const unsub = mod.subscribeGameSettings((next) => seen.push(next.cameraZoom));

    const updated = mod.updateGameSettings({ cameraZoom: 99, autoPickupFilter: "currency" });
    expect(updated.cameraZoom).toBe(2.0);
    expect(updated.autoPickupFilter).toBe("currency");
    expect(seen.length).toBe(1);

    const persisted = JSON.parse(localStorage.getItem("ashwalker_settings_v1") ?? "{}");
    expect(persisted.autoPickupFilter).toBe("currency");

    unsub();
    mod.resetGameSettings();
    expect(seen.length).toBe(1);
  });

  it("defaults camera zoom to 1.65 and clamps to 0.7 through 2.0", async () => {
    const mod = await import("../game/gameSettings");
    expect(mod.getGameSettings().cameraZoom).toBe(1.65);
    expect(mod.updateGameSettings({ cameraZoom: -1 }).cameraZoom).toBe(0.7);
    expect(mod.updateGameSettings({ cameraZoom: 99 }).cameraZoom).toBe(2.0);
    expect(mod.updateGameSettings({ cameraZoom: Number.NaN }).cameraZoom).toBe(1.65);
  });

  it.each([
    [{ cameraZoom: 1.0 }, 1.65],
    [{ cameraZoom: 1.06 }, 1.484],
    [{ cameraZoom: 2 }, 2.0],
    [{}, 1.65],
    [{ cameraZoom: 1.4, settingsVersion: 2 }, 1.65],
    [{ cameraZoom: 1.0, settingsVersion: 2 }, 1.0],
    [{ cameraZoom: 1.85, settingsVersion: 2 }, 1.85],
    [{ cameraZoom: 1.4, settingsVersion: 3 }, 1.4],
  ])("migrates saved zoom once across reloads and writes: %j", async (saved, expected) => {
    const stored = JSON.stringify(saved);
    localStorage.setItem("ashwalker_settings_v1", stored);
    let mod = await import("../game/gameSettings");
    expect(mod.getGameSettings().cameraZoom).toBeCloseTo(expected);
    expect(mod.getGameSettings()).not.toHaveProperty("settingsVersion");
    expect(localStorage.getItem("ashwalker_settings_v1")).toBe(stored);
    vi.resetModules();
    mod = await import("../game/gameSettings");
    expect(mod.getGameSettings().cameraZoom).toBeCloseTo(expected);
    mod.persistGameSettings();
    expect(JSON.parse(localStorage.getItem("ashwalker_settings_v1")!).settingsVersion).toBe(3);
    vi.resetModules();
    mod = await import("../game/gameSettings");
    expect(mod.getGameSettings().cameraZoom).toBeCloseTo(expected);
    expect(mod.getGameSettings()).not.toHaveProperty("settingsVersion");
  });

  it("persists, cycles, synchronizes, and migrates performance overlay modes", async () => {
    const mod = await import("../game/gameSettings");
    expect(mod.DEFAULT_GAME_SETTINGS.perfOverlayMode).toBe("off");
    expect(mod.cyclePerfOverlayMode("off")).toBe("compact");
    expect(mod.cyclePerfOverlayMode("compact")).toBe("graph");
    expect(mod.cyclePerfOverlayMode("graph")).toBe("off");

    expect(mod.updateGameSettings({ showPerfOverlay: true })).toMatchObject({ showPerfOverlay: true, perfOverlayMode: "graph" });
    expect(mod.updateGameSettings({ perfOverlayMode: "compact" })).toMatchObject({ showPerfOverlay: true, perfOverlayMode: "compact" });
    expect(mod.updateGameSettings({ perfOverlayMode: "off" })).toMatchObject({ showPerfOverlay: false, perfOverlayMode: "off" });
    expect(JSON.parse(localStorage.getItem("ashwalker_settings_v1") ?? "{}").perfOverlayMode).toBe("off");

    vi.resetModules();
    localStorage.setItem("ashwalker_settings_v1", JSON.stringify({ showPerfOverlay: true }));
    const migrated = await import("../game/gameSettings");
    expect(migrated.getGameSettings()).toMatchObject({ showPerfOverlay: true, perfOverlayMode: "graph" });
  });

  it("persists and normalizes every high-FPS cap value", async () => {
    const mod = await import("../game/gameSettings");
    for (const cap of [30, 60, 90, 120, 144, 165, 240, 0] as const) {
      expect(mod.updateGameSettings({ fpsCap: cap }).fpsCap).toBe(cap);
      expect(JSON.parse(localStorage.getItem("ashwalker_settings_v1") ?? "{}").fpsCap).toBe(cap);
    }
    for (const cap of [90, 120, 144, 165, 240, 0]) {
      vi.resetModules();
      localStorage.setItem("ashwalker_settings_v1", JSON.stringify({ fpsCap: cap }));
      const reloaded = await import("../game/gameSettings");
      expect(reloaded.getGameSettings().fpsCap).toBe(cap);
    }
  });

  it("persists renderer backend selections and normalizes invalid values", async () => {
    const mod = await import("../game/gameSettings");
    expect(mod.DEFAULT_GAME_SETTINGS.rendererBackend).toBe("auto");
    expect(mod.updateGameSettings({ rendererBackend: "webgl" }).rendererBackend).toBe("webgl");
    expect(JSON.parse(localStorage.getItem("ashwalker_settings_v1") ?? "{}").rendererBackend).toBe("webgl");

    vi.resetModules();
    const reloaded = await import("../game/gameSettings");
    expect(reloaded.getGameSettings().rendererBackend).toBe("webgl");

    vi.resetModules();
    localStorage.setItem("ashwalker_settings_v1", JSON.stringify({ rendererBackend: "invalid" }));
    const normalized = await import("../game/gameSettings");
    expect(normalized.getGameSettings().rendererBackend).toBe("auto");
  });

  it("updates renderer backend with quality presets", async () => {
    const mod = await import("../game/gameSettings");
    expect(mod.applyQualityPreset("low").rendererBackend).toBe("canvas2d");
    expect(mod.applyQualityPreset("high").rendererBackend).toBe("auto");
  });

  it("falls back to uncapped (0) for invalid FPS cap values", async () => {
    const mod = await import("../game/gameSettings");
    for (const bad of [75, 360, -1, "144", null, Number.NaN]) {
      mod.updateGameSettings({ fpsCap: 120 });
      expect(mod.updateGameSettings({ fpsCap: bad as unknown as 0 }).fpsCap).toBe(0);
    }
    vi.resetModules();
    localStorage.setItem("ashwalker_settings_v1", JSON.stringify({ fpsCap: 999 }));
    const reloaded = await import("../game/gameSettings");
    expect(reloaded.getGameSettings().fpsCap).toBe(0);
  });

  it("supports transient updates without writing localStorage until flushed", async () => {
    const mod = await import("../game/gameSettings");
    mod.updateGameSettings({ cameraZoom: 1.0 });
    const seen: number[] = [];
    mod.subscribeGameSettings((next) => seen.push(next.cameraZoom));

    expect(mod.updateGameSettings({ cameraZoom: 1.2 }, { persist: false }).cameraZoom).toBe(1.2);
    expect(mod.updateGameSettingsTransient({ cameraZoom: 1.3 }).cameraZoom).toBe(1.3);
    expect(mod.getGameSettings().cameraZoom).toBe(1.3);
    expect(seen).toEqual([1.2, 1.3]);
    expect(JSON.parse(localStorage.getItem("ashwalker_settings_v1") ?? "{}").cameraZoom).toBe(1.0);

    mod.persistGameSettings();
    expect(JSON.parse(localStorage.getItem("ashwalker_settings_v1") ?? "{}").cameraZoom).toBe(1.3);
  });
});

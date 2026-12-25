import { describe, expect, it, vi } from "vitest";
import type { MapTerrainSnapshot } from "../api/types";
import { DEFAULT_GAME_SETTINGS } from "../game/gameSettings";
import { renderAtmosphereLayer } from "../game/render/atmosphereLayer";
import { isBakedDecalCollision } from "../game/render/clientDecor";
import { classifyElevationTile, decodeElevationGrid } from "../game/render/terrainLayer";

function mockCtx() {
  return {
    save: vi.fn(),
    restore: vi.fn(),
    beginPath: vi.fn(),
    closePath: vi.fn(),
    moveTo: vi.fn(),
    lineTo: vi.fn(),
    stroke: vi.fn(),
    fill: vi.fn(),
    fillRect: vi.fn(),
    arc: vi.fn(),
    ellipse: vi.fn(),
    fillStyle: "",
    strokeStyle: "",
    lineWidth: 1,
    globalAlpha: 1,
    createRadialGradient: () => ({ addColorStop: vi.fn() }),
  } as unknown as CanvasRenderingContext2D;
}

describe("wave3RenderAndElevation", () => {
  it("decodes elevationBase64 row-major and classifies 0/1/2 tiers", () => {
    const bytes = new Uint8Array([0, 1, 2, 1, 0, 2]);
    const b64 = btoa(String.fromCharCode(...bytes));
    const grid = decodeElevationGrid(b64, 3, 2);
    expect(grid).not.toBeNull();
    expect(Array.from(grid!)).toEqual([0, 1, 2, 1, 0, 2]);
    expect(classifyElevationTile(0)).toBe("low");
    expect(classifyElevationTile(1)).toBe("high");
    expect(classifyElevationTile(2)).toBe("ramp");
    expect(decodeElevationGrid(null, 3, 2)).toBeNull();
    expect(decodeElevationGrid(b64, 4, 4)).toBeNull();
  });

  it("suppresses 2D atmospheric motes when suppressMotes is true", () => {
    const terrain = { areaId: "AR01", tileset: "fields" } as MapTerrainSnapshot;
    const withMotes = mockCtx();
    const withoutMotes = mockCtx();
    renderAtmosphereLayer(withMotes, 640, 360, 1.5, terrain, { ...DEFAULT_GAME_SETTINGS, vfxLevel: "high" }, { x: 0, y: 0 });
    renderAtmosphereLayer(withoutMotes, 640, 360, 1.5, terrain, { ...DEFAULT_GAME_SETTINGS, vfxLevel: "high" }, { x: 0, y: 0 }, { suppressMotes: true });
    expect((withMotes.arc as ReturnType<typeof vi.fn>).mock.calls.length).toBeGreaterThan(0);
    expect((withoutMotes.arc as ReturnType<typeof vi.fn>).mock.calls.length).toBe(0);
  });

  it("isBakedDecalCollision is deterministic and skips a subset of floor cells", () => {
    expect(isBakedDecalCollision(4, 7, 12345)).toBe(isBakedDecalCollision(4, 7, 12345));
    let skipped = 0;
    for (let x = 0; x < 20; x++) {
      for (let y = 0; y < 20; y++) {
        if (isBakedDecalCollision(x, y, 42)) skipped++;
      }
    }
    expect(skipped).toBeGreaterThan(50);
    expect(skipped).toBeLessThan(200);
  });
});

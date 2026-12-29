import type { MapTerrainSnapshot, NpcDto, WorldTickSnapshot } from "../../api/types";
import type { UiLang } from "../../i18n/uiText";
import type { GameSettings } from "../gameSettings";
import { renderArena, type RenderState } from "../isoRenderer";

export interface WorldRenderFrame {
  width: number;
  height: number;
  dpr: number;
  dt: number;
  elapsed: number;
  terrain: MapTerrainSnapshot | null;
  tick: WorldTickSnapshot | null;
  state: RenderState;
  settings: GameSettings;
  npcs: readonly NpcDto[];
  npcQuestMarkers?: Readonly<Record<string, string>>;
  lang?: UiLang;
}

export interface WorldRenderer {
  readonly backend: "canvas2d" | "webgl";
  render(frame: WorldRenderFrame): void;
  dispose(): void;
}

let cachedWebglSupport: boolean | null = null;

export function isWebgl2Supported(): boolean {
  if (cachedWebglSupport !== null) return cachedWebglSupport;
  if (typeof document === "undefined" || typeof window === "undefined") {
    cachedWebglSupport = false;
    return false;
  }
  try {
    const probe = document.createElement("canvas");
    const gl = probe.getContext("webgl2", { failIfMajorPerformanceCaveat: true });
    cachedWebglSupport = gl !== null;
    if (gl) {
      const lose = gl.getExtension("WEBGL_lose_context");
      lose?.loseContext();
    }
  } catch {
    cachedWebglSupport = false;
  }
  return cachedWebglSupport;
}

export function shouldUseWebglBackend(settings: GameSettings, webglAvailable = isWebgl2Supported()): boolean {
  if (!webglAvailable) return false;
  const pref = (settings as GameSettings & { rendererBackend?: "auto" | "webgl" | "canvas2d" }).rendererBackend ?? "auto";
  if (pref === "canvas2d") return false;
  if (pref === "webgl") return true;
  // Auto mode enables PixiJS WebGL2 shaders/particles on medium/high and keeps Canvas 2D on low.
  return settings.qualityPreset !== "low";
}

export class Canvas2DWorldRenderer implements WorldRenderer {
  readonly backend = "canvas2d" as const;
  private readonly hostCanvas: HTMLCanvasElement;

  constructor(hostCanvas: HTMLCanvasElement) {
    this.hostCanvas = hostCanvas;
  }

  render(frame: WorldRenderFrame): void {
    const { width, height, dpr } = frame;
    const physW = Math.max(1, Math.floor(width * dpr));
    const physH = Math.max(1, Math.floor(height * dpr));
    if (this.hostCanvas.width !== physW || this.hostCanvas.height !== physH) {
      this.hostCanvas.width = physW;
      this.hostCanvas.height = physH;
    }
    const ctx = this.hostCanvas.getContext("2d");
    if (!ctx) return;
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    renderArena(
      ctx,
      width,
      height,
      frame.dt,
      frame.elapsed,
      frame.terrain,
      frame.tick,
      frame.state,
      frame.settings,
      frame.npcs,
      frame.npcQuestMarkers,
      null,
      frame.lang ?? "en"
    );
  }

  dispose(): void {
    // Host canvas is owned by React.
  }
}

/**
 * Manages seamless switching between Canvas2DWorldRenderer (instant frame-0 startup + Low fallback)
 * and the lazily code-split PixiJS v8 WebGL2 GPU renderer without blocking initial bundle load.
 */
export class WorldRendererController {
  private readonly hostCanvas: HTMLCanvasElement;
  private readonly canvas2d: Canvas2DWorldRenderer;
  private webglRenderer: WorldRenderer | null = null;
  private loadingWebgl = false;
  private webglFailed = false;
  private disposed = false;

  constructor(hostCanvas: HTMLCanvasElement) {
    this.hostCanvas = hostCanvas;
    this.canvas2d = new Canvas2DWorldRenderer(hostCanvas);
  }

  get activeBackend(): "canvas2d" | "webgl" {
    return this.webglRenderer ? "webgl" : "canvas2d";
  }

  render(frame: WorldRenderFrame): void {
    if (this.disposed) return;

    const wantWebgl = !this.webglFailed && shouldUseWebglBackend(frame.settings);
    if (wantWebgl && !this.webglRenderer && !this.loadingWebgl) {
      this.startWebglLoad(frame.width, frame.height, frame.dpr);
    } else if (!wantWebgl && this.webglRenderer) {
      this.webglRenderer.dispose();
      this.webglRenderer = null;
    }

    if (wantWebgl && this.webglRenderer) {
      try {
        this.webglRenderer.render(frame);
        return;
      } catch {
        this.webglRenderer.dispose();
        this.webglRenderer = null;
        this.webglFailed = true;
      }
    }

    this.canvas2d.render(frame);
  }

  private startWebglLoad(width: number, height: number, dpr: number): void {
    this.loadingWebgl = true;
    void import("./pixiWorldRenderer")
      .then(async ({ createPixiWorldRenderer }) => {
        if (this.disposed) return;
        const renderer = await createPixiWorldRenderer(this.hostCanvas, width, height, dpr, () => {
          if (this.webglRenderer) {
            this.webglRenderer.dispose();
            this.webglRenderer = null;
          }
          this.webglFailed = true;
        });
        if (this.disposed) {
          renderer.dispose();
          return;
        }
        this.webglRenderer = renderer;
      })
      .catch(() => {
        this.webglFailed = true;
      })
      .finally(() => {
        this.loadingWebgl = false;
      });
  }

  dispose(): void {
    this.disposed = true;
    if (this.webglRenderer) {
      this.webglRenderer.dispose();
      this.webglRenderer = null;
    }
    this.canvas2d.dispose();
  }
}

import {
  Application,
  BlurFilter,
  CanvasSource,
  ColorMatrixFilter,
  Container,
  DisplacementFilter,
  Particle,
  ParticleContainer,
  Sprite,
  Texture,
} from "pixi.js";
import { renderArena } from "../isoRenderer";
import { resolveBiomeProfile, type BiomeProfileKey } from "./biomeVisuals";
import type { WorldRenderFrame, WorldRenderer } from "./worldRenderer";

interface GpuMote {
  particle: Particle;
  vx: number;
  vy: number;
  phase: number;
  baseAlpha: number;
  baseScale: number;
}

const BIOME_COLOR_TINT: Record<BiomeProfileKey, { tint: number; contrast: number; saturate: number; brightness: number; heatHaze: number }> = {
  fields: { tint: 0xd9a26c, contrast: 0.08, saturate: -0.05, brightness: 1.0, heatHaze: 0 },
  glass_march: { tint: 0xe6b872, contrast: 0.12, saturate: 0.06, brightness: 1.03, heatHaze: 1.2 },
  frost: { tint: 0xa8e0ff, contrast: 0.10, saturate: 0.04, brightness: 1.02, heatHaze: 0.8 },
  fen: { tint: 0x99d978, contrast: 0.10, saturate: -0.04, brightness: 0.98, heatHaze: 0 },
  chasm: { tint: 0xb784ff, contrast: 0.16, saturate: 0.12, brightness: 0.96, heatHaze: 2.0 },
  keep: { tint: 0x9ec0d9, contrast: 0.10, saturate: -0.08, brightness: 0.99, heatHaze: 0 },
  caldera: { tint: 0xff944d, contrast: 0.15, saturate: 0.14, brightness: 1.02, heatHaze: 2.6 },
  crypt: { tint: 0x6ec9b0, contrast: 0.14, saturate: -0.06, brightness: 0.97, heatHaze: 0 },
  spear_pass: { tint: 0xd4c6a8, contrast: 0.09, saturate: -0.06, brightness: 1.0, heatHaze: 0.6 },
  hub: { tint: 0xf2cb74, contrast: 0.06, saturate: 0.05, brightness: 1.04, heatHaze: 0 },
};

function createSoftGlowTexture(): Texture {
  const c = document.createElement("canvas");
  c.width = 32;
  c.height = 32;
  const g = c.getContext("2d");
  if (g) {
    const grad = g.createRadialGradient(16, 16, 0, 16, 16, 16);
    grad.addColorStop(0, "rgba(255,255,255,1)");
    grad.addColorStop(0.35, "rgba(255,255,255,0.55)");
    grad.addColorStop(1, "rgba(255,255,255,0)");
    g.fillStyle = grad;
    g.fillRect(0, 0, 32, 32);
  }
  return Texture.from(c);
}

function createHeatNoiseTexture(): Texture {
  const c = document.createElement("canvas");
  c.width = 128;
  c.height = 128;
  const g = c.getContext("2d");
  if (g) {
    const img = g.createImageData(128, 128);
    const data = img.data;
    for (let y = 0; y < 128; y++) {
      for (let x = 0; x < 128; x++) {
        const i = (y * 128 + x) * 4;
        const waveX = Math.sin((x / 128) * Math.PI * 4) * Math.cos((y / 128) * Math.PI * 4);
        const waveY = Math.cos((x / 128) * Math.PI * 6 + (y / 128) * Math.PI * 2);
        data[i] = Math.max(0, Math.min(255, Math.round(128 + waveX * 110)));
        data[i + 1] = Math.max(0, Math.min(255, Math.round(128 + waveY * 110)));
        data[i + 2] = 128;
        data[i + 3] = 255;
      }
    }
    g.putImageData(img, 0, 0);
  }
  const tex = Texture.from(c);
  tex.source.addressMode = "repeat";
  return tex;
}

class PixiWorldRendererImpl implements WorldRenderer {
  readonly backend = "webgl" as const;
  private readonly app: Application;
  private readonly hostCanvas: HTMLCanvasElement;
  private readonly worldCanvas: HTMLCanvasElement;
  private readonly worldCtx: CanvasRenderingContext2D;
  private readonly worldSource: CanvasSource;
  private readonly worldTexture: Texture;
  private readonly worldContainer: Container;
  private readonly worldSprite: Sprite;
  private readonly bloomSprite: Sprite;
  private readonly colorMatrix: ColorMatrixFilter;
  private readonly bloomBlur: BlurFilter;
  private readonly dispSprite: Sprite;
  private readonly dispFilter: DisplacementFilter;
  private readonly particleTexture: Texture;
  private readonly particleContainer: ParticleContainer;
  private readonly motes: GpuMote[] = [];
  private readonly onContextLost: (e: Event) => void;
  private activeBiome: BiomeProfileKey | null = null;
  private activeParticleTarget = 0;
  private lastCamX = 0;
  private lastCamY = 0;
  private lastW = 0;
  private lastH = 0;
  private lastDpr = 1;
  private disposed = false;

  constructor(
    app: Application,
    hostCanvas: HTMLCanvasElement,
    width: number,
    height: number,
    dpr: number,
    onFallback: () => void
  ) {
    this.app = app;
    this.hostCanvas = hostCanvas;
    this.lastW = Math.max(1, Math.floor(width));
    this.lastH = Math.max(1, Math.floor(height));
    this.lastDpr = dpr;

    this.worldCanvas = document.createElement("canvas");
    this.worldCanvas.width = Math.max(1, Math.floor(this.lastW * dpr));
    this.worldCanvas.height = Math.max(1, Math.floor(this.lastH * dpr));
    const ctx = this.worldCanvas.getContext("2d");
    if (!ctx) throw new Error("Failed to acquire 2D world staging context");
    this.worldCtx = ctx;

    this.worldSource = new CanvasSource({ resource: this.worldCanvas, resolution: dpr });
    this.worldTexture = new Texture({ source: this.worldSource, dynamic: true });

    this.worldContainer = new Container();
    this.worldSprite = new Sprite(this.worldTexture);
    this.worldSprite.width = this.lastW;
    this.worldSprite.height = this.lastH;
    this.worldContainer.addChild(this.worldSprite);

    // GPU selective bloom copy (additive low-alpha blur pass on high preset)
    this.bloomSprite = new Sprite(this.worldTexture);
    this.bloomSprite.width = this.lastW;
    this.bloomSprite.height = this.lastH;
    this.bloomSprite.blendMode = "add";
    this.bloomSprite.alpha = 0.11;
    this.bloomBlur = new BlurFilter({ strength: 7, quality: 2 });
    this.bloomSprite.filters = [this.bloomBlur];
    this.worldContainer.addChild(this.bloomSprite);

    // GPU Biome Color-Grading LUT & procedural Heat-Haze Displacement shader
    this.colorMatrix = new ColorMatrixFilter();
    const dispTex = createHeatNoiseTexture();
    this.dispSprite = new Sprite(dispTex);
    this.dispSprite.width = this.lastW;
    this.dispSprite.height = this.lastH;
    this.dispSprite.visible = false;
    this.app.stage.addChild(this.dispSprite);
    this.dispFilter = new DisplacementFilter({ sprite: this.dispSprite, scale: 0 });
    this.worldContainer.filters = [this.colorMatrix];

    this.app.stage.addChild(this.worldContainer);

    // GPU-batched atmospheric particles (additive glow embers/ash/snow/sparks)
    this.particleTexture = createSoftGlowTexture();
    this.particleContainer = new ParticleContainer({
      dynamicProperties: {
        position: true,
        scale: true,
        color: true,
        rotation: false,
      },
    });
    this.particleContainer.blendMode = "add";
    this.app.stage.addChild(this.particleContainer);

    // Mount WebGL2 canvas cleanly behind hostCanvas (hostCanvas stays transparent on top for crisp World-UI + pointer events)
    const glCanvas = this.app.canvas;
    glCanvas.className = "arena-webgl-canvas";
    glCanvas.setAttribute("aria-hidden", "true");
    glCanvas.style.position = "absolute";
    glCanvas.style.inset = "0";
    glCanvas.style.width = "100%";
    glCanvas.style.height = "100%";
    glCanvas.style.pointerEvents = "none";
    glCanvas.style.zIndex = "0";

    const parent = this.hostCanvas.parentElement;
    if (parent) {
      if (getComputedStyle(parent).position === "static") {
        parent.style.position = "relative";
      }
      parent.insertBefore(glCanvas, this.hostCanvas);
    }
    this.hostCanvas.style.position = "relative";
    this.hostCanvas.style.zIndex = "1";
    this.hostCanvas.style.background = "transparent";

    this.onContextLost = (e: Event) => {
      e.preventDefault();
      onFallback();
    };
    glCanvas.addEventListener("webglcontextlost", this.onContextLost, false);
  }

  private syncBiomeShaders(biome: BiomeProfileKey, highQuality: boolean): void {
    const preset = BIOME_COLOR_TINT[biome] ?? BIOME_COLOR_TINT.fields;
    if (this.activeBiome !== biome) {
      this.activeBiome = biome;
      this.colorMatrix.reset();
      if (preset.contrast !== 0) this.colorMatrix.contrast(preset.contrast, true);
      if (preset.saturate !== 0) this.colorMatrix.saturate(preset.saturate, true);
      if (preset.brightness !== 1) this.colorMatrix.brightness(preset.brightness, true);
      for (const m of this.motes) {
        m.particle.tint = preset.tint;
      }
    }

    this.bloomSprite.visible = highQuality;
    const useHaze = highQuality && preset.heatHaze > 0;
    this.dispFilter.scale.x = useHaze ? preset.heatHaze : 0;
    this.dispFilter.scale.y = useHaze ? preset.heatHaze * 1.4 : 0;
    const wantFilters = useHaze ? [this.colorMatrix, this.dispFilter] : [this.colorMatrix];
    if (this.worldContainer.filters?.length !== wantFilters.length) {
      this.worldContainer.filters = wantFilters;
    }
  }

  private syncParticles(targetCount: number, width: number, height: number, biome: BiomeProfileKey): void {
    if (this.activeParticleTarget === targetCount) return;
    this.activeParticleTarget = targetCount;
    const preset = BIOME_COLOR_TINT[biome] ?? BIOME_COLOR_TINT.fields;

    while (this.motes.length < targetCount) {
      const baseScale = 0.08 + Math.random() * 0.22;
      const baseAlpha = 0.14 + Math.random() * 0.34;
      const p = new Particle({
        texture: this.particleTexture,
        x: Math.random() * width,
        y: Math.random() * height,
        scaleX: baseScale,
        scaleY: baseScale,
        alpha: baseAlpha,
        tint: preset.tint,
      });
      this.particleContainer.addParticle(p);
      this.motes.push({
        particle: p,
        vx: -14 + Math.random() * 28,
        vy: -26 - Math.random() * 24,
        phase: Math.random() * Math.PI * 2,
        baseAlpha,
        baseScale,
      });
    }
    while (this.motes.length > targetCount) {
      const removed = this.motes.pop();
      if (removed) this.particleContainer.removeParticle(removed.particle);
    }
  }

  render(frame: WorldRenderFrame): void {
    if (this.disposed) return;
    const { width, height, dpr, dt, elapsed, terrain, tick, state, settings } = frame;
    const w = Math.max(1, Math.floor(width));
    const h = Math.max(1, Math.floor(height));
    const physW = Math.max(1, Math.floor(w * dpr));
    const physH = Math.max(1, Math.floor(h * dpr));

    if (w !== this.lastW || h !== this.lastH || dpr !== this.lastDpr) {
      this.lastW = w;
      this.lastH = h;
      this.lastDpr = dpr;
      this.worldCanvas.width = physW;
      this.worldCanvas.height = physH;
      this.worldSource.resize(w, h, dpr);
      this.worldSprite.width = w;
      this.worldSprite.height = h;
      this.bloomSprite.width = w;
      this.bloomSprite.height = h;
      this.dispSprite.width = w;
      this.dispSprite.height = h;
      this.app.renderer.resolution = dpr;
      this.app.renderer.resize(w, h);
    }

    if (this.hostCanvas.width !== physW || this.hostCanvas.height !== physH) {
      this.hostCanvas.width = physW;
      this.hostCanvas.height = physH;
    }
    const uiCtx = this.hostCanvas.getContext("2d");
    if (!uiCtx) return;
    uiCtx.setTransform(dpr, 0, 0, dpr, 0, 0);

    // 1. Render deterministic world + lighting into offscreen staging canvas, flush crisp HiDPI World-UI onto hostCanvas
    this.worldCtx.setTransform(dpr, 0, 0, dpr, 0, 0);
    const highQuality = settings.vfxLevel === "high";
    const particleBudget = highQuality ? 260 : settings.vfxLevel === "medium" ? 110 : 0;
    renderArena(
      this.worldCtx,
      w,
      h,
      dt,
      elapsed,
      terrain,
      tick,
      state,
      settings,
      frame.npcs,
      frame.npcQuestMarkers,
      uiCtx,
      frame.lang ?? "en",
      particleBudget > 0
    );
    this.worldSource.update();

    // 2. Update GPU biome LUT, heat-haze displacement & GPU atmospheric particles
    const biome = resolveBiomeProfile(terrain?.areaId, terrain?.tileset);
    this.syncBiomeShaders(biome, highQuality);
    if (highQuality && this.dispFilter.scale.x > 0) {
      this.dispSprite.x = (elapsed * 18) % 128;
      this.dispSprite.y = (elapsed * 32) % 128;
    }

    this.syncParticles(particleBudget, w, h, biome);

    const cam = state.smoothCamera ?? state.smoothPlayer ?? tick?.player.position ?? { x: 0, y: 0 };
    const camDx = (cam.x - this.lastCamX) * 22;
    const camDy = (cam.y - this.lastCamY) * 14;
    this.lastCamX = cam.x;
    this.lastCamY = cam.y;
    const frostFall = biome === "frost" ? 1 : -1;

    for (let i = 0; i < this.motes.length; i++) {
      const m = this.motes[i];
      const p = m.particle;
      p.x += (m.vx + Math.sin(elapsed * 1.4 + m.phase) * 12) * dt - camDx;
      p.y += m.vy * -frostFall * dt - camDy;
      if (p.x < -16) p.x += w + 32;
      else if (p.x > w + 16) p.x -= w + 32;
      if (p.y < -16) p.y += h + 32;
      else if (p.y > h + 16) p.y -= h + 32;
      const pulse = 0.72 + Math.sin(elapsed * 2.6 + m.phase) * 0.28;
      p.alpha = m.baseAlpha * pulse;
    }

    this.app.render();
  }

  dispose(): void {
    if (this.disposed) return;
    this.disposed = true;
    const glCanvas = this.app.canvas;
    glCanvas.removeEventListener("webglcontextlost", this.onContextLost, false);
    glCanvas.remove();
    this.hostCanvas.style.zIndex = "";
    this.hostCanvas.style.background = "";
    this.worldTexture.destroy(true);
    this.particleTexture.destroy(true);
    this.dispSprite.texture.destroy(true);
    this.app.destroy(false, { children: true });
  }
}

export async function createPixiWorldRenderer(
  hostCanvas: HTMLCanvasElement,
  width: number,
  height: number,
  dpr: number,
  onFallback: () => void
): Promise<WorldRenderer> {
  const app = new Application();
  await app.init({
    width: Math.max(1, Math.floor(width)),
    height: Math.max(1, Math.floor(height)),
    resolution: dpr,
    autoDensity: true,
    antialias: false,
    backgroundAlpha: 0,
    preference: "webgl",
    powerPreference: "high-performance",
    autoStart: false,
  });
  return new PixiWorldRendererImpl(app, hostCanvas, width, height, dpr, onFallback);
}

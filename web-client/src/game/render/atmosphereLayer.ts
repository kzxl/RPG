import type { MapTerrainSnapshot, Vec2Dto } from "../../api/types";
import type { GameSettings } from "../gameSettings";
import { BIOME_VISUAL_PROFILES, resolveBiomeProfile, type BiomeProfileKey } from "./biomeVisuals";
import { getCanvasTheme } from "./themeTokens";

export interface AtmosphereLayerOptions {
  /** Skip 2D canvas motes when the GPU particle container renders motes instead. */
  suppressMotes?: boolean;
  /** Optional tile grid and projection used to concentrate soft drifting fog near walls. */
  tiles?: Uint8Array | null;
  halfW?: number;
  halfH?: number;
  w2s?: (pt: Vec2Dto, c: Vec2Dto) => Vec2Dto;
}

export const FOG_TILE_SIZE = 512;
const FOG_BUF_SCALE = 0.25;
const WALL_PUFF_SIZE = 64;
const BOKEH_SIZE = 48;

export interface FogLayerSpec {
  readonly tileW: number;
  readonly tileH: number;
  readonly rotationRad: number;
  readonly driftX: number;
  readonly driftY: number;
  readonly parallax: number;
  readonly alpha: number;
  readonly phaseX: number;
  readonly phaseY: number;
}

/** Two incommensurate, differently-rotated fog layers (>1920px effective period at 1080p). */
export const FOG_LAYER_SPECS: readonly [FogLayerSpec, FogLayerSpec] = [
  { tileW: 540, tileH: 472, rotationRad: 0.31, driftX: 4.2, driftY: 1.3, parallax: 0.48, alpha: 0.50, phaseX: 0, phaseY: 0 },
  { tileW: 408, tileH: 356, rotationRad: -0.58, driftX: -3.1, driftY: 2.0, parallax: 0.86, alpha: 0.38, phaseX: 113, phaseY: 67 },
];

const BIOME_FOG_RGB: Record<BiomeProfileKey, readonly [number, number, number]> = {
  fields: [164, 158, 152],
  glass_march: [194, 174, 146],
  frost: [174, 212, 232],
  fen: [122, 156, 114],
  chasm: [150, 116, 194],
  keep: [148, 162, 182],
  caldera: [188, 134, 108],
  crypt: [108, 154, 148],
  spear_pass: [166, 170, 184],
  hub: [132, 148, 174],
};

const BIOME_EMBER_RGB: Record<BiomeProfileKey, readonly [number, number, number]> = {
  fields: [242, 156, 86],
  glass_march: [244, 184, 96],
  frost: [188, 234, 255],
  fen: [164, 216, 112],
  chasm: [196, 136, 255],
  keep: [176, 204, 232],
  caldera: [255, 132, 54],
  crypt: [124, 212, 186],
  spear_pass: [224, 198, 144],
  hub: [252, 214, 128],
};

const fogTileCache = new Map<string, HTMLCanvasElement>();
const wallPuffCache = new Map<string, HTMLCanvasElement>();
const bokehSpriteCache = new Map<string, HTMLCanvasElement>();
let fogBufCanvas: HTMLCanvasElement | null = null;
let fogBufCtx: CanvasRenderingContext2D | null = null;
let edgeMaskCanvas: HTMLCanvasElement | null = null;
let fogNoiseValues: Float32Array | null = null;
const scratchTilePt: Vec2Dto = { x: 0, y: 0 };

function hashPeriodic(x: number, y: number, period: number, seed: number): number {
  const px = ((x % period) + period) % period;
  const py = ((y % period) + period) % period;
  let h = (Math.imul(px, 374761393) + Math.imul(py, 668265263) + Math.imul(seed, 1442695041)) | 0;
  h = Math.imul(h ^ (h >>> 13), 1274126177);
  return ((h ^ (h >>> 16)) >>> 0) / 4294967296;
}

function periodicSmoothNoise(u: number, v: number, period: number, seed: number): number {
  const sx = u * period;
  const sy = v * period;
  const x0 = Math.floor(sx);
  const y0 = Math.floor(sy);
  const fx = sx - x0;
  const fy = sy - y0;
  const ux = fx * fx * (3 - 2 * fx);
  const uy = fy * fy * (3 - 2 * fy);
  const n00 = hashPeriodic(x0, y0, period, seed);
  const n10 = hashPeriodic(x0 + 1, y0, period, seed);
  const n01 = hashPeriodic(x0, y0 + 1, period, seed);
  const n11 = hashPeriodic(x0 + 1, y0 + 1, period, seed);
  const nx0 = n00 + (n10 - n00) * ux;
  const nx1 = n01 + (n11 - n01) * ux;
  return nx0 + (nx1 - nx0) * uy;
}

function wrap01(v: number): number {
  return v - Math.floor(v);
}

/** Shared tileable 512x512 domain-warped 4-octave fBm alpha field in [0, 1], computed once. */
export function getFogNoiseValues(): Float32Array {
  if (fogNoiseValues) return fogNoiseValues;
  const size = FOG_TILE_SIZE;
  const inv = 1 / size;
  const out = new Float32Array(size * size);
  for (let y = 0; y < size; y++) {
    const v = y * inv;
    const row = y * size;
    for (let x = 0; x < size; x++) {
      const u = x * inv;
      // Domain warp in periodic [0, 1) UV space breaks up axis-aligned grid blobs.
      const wx =
        (periodicSmoothNoise(u, v, 2, 11) * 0.65 +
          periodicSmoothNoise(u, v, 4, 29) * 0.35 -
          0.5) *
        0.24;
      const wy =
        (periodicSmoothNoise(u, v, 2, 37) * 0.65 +
          periodicSmoothNoise(u, v, 4, 71) * 0.35 -
          0.5) *
        0.24;
      const wu = wrap01(u + wx);
      const wv = wrap01(v + wy);
      const n =
        periodicSmoothNoise(wu, wv, 3, 17) * 0.46 +
        periodicSmoothNoise(wu, wv, 6, 53) * 0.28 +
        periodicSmoothNoise(wu, wv, 12, 109) * 0.17 +
        periodicSmoothNoise(wu, wv, 24, 197) * 0.09;
      // Carve soft openings between cloud banks so fog drifts as wispy veils rather than dots.
      const t = Math.max(0, Math.min(1, (n - 0.36) / 0.56));
      out[row + x] = t * t * (3 - 2 * t);
    }
  }
  fogNoiseValues = out;
  return out;
}

function getFogNoiseTile(biome: BiomeProfileKey): HTMLCanvasElement | null {
  const hit = fogTileCache.get(biome);
  if (hit) return hit;
  if (typeof document === "undefined") return null;
  const c = document.createElement("canvas");
  c.width = FOG_TILE_SIZE;
  c.height = FOG_TILE_SIZE;
  const g = c.getContext("2d");
  if (!g || typeof g.createImageData !== "function" || typeof g.putImageData !== "function") return null;
  const [r, gr, b] = BIOME_FOG_RGB[biome] ?? BIOME_FOG_RGB.fields;
  const noise = getFogNoiseValues();
  const img = g.createImageData(FOG_TILE_SIZE, FOG_TILE_SIZE);
  const data = img.data;
  for (let i = 0; i < noise.length; i++) {
    const o = i * 4;
    data[o] = r;
    data[o + 1] = gr;
    data[o + 2] = b;
    data[o + 3] = Math.round(Math.min(1, noise[i]) * 255);
  }
  g.putImageData(img, 0, 0);
  fogTileCache.set(biome, c);
  return c;
}

function getWallFogPuff(biome: BiomeProfileKey): HTMLCanvasElement | null {
  const hit = wallPuffCache.get(biome);
  if (hit) return hit;
  if (typeof document === "undefined") return null;
  const c = document.createElement("canvas");
  c.width = WALL_PUFF_SIZE;
  c.height = WALL_PUFF_SIZE;
  const g = c.getContext("2d");
  if (!g || typeof g.createImageData !== "function" || typeof g.putImageData !== "function") return null;
  const [r, gr, b] = BIOME_FOG_RGB[biome] ?? BIOME_FOG_RGB.fields;
  const noise = getFogNoiseValues();
  const img = g.createImageData(WALL_PUFF_SIZE, WALL_PUFF_SIZE);
  const data = img.data;
  const half = WALL_PUFF_SIZE * 0.5;
  const sampleStep = Math.max(1, Math.floor(FOG_TILE_SIZE / WALL_PUFF_SIZE));
  for (let y = 0; y < WALL_PUFF_SIZE; y++) {
    const ny = (y - half) / half;
    for (let x = 0; x < WALL_PUFF_SIZE; x++) {
      const nx = (x - half) / half;
      const dist = Math.hypot(nx, ny);
      const radial = Math.max(0, 1 - dist);
      const n = noise[((y * sampleStep) & (FOG_TILE_SIZE - 1)) * FOG_TILE_SIZE + ((x * sampleStep) & (FOG_TILE_SIZE - 1))];
      const a = radial * radial * (0.45 + 0.55 * n);
      const o = (y * WALL_PUFF_SIZE + x) * 4;
      data[o] = r;
      data[o + 1] = gr;
      data[o + 2] = b;
      data[o + 3] = Math.round(Math.min(1, a) * 255);
    }
  }
  g.putImageData(img, 0, 0);
  wallPuffCache.set(biome, c);
  return c;
}

function getCenterCutoutMask(): HTMLCanvasElement | null {
  if (edgeMaskCanvas) return edgeMaskCanvas;
  if (typeof document === "undefined") return null;
  const c = document.createElement("canvas");
  c.width = 64;
  c.height = 64;
  const g = c.getContext("2d");
  if (!g || typeof g.createRadialGradient !== "function") return null;
  const grad = g.createRadialGradient(32, 32, 4, 32, 32, 32);
  grad.addColorStop(0, "rgba(0,0,0,0.84)");
  grad.addColorStop(0.55, "rgba(0,0,0,0.58)");
  grad.addColorStop(0.85, "rgba(0,0,0,0.14)");
  grad.addColorStop(1, "rgba(0,0,0,0)");
  g.fillStyle = grad;
  g.fillRect(0, 0, 64, 64);
  edgeMaskCanvas = c;
  return c;
}

function getBokehSprite(rgb: readonly [number, number, number]): HTMLCanvasElement | null {
  const key = `${rgb[0]},${rgb[1]},${rgb[2]}`;
  const hit = bokehSpriteCache.get(key);
  if (hit) return hit;
  if (typeof document === "undefined") return null;
  const c = document.createElement("canvas");
  c.width = BOKEH_SIZE;
  c.height = BOKEH_SIZE;
  const g = c.getContext("2d");
  if (!g || typeof g.createRadialGradient !== "function") return null;
  const r = BOKEH_SIZE * 0.5;
  const grad = g.createRadialGradient(r, r, r * 0.1, r, r, r);
  grad.addColorStop(0, `rgba(${rgb[0]},${rgb[1]},${rgb[2]},0.65)`);
  grad.addColorStop(0.5, `rgba(${rgb[0]},${rgb[1]},${rgb[2]},0.28)`);
  grad.addColorStop(1, `rgba(${rgb[0]},${rgb[1]},${rgb[2]},0)`);
  g.fillStyle = grad;
  g.fillRect(0, 0, BOKEH_SIZE, BOKEH_SIZE);
  bokehSpriteCache.set(key, c);
  return c;
}

function ensureFogBuffer(bw: number, bh: number): CanvasRenderingContext2D | null {
  if (typeof document === "undefined") return null;
  if (!fogBufCanvas || !fogBufCtx) {
    fogBufCanvas = document.createElement("canvas");
    fogBufCanvas.width = bw;
    fogBufCanvas.height = bh;
    fogBufCtx = fogBufCanvas.getContext("2d");
  }
  if (!fogBufCtx) return null;
  if (fogBufCanvas.width !== bw || fogBufCanvas.height !== bh) {
    fogBufCanvas.width = bw;
    fogBufCanvas.height = bh;
  }
  return fogBufCtx;
}

function drawTiledFogLayer(
  g: CanvasRenderingContext2D,
  tile: HTMLCanvasElement,
  bw: number,
  bh: number,
  tileW: number,
  tileH: number,
  offsetX: number,
  offsetY: number,
  rotationRad: number,
  alpha: number
): void {
  const ox = ((offsetX % tileW) + tileW) % tileW;
  const oy = ((offsetY % tileH) + tileH) % tileH;
  g.save();
  g.globalAlpha = alpha;
  if (rotationRad !== 0 && typeof g.translate === "function" && typeof g.rotate === "function") {
    const cx = bw * 0.5;
    const cy = bh * 0.5;
    const halfDiag = Math.ceil(Math.hypot(bw, bh) * 0.5) + 4;
    g.translate(cx, cy);
    g.rotate(rotationRad);
    const startX = -halfDiag - tileW + ox;
    const startY = -halfDiag - tileH + oy;
    for (let y = startY; y < halfDiag; y += tileH) {
      for (let x = startX; x < halfDiag; x += tileW) {
        g.drawImage(tile, x, y, tileW, tileH);
      }
    }
  } else {
    const startX = ox - tileW;
    const startY = oy - tileH;
    for (let y = startY; y < bh; y += tileH) {
      for (let x = startX; x < bw; x += tileW) {
        g.drawImage(tile, x, y, tileW, tileH);
      }
    }
  }
  g.restore();
}

function isWall(t: number): boolean {
  return t === 2 || t === 6;
}

function isFloor(t: number): boolean {
  return t === 1 || t === 4 || t === 7 || t === 8 || t === 9;
}

function drawWallHuggingFog(
  ctx: CanvasRenderingContext2D,
  width: number,
  height: number,
  elapsed: number,
  terrain: MapTerrainSnapshot,
  biome: BiomeProfileKey,
  cam: Vec2Dto,
  tiles: Uint8Array,
  halfW: number,
  halfH: number,
  w2s: (pt: Vec2Dto, c: Vec2Dto) => Vec2Dto,
  high: boolean
): void {
  const puff = getWallFogPuff(biome);
  if (!puff || terrain.width <= 0 || terrain.height <= 0) return;
  const stride = high ? 2 : 3;
  const span = Math.ceil(Math.max(width / Math.max(1, halfW * 2), height / Math.max(1, halfH * 2)) + 3);
  const minGx = Math.max(0, Math.floor((cam.x - span - terrain.originX) / stride) * stride);
  const maxGx = Math.min(terrain.width - 1, Math.ceil(cam.x + span - terrain.originX));
  const minGy = Math.max(0, Math.floor((cam.y - span - terrain.originY) / stride) * stride);
  const maxGy = Math.min(terrain.height - 1, Math.ceil(cam.y + span - terrain.originY));
  const tw = terrain.width;
  const th = terrain.height;
  const puffW = halfW * 3.8;
  const puffH = halfH * 3.4;
  let drawn = 0;
  const maxStamps = high ? 24 : 12;

  ctx.save();
  for (let gy = minGy; gy <= maxGy && drawn < maxStamps; gy += stride) {
    const row = gy * tw;
    for (let gx = minGx; gx <= maxGx && drawn < maxStamps; gx += stride) {
      if (!isWall(tiles[row + gx])) continue;
      const bordersFloor =
        (gx + 1 < tw && isFloor(tiles[row + gx + 1])) ||
        (gy + 1 < th && isFloor(tiles[row + tw + gx])) ||
        (gx > 0 && isFloor(tiles[row + gx - 1])) ||
        (gy > 0 && isFloor(tiles[row - tw + gx]));
      if (!bordersFloor) continue;
      scratchTilePt.x = terrain.originX + gx + 0.5;
      scratchTilePt.y = terrain.originY + gy + 0.5;
      const sp = w2s(scratchTilePt, cam);
      if (sp.x < -puffW || sp.x > width + puffW || sp.y < -puffH || sp.y > height + puffH) continue;
      const phase = (gx * 1.73 + gy * 2.31) % 6.28;
      const driftX = Math.sin(elapsed * 0.35 + phase) * 10;
      const driftY = Math.cos(elapsed * 0.28 + phase) * 4;
      ctx.globalAlpha = (high ? 0.22 : 0.15) * (0.78 + 0.22 * Math.sin(elapsed * 0.5 + phase));
      ctx.drawImage(puff, sp.x + driftX - puffW * 0.5, sp.y + driftY - puffH * 0.45, puffW, puffH);
      drawn++;
    }
  }
  ctx.restore();
}

export function renderAtmosphereLayer(
  ctx: CanvasRenderingContext2D,
  width: number,
  height: number,
  elapsed: number,
  terrain: MapTerrainSnapshot,
  settings: GameSettings,
  cam: Vec2Dto = { x: 0, y: 0 },
  options?: AtmosphereLayerOptions
): void {
  const theme = getCanvasTheme();
  const biomeKey = resolveBiomeProfile(terrain.areaId, terrain.tileset);
  const profile = BIOME_VISUAL_PROFILES[biomeKey];
  const level = settings.vfxLevel;
  const high = level === "high";
  const moteCount = options?.suppressMotes ? 0 : level === "low" ? 12 : level === "medium" ? 28 : 48;
  const isStorm = profile.ambientKind === "storm";
  const isFrost = profile.ambientKind === "frost";
  const isFog = profile.ambientKind === "fog";
  const isChasm = profile.ambientKind === "chasm";
  const isHub = profile.ambientKind === "hub";
  const isSand = profile.ambientKind === "sand";

  // 1. Warm/cool directional key-light wash from biome sun side
  const hasRadialGradient = typeof ctx.createRadialGradient === "function";
  if (hasRadialGradient) {
    const keyX = profile.sunDx >= 0 ? width * 0.86 : width * 0.14;
    const keyY = width > 0 ? height * 0.12 : 0;
    const keyR = Math.max(width, height) * 0.72;
    const keyGrad = ctx.createRadialGradient(keyX, keyY, Math.min(width, height) * 0.08, keyX, keyY, keyR);
    keyGrad.addColorStop(0, profile.tokens.keyLight);
    keyGrad.addColorStop(1, profile.tokens.keyLightEdge);
    ctx.fillStyle = keyGrad;
    ctx.fillRect(0, 0, width, height);
  }

  // 2. Soft, slow drifting fog from cached noise texture with two parallax layers (medium/high only; denser near walls & screen edges, low in center so telegraphs stay sharp)
  if (level !== "low" && typeof ctx.drawImage === "function" && width > 0 && height > 0) {
    const fogTile = getFogNoiseTile(biomeKey);
    const bw = Math.max(1, Math.ceil(width * FOG_BUF_SCALE));
    const bh = Math.max(1, Math.ceil(height * FOG_BUF_SCALE));
    const fctx = fogTile ? ensureFogBuffer(bw, bh) : null;
    if (fogTile && fctx && fogBufCanvas) {
      fctx.setTransform(1, 0, 0, 1, 0, 0);
      fctx.globalCompositeOperation = "source-over";
      fctx.clearRect(0, 0, bw, bh);
      fctx.imageSmoothingEnabled = true;

      const camIsoX = (cam.x - cam.y) * 32 * FOG_BUF_SCALE;
      const camIsoY = (cam.x + cam.y) * 16 * FOG_BUF_SCALE;
      const windDir = profile.sunDx >= 0 ? 1 : -1;

      // Two incommensurate, domain-warped fog layers with distinct scale & rotation so no period repeats at 1920x1080.
      for (let i = 0; i < FOG_LAYER_SPECS.length; i++) {
        const layer = FOG_LAYER_SPECS[i];
        drawTiledFogLayer(
          fctx,
          fogTile,
          bw,
          bh,
          layer.tileW,
          layer.tileH,
          elapsed * layer.driftX * windDir - camIsoX * layer.parallax + layer.phaseX,
          elapsed * layer.driftY - camIsoY * layer.parallax + layer.phaseY,
          layer.rotationRad,
          layer.alpha
        );
      }

      // Carve center attenuation so screen edges hold denser fog while combat telegraphs in the center read cleanly.
      const cutout = getCenterCutoutMask();
      if (cutout) {
        fctx.globalCompositeOperation = "destination-out";
        fctx.globalAlpha = 0.88;
        fctx.drawImage(cutout, 0, 0, bw, bh);
        fctx.globalCompositeOperation = "source-over";
      }

      ctx.save();
      ctx.imageSmoothingEnabled = true;
      ctx.globalAlpha = (high ? 0.34 : 0.22) * (isFog || isChasm ? 1.25 : isHub ? 0.65 : 1.0);
      ctx.drawImage(fogBufCanvas, 0, 0, bw, bh, 0, 0, width, height);
      ctx.restore();
    }

    if (options?.tiles && options.w2s && options.halfW && options.halfH) {
      drawWallHuggingFog(ctx, width, height, elapsed, terrain, biomeKey, cam, options.tiles, options.halfW, options.halfH, options.w2s, high);
    }
  }

  // 3. Ambient biome motes / drifting ash / snow
  if (moteCount > 0) {
    ctx.save();
    const moteColor = isFrost ? theme.frostGlow : isChasm ? theme.chasmGlow : isHub ? theme.interactableGold : isSand ? theme.textGold : isStorm ? theme.textHighlight : isFog ? theme.resEs : theme.textMuted;
    ctx.fillStyle = moteColor;
    for (let i = 0; i < moteCount; i++) {
      const phase = (elapsed * (isFog ? 0.022 : isFrost ? 0.11 : isSand ? 0.08 : 0.045) + i * 0.618) % 1;
      const x = (i * 97.31 + phase * width * 1.2 - (cam.x - cam.y) * 1.4 + width * 4) % Math.max(1, width);
      const y = (i * 53.77 + (isFrost ? phase * height : Math.sin(elapsed * 0.35 + i) * 28) - (cam.x + cam.y) * 0.7 + height * 4) % Math.max(1, height);
      ctx.globalAlpha = (level === "low" ? 0.12 : 0.22) * (0.5 + Math.sin(elapsed + i) * 0.25);
      ctx.beginPath();
      ctx.arc(x, y, isFrost ? 1.6 : isSand ? 1.2 : 1.1, 0, Math.PI * 2);
      ctx.fill();
    }
    ctx.restore();
  }

  // 3b. Larger out-of-focus foreground ash/ember bokeh motes with stronger parallax on "high"
  if (high && typeof ctx.drawImage === "function" && width > 0 && height > 0) {
    const emberSprite = getBokehSprite(BIOME_EMBER_RGB[biomeKey] ?? BIOME_EMBER_RGB.fields);
    const ashSprite = getBokehSprite(BIOME_FOG_RGB[biomeKey] ?? BIOME_FOG_RGB.fields);
    if (emberSprite || ashSprite) {
      const camPxX = (cam.x - cam.y) * 44;
      const camPxY = (cam.x + cam.y) * 22;
      const pad = 40;
      const spanW = width + pad * 2;
      const spanH = height + pad * 2;
      ctx.save();
      for (let i = 0; i < 12; i++) {
        const isEmber = i % 3 !== 0;
        const sprite = isEmber ? (emberSprite ?? ashSprite)! : (ashSprite ?? emberSprite)!;
        const depth = 1.65 + (i % 4) * 0.28;
        const radius = (9 + (i % 5) * 3.1) * (isEmber ? 0.85 : 1.1);
        const speedX = (i % 2 === 0 ? 14 : -11) * (0.7 + (i % 3) * 0.2);
        const speedY = isFrost ? 24 + (i % 3) * 8 : -(12 + (i % 4) * 5);
        const rawX = i * 173.7 + elapsed * speedX + Math.sin(elapsed * 0.65 + i * 1.9) * 22 - camPxX * depth;
        const rawY = i * 119.3 + elapsed * speedY - camPxY * depth;
        const x = ((rawX % spanW) + spanW) % spanW - pad;
        const y = ((rawY % spanH) + spanH) % spanH - pad;
        const pulse = 0.68 + 0.32 * Math.sin(elapsed * 1.6 + i * 2.1);
        ctx.globalAlpha = (isEmber ? 0.16 : 0.12) * pulse;
        ctx.drawImage(sprite, x - radius, y - radius, radius * 2, radius * 2);
      }
      ctx.restore();
    }
  }

  // 4. Subtle storm sheet-lightning pulse
  if (isStorm) {
    ctx.save();
    ctx.globalAlpha = (0.022 + Math.max(0, Math.sin(elapsed * 1.7)) * 0.032) * (high ? 1 : 0.5);
    ctx.fillStyle = theme.textHighlight;
    ctx.fillRect(0, 0, width, height);
    ctx.restore();
  }

  // 5. Cool atmospheric depth vignette (opposite side tinted by biome coolFill)
  if (hasRadialGradient) {
    const g = ctx.createRadialGradient(
      width * 0.5,
      height * 0.5,
      Math.min(width, height) * 0.28,
      width * 0.5,
      height * 0.5,
      Math.max(width, height) * 0.78
    );
    g.addColorStop(0, "rgba(0,0,0,0)");
    g.addColorStop(1, profile.tokens.coolFill);
    ctx.fillStyle = g;
    ctx.fillRect(0, 0, width, height);
  }
}

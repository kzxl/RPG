import type { MapTerrainSnapshot, Vec2Dto, WorldTickSnapshot } from "../../api/types";
import type { GameSettings } from "../gameSettings";
import { isTownArea, SIGHT_RADIUS } from "../minimapRenderer";
import type { VfxLightSource } from "../skillVfx";
import { BIOME_VISUAL_PROFILES, resolveBiomeProfile } from "./biomeVisuals";
import { decodeBase64Bytes, projectGroundRadius, type RenderState } from "./isoMath";
import { LIGHT_COLORS } from "./themeTokens";

/**
 * True half-resolution dynamic lighting pass.
 *
 * 1. Fill a reusable half-res lightmap with the biome ambient RGB.
 * 2. Additively ("lighter") stamp cached radial glow sprites for pooled lights: player lantern, luminous props,
 *    checkpoint / unlocked exit portal / shrines / wells, rare+unique loot beams and dynamic skill VFX lights.
 * 3. Darken unexplored cells outside sight radius (main-view fog of war) with a pre-blurred grid mask.
 * 4. Multiply the lightmap over the world, then (high preset) add a subtle bloom over strong light cores.
 */

const LIGHT_SCALE = 0.5;
const SPRITE_SIZE = 64;
const PLAYER_LANTERN_RADIUS = 7.5;
const FOG_ALPHA = 0.7;
const BLOOM_ALPHA_MIN = 0.1;
const BLOOM_ALPHA_MAX = 0.16;

interface LightSlot {
  x: number;
  y: number;
  radiusMeters: number;
  color: string;
  intensity: number;
  bloom: boolean;
}

interface PropLight {
  color: string;
  radius: number;
  intensity: number;
  flicker: number;
  bloom: boolean;
}

const PROP_LIGHTS: Readonly<Record<string, PropLight>> = {
  PROP_EMBER_BRAZIER: { color: LIGHT_COLORS.brazierFire, radius: 4.6, intensity: 0.85, flicker: 1, bloom: true },
  PROP_IRON_BRAZIER: { color: LIGHT_COLORS.brazierFire, radius: 4.2, intensity: 0.8, flicker: 1, bloom: true },
  PROP_SANCTUARY_LANTERN: { color: LIGHT_COLORS.sanctuaryLantern, radius: 3.8, intensity: 0.75, flicker: 0.5, bloom: true },
  PROP_WARD_PYLON: { color: LIGHT_COLORS.wardPylon, radius: 3.6, intensity: 0.6, flicker: 0.25, bloom: false },
  PROP_CRATER_SHARD: { color: LIGHT_COLORS.magmaEmber, radius: 3.2, intensity: 0.6, flicker: 0.6, bloom: false },
  PROP_OBSIDIAN_SPIRE: { color: LIGHT_COLORS.magmaEmber, radius: 3.6, intensity: 0.5, flicker: 0.4, bloom: false },
  PROP_FROST_BRAZIER: { color: LIGHT_COLORS.frostLight, radius: 4.4, intensity: 0.8, flicker: 0.8, bloom: true },
  PROP_ACID_VENT: { color: LIGHT_COLORS.acidLight, radius: 3.4, intensity: 0.6, flicker: 0.7, bloom: false },
  PROP_CHASM_CRYSTAL: { color: LIGHT_COLORS.chasmLight, radius: 3.6, intensity: 0.65, flicker: 0.3, bloom: true },
  PROP_DEEP_OBELISK: { color: LIGHT_COLORS.chasmLight, radius: 4.2, intensity: 0.55, flicker: 0.25, bloom: false },
  PROP_ICE_SPIRE: { color: LIGHT_COLORS.frostLight, radius: 3.4, intensity: 0.5, flicker: 0.2, bloom: false },
  PROP_FROZEN_SHARD: { color: LIGHT_COLORS.frostLight, radius: 2.8, intensity: 0.45, flicker: 0.2, bloom: false },
};

const lightPool: LightSlot[] = [];
let lightCount = 0;
const skillLightScratch: VfxLightSource[] = [];

let lightCanvas: HTMLCanvasElement | null = null;
let lightCtx: CanvasRenderingContext2D | null = null;
let fogCanvas: HTMLCanvasElement | null = null;
let fogCtx: CanvasRenderingContext2D | null = null;
let contextUnavailable = false;

const spriteCache = new Map<string, HTMLCanvasElement>();

let fogMaskCanvas: HTMLCanvasElement | null = null;
let fogMaskKey = "";
let fogMaskB64: string | null = null;

function withAlpha(rgb: string, a: number): string {
  return rgb.startsWith("rgb(") ? `rgba(${rgb.slice(4, -1)},${a})` : rgb;
}

function parseRgb(rgb: string): [number, number, number] {
  const m = /rgba?\((\d+)\s*,\s*(\d+)\s*,\s*(\d+)/.exec(rgb);
  return m ? [Number(m[1]), Number(m[2]), Number(m[3])] : [0, 0, 0];
}

function create2d(w: number, h: number): [HTMLCanvasElement, CanvasRenderingContext2D] | null {
  const c = document.createElement("canvas");
  c.width = w;
  c.height = h;
  let g: CanvasRenderingContext2D | null = null;
  try {
    g = c.getContext("2d");
  } catch {
    g = null;
  }
  return g ? [c, g] : null;
}

/** Cached 64x64 radial sprite keyed by color + falloff kind ("glow" soft falloff, "hole" wide plateau). */
function radialSprite(color: string, kind: "glow" | "hole"): HTMLCanvasElement | null {
  const key = `${kind}:${color}`;
  const hit = spriteCache.get(key);
  if (hit) return hit;
  const made = create2d(SPRITE_SIZE, SPRITE_SIZE);
  if (!made) return null;
  const [c, g] = made;
  if (typeof g.createRadialGradient !== "function") return null;
  const r = SPRITE_SIZE / 2;
  const grd = g.createRadialGradient(r, r, 0, r, r, r);
  if (kind === "glow") {
    grd.addColorStop(0, withAlpha(color, 1));
    grd.addColorStop(0.38, withAlpha(color, 0.58));
    grd.addColorStop(0.72, withAlpha(color, 0.16));
    grd.addColorStop(1, withAlpha(color, 0));
  } else {
    grd.addColorStop(0, withAlpha(color, 1));
    grd.addColorStop(0.62, withAlpha(color, 1));
    grd.addColorStop(1, withAlpha(color, 0));
  }
  g.fillStyle = grd;
  g.fillRect(0, 0, SPRITE_SIZE, SPRITE_SIZE);
  spriteCache.set(key, c);
  return c;
}

function ensureLightmap(lw: number, lh: number): CanvasRenderingContext2D | null {
  if (contextUnavailable) return null;
  let canvas = lightCanvas;
  let g = lightCtx;
  if (!canvas || !g) {
    const made = create2d(lw, lh);
    if (!made) {
      contextUnavailable = true;
      return null;
    }
    canvas = made[0];
    g = made[1];
    lightCanvas = canvas;
    lightCtx = g;
  }
  if (canvas.width !== lw || canvas.height !== lh) {
    canvas.width = lw;
    canvas.height = lh;
  }
  return g;
}

function ensureFogCanvas(lw: number, lh: number): CanvasRenderingContext2D | null {
  let canvas = fogCanvas;
  let g = fogCtx;
  if (!canvas || !g) {
    const made = create2d(lw, lh);
    if (!made) return null;
    canvas = made[0];
    g = made[1];
    fogCanvas = canvas;
    fogCtx = g;
  }
  if (canvas.width !== lw || canvas.height !== lh) {
    canvas.width = lw;
    canvas.height = lh;
  }
  return g;
}

function pushLight(cap: number, x: number, y: number, radiusMeters: number, color: string, intensity: number, bloom: boolean): void {
  if (lightCount >= cap || intensity <= 0.01 || radiusMeters <= 0) return;
  let slot = lightPool[lightCount];
  if (!slot) {
    slot = { x, y, radiusMeters, color, intensity, bloom };
    lightPool[lightCount] = slot;
  } else {
    slot.x = x;
    slot.y = y;
    slot.radiusMeters = radiusMeters;
    slot.color = color;
    slot.intensity = intensity;
    slot.bloom = bloom;
  }
  lightCount++;
}

/** Gentle organic flicker: two incommensurate sines seeded by world position. */
function flicker(elapsed: number, seed: number, amount: number): number {
  const f = Math.sin(elapsed * 7.3 + seed) * 0.06 + Math.sin(elapsed * 12.7 + seed * 1.7) * 0.04;
  return 1 + f * amount;
}

function onScreen(sx: number, sy: number, rPx: number, width: number, height: number): boolean {
  return sx > -rPx && sx < width + rPx && sy > -rPx && sy < height + rPx;
}

function isBitSet(bits: Uint8Array, idx: number): boolean {
  const b = idx >> 3;
  return b < bits.length && (bits[b] & (1 << (idx & 7))) !== 0;
}

/** Separable 3-tap box blur, in place (`a` is mutated), repeated `passes` times — softens the cell grid. */
function blurAlpha(a: Float32Array, w: number, h: number, passes: number): Float32Array {
  const b = new Float32Array(a.length);
  for (let p = 0; p < passes; p++) {
    for (let y = 0; y < h; y++) {
      const row = y * w;
      for (let x = 0; x < w; x++) {
        const l = x > 0 ? a[row + x - 1] : 0;
        const r = x < w - 1 ? a[row + x + 1] : 0;
        b[row + x] = (l + a[row + x] + r) / 3;
      }
    }
    for (let y = 0; y < h; y++) {
      for (let x = 0; x < w; x++) {
        const i = y * w + x;
        const u = y > 0 ? b[i - w] : 0;
        const d = y < h - 1 ? b[i + w] : 0;
        a[i] = (u + b[i] + d) / 3;
      }
    }
  }
  return a;
}

/** 1px-per-cell fog mask (fog RGB, alpha = blurred "unexplored"), rebuilt only when the explored string changes. */
function getFogMask(terrain: MapTerrainSnapshot, exploredB64: string): HTMLCanvasElement | null {
  const key = `${terrain.areaSeed}:${terrain.width}x${terrain.height}`;
  if (fogMaskCanvas && fogMaskKey === key && fogMaskB64 === exploredB64) return fogMaskCanvas;
  const w = terrain.width;
  const h = terrain.height;
  if (!(w > 0 && h > 0)) return null;
  // Pad by 2 cells so the blur fades out past the map border instead of clipping hard.
  const pad = 2;
  const pw = w + pad * 2;
  const ph = h + pad * 2;
  let canvas = fogMaskCanvas;
  let g: CanvasRenderingContext2D | null = null;
  if (canvas && canvas.width === pw && canvas.height === ph) {
    g = canvas.getContext("2d");
  } else {
    const made = create2d(pw, ph);
    if (made) {
      canvas = made[0];
      g = made[1];
    }
  }
  if (!canvas || !g || typeof g.createImageData !== "function" || typeof g.putImageData !== "function") return null;
  const bits = decodeBase64Bytes(exploredB64);
  const alpha = new Float32Array(pw * ph);
  for (let gy = 0; gy < h; gy++) {
    for (let gx = 0; gx < w; gx++) {
      if (!isBitSet(bits, gy * w + gx)) alpha[(gy + pad) * pw + gx + pad] = 1;
    }
  }
  const soft = blurAlpha(alpha, pw, ph, 2);
  const img = g.createImageData(pw, ph);
  const [fr, fg, fb] = parseRgb(LIGHT_COLORS.fogOfWar);
  const data = img.data;
  for (let i = 0; i < soft.length; i++) {
    const o = i * 4;
    data[o] = fr;
    data[o + 1] = fg;
    data[o + 2] = fb;
    data[o + 3] = Math.round(Math.min(1, soft[i]) * 255);
  }
  g.putImageData(img, 0, 0);
  fogMaskCanvas = canvas;
  fogMaskKey = key;
  fogMaskB64 = exploredB64;
  return canvas;
}

function applyFogOfWar(
  lctx: CanvasRenderingContext2D,
  lw: number,
  lh: number,
  terrain: MapTerrainSnapshot,
  tick: WorldTickSnapshot,
  playerPos: Vec2Dto,
  cam: Vec2Dto,
  halfW: number,
  halfH: number,
  w2s: (pt: Vec2Dto, c: Vec2Dto) => Vec2Dto
): void {
  const exploredB64 = tick.exploredBase64;
  if (!exploredB64) return;
  const mask = getFogMask(terrain, exploredB64);
  const fctx = mask ? ensureFogCanvas(lw, lh) : null;
  const fogLayer = fogCanvas;
  if (!mask || !fctx || !fogLayer) return;
  const pad = 2;
  // Affine grid→screen basis derived from w2s itself so pitch/zoom stay consistent with the world render.
  const o = w2s({ x: terrain.originX - pad, y: terrain.originY - pad }, cam);
  const ex = w2s({ x: terrain.originX - pad + 1, y: terrain.originY - pad }, cam);
  const ey = w2s({ x: terrain.originX - pad, y: terrain.originY - pad + 1 }, cam);
  fctx.setTransform(1, 0, 0, 1, 0, 0);
  fctx.globalCompositeOperation = "source-over";
  fctx.globalAlpha = 1;
  fctx.clearRect(0, 0, lw, lh);
  fctx.imageSmoothingEnabled = true;
  fctx.setTransform(
    (ex.x - o.x) * LIGHT_SCALE,
    (ex.y - o.y) * LIGHT_SCALE,
    (ey.x - o.x) * LIGHT_SCALE,
    (ey.y - o.y) * LIGHT_SCALE,
    o.x * LIGHT_SCALE,
    o.y * LIGHT_SCALE
  );
  fctx.drawImage(mask, 0, 0);
  fctx.setTransform(1, 0, 0, 1, 0, 0);
  // Carve soft sight holes around the hero and living allies so nearby terrain is never fogged.
  const hole = radialSprite(LIGHT_COLORS.physical, "hole");
  if (hole) {
    fctx.globalCompositeOperation = "destination-out";
    const { rx, ry } = projectGroundRadius(SIGHT_RADIUS, halfW * LIGHT_SCALE, halfH * LIGHT_SCALE);
    const carve = (p: Vec2Dto) => {
      const s = w2s(p, cam);
      fctx.drawImage(hole, s.x * LIGHT_SCALE - rx, s.y * LIGHT_SCALE - ry, rx * 2, ry * 2);
    };
    carve(playerPos);
    const allies = tick.otherPlayers;
    if (allies) for (let i = 0; i < allies.length; i++) if (allies[i].isAlive) carve(allies[i].position);
    fctx.globalCompositeOperation = "source-over";
  }
  lctx.globalCompositeOperation = "source-over";
  lctx.globalAlpha = FOG_ALPHA;
  lctx.drawImage(fogLayer, 0, 0);
  lctx.globalAlpha = 1;
}

function collectLights(
  cap: number,
  width: number,
  height: number,
  elapsed: number,
  terrain: MapTerrainSnapshot,
  tick: WorldTickSnapshot,
  state: RenderState,
  playerPos: Vec2Dto,
  cam: Vec2Dto,
  zoom: number,
  w2s: (pt: Vec2Dto, c: Vec2Dto) => Vec2Dto
): void {
  lightCount = 0;
  // 1. Player lantern: steady warm aura so combat around the hero always reads crisp.
  pushLight(cap, playerPos.x, playerPos.y, PLAYER_LANTERN_RADIUS, LIGHT_COLORS.playerLantern, 0.95 * flicker(elapsed, 0.3, 0.15), false);

  // 2. Unlocked exit portal + active checkpoint waypoint.
  const portal = terrain.exitPortalPosition;
  if (portal && tick.isExitUnlocked) {
    pushLight(cap, portal.x, portal.y, 5.2, LIGHT_COLORS.portal, 0.85 + Math.sin(elapsed * 2.4) * 0.1, true);
  }
  const cp = terrain.activeCheckpoint;
  if (cp) pushLight(cap, cp.x, cp.y, 3.6, LIGHT_COLORS.checkpoint, 0.6 * flicker(elapsed, cp.x * 3.1, 0.4), false);

  // 3. Dynamic skill VFX lights (projectiles, explosions, pools, novas).
  skillLightScratch.length = 0;
  state.vfx.collectLightSources(skillLightScratch, Math.max(0, cap - lightCount - 4));
  for (let i = 0; i < skillLightScratch.length; i++) {
    const l = skillLightScratch[i];
    pushLight(cap, l.x, l.y, l.radiusMeters, l.color, l.intensity, l.intensity > 0.6);
  }
  skillLightScratch.length = 0;

  const margin = 160 * zoom;
  // 4. Unactivated shrines / wells.
  const interactives = tick.interactives;
  if (interactives) {
    for (let i = 0; i < interactives.length && lightCount < cap; i++) {
      const it = interactives[i];
      if (it.isActivated) continue;
      const kind = it.kind;
      const isWell = /well/i.test(kind);
      if (!isWell && !it.isCorruptedShrine && !/shrine/i.test(kind)) continue;
      const s = w2s(it.position, cam);
      if (!onScreen(s.x, s.y, margin, width, height)) continue;
      const color = it.isCorruptedShrine ? LIGHT_COLORS.corruptedShrine : isWell ? LIGHT_COLORS.wellspring : LIGHT_COLORS.shrine;
      pushLight(cap, it.position.x, it.position.y, 3.4, color, 0.62 * flicker(elapsed, it.position.y * 2.3, 0.35), false);
    }
  }

  // 5. Rare / unique ground loot beams.
  const loot = tick.groundLoot;
  if (loot) {
    for (let i = 0; i < loot.length && lightCount < cap; i++) {
      const it = loot[i];
      const unique = it.rarity === "Unique";
      if (!unique && it.rarity !== "Rare") continue;
      const s = w2s(it.position, cam);
      if (!onScreen(s.x, s.y, margin, width, height)) continue;
      pushLight(cap, it.position.x, it.position.y, unique ? 2.6 : 2.1, unique ? LIGHT_COLORS.lootUnique : LIGHT_COLORS.lootRare, unique ? 0.6 : 0.45, false);
    }
  }

  // 6. Visible luminous props with gentle organic flicker.
  const props = terrain.props;
  if (props) {
    for (let i = 0; i < props.length && lightCount < cap; i++) {
      const prop = props[i];
      const def = PROP_LIGHTS[prop.propType];
      if (!def) continue;
      const s = w2s(prop.position, cam);
      if (!onScreen(s.x, s.y, margin, width, height)) continue;
      const seed = prop.position.x * 1.37 + prop.position.y * 2.11;
      const scale = Math.max(0.6, Math.min(1.6, prop.scale || 1));
      pushLight(cap, prop.position.x, prop.position.y, def.radius * scale, def.color, def.intensity * flicker(elapsed, seed, def.flicker), def.bloom);
    }
  }
}

export function renderLightingLayer(
  ctx: CanvasRenderingContext2D,
  width: number,
  height: number,
  elapsed: number,
  terrain: MapTerrainSnapshot,
  tick: WorldTickSnapshot,
  state: RenderState,
  settings: GameSettings,
  cam: Vec2Dto,
  zoom: number,
  halfW: number,
  halfH: number,
  w2s: (pt: Vec2Dto, c: Vec2Dto) => Vec2Dto
): void {
  if (typeof document === "undefined" || settings.vfxLevel === "low") return;
  if (!(width > 0 && height > 0) || typeof ctx.drawImage !== "function") return;
  const lw = Math.max(1, Math.ceil(width * LIGHT_SCALE));
  const lh = Math.max(1, Math.ceil(height * LIGHT_SCALE));
  const lctx = ensureLightmap(lw, lh);
  const lightmap = lightCanvas;
  if (!lctx || !lightmap) return;

  const profile = BIOME_VISUAL_PROFILES[resolveBiomeProfile(terrain.areaId, terrain.tileset)] ?? BIOME_VISUAL_PROFILES.fields;
  const high = settings.vfxLevel === "high";
  const cap = high ? 40 : 24;
  const playerPos = state.smoothPlayer ?? tick.player.position;

  lctx.setTransform(1, 0, 0, 1, 0, 0);
  lctx.globalCompositeOperation = "source-over";
  lctx.globalAlpha = 1;
  lctx.fillStyle = profile.tokens.ambientLight;
  lctx.fillRect(0, 0, lw, lh);

  collectLights(cap, width, height, elapsed, terrain, tick, state, playerPos, cam, zoom, w2s);

  lctx.globalCompositeOperation = "lighter";
  const { rx: rxPerMeter, ry: ryPerMeter } = projectGroundRadius(1, halfW, halfH);
  for (let i = 0; i < lightCount; i++) {
    const l = lightPool[i];
    const sprite = radialSprite(l.color, "glow");
    if (!sprite) continue;
    // Sprite falloff reaches zero at its edge; oversize slightly so the bright plateau spans the radius.
    const rx = l.radiusMeters * 1.25 * rxPerMeter;
    const ry = l.radiusMeters * 1.25 * ryPerMeter;
    const s = w2s(l, cam);
    if (!onScreen(s.x, s.y, Math.max(rx, ry), width, height)) continue;
    lctx.globalAlpha = Math.min(1, l.intensity);
    lctx.drawImage(sprite, (s.x - rx) * LIGHT_SCALE, (s.y - ry) * LIGHT_SCALE, rx * 2 * LIGHT_SCALE, ry * 2 * LIGHT_SCALE);
  }
  lctx.globalAlpha = 1;
  lctx.globalCompositeOperation = "source-over";

  if (tick.exploredBase64 && !isTownArea(terrain)) {
    applyFogOfWar(lctx, lw, lh, terrain, tick, playerPos, cam, halfW, halfH, w2s);
  }

  ctx.save();
  ctx.globalAlpha = 1;
  ctx.imageSmoothingEnabled = true;
  ctx.globalCompositeOperation = "multiply";
  ctx.drawImage(lightmap, 0, 0, lw, lh, 0, 0, width, height);
  ctx.globalCompositeOperation = "source-over";

  if (high) {
    ctx.globalCompositeOperation = "lighter";
    for (let i = 0; i < lightCount; i++) {
      const l = lightPool[i];
      if (!l.bloom) continue;
      const sprite = radialSprite(l.color, "glow");
      if (!sprite) continue;
      const rx = l.radiusMeters * 0.55 * rxPerMeter;
      const ry = l.radiusMeters * 0.55 * ryPerMeter;
      const s = w2s(l, cam);
      if (!onScreen(s.x, s.y, Math.max(rx, ry), width, height)) continue;
      ctx.globalAlpha = BLOOM_ALPHA_MIN + (BLOOM_ALPHA_MAX - BLOOM_ALPHA_MIN) * Math.min(1, l.intensity);
      ctx.drawImage(sprite, s.x - rx, s.y - ry, rx * 2, ry * 2);
    }
    ctx.globalAlpha = 1;
    ctx.globalCompositeOperation = "source-over";
  }
  ctx.restore();
}

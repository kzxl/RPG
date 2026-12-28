import { labelDistance, queueWorldText } from "./worldLabels";
import type { MapTerrainSnapshot, NpcDto, Vec2Dto, WorldTickSnapshot } from "../../api/types";
import { getAreaDisplayName } from "../displayNames";
import { formatTemplate, t, type UiLang } from "../../i18n/uiText";
import {
  getBiomeCliffImage,
  getBiomeGroundImage,
  getDecorImage,
  getLandmarkImage,
  getPropImage,
  getTilesetImage,
} from "../assetLoader";
import type { GameSettings } from "../gameSettings";
import {
  BIOME_VISUAL_PROFILES,
  drawDirectionalShadow,
  drawGroundSkirt,
  resolveBiomeProfile,
  type BiomeProfileKey,
  type DecorFamily,
} from "./biomeVisuals";
import { ISO_HALF_W, drawDiamond, spritePickRect, recordPickBox, projectGroundRadius, tileAt, type RenderState } from "./isoMath";
import { BIOME_PALETTES, CANVAS_FONTS, getCanvasTheme, type BiomePalette } from "./themeTokens";

export type Palette = BiomePalette;
export const PALETTES: Record<string, BiomePalette> = BIOME_PALETTES;

const MAX_OFFSCREEN_DIM = 6144;
const CHUNK_TILES = 16;
/** Large maps are 180x96 tiles = 12x6 = 72 chunks of 16; 64 keeps nearly the whole map warm without thrash. */
export const MAX_TERRAIN_CHUNKS = 64;

export type ElevationTier = "low" | "high" | "ramp";

/** Pure helper mapping raw elevation bytes (0=low, 1=high, 2=ramp) to terrace categories. */
export function classifyElevationTile(value: number): ElevationTier {
  if (value === 2) return "ramp";
  if (value === 1) return "high";
  return "low";
}

/** Pure Base64 decoder for optional 2-tier terrain elevation grids (row-major gy*width+gx). */
export function decodeElevationGrid(
  base64: string | null | undefined,
  width: number,
  height: number
): Uint8Array | null {
  if (!base64 || width <= 0 || height <= 0) return null;
  try {
    const binary = atob(base64);
    const expected = width * height;
    if (binary.length < expected) return null;
    const out = new Uint8Array(expected);
    for (let i = 0; i < expected; i++) out[i] = binary.charCodeAt(i);
    return out;
  } catch {
    return null;
  }
}

/** Same-spot tolerance (meters) when de-duplicating the primary exit from the multi-exit portal map. */
const PORTAL_DEDUPE_METERS = 0.5;

/**
 * Secondary exit portals from `exitPortalPositions` (Wave 2B2), excluding the primary `exitPortalPosition`,
 * sorted by destination id so draw order is deterministic.
 */
export function listSecondaryExitPortals(terrain: Pick<MapTerrainSnapshot, "exitPortalPosition" | "exitPortalPositions">): Array<{ areaId: string; position: Vec2Dto }> {
  const portals = terrain.exitPortalPositions;
  if (!portals) return [];
  const primary = terrain.exitPortalPosition;
  return Object.keys(portals)
    .sort()
    .map((areaId) => ({ areaId, position: portals[areaId] }))
    .filter((p) => p.position && Number.isFinite(p.position.x) && Number.isFinite(p.position.y))
    .filter((p) => !primary || Math.hypot(p.position.x - primary.x, p.position.y - primary.y) > PORTAL_DEDUPE_METERS);
}
const LANDMARK_SCENE_KINDS = [
  "AmbushCaravan",
  "WardenOutpost",
  "ChoirRitualCircle",
  "SunkenReliquary",
  "FrozenRift",
  "BlightGrove",
  "ChasmAltar",
] as const;
const DECOR_FAMILIES: readonly DecorFamily[] = ["pebble", "crack", "tuft", "bone", "frost", "moss"];
const cliffImgBuffer: (HTMLImageElement | null)[] = [null, null, null];
const decorImgBuffers: Record<DecorFamily, (HTMLImageElement | null)[]> = {
  pebble: [null, null, null, null],
  crack: [null, null, null, null],
  tuft: [null, null, null, null],
  bone: [null, null, null, null],
  frost: [null, null, null, null],
  moss: [null, null, null, null],
};
const landmarkImgMap = new Map<string, HTMLImageElement | null>();

interface TerrainChunk {
  canvas: HTMLCanvasElement;
  key: string;
  logicalW: number;
  logicalH: number;
  offsetX: number;
  offsetY: number;
  bakeZoom: number;
  dpr: number;
}

const terrainChunkCache = new Map<string, TerrainChunk>();
let lastTerrainBaseKey = "";

function resolveChunkDpr(dprScale: GameSettings["dprScale"]): number {
  if (dprScale === "0.75") return 0.75;
  if (dprScale === "1.0") return 1;
  return typeof window !== "undefined" ? Math.min(2, window.devicePixelRatio || 1) : 1;
}

function hashCell(u: number, v: number, seed: number): number {
  let h = (u * 374761393 + v * 668265263 + seed * 1442695041) | 0;
  h = ((h ^ (h >>> 13)) * 1274126177) | 0;
  return ((h ^ (h >>> 16)) >>> 0) % 100;
}

function hashFloat(u: number, v: number, seed: number): number {
  let h = (u * 2246822519 + v * 3266489917 + seed * 668265263) | 0;
  h = Math.imul(h ^ (h >>> 15), 2246822507);
  h = Math.imul(h ^ (h >>> 13), 3266489909);
  return ((h ^ (h >>> 16)) >>> 0) / 4294967296;
}

export function resolveInteractivePropId(id: string, kind: string, displayName: string): string {
  const token = `${id} ${kind} ${displayName}`;
  if (/rare.?resource|heartstone|flame.?vein|vein/i.test(token)) return "PROP_FLAME_VEIN";
  if (/resource.?node/i.test(token)) {
    if (/herb/i.test(token)) return "PROP_SHRINE";
    if (/relic/i.test(token)) return "PROP_RESONANCE_DIAL";
    return "PROP_FLAME_VEIN";
  }
  if (/healing.?well|wellspring/i.test(token)) return "PROP_WELLSPRING";
  if (/well/i.test(token)) return "PROP_WELLSPRING";
  if (/vault|stash/i.test(token)) return "PROP_STASH_CHEST";
  if (/crucible|forge|anvil/i.test(token)) return "PROP_CRUCIBLE";
  if (/obelisk|spire|waygate/i.test(token)) return "PROP_SPIRE_GATE";
  if (/shrine/i.test(token)) return "PROP_SHRINE";
  if (/waypoint/i.test(token)) return "PROP_WAYPOINT";
  if (/resonance|dial/i.test(token)) return "PROP_RESONANCE_DIAL";
  if (/ambush|beacon/i.test(token)) return "PROP_EMBER_BRAZIER";
  return "PROP_TREASURE";
}

function isWalkableFloor(t: number): boolean {
  return t === 1 || t === 4 || t === 7 || t === 8 || t === 9;
}

function isWallTile(t: number): boolean {
  return t === 2 || t === 6;
}

function traceDiamond(
  ctx: CanvasRenderingContext2D,
  p0: Vec2Dto,
  p1: Vec2Dto,
  p2: Vec2Dto,
  p3: Vec2Dto
): void {
  ctx.moveTo(p0.x, p0.y);
  ctx.lineTo(p1.x, p1.y);
  ctx.lineTo(p2.x, p2.y);
  ctx.lineTo(p3.x, p3.y);
  ctx.closePath();
}

function drawWallExtrusion(
  ctx: CanvasRenderingContext2D,
  t: number,
  p0: Vec2Dto,
  p1: Vec2Dto,
  p2: Vec2Dto,
  p3: Vec2Dto,
  halfW: number,
  halfH: number,
  zoom: number,
  showShadows: boolean,
  pal: Palette,
  wallImg: HTMLImageElement | null,
  secretWallImg: HTMLImageElement | null
): void {
  const theme = getCanvasTheme();
  const tex = t === 6 ? (secretWallImg ?? wallImg) : wallImg;
  const fill = pal.wall;

  if (!showShadows) {
    drawDiamond(ctx, p0, p1, p2, p3, fill, "rgba(0,0,0,0.08)");
    if (tex) {
      ctx.save();
      ctx.beginPath();
      traceDiamond(ctx, p0, p1, p2, p3);
      ctx.clip();
      ctx.globalAlpha = 0.62;
      ctx.drawImage(tex, p3.x, p0.y, halfW * 2, halfH * 2);
      ctx.restore();
    }
    return;
  }

  const capH = 20 * zoom;
  // Left shaded rock face
  ctx.save();
  ctx.fillStyle = theme.wallFaceLeft;
  ctx.beginPath();
  ctx.moveTo(p3.x, p3.y);
  ctx.lineTo(p2.x, p2.y);
  ctx.lineTo(p2.x, p2.y - capH);
  ctx.lineTo(p3.x, p3.y - capH);
  ctx.closePath();
  ctx.fill();
  if (tex) {
    ctx.clip();
    ctx.globalAlpha = 0.24;
    ctx.drawImage(tex, p3.x, p2.y - capH - halfH, halfW * 1.15, capH + halfH * 1.1);
  }
  ctx.restore();

  // Right rock face
  ctx.save();
  ctx.fillStyle = theme.wallFaceRight;
  ctx.beginPath();
  ctx.moveTo(p2.x, p2.y);
  ctx.lineTo(p1.x, p1.y);
  ctx.lineTo(p1.x, p1.y - capH);
  ctx.lineTo(p2.x, p2.y - capH);
  ctx.closePath();
  ctx.fill();
  if (tex) {
    ctx.clip();
    ctx.globalAlpha = 0.34;
    ctx.drawImage(tex, p2.x - halfW * 0.1, p2.y - capH - halfH, halfW * 1.15, capH + halfH * 1.1);
  }
  ctx.restore();

  // Top plateau
  ctx.save();
  ctx.beginPath();
  ctx.moveTo(p0.x, p0.y - capH);
  ctx.lineTo(p1.x, p1.y - capH);
  ctx.lineTo(p2.x, p2.y - capH);
  ctx.lineTo(p3.x, p3.y - capH);
  ctx.closePath();
  ctx.fillStyle = t === 6 ? theme.interactableGold : fill;
  ctx.globalAlpha = t === 6 ? 0.44 : 0.96;
  ctx.fill();
  if (tex) {
    ctx.clip();
    ctx.globalAlpha = 0.52;
    ctx.drawImage(tex, p3.x, p0.y - capH, halfW * 2, halfH * 2);
  }
  ctx.restore();

  ctx.save();
  ctx.strokeStyle = theme.wallAoShadow;
  ctx.globalAlpha = 0.55;
  ctx.lineWidth = Math.max(0.8, zoom);
  ctx.beginPath();
  ctx.moveTo(p0.x, p0.y - capH);
  ctx.lineTo(p1.x, p1.y - capH);
  ctx.lineTo(p2.x, p2.y - capH);
  ctx.lineTo(p3.x, p3.y - capH);
  ctx.closePath();
  ctx.stroke();
  ctx.restore();
}

/** Draw one foreground wall tile over the terrain bake so actors can depth-sort against it. */
export function drawForegroundWallTile(
  ctx: CanvasRenderingContext2D,
  tileType: number,
  u: number,
  v: number,
  cam: Vec2Dto,
  halfW: number,
  halfH: number,
  zoom: number,
  showShadows: boolean,
  pal: Palette,
  tilesetKey: string,
  w2s: (pt: Vec2Dto, c: Vec2Dto) => Vec2Dto
): void {
  const areaId = tilesetKey === "crypt" ? "AR02" : tilesetKey === "keep" ? "AR03" : tilesetKey === "hub" ? "AR04" : "AR01";
  const wallImg = getTilesetImage(tilesetKey === "crypt" || tilesetKey === "keep" || tilesetKey === "hub" ? "TILE_WALL_BRICK" : "TILE_WALL_STONE") ?? getTilesetImage(areaId);
  const secretWallImg = getTilesetImage("TILE_SECRET_WALL");
  const p0 = w2s({ x: u, y: v }, cam);
  const p1 = w2s({ x: u + 1, y: v }, cam);
  const p2 = w2s({ x: u + 1, y: v + 1 }, cam);
  const p3 = w2s({ x: u, y: v + 1 }, cam);
  drawWallExtrusion(ctx, tileType, p0, p1, p2, p3, halfW, halfH, zoom, showShadows, pal, wallImg, secretWallImg);
}

function drawFallbackSingleTile(
  ctx: CanvasRenderingContext2D,
  t: number,
  u: number,
  v: number,
  seed: number,
  p0: Vec2Dto,
  p1: Vec2Dto,
  p2: Vec2Dto,
  p3: Vec2Dto,
  halfW: number,
  halfH: number,
  zoom: number,
  showShadows: boolean,
  isBossDoorLocked: boolean,
  pal: Palette,
  biomeGroundImg: HTMLImageElement | null,
  floorImg: HTMLImageElement | null,
  floorAltImg: HTMLImageElement | null,
  wallImg: HTMLImageElement | null,
  secretWallImg: HTMLImageElement | null,
  bossDoorImg: HTMLImageElement | null,
  waterImg: HTMLImageElement | null,
  bridgeImg: HTMLImageElement | null
): void {
  const theme = getCanvasTheme();
  if (isWallTile(t)) {
    drawWallExtrusion(ctx, t, p0, p1, p2, p3, halfW, halfH, zoom, showShadows, pal, wallImg, secretWallImg);
    return;
  }

  let fill = pal.floor;
  let tex: HTMLImageElement | null = biomeGroundImg ?? (hashCell(u, v, seed) < 22 && floorAltImg ? floorAltImg : floorImg);
  if (t === 3) {
    fill = theme.tileWater;
    tex = waterImg ?? floorImg;
  } else if (t === 4) {
    fill = theme.tileBridge;
    tex = bridgeImg ?? floorImg;
  } else if (t === 5) {
    fill = isBossDoorLocked ? theme.tileBossLocked : theme.tileBossOpen;
    tex = bossDoorImg ?? wallImg;
  } else if (t === 7) {
    fill = theme.tileRoad;
  } else if (t === 8) {
    fill = theme.tileSanctum;
    tex = floorAltImg ?? tex;
  } else if (t === 9) {
    fill = theme.tileShallowWater;
    tex = waterImg ?? tex;
  }

  // Seamless fill without hard dark checkerboard border
  drawDiamond(ctx, p0, p1, p2, p3, fill, undefined);
  if (tex) {
    ctx.save();
    ctx.beginPath();
    traceDiamond(ctx, p0, p1, p2, p3);
    ctx.clip();
    ctx.globalAlpha = t === 5 ? 0.65 : t === 4 ? 0.56 : 0.78;
    ctx.drawImage(tex, p3.x, p0.y, halfW * 2, halfH * 2);
    ctx.restore();
  }
}

function buildTerrainBaseKey(
  terrain: MapTerrainSnapshot,
  biomeKey: BiomeProfileKey,
  bakeZoom: number,
  pitch: number,
  dpr: number,
  showShadows: boolean,
  isBossDoorLocked: boolean,
  tilesetKey: string,
  biomeGroundImg: HTMLImageElement | null,
  floorImg: HTMLImageElement | null,
  floorAltImg: HTMLImageElement | null,
  wallImg: HTMLImageElement | null,
  secretWallImg: HTMLImageElement | null,
  bossDoorImg: HTMLImageElement | null,
  waterImg: HTMLImageElement | null,
  bridgeImg: HTMLImageElement | null,
  cliffImgs: (HTMLImageElement | null)[],
  decorImgs: Record<DecorFamily, (HTMLImageElement | null)[]>,
  landmarkImgs: Map<string, HTMLImageElement | null>
): string {
  const cliffMask = cliffImgs.map((img) => (img ? "1" : "0")).join("");
  const decorCount = Object.values(decorImgs).reduce((acc, arr) => acc + arr.filter(Boolean).length, 0);
  const landmarkMask = LANDMARK_SCENE_KINDS.map((k) => (landmarkImgs.get(k) ? "1" : "0")).join("");
  return [
    terrain.areaId,
    terrain.areaSeed,
    biomeKey,
    bakeZoom.toFixed(2),
    pitch.toFixed(3),
    dpr.toFixed(2),
    showShadows ? 1 : 0,
    isBossDoorLocked ? 1 : 0,
    tilesetKey,
    biomeGroundImg ? 1 : 0,
    floorImg ? 1 : 0,
    floorAltImg ? 1 : 0,
    wallImg ? 1 : 0,
    secretWallImg ? 1 : 0,
    bossDoorImg ? 1 : 0,
    waterImg ? 1 : 0,
    bridgeImg ? 1 : 0,
    cliffMask,
    decorCount,
    landmarkMask,
    terrain.scenes?.length ?? 0,
  ].join("|");
}

function getOrBuildTerrainChunk(
  terrain: MapTerrainSnapshot,
  tiles: Uint8Array | null,
  cx: number,
  cy: number,
  baseKey: string,
  halfW: number,
  halfH: number,
  zoom: number,
  pitch: number,
  dpr: number,
  showShadows: boolean,
  isBossDoorLocked: boolean,
  biomeKey: BiomeProfileKey,
  pal: Palette,
  biomeGroundImg: HTMLImageElement | null,
  floorImg: HTMLImageElement | null,
  _floorAltImg: HTMLImageElement | null,
  wallImg: HTMLImageElement | null,
  secretWallImg: HTMLImageElement | null,
  bossDoorImg: HTMLImageElement | null,
  waterImg: HTMLImageElement | null,
  bridgeImg: HTMLImageElement | null,
  cliffImgs: (HTMLImageElement | null)[],
  decorImgs: Record<DecorFamily, (HTMLImageElement | null)[]>,
  landmarkImgs: Map<string, HTMLImageElement | null>
): TerrainChunk | null {
  if (typeof document === "undefined" || !tiles || terrain.width <= 0 || terrain.height <= 0) {
    return null;
  }

  if (lastTerrainBaseKey !== baseKey) {
    terrainChunkCache.clear();
    lastTerrainBaseKey = baseKey;
  }

  const chunkKey = `${baseKey}|${cx},${cy}`;
  const existing = terrainChunkCache.get(chunkKey);
  if (existing) {
    terrainChunkCache.delete(chunkKey);
    terrainChunkCache.set(chunkKey, existing);
    return existing;
  }

  const w = terrain.width;
  const h = terrain.height;
  const gx0 = cx * CHUNK_TILES;
  const gy0 = cy * CHUNK_TILES;
  const gx1 = Math.min(w, gx0 + CHUNK_TILES);
  const gy1 = Math.min(h, gy0 + CHUNK_TILES);
  const cw = gx1 - gx0;
  const ch = gy1 - gy0;
  if (cw <= 0 || ch <= 0) return null;

  const profile = BIOME_VISUAL_PROFILES[biomeKey];
  const mistPad = Math.ceil(profile.voidMistRadiusTiles * halfW * 0.75 + 28 * zoom);
  const capPad = Math.ceil(68 * zoom) + mistPad;
  const botPad = Math.ceil(28 * zoom) + mistPad;
  const logicalW = Math.ceil((cw + ch) * halfW + mistPad * 2 + 8);
  const logicalH = Math.ceil((cw + ch) * halfH + capPad + botPad + 8);
  const physW = Math.ceil(logicalW * dpr);
  const physH = Math.ceil(logicalH * dpr);
  if (physW > MAX_OFFSCREEN_DIM || physH > MAX_OFFSCREEN_DIM) {
    return null;
  }

  const canvas = document.createElement("canvas");
  canvas.width = physW;
  canvas.height = physH;
  const octx = canvas.getContext("2d");
  if (!octx) return null;

  const theme = getCanvasTheme();
  octx.setTransform(dpr, 0, 0, dpr, 0, 0);
  octx.clearRect(0, 0, logicalW, logicalH);

  const chunkOriginX = terrain.originX + gx0;
  const chunkOriginY = terrain.originY + gy0;
  const offsetX = ch * halfW + mistPad + 4;
  const offsetY = capPad + 4;
  const seed = terrain.areaSeed;

  const localPoint = (wx: number, wy: number): Vec2Dto => {
    const dx = wx - chunkOriginX;
    const dy = wy - chunkOriginY;
    return {
      x: (dx - dy) * halfW + offsetX,
      y: (dx + dy) * halfH + offsetY,
    };
  };

  const getTileAtGrid = (gx: number, gy: number): number => {
    if (gx < 0 || gy < 0 || gx >= w || gy >= h) return 0;
    return tiles[gy * w + gx];
  };

  // --- PASS 1: Layered void edge mist backdrop along perimeter facing Void (0) ---
  if (typeof octx.createRadialGradient === "function") {
    const mistR = profile.voidMistRadiusTiles * halfW * 0.85;
    octx.save();
    for (let gy = gy0; gy < gy1; gy++) {
      for (let gx = gx0; gx < gx1; gx++) {
        const t = tiles[gy * w + gx];
        if (t === 0) continue;
        const touchesVoid =
          getTileAtGrid(gx - 1, gy) === 0 ||
          getTileAtGrid(gx + 1, gy) === 0 ||
          getTileAtGrid(gx, gy - 1) === 0 ||
          getTileAtGrid(gx, gy + 1) === 0;
        if (!touchesVoid || ((gx + gy) % 2 === 1 && hashCell(gx, gy, seed) > 48)) continue;
        const c = localPoint(terrain.originX + gx + 0.5, terrain.originY + gy + 0.5);
        const r = mistR * (0.78 + hashFloat(gx, gy, seed + 17) * 0.55);
        octx.save();
        octx.translate(c.x, c.y);
        octx.scale(1, 0.58);
        const g = octx.createRadialGradient(0, 0, r * 0.08, 0, 0, r);
        g.addColorStop(0, profile.tokens.voidMist);
        g.addColorStop(0.55, profile.tokens.voidMistMid);
        g.addColorStop(1, "rgba(0,0,0,0)");
        octx.globalAlpha = profile.voidMistDensity * 0.55;
        octx.fillStyle = g;
        octx.beginPath();
        octx.arc(0, 0, r, 0, Math.PI * 2);
        octx.fill();
        octx.restore();
      }
    }
    octx.restore();
  }

  // --- PASS 2: Seamless world-space ground (zero checkerboard / zero chunk seams) ---
  octx.save();
  octx.beginPath();
  let hasFloor = false;
  for (let gy = gy0; gy < gy1; gy++) {
    const v = terrain.originY + gy;
    for (let gx = gx0; gx < gx1; gx++) {
      const t = tiles[gy * w + gx];
      if (!isWalkableFloor(t)) continue;
      hasFloor = true;
      const u = terrain.originX + gx;
      traceDiamond(octx, localPoint(u, v), localPoint(u + 1, v), localPoint(u + 1, v + 1), localPoint(u, v + 1));
    }
  }
  if (hasFloor) {
    octx.fillStyle = pal.floor;
    octx.fill();
    octx.clip();

    const groundSource = biomeGroundImg ?? floorImg;
    if (groundSource && typeof octx.createPattern === "function") {
      const pattern = octx.createPattern(groundSource, "repeat");
      if (pattern) {
        const scale = Math.max(0.45, zoom * 0.85);
        const worldOrigin = localPoint(terrain.originX, terrain.originY);
        octx.save();
        if (typeof DOMMatrix !== "undefined" && typeof pattern.setTransform === "function") {
          try {
            pattern.setTransform(
              new DOMMatrix()
                .translate(worldOrigin.x, worldOrigin.y)
                .scale(scale, scale * pitch * 2)
                .rotate(45)
            );
          } catch {
            // Draw pattern untransformed when DOMMatrix transforms are unavailable.
          }
        }
        octx.globalAlpha = biomeGroundImg ? 0.94 : 0.45;
        octx.fillStyle = pattern;
        octx.fillRect(0, 0, logicalW, logicalH);
        octx.restore();
      }
    }

    // Macro tonal variation patches aligned to world 5-tile grid so chunks match seamlessly
    if (typeof octx.createRadialGradient === "function") {
      const patchStep = 5;
      const startGx = Math.max(0, Math.floor((gx0 - patchStep) / patchStep) * patchStep);
      const startGy = Math.max(0, Math.floor((gy0 - patchStep) / patchStep) * patchStep);
      const endGx = Math.min(w, gx1 + patchStep);
      const endGy = Math.min(h, gy1 + patchStep);
      for (let gy = startGy; gy < endGy; gy += patchStep) {
        for (let gx = startGx; gx < endGx; gx += patchStep) {
          if (!isWalkableFloor(getTileAtGrid(gx, gy))) continue;
          const jx = gx + hashFloat(gx, gy, seed + 5) * patchStep;
          const jy = gy + hashFloat(gx, gy, seed + 13) * patchStep;
          const center = localPoint(terrain.originX + jx, terrain.originY + jy);
          const radius = (3.4 + hashFloat(gx, gy, seed + 29) * 4.2) * halfW;
          const isWarm = hashFloat(gx, gy, seed + 41) > 0.46;
          octx.save();
          octx.translate(center.x, center.y);
          octx.scale(1, 0.56);
          const mg = octx.createRadialGradient(0, 0, radius * 0.1, 0, 0, radius);
          mg.addColorStop(0, isWarm ? profile.tokens.keyLight : profile.tokens.coolFill);
          mg.addColorStop(1, "rgba(0,0,0,0)");
          octx.globalAlpha = isWarm ? 0.65 : 0.48;
          octx.fillStyle = mg;
          octx.beginPath();
          octx.arc(0, 0, radius, 0, Math.PI * 2);
          octx.fill();
          octx.restore();
        }
      }
    }

    // Soft feathered overlays for Road (7), SanctumFloor (8), ShallowWater (9), Bridge (4)
    const padGy0 = Math.max(0, gy0 - 1);
    const padGy1 = Math.min(h, gy1 + 1);
    const padGx0 = Math.max(0, gx0 - 1);
    const padGx1 = Math.min(w, gx1 + 1);
    for (let gy = padGy0; gy < padGy1; gy++) {
      const v = terrain.originY + gy;
      for (let gx = padGx0; gx < padGx1; gx++) {
        const t = tiles[gy * w + gx];
        if (t !== 7 && t !== 8 && t !== 9 && t !== 4) continue;
        const u = terrain.originX + gx;
        const c = localPoint(u + 0.5, v + 0.5);
        if (t === 4) {
          if (gx < gx0 || gx >= gx1 || gy < gy0 || gy >= gy1) continue;
          const p0 = localPoint(u, v);
          const p1 = localPoint(u + 1, v);
          const p2 = localPoint(u + 1, v + 1);
          const p3 = localPoint(u, v + 1);
          drawDiamond(octx, p0, p1, p2, p3, theme.tileBridge, undefined);
          if (bridgeImg) {
            octx.save();
            octx.beginPath();
            traceDiamond(octx, p0, p1, p2, p3);
            octx.clip();
            octx.globalAlpha = 0.62;
            octx.drawImage(bridgeImg, p3.x, p0.y, halfW * 2, halfH * 2);
            octx.restore();
          }
          continue;
        }

        if (typeof octx.createRadialGradient === "function") {
          const blendR = halfW * 1.38;
          const tint = t === 7 ? profile.tokens.roadBlend : t === 8 ? profile.tokens.sanctumBlend : profile.tokens.shallowWaterEdge;
          octx.save();
          octx.translate(c.x, c.y);
          octx.scale(1, pitch * 1.08);
          const sg = octx.createRadialGradient(0, 0, blendR * 0.16, 0, 0, blendR);
          sg.addColorStop(0, tint);
          sg.addColorStop(1, "rgba(0,0,0,0)");
          octx.fillStyle = sg;
          octx.beginPath();
          octx.arc(0, 0, blendR, 0, Math.PI * 2);
          octx.fill();
          octx.restore();
        }
      }
    }
  }
  octx.restore();

  // Deep water (3) & boss door (5) tiles with soft shoreline edge blending
  for (let gy = gy0; gy < gy1; gy++) {
    const v = terrain.originY + gy;
    for (let gx = gx0; gx < gx1; gx++) {
      const t = tiles[gy * w + gx];
      if (t !== 3 && t !== 5) continue;
      const u = terrain.originX + gx;
      const p0 = localPoint(u, v);
      const p1 = localPoint(u + 1, v);
      const p2 = localPoint(u + 1, v + 1);
      const p3 = localPoint(u, v + 1);
      const fill = t === 3 ? theme.tileWater : isBossDoorLocked ? theme.tileBossLocked : theme.tileBossOpen;
      const tex = t === 3 ? (waterImg ?? floorImg) : (bossDoorImg ?? wallImg);
      drawDiamond(octx, p0, p1, p2, p3, fill, undefined);
      if (tex) {
        octx.save();
        octx.beginPath();
        traceDiamond(octx, p0, p1, p2, p3);
        octx.clip();
        octx.globalAlpha = t === 5 ? 0.68 : 0.45;
        octx.drawImage(tex, p3.x, p0.y, halfW * 2, halfH * 2);
        octx.restore();
      }
      if (t === 3 && typeof octx.createRadialGradient === "function") {
        const touchesFloor =
          isWalkableFloor(getTileAtGrid(gx - 1, gy)) ||
          isWalkableFloor(getTileAtGrid(gx + 1, gy)) ||
          isWalkableFloor(getTileAtGrid(gx, gy - 1)) ||
          isWalkableFloor(getTileAtGrid(gx, gy + 1));
        if (touchesFloor) {
          const c = localPoint(u + 0.5, v + 0.5);
          const shoreR = halfW * 1.28;
          octx.save();
          octx.translate(c.x, c.y);
          octx.scale(1, pitch * 1.04);
          const sg = octx.createRadialGradient(0, 0, shoreR * 0.25, 0, 0, shoreR);
          sg.addColorStop(0, "rgba(0,0,0,0)");
          sg.addColorStop(0.68, profile.tokens.shallowWaterEdge);
          sg.addColorStop(1, "rgba(0,0,0,0)");
          octx.globalAlpha = 0.58;
          octx.fillStyle = sg;
          octx.beginPath();
          octx.arc(0, 0, shoreR, 0, Math.PI * 2);
          octx.fill();
          octx.restore();
        }
      }
    }
  }

  // --- PASS 3: Baked deterministic per-cell micro-decals (chunk-local, zero seams) ---
  const families: DecorFamily[] = [profile.primaryDecor, profile.primaryDecor, profile.secondaryDecor, profile.tertiaryDecor];
  const excluded: Vec2Dto[] = [terrain.activeCheckpoint];
  if (terrain.exitPortalPosition) excluded.push(terrain.exitPortalPosition);
  for (const portal of listSecondaryExitPortals(terrain)) excluded.push(portal.position);
  for (let gy = gy0; gy < gy1; gy++) {
    for (let gx = gx0; gx < gx1; gx++) {
      if (tiles[gy * w + gx] !== 1) continue;
      if (hashFloat(gx, gy, seed + 101) > 0.14) continue;
      const wx = terrain.originX + gx + 0.18 + hashFloat(gx, gy, seed + 107) * 0.64;
      const wy = terrain.originY + gy + 0.18 + hashFloat(gx, gy, seed + 109) * 0.64;
      if (excluded.some((p) => Math.hypot(wx - p.x, wy - p.y) < 2.2)) continue;
      const fam = families[Math.floor(hashFloat(gx, gy, seed + 113) * families.length)];
      const variant = Math.floor(hashFloat(gx, gy, seed + 127) * 4);
      const img = decorImgs[fam]?.[variant] ?? null;
      if (!img) continue;
      const sp = localPoint(wx, wy);
      const size = (15 + hashFloat(gx, gy, seed + 131) * 11) * zoom;
      const flip = hashFloat(gx, gy, seed + 137) > 0.5 ? -1 : 1;
      octx.save();
      octx.translate(sp.x, sp.y);
      octx.scale(flip, 1);
      octx.globalAlpha = 0.52 + hashFloat(gx, gy, seed + 139) * 0.28;
      octx.drawImage(img, -size * 0.5, -size * 0.68, size, size);
      octx.restore();
    }
  }

  // --- PASS 4: Baked 256×256 Multi-Tile Landmarks owned by this chunk ---
  for (const scene of terrain.scenes ?? []) {
    const sgx = Math.floor(scene.center.x) - terrain.originX;
    const sgy = Math.floor(scene.center.y) - terrain.originY;
    if (sgx < gx0 || sgx >= gx1 || sgy < gy0 || sgy >= gy1) continue;
    const sp = localPoint(scene.center.x, scene.center.y);
    const landmarkImg = landmarkImgs.get(scene.sceneKind) ?? null;
    const drawSize = Math.max(118, Math.min(256, scene.radiusMeters * halfW * 1.15)) * Math.max(0.85, zoom * 0.95);
    drawGroundSkirt(octx, sp.x, sp.y, drawSize * 0.58, drawSize * 0.29, biomeKey, 0.78);
    if (showShadows) {
      drawDirectionalShadow(octx, sp.x, sp.y + drawSize * 0.06, drawSize * 0.36, drawSize * 0.16, drawSize * 0.42, biomeKey, zoom, 0.72);
    }
    if (landmarkImg) {
      octx.save();
      octx.globalAlpha = 0.96;
      octx.drawImage(landmarkImg, sp.x - drawSize * 0.5, sp.y - drawSize * 0.74, drawSize, drawSize);
      octx.restore();
    }
  }

  // --- PASS 5: Extruded walls + directional cliff shadows + organic cliff rock stamps ---
  const loadedCliffs = cliffImgs.filter((img): img is HTMLImageElement => img !== null);
  for (let gy = gy0; gy < gy1; gy++) {
    const v = terrain.originY + gy;
    for (let gx = gx0; gx < gx1; gx++) {
      const t = tiles[gy * w + gx];
      if (isWalkableFloor(t)) {
        if (showShadows) {
          const p0 = localPoint(terrain.originX + gx, v);
          const p1 = localPoint(terrain.originX + gx + 1, v);
          const p3 = localPoint(terrain.originX + gx, v + 1);
          const northWall = isWallTile(getTileAtGrid(gx, gy - 1));
          const westWall = isWallTile(getTileAtGrid(gx - 1, gy));
          if (northWall || westWall) {
            octx.save();
            octx.strokeStyle = theme.wallAoShadow;
            octx.globalAlpha = 0.5;
            octx.lineWidth = Math.max(2, zoom * 4.5);
            if (northWall) {
              octx.beginPath();
              octx.moveTo(p0.x, p0.y);
              octx.lineTo(p1.x, p1.y);
              octx.stroke();
            }
            if (westWall) {
              octx.beginPath();
              octx.moveTo(p0.x, p0.y);
              octx.lineTo(p3.x, p3.y);
              octx.stroke();
            }
            octx.restore();
          }
        }
        continue;
      }

      if (!isWallTile(t)) continue;
      const u = terrain.originX + gx;
      const p0 = localPoint(u, v);
      const p1 = localPoint(u + 1, v);
      const p2 = localPoint(u + 1, v + 1);
      const p3 = localPoint(u, v + 1);
      drawWallExtrusion(octx, t, p0, p1, p2, p3, halfW, halfH, zoom, showShadows, pal, wallImg, secretWallImg);

      if (loadedCliffs.length > 0 && t === 2) {
        const edgeFloor =
          isWalkableFloor(getTileAtGrid(gx + 1, gy)) ||
          isWalkableFloor(getTileAtGrid(gx - 1, gy)) ||
          isWalkableFloor(getTileAtGrid(gx, gy + 1)) ||
          isWalkableFloor(getTileAtGrid(gx, gy - 1));
        const edgeVoid =
          getTileAtGrid(gx + 1, gy) === 0 ||
          getTileAtGrid(gx - 1, gy) === 0 ||
          getTileAtGrid(gx, gy + 1) === 0 ||
          getTileAtGrid(gx, gy - 1) === 0;
        if ((edgeFloor || edgeVoid) && hashFloat(gx, gy, seed + 211) < (edgeVoid ? 0.68 : 0.44)) {
          const cliff = loadedCliffs[Math.floor(hashFloat(gx, gy, seed + 223) * loadedCliffs.length)];
          const cPos = localPoint(u + 0.5, v + 0.5);
          const scale = 0.78 + hashFloat(gx, gy, seed + 227) * 0.48;
          const cw = halfW * 2.25 * scale;
          const ch = cw;
          const flip = hashFloat(gx, gy, seed + 229) > 0.5 ? -1 : 1;
          const jx = (hashFloat(gx, gy, seed + 233) - 0.5) * halfW * 0.45;
          const jy = (hashFloat(gx, gy, seed + 239) - 0.5) * halfH * 0.35;
          octx.save();
          octx.translate(cPos.x + jx, cPos.y + jy - 8 * zoom);
          octx.scale(flip, 1);
          octx.globalAlpha = 0.9;
          octx.drawImage(cliff, -cw * 0.5, -ch * 0.66, cw, ch);
          octx.restore();
        }
      }
    }
  }

  // Subtle stepped terrace shading/bevels for 2-tier elevation grids (0=low, 1=high, 2=ramp).
  const elevGrid = decodeElevationGrid(terrain.elevationBase64, terrain.width, terrain.height);
  if (elevGrid) {
    for (let gy = gy0; gy < gy1; gy++) {
      for (let gx = gx0; gx < gx1; gx++) {
        const tier = classifyElevationTile(elevGrid[gy * terrain.width + gx] ?? 0);
        if (tier === "low") continue;
        const u = terrain.originX + gx;
        const v = terrain.originY + gy;
        const p0 = localPoint(u, v);
        const p1 = localPoint(u + 1, v);
        const p2 = localPoint(u + 1, v + 1);
        const p3 = localPoint(u, v + 1);
        octx.save();
        octx.beginPath();
        octx.moveTo(p0.x, p0.y);
        octx.lineTo(p1.x, p1.y);
        octx.lineTo(p2.x, p2.y);
        octx.lineTo(p3.x, p3.y);
        octx.closePath();
        if (tier === "high") {
          octx.fillStyle = profile.tokens.keyLight;
          octx.globalAlpha = 0.22;
          octx.fill();
          octx.strokeStyle = profile.tokens.coolFill;
          octx.globalAlpha = 0.35;
          octx.lineWidth = Math.max(1, 1.2 * zoom);
          octx.stroke();
        } else {
          // Ramp hatch lines indicating walkable terrace step transition
          octx.strokeStyle = profile.tokens.keyLight;
          octx.globalAlpha = 0.38;
          octx.lineWidth = Math.max(1, 1.1 * zoom);
          octx.stroke();
        }
        octx.restore();
      }
    }
  }

  // --- PASS 6: Subtle foreground mist wisps hugging outer void cliffs ---
  if (typeof octx.createRadialGradient === "function") {
    const wispR = profile.voidMistRadiusTiles * halfW * 0.52;
    const startGy = gy0 + (gy0 % 2);
    const startGx = gx0 + (gx0 % 2);
    for (let gy = startGy; gy < gy1; gy += 2) {
      for (let gx = startGx; gx < gx1; gx += 2) {
        if (!isWallTile(getTileAtGrid(gx, gy))) continue;
        const facesVoid =
          getTileAtGrid(gx + 1, gy) === 0 || getTileAtGrid(gx, gy + 1) === 0;
        if (!facesVoid || hashFloat(gx, gy, seed + 307) > 0.42) continue;
        const c = localPoint(terrain.originX + gx + 0.5, terrain.originY + gy + 0.5);
        octx.save();
        octx.translate(c.x, c.y + halfH * 0.35);
        octx.scale(1, 0.46);
        const fg = octx.createRadialGradient(0, 0, wispR * 0.08, 0, 0, wispR);
        fg.addColorStop(0, profile.tokens.voidMistMid);
        fg.addColorStop(1, "rgba(0,0,0,0)");
        octx.globalAlpha = profile.voidMistDensity * 0.42;
        octx.fillStyle = fg;
        octx.beginPath();
        octx.arc(0, 0, wispR, 0, Math.PI * 2);
        octx.fill();
        octx.restore();
      }
    }
  }

  const chunk: TerrainChunk = {
    canvas,
    key: chunkKey,
    logicalW,
    logicalH,
    offsetX,
    offsetY,
    bakeZoom: zoom,
    dpr,
  };
  terrainChunkCache.set(chunkKey, chunk);
  while (terrainChunkCache.size > MAX_TERRAIN_CHUNKS) {
    const oldest = terrainChunkCache.keys().next().value;
    if (oldest === undefined) break;
    terrainChunkCache.delete(oldest);
  }
  return chunk;
}

export function renderTerrainLayer(
  ctx: CanvasRenderingContext2D,
  width: number,
  height: number,
  elapsed: number,
  terrain: MapTerrainSnapshot,
  tick: WorldTickSnapshot,
  state: RenderState,
  settings: GameSettings,
  cam: Vec2Dto,
  halfW: number,
  halfH: number,
  pal: Palette,
  tilesetKey: string,
  npcs: readonly NpcDto[],
  w2s: (pt: Vec2Dto, c: Vec2Dto) => Vec2Dto,
  lang: UiLang = "en"
): void {
  const theme = getCanvasTheme();
  const zoom = state.smoothZoom ?? settings.cameraZoom;
  const pitch = settings.isoPitch;
  const biomeKey = resolveBiomeProfile(terrain.areaId, tilesetKey);
  const profile = BIOME_VISUAL_PROFILES[biomeKey];

  const fallbackArea =
    tilesetKey === "crypt" ? "AR02" : tilesetKey === "keep" ? "AR03" : tilesetKey === "hub" ? "AR04" : "AR01";
  const biomeGroundImg = getBiomeGroundImage(biomeKey);
  const floorImg = getTilesetImage(terrain.areaId) ?? getTilesetImage(fallbackArea);
  const floorAltImg = getTilesetImage(
    tilesetKey === "crypt" ? "TILE_FLOOR_ALT_CRYPT" : tilesetKey === "keep" || tilesetKey === "hub" ? "TILE_FLOOR_ALT_KEEP" : "TILE_FLOOR_ALT_FIELDS"
  );
  const wallImg = getTilesetImage(
    tilesetKey === "crypt" || tilesetKey === "keep" || tilesetKey === "hub" ? "TILE_WALL_BRICK" : "TILE_WALL_STONE"
  );
  const secretWallImg = getTilesetImage("TILE_SECRET_WALL");
  const bossDoorImg = getTilesetImage("TILE_BOSS_DOOR");
  const waterImg = getTilesetImage("TILE_WATER");
  const bridgeImg = getTilesetImage("TILE_BRIDGE");

  for (let v = 0; v < 3; v++) {
    cliffImgBuffer[v] = getBiomeCliffImage(biomeKey, v);
  }
  for (let f = 0; f < DECOR_FAMILIES.length; f++) {
    const fam = DECOR_FAMILIES[f];
    const row = decorImgBuffers[fam];
    for (let v = 0; v < 4; v++) {
      row[v] = getDecorImage(fam, v);
    }
  }
  for (let k = 0; k < LANDMARK_SCENE_KINDS.length; k++) {
    const kind = LANDMARK_SCENE_KINDS[k];
    landmarkImgMap.set(kind, getLandmarkImage(kind));
  }

  // DPR-aware 16x16 chunked terrain cache: bakes only viewport-visible chunks at native DPR
  // and scales smoothly during wheel zoom (zero 54MB hitches, zero >1.21x zoom fallback).
  const chunkDpr = resolveChunkDpr(settings.dprScale);
  const bakeZoom = 1.0;
  const bakeHalfW = ISO_HALF_W * bakeZoom;
  const bakeHalfH = bakeHalfW * pitch;
  const canUseChunkCache =
    typeof document !== "undefined" &&
    state.decodedTiles !== null &&
    terrain.width > 0 &&
    terrain.height > 0;

  let renderedViaChunks = false;
  if (canUseChunkCache) {
    const baseKey = buildTerrainBaseKey(
      terrain,
      biomeKey,
      bakeZoom,
      pitch,
      chunkDpr,
      settings.showShadows,
      tick.isBossDoorLocked,
      tilesetKey,
      biomeGroundImg,
      floorImg,
      floorAltImg,
      wallImg,
      secretWallImg,
      bossDoorImg,
      waterImg,
      bridgeImg,
      cliffImgBuffer,
      decorImgBuffers,
      landmarkImgMap
    );
    const numCx = Math.ceil(terrain.width / CHUNK_TILES);
    const numCy = Math.ceil(terrain.height / CHUNK_TILES);
    const span = Math.ceil(Math.max(width / Math.max(1, halfW * 2), height / Math.max(1, halfH * 2)) + 8);
    const minCx = Math.max(0, Math.floor((cam.x - span - terrain.originX) / CHUNK_TILES) - 1);
    const maxCx = Math.min(numCx - 1, Math.floor((cam.x + span - terrain.originX) / CHUNK_TILES) + 1);
    const minCy = Math.max(0, Math.floor((cam.y - span - terrain.originY) / CHUNK_TILES) - 1);
    const maxCy = Math.min(numCy - 1, Math.floor((cam.y + span - terrain.originY) / CHUNK_TILES) + 1);

    // Draw visible chunks in isometric back-to-front diagonal order (cx + cy ascending).
    const minDiag = minCx + minCy;
    const maxDiag = maxCx + maxCy;
    const scale = zoom / bakeZoom;
    let builtAny = false;
    for (let diag = minDiag; diag <= maxDiag; diag++) {
      const cxStart = Math.max(minCx, diag - maxCy);
      const cxEnd = Math.min(maxCx, diag - minCy);
      for (let cx = cxStart; cx <= cxEnd; cx++) {
        const cy = diag - cx;
        const chunkOriginX = terrain.originX + cx * CHUNK_TILES;
        const chunkOriginY = terrain.originY + cy * CHUNK_TILES;
        const chunkScreen = w2s({ x: chunkOriginX, y: chunkOriginY }, cam);
        const approxSpanX = CHUNK_TILES * halfW * 2 + 280 * zoom;
        const approxSpanY = CHUNK_TILES * halfH * 2 + 280 * zoom;
        if (
          chunkScreen.x + approxSpanX < -64 ||
          chunkScreen.x - approxSpanX > width + 64 ||
          chunkScreen.y + approxSpanY < -64 ||
          chunkScreen.y - approxSpanY > height + 64
        ) {
          continue;
        }
        const chunk = getOrBuildTerrainChunk(
          terrain,
          state.decodedTiles,
          cx,
          cy,
          baseKey,
          bakeHalfW,
          bakeHalfH,
          bakeZoom,
          pitch,
          chunkDpr,
          settings.showShadows,
          tick.isBossDoorLocked,
          biomeKey,
          pal,
          biomeGroundImg,
          floorImg,
          floorAltImg,
          wallImg,
          secretWallImg,
          bossDoorImg,
          waterImg,
          bridgeImg,
          cliffImgBuffer,
          decorImgBuffers,
          landmarkImgMap
        );
        if (!chunk) continue;
        builtAny = true;
        ctx.drawImage(
          chunk.canvas,
          chunkScreen.x - chunk.offsetX * scale,
          chunkScreen.y - chunk.offsetY * scale,
          chunk.logicalW * scale,
          chunk.logicalH * scale
        );
      }
    }
    renderedViaChunks = builtAny;
  }

  if (!renderedViaChunks) {
    const span = Math.ceil(Math.max(width / Math.max(1, halfW * 2), height / Math.max(1, halfH * 2)) + 6);
    const minU = Math.floor(cam.x) - span;
    const maxU = minU + span * 2;
    const minV = Math.floor(cam.y) - span;
    const maxV = minV + span * 2;

    for (let u = minU; u <= maxU; u++) {
      for (let v = minV; v <= maxV; v++) {
        const t = tileAt(terrain, state.decodedTiles, u + 0.5, v + 0.5);
        if (t === 0) continue;

        const p0 = w2s({ x: u, y: v }, cam);
        const p1 = w2s({ x: u + 1, y: v }, cam);
        const p2 = w2s({ x: u + 1, y: v + 1 }, cam);
        const p3 = w2s({ x: u, y: v + 1 }, cam);
        if (p2.x < -halfW * 2 || p0.x > width + halfW * 2 || p2.y < -halfH * 2 || p0.y > height + halfH * 2) continue;

        drawFallbackSingleTile(
          ctx,
          t,
          u,
          v,
          terrain.areaSeed,
          p0,
          p1,
          p2,
          p3,
          halfW,
          halfH,
          zoom,
          settings.showShadows,
          tick.isBossDoorLocked,
          pal,
          biomeGroundImg,
          floorImg,
          floorAltImg,
          wallImg,
          secretWallImg,
          bossDoorImg,
          waterImg,
          bridgeImg
        );
      }
    }
  }

  // Animated mystical shimmer on special landmarks (live frame, very cheap)
  for (const scene of terrain.scenes ?? []) {
    const kind = scene.sceneKind;
    const isMystical = /ChoirRitualCircle|ChasmAltar|FrozenRift|BlightGrove/.test(kind);
    if (!isMystical) continue;
    const sp = w2s(scene.center, cam);
    const { rx: r, ry } = projectGroundRadius(scene.radiusMeters, halfW, halfH);
    if (sp.x + r < 0 || sp.x - r > width || sp.y + ry < 0 || sp.y - ry > height) continue;
    if (typeof ctx.createRadialGradient === "function") {
      const pulse = 0.72 + Math.sin(elapsed * 2.0 + scene.center.x * 0.5) * 0.28;
      ctx.save();
      ctx.translate(sp.x, sp.y);
      ctx.scale(1, halfH / halfW);
      const rg = ctx.createRadialGradient(0, 0, r * 0.08, 0, 0, r * 0.78 * pulse);
      rg.addColorStop(0, profile.tokens.runePulse);
      rg.addColorStop(1, "rgba(0,0,0,0)");
      ctx.globalAlpha = 0.55;
      ctx.fillStyle = rg;
      ctx.beginPath();
      ctx.arc(0, 0, r * 0.78 * pulse, 0, Math.PI * 2);
      ctx.fill();
      ctx.restore();
    }
  }

  // Town hub lighting is handled by lightingLayer (skip duplicate radial glow pass here).
  void npcs;

  // Move target marker (grounded 2.5D isometric ellipse)
  if (tick.player.moveTarget) {
    const mt = w2s(tick.player.moveTarget, cam);
    const pulseRx = (10 + Math.sin(elapsed * 8) * 2.5) * zoom;
    ctx.save();
    ctx.beginPath();
    ctx.ellipse(mt.x, mt.y, pulseRx, pulseRx * pitch, 0, 0, Math.PI * 2);
    ctx.strokeStyle = "rgba(46,176,138,0.85)";
    ctx.lineWidth = 1.6;
    ctx.stroke();
    ctx.beginPath();
    ctx.ellipse(mt.x, mt.y, 3.2 * zoom, 3.2 * zoom * pitch, 0, 0, Math.PI * 2);
    ctx.fillStyle = "rgba(46,176,138,0.9)";
    ctx.fill();
    ctx.restore();
  }

  // Checkpoint beacon (grounded 2.5D isometric ellipse)
  const cp = w2s(terrain.activeCheckpoint, cam);
  const cpRx = 21 * zoom;
  ctx.save();
  ctx.beginPath();
  ctx.ellipse(cp.x, cp.y + 4 * zoom, cpRx, cpRx * pitch, 0, 0, Math.PI * 2);
  ctx.fillStyle = "rgba(243,223,150,0.2)";
  ctx.fill();
  ctx.strokeStyle = theme.interactableGold;
  ctx.lineWidth = 1.8;
  ctx.stroke();
  ctx.restore();
  const waypointImg = getPropImage("PROP_WAYPOINT");
  if (waypointImg) ctx.drawImage(waypointImg, cp.x - 23 * zoom, cp.y - 23 * zoom, 46 * zoom, 46 * zoom);
  ctx.fillStyle = theme.interactableGold;
  ctx.font = CANVAS_FONTS.display(11, 600);
  ctx.textAlign = "center";
  queueWorldText(ctx, state, "waypoint", labelDistance(tick.player.position, terrain.activeCheckpoint), t(lang, "waypointLabel"), cp.x, cp.y - (waypointImg ? 29 : 17) * zoom);

  // Exit portal (grounded 2.5D isometric ellipse)
  if (terrain.exitPortalPosition) {
    const ex = w2s(terrain.exitPortalPosition, cam);
    const col = tick.isExitUnlocked ? theme.interactableGold : theme.telegraphDanger;
    const portalImg = getPropImage(tick.isExitUnlocked ? "PROP_PORTAL_OPEN" : "PROP_PORTAL_LOCKED");
    recordPickBox(state, { kind: "portal", id: "exit" }, spritePickRect(portalImg ? { img: portalImg } : null,
      portalImg ? { x: ex.x - 27 * zoom, y: ex.y - 34 * zoom, w: 54 * zoom, h: 54 * zoom } : { x: ex.x - 20 * zoom, y: ex.y - 20 * zoom, w: 40 * zoom, h: 40 * zoom }));
    const hovered = state.hoveredPick?.kind === "portal" && state.hoveredPick.id === "exit";
    const exRx = (hovered ? 26 : 21) * zoom;
    ctx.save();
    ctx.beginPath();
    ctx.ellipse(ex.x, ex.y + 8 * zoom, exRx, exRx * pitch, 0, 0, Math.PI * 2);
    ctx.fillStyle = tick.isExitUnlocked
      ? hovered ? "rgba(243,223,150,0.32)" : "rgba(243,223,150,0.2)"
      : hovered ? "rgba(217,74,42,0.32)" : "rgba(217,74,42,0.2)";
    ctx.fill();
    ctx.strokeStyle = col;
    ctx.lineWidth = hovered ? 2.6 : 2;
    ctx.stroke();
    ctx.restore();
    if (portalImg) ctx.drawImage(portalImg, ex.x - 27 * zoom, ex.y - 34 * zoom, 54 * zoom, 54 * zoom);
    ctx.fillStyle = hovered ? theme.textHighlight : col;
    ctx.font = CANVAS_FONTS.display(13, 600);
    ctx.textAlign = "center";
    const destName = terrain.nextExitAreaId
      ? getAreaDisplayName(terrain.nextExitAreaId, null, lang, terrain.nextExitAreaNameKey)
      : "";
    const label = destName
      ? formatTemplate(t(lang, tick.isExitUnlocked ? "exitToLabel" : "exitToLockedLabel"), destName)
      : t(lang, "exitPortalLabel");
    queueWorldText(ctx, state, "exit", labelDistance(tick.player.position, terrain.exitPortalPosition), label, ex.x, ex.y - (portalImg ? 40 : 26) * zoom);
  }

  // Multi-exit portals (hubs / crossroads): one grounded ring + destination label per extra exit.
  const secondary = listSecondaryExitPortals(terrain);
  if (secondary.length > 0) {
    const col = tick.isExitUnlocked ? theme.interactableGold : theme.telegraphDanger;
    const portalImg = getPropImage(tick.isExitUnlocked ? "PROP_PORTAL_OPEN" : "PROP_PORTAL_LOCKED");
    ctx.font = CANVAS_FONTS.display(12, 600);
    ctx.textAlign = "center";
    for (const portal of secondary) {
      const ex = w2s(portal.position, cam);
      const portalId = `exit:${portal.areaId}`;
      recordPickBox(state, { kind: "portal", id: portalId }, spritePickRect(portalImg ? { img: portalImg } : null,
        portalImg ? { x: ex.x - 24 * zoom, y: ex.y - 30 * zoom, w: 48 * zoom, h: 48 * zoom } : { x: ex.x - 19 * zoom, y: ex.y - 19 * zoom, w: 38 * zoom, h: 38 * zoom }));
      const secHovered = state.hoveredPick?.kind === "portal" && state.hoveredPick.id === portalId;
      const rx = (secHovered ? 23 : 19) * zoom;
      ctx.save();
      ctx.beginPath();
      ctx.ellipse(ex.x, ex.y + 8 * zoom, rx, rx * pitch, 0, 0, Math.PI * 2);
      ctx.globalAlpha = secHovered ? 1 : 0.85;
      ctx.strokeStyle = col;
      ctx.lineWidth = secHovered ? 2.4 : 1.8;
      ctx.stroke();
      ctx.restore();
      if (portalImg) ctx.drawImage(portalImg, ex.x - 24 * zoom, ex.y - 30 * zoom, 48 * zoom, 48 * zoom);
      ctx.fillStyle = secHovered ? theme.textHighlight : col;
      const secDest = getAreaDisplayName(portal.areaId, null, lang);
      const secLabel = formatTemplate(t(lang, tick.isExitUnlocked ? "exitToLabel" : "exitToLockedLabel"), secDest);
      queueWorldText(ctx, state, portalId, labelDistance(tick.player.position, portal.position), secLabel, ex.x, ex.y - (portalImg ? 36 : 22) * zoom);
    }
  }
}

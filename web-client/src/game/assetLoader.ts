import { sheetLevel, SHEET_FOOT_RATIO } from "./render/actorFrames";
import type { SpriteSource } from "./render/entityAnimator";
import {
  getAllPaintedFxUrls,
  getAllRegisteredSheetUrls,
  getPaintedFxEntry,
  getSheetEntry,
  getVfxSheetEntry,
  type PaintedFxSheetEntry,
} from "./render/spriteSheetRegistry";
type ImageEntry = {
  img: HTMLImageElement;
  loaded: boolean;
  failed: boolean;
};

export type AssetCategory =
  | "tileset"
  | "biomeGround"
  | "biomeCliff"
  | "landmark"
  | "decor"
  | "combatant"
  | "skill"
  | "support"
  | "item"
  | "unique"
  | "currency"
  | "component"
  | "prop"
  | "npc"
  | "portrait"
  | "uiIcon";

const cache = new Map<string, ImageEntry>();
const mipmapCache = new WeakMap<HTMLImageElement, Map<number, HTMLCanvasElement>>();
let cachedWebpSupport: boolean | null = null;

export function getMipmappedSprite(img: HTMLImageElement, targetPx: number): CanvasImageSource {
  if (typeof document === "undefined" || !img.complete || img.naturalWidth <= 0 || img.naturalWidth < targetPx * 1.8) return img;
  const level = targetPx >= 96 ? 128 : 64;
  let levels = mipmapCache.get(img);
  if (!levels) { levels = new Map(); mipmapCache.set(img, levels); }
  const cached = levels.get(level);
  if (cached) return cached;
  const canvas = document.createElement("canvas");
  const ratio = level / img.naturalWidth;
  canvas.width = level;
  canvas.height = Math.max(1, Math.round(img.naturalHeight * ratio));
  const ctx = canvas.getContext("2d");
  if (!ctx) return img;
  ctx.imageSmoothingEnabled = true;
  ctx.imageSmoothingQuality = "high";
  ctx.drawImage(img, 0, 0, canvas.width, canvas.height);
  levels.set(level, canvas);
  return canvas;
}

function supportsWebpAssets(): boolean {
  if (cachedWebpSupport !== null) return cachedWebpSupport;
  if (typeof document === "undefined") {
    cachedWebpSupport = false;
    return false;
  }
  try {
    const canvas = document.createElement("canvas");
    cachedWebpSupport =
      typeof canvas.toDataURL === "function" &&
      canvas.toDataURL("image/webp").startsWith("data:image/webp");
  } catch {
    cachedWebpSupport = false;
  }
  return cachedWebpSupport;
}

function resolvePreferredAssetUrl(url: string): string {
  if (supportsWebpAssets() && url.startsWith("/assets/") && url.endsWith(".png")) {
    return `${url.slice(0, -4)}.webp`;
  }
  return url;
}

export function getImageUrlForAsset(category: AssetCategory, id: string): string {
  switch (category) {
    case "tileset":
      return `/assets/tilesets/tileset_${id}.png`;
    case "biomeGround":
      return `/assets/biomes/ground_${id}.png`;
    case "biomeCliff":
      return `/assets/biomes/cliff_${id}.png`;
    case "landmark":
      return `/assets/landmarks/LANDMARK_${id}.png`;
    case "decor":
      return `/assets/decors/DECOR_${id}.png`;
    case "combatant":
      return `/assets/sprites/combatants/${id}.png`;
    case "skill":
      return `/assets/icons/skills/${id}.png`;
    case "support":
      return `/assets/icons/supports/${id}.png`;
    case "unique":
      return `/assets/icons/uniques/${id}.png`;
    case "currency":
      return `/assets/icons/currencies/${id}.png`;
    case "component":
      return `/assets/icons/components/${id}.png`;
    case "prop":
      return `/assets/sprites/props/${id}.png`;
    case "npc":
      return `/assets/sprites/npcs/${id}.png`;
    case "portrait":
      return `/assets/sprites/portraits/${id}.png`;
    case "uiIcon":
      return `/assets/icons/ui/${id}.png`;
    case "item":
    default:
      return `/assets/icons/items/${id}.png`;
  }
}

export function getOrLoadImage(url: string): HTMLImageElement | null {
  if (typeof Image === "undefined") return null;
  let entry = cache.get(url);
  if (!entry) {
    const img = new Image();
    img.decoding = "async";
    const preferredUrl = resolvePreferredAssetUrl(url);
    let fellBackToPng = preferredUrl === url;
    entry = { img, loaded: false, failed: false };
    img.onload = () => {
      if (entry) entry.loaded = true;
    };
    img.onerror = () => {
      if (!fellBackToPng) {
        fellBackToPng = true;
        img.src = url;
        return;
      }
      if (entry) entry.failed = true;
    };
    img.src = preferredUrl;
    cache.set(url, entry);
  }
  return entry.loaded && !entry.failed ? entry.img : null;
}

/** Loads every URL into the shared cache with bounded concurrency; resolves once each has loaded or failed. */
export async function preloadImages(
  urls: string[],
  onEach?: () => void,
  concurrency = 6
): Promise<void> {
  const unique = [...new Set(urls)];
  if (unique.length === 0) return;

  let nextIdx = 0;
  const workerCount = Math.min(Math.max(1, concurrency), unique.length);

  const loadOne = (url: string): Promise<void> =>
    new Promise<void>((resolve) => {
      getOrLoadImage(url);
      const entry = cache.get(url)!;
      const finish = () => {
        onEach?.();
        resolve();
      };
      const settleLoaded = () => {
        if (typeof entry.img.decode === "function") {
          void entry.img.decode().catch(() => undefined).finally(finish);
        } else {
          finish();
        }
      };

      if (entry.loaded) {
        settleLoaded();
      } else if (entry.failed) {
        finish();
      } else {
        const onLoad = () => {
          entry.img.removeEventListener?.("error", onError);
          settleLoaded();
        };
        const onError = () => {
          if (!entry.failed) return;
          entry.img.removeEventListener?.("load", onLoad);
          entry.img.removeEventListener?.("error", onError);
          finish();
        };
        entry.img.addEventListener("load", onLoad, { once: true });
        entry.img.addEventListener("error", onError);
      }
    });

  const worker = async (): Promise<void> => {
    while (nextIdx < unique.length) {
      const idx = nextIdx++;
      await loadOne(unique[idx]);
      if (nextIdx < unique.length) {
        await new Promise<void>((r) => setTimeout(r, 0));
      }
    }
  };

  await Promise.all(Array.from({ length: workerCount }, () => worker()));
}

export function getHeroSheetUrl(archetype: string): string {
  const key = (archetype ?? "").toUpperCase();
  const entry = getSheetEntry(key);
  if (entry) return entry.url;
  const spriteId = HERO_SPRITE_BY_ARCHETYPE[key] ?? "HERO_ASHWALKER_MALE";
  return `/assets/sprites/sheets/${spriteId}_SHEET.png`;
}

export function getTilesetImage(id: string): HTMLImageElement | null {
  return getOrLoadImage(getImageUrlForAsset("tileset", id));
}

export function getBiomeGroundImage(biome: string): HTMLImageElement | null {
  return getOrLoadImage(getImageUrlForAsset("biomeGround", biome));
}

export function getBiomeCliffImage(biome: string, variant: number): HTMLImageElement | null {
  return getOrLoadImage(getImageUrlForAsset("biomeCliff", `${biome}_${variant}`));
}

export function getLandmarkImage(sceneKind: string): HTMLImageElement | null {
  return getOrLoadImage(getImageUrlForAsset("landmark", sceneKind));
}

export function getDecorImage(family: string, variant: number): HTMLImageElement | null {
  return getOrLoadImage(getImageUrlForAsset("decor", `${family}_${variant}`));
}

export function getCombatantImage(id: string): HTMLImageElement | null {
  return getOrLoadImage(getImageUrlForAsset("combatant", id));
}

export function getPortraitUrl(id: string): string {
  return getImageUrlForAsset("portrait", id);
}

export function getPortraitImage(id: string): HTMLImageElement | null {
  if (!id) return null;
  return getOrLoadImage(getPortraitUrl(id));
}

export function getSupportUrl(id: string): string {
  return getImageUrlForAsset("support", id);
}

export function getSupportImage(id: string): HTMLImageElement | null {
  if (!id) return null;
  return getOrLoadImage(getSupportUrl(id));
}

export function getItemImage(baseItemId: string, uniqueId?: string | null): HTMLImageElement | null {
  if (uniqueId) {
    const u = getOrLoadImage(getImageUrlForAsset("unique", uniqueId));
    if (u) return u;
  }
  return getOrLoadImage(getImageUrlForAsset("item", baseItemId));
}

export function getCurrencyImage(id: string): HTMLImageElement | null {
  return getOrLoadImage(getImageUrlForAsset("currency", id));
}

export function getComponentImage(id: string): HTMLImageElement | null {
  return getOrLoadImage(getImageUrlForAsset("component", id));
}

export function getPropImage(id: string): HTMLImageElement | null {
  return getOrLoadImage(getImageUrlForAsset("prop", id));
}

export function getNpcSpriteImage(spriteId: string): HTMLImageElement | null {
  if (!spriteId) return null;
  if (spriteId.startsWith("PROP_")) return getPropImage(spriteId);
  return getOrLoadImage(getImageUrlForAsset("npc", spriteId));
}

const HERO_SPRITE_BY_ARCHETYPE: Record<string, string> = {
  ASHWALKER_MALE: "HERO_ASHWALKER_MALE",
  ASHWALKER_FEMALE: "HERO_ASHWALKER_FEMALE",
  ASHWALKER: "HERO_ASHWALKER_MALE",
  ASSASSIN: "HERO_ASSASSIN",
  VANGUARD: "HERO_VANGUARD",
  ARCANIST: "HERO_ARCANIST",
};

export function getHeroPortraitUrl(archetype: string): string {
  const spriteId = HERO_SPRITE_BY_ARCHETYPE[(archetype ?? "").toUpperCase()] ?? "HERO_ASHWALKER_MALE";
  return getImageUrlForAsset("combatant", spriteId);
}

export function getHeroSpriteImage(archetype: string): HTMLImageElement | null {
  const spriteId = HERO_SPRITE_BY_ARCHETYPE[(archetype ?? "").toUpperCase()];
  if (spriteId) {
    const img = getCombatantImage(spriteId);
    if (img) return img;
  }
  return getCombatantImage("HERO_ASHWALKER");
}

export function getAnimationUrl(id: string): string { return `/assets/sprites/anim/${id}.webp`; }
const sheetMips = new WeakMap<HTMLImageElement, Map<number, SpriteSource[][]>>();
/** Whole-sheet mips are built once per image/level; animation frames only select cached source rectangles. */
export function getAnimationFrame(id: string, hero: boolean, targetPx: number, row: number, frame: number): SpriteSource | null {
  const img = getOrLoadImage(getAnimationUrl(id));
  if (!img) return null;
  const level = typeof document === "undefined" ? 256 : sheetLevel(targetPx);
  let levels = sheetMips.get(img);
  if (!levels) { levels = new Map(); sheetMips.set(img, levels); }
  let frames = levels.get(level);
  if (!frames) {
    const cols = img.naturalWidth >= 256 ? Math.floor(img.naturalWidth / 256) : (hero ? 8 : 4);
    const rows = img.naturalHeight >= 256 ? Math.floor(img.naturalHeight / 256) : (hero ? 5 : 4);
    let source: CanvasImageSource = img;
    if (level < 256 && typeof document !== "undefined") {
      const canvas = document.createElement("canvas");
      canvas.width = cols * level; canvas.height = rows * level;
      const ctx = canvas.getContext("2d");
      if (!ctx) return null;
      ctx.imageSmoothingEnabled = true; ctx.imageSmoothingQuality = "high";
      ctx.drawImage(img, 0, 0, canvas.width, canvas.height);
      source = canvas;
    }
    frames = Array.from({ length: rows }, (_, r) => Array.from({ length: cols }, (_, c) => ({
      img: source, src: [c * level, r * level, level, level] as const, footRatio: SHEET_FOOT_RATIO,
    })));
    levels.set(level, frames);
  }
  const safeRow = frames[Math.max(0, Math.min(frames.length - 1, row))];
  return safeRow[Math.max(0, Math.min(safeRow.length - 1, frame))] ?? null;
}
export function heroAnimationId(archetype: string): string {
  return HERO_SPRITE_BY_ARCHETYPE[(archetype ?? "").toUpperCase()] ?? "HERO_ASHWALKER_MALE";
}

export function getEntitySheetImage(entityId: string): HTMLImageElement | null {
  const entry = getSheetEntry(entityId);
  if (!entry) return null;
  return getOrLoadImage(entry.url);
}

export function getVfxSheetImage(sheetId: string): HTMLImageElement | null {
  const entry = getVfxSheetEntry(sheetId);
  if (!entry) return null;
  return getOrLoadImage(entry.url);
}

export function getHeroSheetImage(archetype: string): HTMLImageElement | null {
  const key = (archetype ?? "").toUpperCase();
  const entry = getSheetEntry(key);
  if (entry) return getOrLoadImage(entry.url);
  const spriteId = HERO_SPRITE_BY_ARCHETYPE[key] ?? "HERO_ASHWALKER_MALE";
  return getOrLoadImage(`/assets/sprites/sheets/${spriteId}_SHEET.png`);
}

export interface PaintedFxCell {
  readonly source: CanvasImageSource;
  readonly sx: number;
  readonly sy: number;
  readonly sw: number;
  readonly sh: number;
}

export interface PaintedFxCachedSheet {
  readonly entry: PaintedFxSheetEntry;
  readonly cells: readonly PaintedFxCell[];
}

const paintedFxCellCache = new WeakMap<HTMLImageElement, PaintedFxCachedSheet>();

function buildPaintedFxCells(img: HTMLImageElement, entry: PaintedFxSheetEntry): PaintedFxCachedSheet {
  const cols = Math.max(1, entry.cols);
  const rows = Math.max(1, entry.rows);
  const total = cols * rows;
  const naturalW = img.naturalWidth > 0 ? img.naturalWidth : entry.frameWidth * cols;
  const naturalH = img.naturalHeight > 0 ? img.naturalHeight : entry.frameHeight * rows;
  const fw = Math.max(1, Math.floor(naturalW / cols));
  const fh = Math.max(1, Math.floor(naturalH / rows));
  const maxDim = entry.kind === "mark" ? 256 : 256;
  const scale = Math.min(1, maxDim / Math.max(fw, fh));
  const canSlice = typeof document !== "undefined" && typeof document.createElement === "function";

  const cells: PaintedFxCell[] = new Array(total);
  for (let i = 0; i < total; i++) {
    const r = Math.floor(i / cols);
    const c = i % cols;
    const sx = c * fw;
    const sy = r * fh;
    let cached: PaintedFxCell | null = null;
    if (canSlice) {
      const cw = Math.max(1, Math.round(fw * scale));
      const ch = Math.max(1, Math.round(fh * scale));
      const canvas = document.createElement("canvas");
      canvas.width = cw;
      canvas.height = ch;
      const ctx = canvas.getContext?.("2d");
      if (ctx && typeof ctx.drawImage === "function") {
        ctx.imageSmoothingEnabled = true;
        ctx.imageSmoothingQuality = "high";
        ctx.drawImage(img, sx, sy, fw, fh, 0, 0, cw, ch);
        cached = { source: canvas, sx: 0, sy: 0, sw: cw, sh: ch };
      }
    }
    cells[i] = cached ?? { source: img, sx, sy, sw: fw, sh: fh };
  }
  return { entry, cells };
}

/**
 * Returns the loaded painted FX sheet with pre-sliced cached cells, or null when missing/loading.
 * Zero per-frame allocations after initial slice.
 */
export function getPaintedFxSheet(sheetId: string): PaintedFxCachedSheet | null {
  const entry = getPaintedFxEntry(sheetId);
  if (!entry) return null;
  const img = getOrLoadImage(entry.url);
  if (!img) return null;
  let cached = paintedFxCellCache.get(img);
  if (!cached) {
    cached = buildPaintedFxCells(img, entry);
    paintedFxCellCache.set(img, cached);
  }
  return cached;
}

/** Clears the shared image cache (for isolated unit tests). */
export function clearAssetLoaderCacheForTests(): void {
  cache.clear();
}

export { getAllPaintedFxUrls, getAllRegisteredSheetUrls };

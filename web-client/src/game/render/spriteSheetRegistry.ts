export type AnimPhaseRange = readonly [number, number];

export interface SpriteAnimClip {
  row: number;
  frames: number;
  fps: number;
  loop: boolean;
  phases?: {
    anticipation?: AnimPhaseRange;
    active?: AnimPhaseRange;
    recovery?: AnimPhaseRange;
  };
  hitFrame?: number;
  footstepFrames?: readonly number[];
}

export interface SpriteSheetEntry {
  url: string;
  cols: number;
  rows: number;
  frameWidth: number;
  frameHeight: number;
  pivot: { x: number; y: number };
  tier: "hero" | "boss" | "elite" | "monster";
  animations: Record<string, SpriteAnimClip>;
}

export interface VfxClipEntry {
  row: number;
  frames: number;
  fps: number;
  loop: boolean;
}

export interface VfxSheetEntry {
  url: string;
  cols: number;
  rows: number;
  frameWidth: number;
  frameHeight: number;
  blendMode: "lighter" | "source-over";
  clips: Record<string, VfxClipEntry>;
}

export interface PaintedFxSheetEntry {
  url: string;
  kind: "fx" | "mark";
  cols: number;
  rows: number;
  frames: number;
  frameWidth: number;
  frameHeight: number;
  anchor: { x: number; y: number };
  fillRatioX: number;
  blendMode: "lighter" | "source-over";
}

export interface PaintedFxManifest {
  schemaVersion: string;
  sheets: Record<string, PaintedFxSheetEntry>;
}

export interface SheetsManifestV2 {
  schemaVersion: string;
  sheetFormat: {
    width: number;
    height: number;
    cols: number;
    rows: number;
    frameWidth: number;
    frameHeight: number;
    animations: Record<string, SpriteAnimClip>;
  };
  sheets: Record<string, string>;
  entities: Record<string, SpriteSheetEntry>;
  vfxSheets: Record<string, VfxSheetEntry>;
}

const DEFAULT_HERO_ANIMS: Record<string, SpriteAnimClip> = {
  idle: { row: 0, frames: 4, fps: 5, loop: true },
  run: { row: 1, frames: 4, fps: 10, loop: true, footstepFrames: [1, 3] },
  attack: {
    row: 2,
    frames: 4,
    fps: 12,
    loop: false,
    phases: { anticipation: [0, 0], active: [1, 2], recovery: [3, 3] },
    hitFrame: 2,
  },
  cast: {
    row: 3,
    frames: 4,
    fps: 9,
    loop: false,
    phases: { anticipation: [0, 1], active: [2, 2], recovery: [3, 3] },
    hitFrame: 2,
  },
};

const DEFAULT_PIVOT = { x: 0.5, y: 0.953 };

function makeSheetEntry(url: string, tier: SpriteSheetEntry["tier"]): SpriteSheetEntry {
  const idleFps = tier === "hero" ? 5 : 4;
  const runFps = tier === "hero" ? 10 : tier === "boss" ? 7 : 8;
  return {
    url,
    cols: 4,
    rows: 4,
    frameWidth: 256,
    frameHeight: 256,
    pivot: DEFAULT_PIVOT,
    tier,
    animations: {
      ...DEFAULT_HERO_ANIMS,
      idle: { row: 0, frames: 4, fps: idleFps, loop: true },
      run: { row: 1, frames: 4, fps: runFps, loop: true, footstepFrames: [1, 3] },
    },
  };
}

export const DEFAULT_SHEETS_MANIFEST: SheetsManifestV2 = {
  schemaVersion: "2.0.0",
  sheetFormat: {
    width: 1024,
    height: 1024,
    cols: 4,
    rows: 4,
    frameWidth: 256,
    frameHeight: 256,
    animations: DEFAULT_HERO_ANIMS,
  },
  sheets: {
    ASHWALKER_MALE: "/assets/sprites/sheets/HERO_ASHWALKER_MALE_SHEET.png",
    ASHWALKER_FEMALE: "/assets/sprites/sheets/HERO_ASHWALKER_FEMALE_SHEET.png",
    ASSASSIN: "/assets/sprites/sheets/HERO_ASSASSIN_SHEET.png",
    VANGUARD: "/assets/sprites/sheets/HERO_VANGUARD_SHEET.png",
    ARCANIST: "/assets/sprites/sheets/HERO_ARCANIST_SHEET.png",
    B01: "/assets/sprites/sheets/B01_SHEET.png",
    B02: "/assets/sprites/sheets/B02_SHEET.png",
    MON004: "/assets/sprites/sheets/MON004_SHEET.png",
  },
  entities: {
    ASHWALKER_MALE: makeSheetEntry("/assets/sprites/sheets/HERO_ASHWALKER_MALE_SHEET.png", "hero"),
    ASHWALKER_FEMALE: makeSheetEntry("/assets/sprites/sheets/HERO_ASHWALKER_FEMALE_SHEET.png", "hero"),
    ASHWALKER: makeSheetEntry("/assets/sprites/sheets/HERO_ASHWALKER_MALE_SHEET.png", "hero"),
    ASSASSIN: makeSheetEntry("/assets/sprites/sheets/HERO_ASSASSIN_SHEET.png", "hero"),
    VANGUARD: makeSheetEntry("/assets/sprites/sheets/HERO_VANGUARD_SHEET.png", "hero"),
    ARCANIST: makeSheetEntry("/assets/sprites/sheets/HERO_ARCANIST_SHEET.png", "hero"),
    B01: makeSheetEntry("/assets/sprites/sheets/B01_SHEET.png", "boss"),
    B02: makeSheetEntry("/assets/sprites/sheets/B02_SHEET.png", "boss"),
    MON004: makeSheetEntry("/assets/sprites/sheets/MON004_SHEET.png", "elite"),
  },
  vfxSheets: {
    VFX_COMBAT: {
      url: "/assets/vfx/VFX_COMBAT_SHEET.png",
      cols: 4,
      rows: 4,
      frameWidth: 256,
      frameHeight: 256,
      blendMode: "lighter",
      clips: {
        slash_arc: { row: 0, frames: 4, fps: 18, loop: false },
        fire_burst: { row: 1, frames: 4, fps: 14, loop: false },
        frost_shatter: { row: 2, frames: 4, fps: 14, loop: false },
        crit_impact: { row: 3, frames: 4, fps: 18, loop: false },
      },
    },
  },
};

let activeManifest: SheetsManifestV2 = DEFAULT_SHEETS_MANIFEST;
let manifestLoadPromise: Promise<SheetsManifestV2> | null = null;

function mergeManifest(incoming: Partial<SheetsManifestV2>): SheetsManifestV2 {
  return {
    schemaVersion: incoming.schemaVersion ?? DEFAULT_SHEETS_MANIFEST.schemaVersion,
    sheetFormat: incoming.sheetFormat ?? DEFAULT_SHEETS_MANIFEST.sheetFormat,
    sheets: { ...DEFAULT_SHEETS_MANIFEST.sheets, ...(incoming.sheets ?? {}) },
    entities: { ...DEFAULT_SHEETS_MANIFEST.entities, ...(incoming.entities ?? {}) },
    vfxSheets: { ...DEFAULT_SHEETS_MANIFEST.vfxSheets, ...(incoming.vfxSheets ?? {}) },
  };
}

/** Fetches `/assets/sprites/sheets/sheets_manifest.json` once and merges into the in-memory registry. */
export function loadSheetsManifest(): Promise<SheetsManifestV2> {
  if (manifestLoadPromise) return manifestLoadPromise;
  if (typeof fetch !== "function") return Promise.resolve(activeManifest);
  manifestLoadPromise = fetch("/assets/sprites/sheets/sheets_manifest.json")
    .then(async (res) => {
      if (!res.ok) return activeManifest;
      const json = (await res.json()) as Partial<SheetsManifestV2>;
      if (json && typeof json === "object") {
        activeManifest = mergeManifest(json);
      }
      return activeManifest;
    })
    .catch(() => activeManifest);
  return manifestLoadPromise;
}

export function getActiveSheetsManifest(): SheetsManifestV2 {
  return activeManifest;
}

export function getSheetEntry(entityKey: string): SpriteSheetEntry | null {
  if (!entityKey) return null;
  const key = entityKey.toUpperCase();
  return activeManifest.entities[key] ?? null;
}

export function getVfxSheetEntry(sheetKey: string): VfxSheetEntry | null {
  if (!sheetKey) return null;
  return activeManifest.vfxSheets[sheetKey] ?? null;
}

export function getAllRegisteredSheetUrls(): string[] {
  const urls = new Set<string>();
  for (const e of Object.values(activeManifest.entities)) urls.add(e.url);
  for (const v of Object.values(activeManifest.vfxSheets)) urls.add(v.url);
  return [...urls];
}

function makeFx4x2(name: string, ax: number, ay: number, fillRatioX: number): PaintedFxSheetEntry {
  return {
    url: `/assets/vfx/fx/${name}.webp`,
    kind: "fx",
    cols: 4,
    rows: 2,
    frames: 8,
    frameWidth: 336,
    frameHeight: 378,
    anchor: { x: ax, y: ay },
    fillRatioX,
    blendMode: "lighter",
  };
}

function makeMark1x1(name: string, ax = 0.5, ay = 0.5, fillRatioX = 0.86): PaintedFxSheetEntry {
  return {
    url: `/assets/vfx/fx/${name}.webp`,
    kind: "mark",
    cols: 1,
    rows: 1,
    frames: 1,
    frameWidth: 1024,
    frameHeight: 1024,
    anchor: { x: ax, y: ay },
    fillRatioX,
    blendMode: "lighter",
  };
}

export const DEFAULT_PAINTED_FX_SHEETS: Record<string, PaintedFxSheetEntry> = {
  FX_ACID: makeFx4x2("FX_ACID", 0.506, 0.696, 0.869),
  FX_ARCANE: makeFx4x2("FX_ARCANE", 0.502, 0.786, 0.905),
  FX_CHAOS_WAVE: makeFx4x2("FX_CHAOS_WAVE", 0.493, 0.675, 0.783),
  FX_CLEAVE: makeFx4x2("FX_CLEAVE", 0.501, 0.665, 0.929),
  FX_DUST: makeFx4x2("FX_DUST", 0.5, 0.684, 0.881),
  FX_FIRE_BURST: makeFx4x2("FX_FIRE_BURST", 0.501, 0.535, 0.881),
  FX_FROST_NOVA: makeFx4x2("FX_FROST_NOVA", 0.502, 0.584, 0.961),
  FX_HIT: makeFx4x2("FX_HIT", 0.5, 0.5, 0.819),
  FX_LIGHTNING: makeFx4x2("FX_LIGHTNING", 0.5, 0.802, 0.934),
  FX_PORTAL: makeFx4x2("FX_PORTAL", 0.499, 0.504, 0.679),
  FX_SLASH: makeFx4x2("FX_SLASH", 0.5, 0.5, 0.896),
  FX_VORTEX: makeFx4x2("FX_VORTEX", 0.497, 0.549, 0.878),
  MARK_ACID: makeMark1x1("MARK_ACID", 0.499, 0.518, 0.852),
  MARK_CHAOS: makeMark1x1("MARK_CHAOS", 0.498, 0.512, 0.825),
  MARK_FIRE: makeMark1x1("MARK_FIRE", 0.501, 0.518, 0.856),
  MARK_FROST: makeMark1x1("MARK_FROST", 0.5, 0.52, 0.894),
  MARK_LIGHTNING: makeMark1x1("MARK_LIGHTNING", 0.499, 0.514, 0.84),
};

let activePaintedFx: Record<string, PaintedFxSheetEntry> = { ...DEFAULT_PAINTED_FX_SHEETS };
let manifestPaintedFxKeys: Set<string> | null = null;
let paintedFxLoadPromise: Promise<Record<string, PaintedFxSheetEntry>> | null = null;

/** Fetches `/assets/vfx/fx/fx_manifest.json` once and merges measured anchors & grid metadata. */
export function loadPaintedFxManifest(): Promise<Record<string, PaintedFxSheetEntry>> {
  if (paintedFxLoadPromise) return paintedFxLoadPromise;
  if (typeof fetch !== "function") return Promise.resolve(activePaintedFx);
  paintedFxLoadPromise = fetch("/assets/vfx/fx/fx_manifest.json")
    .then(async (res) => {
      if (!res.ok) return activePaintedFx;
      const json = (await res.json()) as Partial<PaintedFxManifest>;
      if (json && json.sheets && typeof json.sheets === "object") {
        activePaintedFx = { ...DEFAULT_PAINTED_FX_SHEETS, ...json.sheets };
        manifestPaintedFxKeys = new Set(Object.keys(json.sheets).map((k) => k.toUpperCase()));
      }
      return activePaintedFx;
    })
    .catch(() => activePaintedFx);
  return paintedFxLoadPromise;
}

export function getPaintedFxEntry(sheetKey: string): PaintedFxSheetEntry | null {
  if (!sheetKey) return null;
  const key = sheetKey.toUpperCase();
  if (manifestPaintedFxKeys !== null && !manifestPaintedFxKeys.has(key)) return null;
  return activePaintedFx[key] ?? null;
}

export function getAllPaintedFxUrls(): string[] {
  const keys = manifestPaintedFxKeys ? [...manifestPaintedFxKeys] : Object.keys(activePaintedFx);
  const urls = new Set<string>();
  for (const key of keys) {
    const entry = activePaintedFx[key];
    if (entry) urls.add(entry.url);
  }
  return [...urls];
}

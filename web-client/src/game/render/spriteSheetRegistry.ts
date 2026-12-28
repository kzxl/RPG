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

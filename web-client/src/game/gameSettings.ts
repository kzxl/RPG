export type QualityPreset = "low" | "medium" | "high";
export type RendererBackend = "auto" | "webgl" | "canvas2d";
export type DprScale = "0.75" | "1.0" | "auto";
/** `0` = uncapped (native monitor refresh rate, supports 144/240/360Hz+ displays). */
export type FpsCap = 0 | 30 | 60 | 90 | 120 | 144 | 165 | 240;

export const FPS_CAP_VALUES: readonly FpsCap[] = [30, 60, 90, 120, 144, 165, 240, 0];
export const RENDERER_BACKEND_VALUES: readonly RendererBackend[] = ["auto", "webgl", "canvas2d"];

export function isValidRendererBackend(v: unknown): v is RendererBackend {
  return typeof v === "string" && (RENDERER_BACKEND_VALUES as readonly string[]).includes(v);
}

export function isValidFpsCap(v: unknown): v is FpsCap {
  return typeof v === "number" && (FPS_CAP_VALUES as readonly number[]).includes(v);
}
export type VfxLevel = "low" | "medium" | "high";
export type DamageNumbersMode = "all" | "crits" | "off";
export type CameraSmoothing = "instant" | "balanced" | "cinematic";
export type HudScale = 0.85 | 1.0 | 1.15;
export type LootFilterMode = "starter" | "standard" | "strict" | "all" | "magic" | "rare" | "unique";
export type HealthBarsMode = "always" | "damaged" | "boss";
export type MinimapSize = "compact" | "medium" | "large";
export type SkillRangeRingMode = "hover" | "always" | "off";
export type AutoPickupFilter = "off" | "currency" | "rare" | "all";
export type RmbSkillSlot = 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8;
export type PerfOverlayMode = "off" | "compact" | "graph";

export function isValidPerfOverlayMode(v: unknown): v is PerfOverlayMode {
  return v === "off" || v === "compact" || v === "graph";
}

export interface GameKeybindings {
  skill1: string;
  skill2: string;
  skill3: string;
  skill4: string;
  skill5: string;
  skill6: string;
  skill7: string;
  skill8: string;
  flaskLife: string;
  flaskMana: string;
  townPortal: string;
  quickLoot: string;
  forceMove: string;
  toggleMap: string;
  bag: string;
  hero: string;
  passives: string;
  skills: string;
  quests: string;
  map: string;
  market: string;
}

export interface GameSettings {
  // Graphics
  qualityPreset: QualityPreset;
  rendererBackend: RendererBackend;
  dprScale: DprScale;
  fpsCap: FpsCap;
  vfxLevel: VfxLevel;
  showShadows: boolean;
  damageNumbers: DamageNumbersMode;
  // Camera
  cameraZoom: number;
  lockCameraZoom: boolean;
  isoPitch: number;
  cameraSmoothing: CameraSmoothing;
  cursorLookAhead: number;
  screenShake: number;
  // Interface
  hudScale: HudScale;
  lootFilter: LootFilterMode;
  healthBars: HealthBarsMode;
  minimapSize: MinimapSize;
  minimapOpacity: number;
  showPerfOverlay: boolean;
  perfOverlayMode: PerfOverlayMode;
  // Controls
  holdLmbMove: boolean;
  showSkillRangeRing: SkillRangeRingMode;
  autoPickupFilter: AutoPickupFilter;
  rmbSkillSlot: RmbSkillSlot;
  keybindings: GameKeybindings;
}

const SETTINGS_STORAGE_KEY = "ashwalker_settings_v1";
const SETTINGS_VERSION = 3;
const PREV_CAMERA_ZOOM_DEFAULT = 1.4;
export const CAMERA_ZOOM_MIN = 0.7;
export const CAMERA_ZOOM_MAX = 2.0;
export const CAMERA_ZOOM_DEFAULT = 1.65;

export const DEFAULT_KEYBINDINGS: GameKeybindings = {
  skill1: "1",
  skill2: "2",
  skill3: "3",
  skill4: "4",
  skill5: "5",
  skill6: "6",
  skill7: "7",
  skill8: "8",
  flaskLife: "q",
  flaskMana: "e",
  townPortal: "t",
  quickLoot: "f",
  forceMove: " ",
  toggleMap: "tab",
  bag: "i",
  hero: "c",
  passives: "p",
  skills: "k",
  quests: "l",
  map: "m",
  market: "o",
};

export const DEFAULT_GAME_SETTINGS: GameSettings = {
  qualityPreset: "high",
  rendererBackend: "auto",
  dprScale: "auto",
  fpsCap: 0,
  vfxLevel: "high",
  showShadows: true,
  damageNumbers: "all",
  cameraZoom: CAMERA_ZOOM_DEFAULT,
  lockCameraZoom: false,
  isoPitch: 0.5,
  cameraSmoothing: "balanced",
  cursorLookAhead: 0.08,
  screenShake: 0.7,
  hudScale: 1.0,
  lootFilter: "standard",
  healthBars: "damaged",
  minimapSize: "medium",
  minimapOpacity: 0.95,
  showPerfOverlay: false,
  perfOverlayMode: "off",
  holdLmbMove: true,
  showSkillRangeRing: "hover",
  autoPickupFilter: "currency",
  rmbSkillSlot: 1,
  keybindings: { ...DEFAULT_KEYBINDINGS },
};

const PRESET_PATCHES: Record<QualityPreset, Partial<GameSettings>> = {
  low: { qualityPreset: "low", rendererBackend: "canvas2d", dprScale: "0.75", fpsCap: 30, vfxLevel: "low", showShadows: false, damageNumbers: "crits" },
  medium: { qualityPreset: "medium", rendererBackend: "auto", dprScale: "1.0", fpsCap: 60, vfxLevel: "medium", showShadows: true, damageNumbers: "all" },
  high: { qualityPreset: "high", rendererBackend: "auto", dprScale: "auto", fpsCap: 0, vfxLevel: "high", showShadows: true, damageNumbers: "all" },
};

type Listener = (settings: GameSettings) => void;

const listeners = new Set<Listener>();
let currentSettings: GameSettings | null = null;

function clamp(value: number, min: number, max: number): number {
  return Math.min(max, Math.max(min, value));
}

function normalizeSettings(raw: Partial<GameSettings> | null | undefined): GameSettings {
  const merged: GameSettings = {
    ...DEFAULT_GAME_SETTINGS,
    ...(raw ?? {}),
    keybindings: {
      ...DEFAULT_KEYBINDINGS,
      ...(raw?.keybindings ?? {}),
    },
  };
  merged.cameraZoom = clamp(Number(merged.cameraZoom) || CAMERA_ZOOM_DEFAULT, CAMERA_ZOOM_MIN, CAMERA_ZOOM_MAX);
  merged.isoPitch = clamp(Number(merged.isoPitch) || 0.5, 0.45, 0.62);
  merged.cursorLookAhead = clamp(Number(merged.cursorLookAhead) || 0, 0, 0.25);
  merged.screenShake = clamp(Number(merged.screenShake) || 0, 0, 1);
  merged.minimapOpacity = clamp(Number(merged.minimapOpacity) || 0.95, 0.4, 1.0);
  if (!isValidRendererBackend(merged.rendererBackend)) {
    merged.rendererBackend = "auto";
  }
  if (isValidPerfOverlayMode(raw?.perfOverlayMode)) {
    merged.perfOverlayMode = raw.perfOverlayMode;
    merged.showPerfOverlay = merged.perfOverlayMode !== "off";
  } else if (raw?.showPerfOverlay === true) {
    merged.perfOverlayMode = "graph";
    merged.showPerfOverlay = true;
  } else {
    merged.perfOverlayMode = "off";
    merged.showPerfOverlay = false;
  }
  if (merged.hudScale !== 0.85 && merged.hudScale !== 1.0 && merged.hudScale !== 1.15) {
    merged.hudScale = 1.0;
  }
  if (!isValidFpsCap(merged.fpsCap)) {
    merged.fpsCap = 0;
  }
  if (![1, 2, 3, 4, 5, 6, 7, 8].includes(merged.rmbSkillSlot)) {
    merged.rmbSkillSlot = 1;
  }
  return merged;
}

function loadSettings(): GameSettings {
  if (currentSettings) return currentSettings;
  try {
    if (typeof localStorage !== "undefined") {
      const saved = localStorage.getItem(SETTINGS_STORAGE_KEY);
      if (saved) {
        const { settingsVersion, ...raw } = JSON.parse(saved) as Partial<GameSettings> & { settingsVersion?: number };
        const ver = typeof settingsVersion === "number" ? settingsVersion : 1;
        if (ver < 2 && typeof raw.cameraZoom === "number" && Number.isFinite(raw.cameraZoom)) {
          raw.cameraZoom *= PREV_CAMERA_ZOOM_DEFAULT;
        }
        if (ver < 3 && typeof raw.cameraZoom === "number" && Number.isFinite(raw.cameraZoom) && Math.abs(raw.cameraZoom - PREV_CAMERA_ZOOM_DEFAULT) < 1e-6) {
          raw.cameraZoom = CAMERA_ZOOM_DEFAULT;
        }
        currentSettings = normalizeSettings(raw);
        return currentSettings;
      }
    }
  } catch {
    // Fallback to defaults if storage is unavailable or corrupted.
  }
  currentSettings = normalizeSettings(DEFAULT_GAME_SETTINGS);
  return currentSettings;
}

function writeStorage(next: GameSettings): void {
  try {
    if (typeof localStorage !== "undefined") {
      localStorage.setItem(SETTINGS_STORAGE_KEY, JSON.stringify({ ...next, settingsVersion: SETTINGS_VERSION }));
    }
  } catch {
    // Ignore storage quota/access issues; runtime state remains updated.
  }
}

function persistAndNotify(next: GameSettings, persist = true): GameSettings {
  currentSettings = next;
  if (persist) writeStorage(next);
  listeners.forEach((fn) => fn(next));
  return next;
}

export interface UpdateGameSettingsOptions {
  /** Defaults to `true`. Pass `false` for high-frequency runtime updates (e.g. wheel zoom), then call `persistGameSettings()` later. */
  persist?: boolean;
}

export function getGameSettings(): GameSettings {
  return loadSettings();
}

export function updateGameSettings(patch: Partial<GameSettings>, options?: UpdateGameSettingsOptions): GameSettings {
  const prev = loadSettings();
  const next = normalizeSettings({
    ...prev,
    ...patch,
    keybindings: {
      ...prev.keybindings,
      ...(patch.keybindings ?? {}),
    },
  });
  if (patch.perfOverlayMode !== undefined && isValidPerfOverlayMode(patch.perfOverlayMode)) {
    next.showPerfOverlay = patch.perfOverlayMode !== "off";
  } else if (patch.showPerfOverlay !== undefined) {
    next.perfOverlayMode = patch.showPerfOverlay ? "graph" : "off";
    next.showPerfOverlay = patch.showPerfOverlay;
  }
  return persistAndNotify(next, options?.persist !== false);
}

/** Updates runtime settings and notifies subscribers without writing to localStorage. */
export function updateGameSettingsTransient(patch: Partial<GameSettings>): GameSettings {
  return updateGameSettings(patch, { persist: false });
}

/** Writes the current runtime settings to localStorage (flushes prior transient updates). */
export function persistGameSettings(): void {
  writeStorage(loadSettings());
}

export function cyclePerfOverlayMode(current: PerfOverlayMode): PerfOverlayMode {
  return current === "off" ? "compact" : current === "compact" ? "graph" : "off";
}

export function applyQualityPreset(preset: QualityPreset): GameSettings {
  return updateGameSettings(PRESET_PATCHES[preset]);
}

export function resetGameSettings(): GameSettings {
  return persistAndNotify(normalizeSettings(DEFAULT_GAME_SETTINGS));
}

export function subscribeGameSettings(listener: Listener): () => void {
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
  };
}

export function formatKeybindLabel(key: string): string {
  if (key === " ") return "Space";
  if (key === "tab") return "Tab";
  if (key === "escape") return "Esc";
  return key.toUpperCase();
}

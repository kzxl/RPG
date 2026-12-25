const VOLUME_STORAGE_KEY = "ashwalker_sfx_volume";
const MUTED_STORAGE_KEY = "ashwalker_sfx_muted";
const MUSIC_STORAGE_KEY = "ashwalker_music_volume";
const AMBIENCE_STORAGE_KEY = "ashwalker_ambience_volume";
const DEFAULT_VOLUME = 0.45;
const DEFAULT_MUSIC = 0.35;
const DEFAULT_AMBIENCE = 0.4;
const CUE_COOLDOWN_MS = 80;
const MAX_VOICES = 12;
const CROSSFADE_SECONDS = 1.4;
const AUDIO_ROOT = "/assets/audio/";

export type SfxKey =
  | "SFX_HIT_PHYS"
  | "SFX_HIT_CRIT"
  | "SFX_SKILL_CAST"
  | "SFX_LOOT_DROP"
  | "SFX_LOOT_PICKUP"
  | "SFX_EQUIP"
  | "SFX_BOSS_PHASE"
  | "SFX_LEVEL_UP";

export type MusicId = "title" | "explore" | "boss_intro" | "boss" | "climax";
export type AmbienceId = "dungeon" | "vault";

export interface SoundSettings {
  volume: number;
  muted: boolean;
  music: number;
  ambience: number;
}

export interface SfxCue {
  files: string[];
  gain: number;
  /** Random playback-rate spread, e.g. 0.05 = +-5%. */
  pitch?: number;
  cooldownMs?: number;
}

const kenney = (name: string, count = 4) => Array.from({ length: count }, (_, i) => `sfx/${name}_00${i}.ogg`);
const step = (name: string): SfxCue => ({ files: kenney(name, 4), gain: 0.2, pitch: 0.08, cooldownMs: 0 });

/**
 * Cue table. Server `SFX_HIT_*` / `SFX_LOOT_DROP` (kill) fire at cast time, before the projectile lands, so they
 * are muted here and replaced by client cues timed to the visual impact (`IMPACT*`, `MONSTER_DIE`).
 */
export const SFX_CUES: Record<string, SfxCue | null> = {
  SFX_HIT_PHYS: null,
  SFX_HIT_CRIT: null,
  SFX_LOOT_DROP: null,
  SFX_SKILL_CAST: { files: ["SFX_SKILL_CAST.wav"], gain: 0.3, pitch: 0.06 },
  SFX_LOOT_PICKUP: { files: ["sfx/beltHandle1.ogg", "sfx/cloth2.ogg"], gain: 0.55 },
  SFX_EQUIP: { files: ["sfx/cloth3.ogg", "sfx/metalLatch.ogg"], gain: 0.6 },
  SFX_BOSS_PHASE: { files: ["sfx/phase_change.ogg"], gain: 0.85, pitch: 0 },
  SFX_LEVEL_UP: { files: ["sfx/world_item_assign.ogg"], gain: 0.75, pitch: 0 },

  IMPACT: { files: kenney("impactPunch_medium"), gain: 0.5, pitch: 0.08, cooldownMs: 40 },
  IMPACT_CRIT: { files: kenney("impactPunch_heavy"), gain: 0.75, pitch: 0.06, cooldownMs: 40 },
  IMPACT_MAGIC: { files: kenney("impactSoft_heavy"), gain: 0.55, pitch: 0.1, cooldownMs: 40 },
  IMPACT_COLD: { files: kenney("impactGlass_light"), gain: 0.4, pitch: 0.1, cooldownMs: 40 },
  IMPACT_SHOCK: { files: kenney("impactMetal_light"), gain: 0.4, pitch: 0.12, cooldownMs: 40 },
  PLAYER_HURT: { files: kenney("impactPlate_light"), gain: 0.45, pitch: 0.08, cooldownMs: 220 },
  MONSTER_DIE: { files: kenney("impactSoft_medium"), gain: 0.5, pitch: 0.12, cooldownMs: 60 },
  BOSS_DIE: { files: kenney("impactBell_heavy"), gain: 0.85, pitch: 0 },
  PLAYER_DIE: { files: kenney("impactBell_heavy"), gain: 0.7, pitch: 0 },
  BOSS_STEP: { files: kenney("impactWood_heavy"), gain: 0.28, pitch: 0.1, cooldownMs: 0 },

  STEP_GRASS: step("footstep_grass"),
  STEP_STONE: step("footstep_concrete"),
  STEP_WOOD: step("footstep_wood"),

  LOOT_LAND: { files: kenney("impactMetal_light"), gain: 0.35, pitch: 0.1, cooldownMs: 30 },
  LOOT_LAND_RARE: { files: ["sfx/hit_metal.ogg"], gain: 0.5, pitch: 0.06 },
  LOOT_LAND_UNIQUE: { files: ["sfx/world_item_assign.ogg"], gain: 0.7, pitch: 0 },
  GOLD: { files: ["sfx/handleCoins.ogg", "sfx/handleCoins2.ogg"], gain: 0.55, pitch: 0.06 },

  UI_CLICK: { files: ["sfx/ui_click1.ogg", "sfx/ui_click3.ogg"], gain: 0.3, pitch: 0.04, cooldownMs: 40 },
  UI_OPEN: { files: ["sfx/bookOpen.ogg"], gain: 0.45 },
  UI_CLOSE: { files: ["sfx/bookClose.ogg"], gain: 0.4 },
  UI_INVENTORY: { files: ["sfx/inventory_open.ogg"], gain: 0.5 },
  UI_PAGE: { files: ["sfx/bookFlip1.ogg"], gain: 0.35, pitch: 0.08 },
  UI_CONFIRM: { files: ["sfx/ui_confirm.ogg"], gain: 0.45 },
  UI_CANCEL: { files: ["sfx/ui_cancel.ogg"], gain: 0.4 },
  TELEPORT: { files: ["sfx/teleport.ogg"], gain: 0.65, pitch: 0 },
  RESPAWN: { files: ["sfx/resurrection.ogg"], gain: 0.7, pitch: 0 },
};

const MUSIC: Record<MusicId, { file: string; gain: number }> = {
  title: { file: "music/title.ogg", gain: 0.9 },
  explore: { file: "music/explore.ogg", gain: 0.8 },
  boss_intro: { file: "music/boss_intro.ogg", gain: 0.9 },
  boss: { file: "music/boss.ogg", gain: 0.95 },
  climax: { file: "music/climax.ogg", gain: 1 },
};

const AMBIENCE: Record<AmbienceId, { file: string; gain: number }> = {
  dungeon: { file: "ambience/dungeon.ogg", gain: 0.8 },
  vault: { file: "ambience/vault.ogg", gain: 0.6 },
};

// ---------------------------------------------------------------- biome ambience beds (pure config types)

export type AmbienceFilterType = "lowpass" | "highpass" | "bandpass";
export type NoiseColor = "white" | "pink" | "brown";

export interface AmbienceFilterConfig {
  type: AmbienceFilterType;
  frequency: number;
  q: number;
}

/** Looping OGG layer re-voiced per biome via playback rate + filter. */
export interface AmbienceSampleLayer {
  file: AmbienceId;
  playbackRate: number;
  gain: number;
  filter: AmbienceFilterConfig;
}

/** Procedural filtered-noise bed (wind, crystal wind, swamp, rumble, abyss) with optional sine drone. */
export interface AmbienceNoiseLayer {
  color: NoiseColor;
  gain: number;
  filter: AmbienceFilterConfig;
  /** Slow gain swell frequency (Hz); 0 disables the LFO. */
  lfoHz: number;
  /** Swell depth as a fraction of `gain` (0..1). */
  lfoDepth: number;
  droneHz?: number;
  droneGain?: number;
}

export interface AmbienceBedConfig {
  /** Stable identity; the bed channel only crossfades when this changes. */
  id: string;
  sample: AmbienceSampleLayer | null;
  noise: AmbienceNoiseLayer | null;
}

/**
 * Deterministic noise generator (pure, no AudioContext) used to fill procedural ambience buffers.
 * Output is clamped to [-1, 1].
 */
export function generateNoiseSamples(length: number, color: NoiseColor, seed = 1): Float32Array {
  const out = new Float32Array(Math.max(0, Math.floor(length)));
  let s = (seed >>> 0) || 1;
  const rand = () => {
    s = (Math.imul(s, 1664525) + 1013904223) >>> 0;
    return (s / 4294967296) * 2 - 1;
  };
  let b0 = 0, b1 = 0, b2 = 0, brown = 0;
  for (let i = 0; i < out.length; i++) {
    const white = rand();
    let v: number;
    if (color === "pink") {
      b0 = 0.99765 * b0 + white * 0.099046;
      b1 = 0.963 * b1 + white * 0.2965164;
      b2 = 0.57 * b2 + white * 1.0526913;
      v = (b0 + b1 + b2 + white * 0.1848) * 0.2;
    } else if (color === "brown") {
      brown = (brown + 0.02 * white) / 1.02;
      v = brown * 3.5;
    } else {
      v = white;
    }
    out[i] = Math.max(-1, Math.min(1, v));
  }
  return out;
}

export function resolveCue(key: string): SfxCue | null {
  if (key in SFX_CUES) return SFX_CUES[key];
  return key.startsWith("SFX_") ? { files: [`${key}.wav`], gain: 0.6 } : null;
}

// ---------------------------------------------------------------- settings

let cachedSettings: SoundSettings | null = null;

function clamp01(value: number, fallback: number): number {
  if (!Number.isFinite(value)) return fallback;
  return Math.min(1, Math.max(0, value));
}

function readStorage(key: string): string | null {
  try {
    if (typeof localStorage === "undefined") return null;
    return localStorage.getItem(key);
  } catch {
    return null;
  }
}

function writeStorage(key: string, value: string): void {
  try {
    if (typeof localStorage === "undefined") return;
    localStorage.setItem(key, value);
  } catch {
    // Storage may be unavailable (private mode, quota); settings stay in-memory.
  }
}

function readVolume(key: string, fallback: number): number {
  const raw = readStorage(key);
  return raw === null ? fallback : clamp01(Number(raw), fallback);
}

function ensureSettings(): SoundSettings {
  if (cachedSettings) return cachedSettings;
  cachedSettings = {
    volume: readVolume(VOLUME_STORAGE_KEY, DEFAULT_VOLUME),
    muted: readStorage(MUTED_STORAGE_KEY) === "true",
    music: readVolume(MUSIC_STORAGE_KEY, DEFAULT_MUSIC),
    ambience: readVolume(AMBIENCE_STORAGE_KEY, DEFAULT_AMBIENCE),
  };
  return cachedSettings;
}

export function getSoundSettings(): SoundSettings {
  return { ...ensureSettings() };
}

function patchSettings(next: Partial<SoundSettings>): void {
  cachedSettings = { ...ensureSettings(), ...next };
  applyBusVolumes();
}

export function setSoundVolume(v: number): void {
  const volume = clamp01(v, DEFAULT_VOLUME);
  patchSettings({ volume });
  writeStorage(VOLUME_STORAGE_KEY, String(volume));
}

export function setMusicVolume(v: number): void {
  const music = clamp01(v, DEFAULT_MUSIC);
  patchSettings({ music });
  writeStorage(MUSIC_STORAGE_KEY, String(music));
}

export function setAmbienceVolume(v: number): void {
  const ambience = clamp01(v, DEFAULT_AMBIENCE);
  patchSettings({ ambience });
  writeStorage(AMBIENCE_STORAGE_KEY, String(ambience));
}

export function setSoundMuted(m: boolean): void {
  patchSettings({ muted: m });
  writeStorage(MUTED_STORAGE_KEY, m ? "true" : "false");
}

// ---------------------------------------------------------------- Web Audio graph

interface Graph {
  ctx: AudioContext;
  master: GainNode;
  music: GainNode;
  ambience: GainNode;
  sfx: GainNode;
}

let graph: Graph | null = null;
let voices = 0;
const buffers = new Map<string, Promise<AudioBuffer | null>>();
const lastPlayedAt = new Map<string, number>();

function ensureGraph(): Graph | null {
  if (graph) return graph;
  const Ctor = typeof window !== "undefined"
    ? window.AudioContext ?? (window as unknown as { webkitAudioContext?: typeof AudioContext }).webkitAudioContext
    : undefined;
  if (!Ctor) return null;
  try {
    const ctx = new Ctor();
    const master = ctx.createGain();
    master.connect(ctx.destination);
    const bus = () => {
      const g = ctx.createGain();
      g.connect(master);
      return g;
    };
    graph = { ctx, master, music: bus(), ambience: bus(), sfx: bus() };
    applyBusVolumes();
    return graph;
  } catch {
    return null;
  }
}

function runningGraph(): Graph | null {
  return graph && graph.ctx.state === "running" ? graph : null;
}

function applyBusVolumes(): void {
  if (!graph) return;
  const s = ensureSettings();
  const t = graph.ctx.currentTime;
  graph.master.gain.setTargetAtTime(s.muted ? 0 : 1, t, 0.05);
  graph.sfx.gain.setTargetAtTime(s.volume, t, 0.05);
  graph.music.gain.setTargetAtTime(s.music, t, 0.05);
  graph.ambience.gain.setTargetAtTime(s.ambience, t, 0.05);
}

function loadBuffer(file: string): Promise<AudioBuffer | null> {
  let pending = buffers.get(file);
  if (!pending) {
    const g = ensureGraph();
    pending = g
      ? fetch(AUDIO_ROOT + file)
          .then((r) => (r.ok ? r.arrayBuffer() : Promise.reject(new Error(String(r.status)))))
          .then((data) => g.ctx.decodeAudioData(data))
          .catch(() => null)
      : Promise.resolve(null);
    buffers.set(file, pending);
  }
  return pending;
}

/** Fetches and decodes audio ahead of time with bounded concurrency; `onProgress` receives (loaded, total). */
export async function preloadAudio(
  files: string[] = defaultPreloadList(),
  onProgress?: (loaded: number, total: number) => void,
  concurrency = 3
): Promise<void> {
  let loaded = 0;
  onProgress?.(0, files.length);
  if (files.length === 0) return;

  let nextIdx = 0;
  const workerCount = Math.min(Math.max(1, concurrency), files.length);

  const worker = async (): Promise<void> => {
    while (nextIdx < files.length) {
      const idx = nextIdx++;
      await loadBuffer(files[idx]);
      loaded++;
      onProgress?.(loaded, files.length);
      if (nextIdx < files.length) {
        await new Promise<void>((r) => setTimeout(r, 0));
      }
    }
  };

  await Promise.all(Array.from({ length: workerCount }, () => worker()));
}

/** One-shot cues only: looping tracks are large and fade in on demand anyway. */
export function defaultPreloadList(): string[] {
  return [...new Set(Object.values(SFX_CUES).flatMap((c) => c?.files ?? []))];
}

let unlockBound = false;

/** Browsers keep the AudioContext suspended until a user gesture; resume on the first one. */
export function bindAudioUnlock(): void {
  if (unlockBound || typeof window === "undefined") return;
  unlockBound = true;
  const unlock = () => {
    const g = ensureGraph();
    if (!g) return;
    void g.ctx.resume().then(() => {
      musicChannel.sync();
      ambienceChannel.sync();
      ambienceBedChannel.sync();
    });
  };
  for (const ev of ["pointerdown", "keydown", "touchstart"]) {
    window.addEventListener(ev, unlock, { capture: true, passive: true });
  }
  document.addEventListener("visibilitychange", () => {
    if (!graph) return;
    if (document.hidden) void graph.ctx.suspend();
    else void graph.ctx.resume();
  });
}

// ---------------------------------------------------------------- one-shots

/** `rateScale` multiplies the cue's randomized playback rate (biome footstep re-voicing). */
export function playSfx(key: string, gainScale = 1, rateScale = 1): void {
  const cue = resolveCue(key);
  if (!cue || cue.files.length === 0) return;
  const settings = ensureSettings();
  if (settings.muted || settings.volume <= 0) return;

  const now = Date.now();
  const last = lastPlayedAt.get(key) ?? 0;
  if (now - last < (cue.cooldownMs ?? CUE_COOLDOWN_MS)) return;
  lastPlayedAt.set(key, now);

  const g = runningGraph();
  if (!g) return;
  const file = cue.files[Math.floor(Math.random() * cue.files.length)];
  void loadBuffer(file).then((buffer) => {
    if (!buffer || voices >= MAX_VOICES || g.ctx.state !== "running") return;
    try {
      const src = g.ctx.createBufferSource();
      src.buffer = buffer;
      const spread = cue.pitch ?? 0.04;
      const rate = Number.isFinite(rateScale) && rateScale > 0 ? rateScale : 1;
      src.playbackRate.value = (1 + (Math.random() * 2 - 1) * spread) * rate;
      const gain = g.ctx.createGain();
      gain.gain.value = cue.gain * gainScale;
      src.connect(gain).connect(g.sfx);
      voices++;
      src.onended = () => {
        voices--;
        gain.disconnect();
      };
      src.start();
    } catch {
      // Playback failures must never break gameplay.
    }
  });
}

export function playAudioEventsDelta(prev: string[], next: string[]): void {
  const remaining = new Map<string, number>();
  for (const event of prev) {
    remaining.set(event, (remaining.get(event) ?? 0) + 1);
  }

  for (const event of next) {
    const count = remaining.get(event) ?? 0;
    if (count > 0) {
      remaining.set(event, count - 1);
      continue;
    }
    playSfx(event);
  }
}

// ---------------------------------------------------------------- looping music / ambience

class LoopChannel<Id extends string> {
  private want: Id | null = null;
  private cur: { id: Id; src: AudioBufferSourceNode | null; gain: GainNode | null } | null = null;

  constructor(
    private readonly tracks: Record<Id, { file: string; gain: number }>,
    private readonly bus: (g: Graph) => GainNode
  ) {}

  set(id: Id | null): void {
    if (this.want === id) return;
    this.want = id;
    this.sync();
  }

  sync(): void {
    const g = runningGraph();
    if (!g || this.cur?.id === this.want) return;
    if (this.cur) fadeOut(g, this.cur.src, this.cur.gain);
    this.cur = null;
    if (!this.want) return;
    const track = this.tracks[this.want];
    const entry = { id: this.want, src: null as AudioBufferSourceNode | null, gain: null as GainNode | null };
    this.cur = entry;
    void loadBuffer(track.file).then((buffer) => {
      if (this.cur !== entry || !buffer) return;
      const src = g.ctx.createBufferSource();
      src.buffer = buffer;
      src.loop = true;
      const gain = g.ctx.createGain();
      const t = g.ctx.currentTime;
      gain.gain.setValueAtTime(0, t);
      gain.gain.linearRampToValueAtTime(track.gain, t + CROSSFADE_SECONDS);
      src.connect(gain).connect(this.bus(g));
      src.start();
      entry.src = src;
      entry.gain = gain;
    });
  }
}

function fadeOut(g: Graph, src: AudioBufferSourceNode | null, gain: GainNode | null): void {
  if (!src || !gain) return;
  const t = g.ctx.currentTime;
  gain.gain.cancelScheduledValues(t);
  gain.gain.setValueAtTime(gain.gain.value, t);
  gain.gain.linearRampToValueAtTime(0, t + CROSSFADE_SECONDS);
  src.stop(t + CROSSFADE_SECONDS + 0.05);
  src.onended = () => gain.disconnect();
}

const musicChannel = new LoopChannel<MusicId>(MUSIC, (g) => g.music);
const ambienceChannel = new LoopChannel<AmbienceId>(AMBIENCE, (g) => g.ambience);

export function playMusic(id: MusicId | null): void {
  musicChannel.set(id);
}

export function playAmbience(id: AmbienceId | null): void {
  ambienceChannel.set(id);
}

// ---------------------------------------------------------------- biome ambience bed channel

const NOISE_BUFFER_SECONDS = 4;
const noiseBuffers = new Map<NoiseColor, AudioBuffer>();

function noiseBuffer(g: Graph, color: NoiseColor): AudioBuffer {
  let buf = noiseBuffers.get(color);
  if (!buf) {
    const length = Math.floor(g.ctx.sampleRate * NOISE_BUFFER_SECONDS);
    buf = g.ctx.createBuffer(1, length, g.ctx.sampleRate);
    buf.getChannelData(0).set(generateNoiseSamples(length, color, color.length * 7919));
    noiseBuffers.set(color, buf);
  }
  return buf;
}

function makeFilter(g: Graph, cfg: AmbienceFilterConfig): BiquadFilterNode {
  const f = g.ctx.createBiquadFilter();
  f.type = cfg.type;
  f.frequency.value = cfg.frequency;
  f.Q.value = cfg.q;
  return f;
}

class AmbienceBedChannel {
  private want: AmbienceBedConfig | null = null;
  private curId: string | null = null;
  private stopCurrent: ((g: Graph) => void) | null = null;
  private token = 0;

  set(cfg: AmbienceBedConfig | null): void {
    if ((this.want?.id ?? null) === (cfg?.id ?? null)) return;
    this.want = cfg;
    this.sync();
  }

  sync(): void {
    const g = runningGraph();
    const wantId = this.want?.id ?? null;
    if (!g || this.curId === wantId) return;
    this.stopCurrent?.(g);
    this.stopCurrent = null;
    this.curId = wantId;
    // Bump on every transition so a late-decoding sample from a stopped bed never starts.
    const token = ++this.token;
    const cfg = this.want;
    if (!cfg) return;
    try {
      const out = g.ctx.createGain();
      const t = g.ctx.currentTime;
      out.gain.setValueAtTime(0, t);
      out.gain.linearRampToValueAtTime(1, t + CROSSFADE_SECONDS);
      out.connect(g.ambience);
      const sources: AudioScheduledSourceNode[] = [];

      if (cfg.noise) {
        const n = cfg.noise;
        const src = g.ctx.createBufferSource();
        src.buffer = noiseBuffer(g, n.color);
        src.loop = true;
        const gain = g.ctx.createGain();
        gain.gain.value = n.gain;
        src.connect(makeFilter(g, n.filter)).connect(gain).connect(out);
        sources.push(src);
        if (n.lfoHz > 0 && n.lfoDepth > 0) {
          const lfo = g.ctx.createOscillator();
          lfo.frequency.value = n.lfoHz;
          const depth = g.ctx.createGain();
          depth.gain.value = n.gain * Math.min(1, n.lfoDepth);
          lfo.connect(depth).connect(gain.gain);
          sources.push(lfo);
        }
        if (n.droneHz && n.droneGain) {
          const drone = g.ctx.createOscillator();
          drone.type = "sine";
          drone.frequency.value = n.droneHz;
          const dg = g.ctx.createGain();
          dg.gain.value = n.droneGain;
          drone.connect(dg).connect(out);
          sources.push(drone);
        }
        for (const s of sources) s.start();
      }

      if (cfg.sample) {
        const layer = cfg.sample;
        void loadBuffer(AMBIENCE[layer.file].file).then((buffer) => {
          if (this.token !== token || !buffer) return;
          try {
            const src = g.ctx.createBufferSource();
            src.buffer = buffer;
            src.loop = true;
            src.playbackRate.value = layer.playbackRate;
            const gain = g.ctx.createGain();
            gain.gain.value = layer.gain;
            src.connect(makeFilter(g, layer.filter)).connect(gain).connect(out);
            src.start();
            sources.push(src);
          } catch {
            // Ambience must never break gameplay.
          }
        });
      }

      this.stopCurrent = (graphNow) => {
        const now = graphNow.ctx.currentTime;
        try {
          out.gain.cancelScheduledValues(now);
          out.gain.setValueAtTime(out.gain.value, now);
          out.gain.linearRampToValueAtTime(0, now + CROSSFADE_SECONDS);
          for (const s of sources) s.stop(now + CROSSFADE_SECONDS + 0.05);
          if (sources[0]) sources[0].onended = () => out.disconnect();
          else out.disconnect();
        } catch {
          // ignore teardown failures
        }
      };
    } catch {
      this.stopCurrent = null;
    }
  }
}

const ambienceBedChannel = new AmbienceBedChannel();

/** Biome-aware ambience: re-voiced OGG layer and/or procedural noise bed. Replaces the plain loop channel. */
export function playAmbienceBed(cfg: AmbienceBedConfig | null): void {
  ambienceChannel.set(null);
  ambienceBedChannel.set(cfg);
}

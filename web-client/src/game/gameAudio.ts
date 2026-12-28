import type { MapTerrainSnapshot, WorldTickSnapshot } from "../api/types";
import { selectVisibleBoss } from "./bossProximity";
import { ALL_BIOME_PROFILES, resolveBiomeProfile, type BiomeProfileKey } from "./render/biomeVisuals";
import {
  playAmbienceBed,
  playMusic,
  playSfx,
  resolveCue,
  type AmbienceBedConfig,
  type MusicId,
} from "./soundEngine";

export type FootstepFamily = "grass" | "stone" | "wood";

export interface BiomeFootstepConfig {
  family: FootstepFamily;
  /** Cue key in `SFX_CUES`. */
  cue: string;
  /** Playback-rate multiplier applied on top of the cue's random pitch spread. */
  rate: number;
  /** Absolute cue gain (converted to a gain scale against the base cue gain). */
  gain: number;
}

export interface BiomeAudioProfile {
  biome: BiomeProfileKey;
  footstep: BiomeFootstepConfig;
  ambience: AmbienceBedConfig;
}

const STEP_CUE: Record<FootstepFamily, string> = {
  grass: "STEP_GRASS",
  stone: "STEP_STONE",
  wood: "STEP_WOOD",
};

const step = (family: FootstepFamily, rate: number, gain: number): BiomeFootstepConfig => ({
  family,
  cue: STEP_CUE[family],
  rate,
  gain,
});

/**
 * Ten distinct biome voicings. Dedicated OGG beds only exist for `dungeon` / `vault`, so open-air biomes
 * (wind, frost crystal wind, swamp fen, caldera rumble, abyssal chasm) layer a procedural filtered-noise bed.
 */
export const BIOME_AUDIO_PROFILES: Record<BiomeProfileKey, BiomeAudioProfile> = {
  fields: {
    biome: "fields",
    footstep: step("grass", 1, 0.2),
    ambience: {
      id: "fields",
      sample: null,
      noise: { color: "pink", gain: 0.32, filter: { type: "lowpass", frequency: 900, q: 0.7 }, lfoHz: 0.08, lfoDepth: 0.45 },
    },
  },
  glass_march: {
    biome: "glass_march",
    footstep: step("stone", 1.18, 0.18),
    ambience: {
      id: "glass_march",
      sample: { file: "vault", playbackRate: 1.15, gain: 0.35, filter: { type: "highpass", frequency: 700, q: 0.6 } },
      noise: { color: "white", gain: 0.12, filter: { type: "bandpass", frequency: 2400, q: 1.2 }, lfoHz: 0.11, lfoDepth: 0.5 },
    },
  },
  frost: {
    biome: "frost",
    footstep: step("grass", 1.25, 0.17),
    ambience: {
      id: "frost",
      sample: null,
      noise: { color: "white", gain: 0.2, filter: { type: "highpass", frequency: 3200, q: 0.9 }, lfoHz: 0.15, lfoDepth: 0.6 },
    },
  },
  fen: {
    biome: "fen",
    footstep: step("grass", 0.82, 0.22),
    ambience: {
      id: "fen",
      sample: null,
      noise: {
        color: "brown",
        gain: 0.4,
        filter: { type: "lowpass", frequency: 520, q: 1.4 },
        lfoHz: 0.05,
        lfoDepth: 0.35,
        droneHz: 55,
        droneGain: 0.04,
      },
    },
  },
  chasm: {
    biome: "chasm",
    footstep: step("stone", 0.78, 0.2),
    ambience: {
      id: "chasm",
      sample: { file: "dungeon", playbackRate: 0.7, gain: 0.45, filter: { type: "lowpass", frequency: 800, q: 0.8 } },
      noise: {
        color: "brown",
        gain: 0.42,
        filter: { type: "lowpass", frequency: 260, q: 1 },
        lfoHz: 0.03,
        lfoDepth: 0.4,
        droneHz: 41,
        droneGain: 0.06,
      },
    },
  },
  keep: {
    biome: "keep",
    footstep: step("stone", 1, 0.2),
    ambience: {
      id: "keep",
      sample: { file: "dungeon", playbackRate: 1, gain: 0.8, filter: { type: "lowpass", frequency: 6000, q: 0.7 } },
      noise: null,
    },
  },
  caldera: {
    biome: "caldera",
    footstep: step("stone", 0.9, 0.22),
    ambience: {
      id: "caldera",
      sample: { file: "dungeon", playbackRate: 0.85, gain: 0.55, filter: { type: "lowpass", frequency: 1400, q: 0.8 } },
      noise: {
        color: "brown",
        gain: 0.38,
        filter: { type: "lowpass", frequency: 180, q: 1.2 },
        lfoHz: 0.07,
        lfoDepth: 0.5,
        droneHz: 36,
        droneGain: 0.05,
      },
    },
  },
  crypt: {
    biome: "crypt",
    footstep: step("stone", 0.95, 0.19),
    ambience: {
      id: "crypt",
      sample: { file: "dungeon", playbackRate: 0.92, gain: 0.75, filter: { type: "lowpass", frequency: 3200, q: 0.9 } },
      noise: null,
    },
  },
  spear_pass: {
    biome: "spear_pass",
    footstep: step("stone", 1.08, 0.21),
    ambience: {
      id: "spear_pass",
      sample: null,
      noise: { color: "pink", gain: 0.34, filter: { type: "bandpass", frequency: 1200, q: 0.8 }, lfoHz: 0.12, lfoDepth: 0.55 },
    },
  },
  hub: {
    biome: "hub",
    footstep: step("wood", 1, 0.2),
    ambience: {
      id: "hub",
      sample: { file: "vault", playbackRate: 1, gain: 0.6, filter: { type: "lowpass", frequency: 8000, q: 0.7 } },
      noise: null,
    },
  },
};

/**
 * Pure lookup: resolves the audio profile for a biome key / tileset, optionally refined by area id
 * (same precedence as the visual biome resolver). Unknown input falls back to `fields`.
 */
export function resolveBiomeAudioProfile(biomeOrTileset?: string, areaId?: string): BiomeAudioProfile {
  return BIOME_AUDIO_PROFILES[resolveBiomeProfile(areaId, biomeOrTileset)];
}

export function listBiomeAudioProfiles(): BiomeAudioProfile[] {
  return ALL_BIOME_PROFILES.map((key) => BIOME_AUDIO_PROFILES[key]);
}

/** Seconds the boss-intro sting plays before the looping fight track takes over. */
const BOSS_INTRO_SECONDS = 7;

interface DirectorState {
  areaSeed: number | null;
  tileset: string;
  biome: BiomeProfileKey;
  alive: boolean;
  health: number;
  goldCount: number;
  bossId: string | null;
  bossEngagedFor: number;
  inWorldSeconds: number;
}

const state: DirectorState = {
  areaSeed: null,
  tileset: "fields",
  biome: "fields",
  alive: true,
  health: 0,
  goldCount: 0,
  bossId: null,
  bossEngagedFor: 0,
  inWorldSeconds: 0,
};

function isGold(category: string | undefined, baseItemId: string): boolean {
  return category === "Currency" || /gold|coin/i.test(baseItemId);
}

let musicOverride: MusicId | null = null;

/** Cutscenes pin a track; `null` hands control back to the area/boss logic. */
export function setMusicOverride(id: MusicId | null): void {
  musicOverride = id;
  if (id) playMusic(id);
}

/** Per-frame audio director: picks music/ambience and fires state-change cues (portal, death, respawn, hurt). */
export function updateGameAudio(terrain: MapTerrainSnapshot, tick: WorldTickSnapshot, dt: number): void {
  const tileset = terrain.tileset || "fields";
  state.tileset = tileset;
  const profile = resolveBiomeAudioProfile(tileset, terrain.areaId);
  state.biome = profile.biome;

  state.inWorldSeconds += dt;
  if (state.areaSeed !== terrain.areaSeed) {
    if (state.areaSeed !== null && state.inWorldSeconds > 2) playSfx("TELEPORT");
    state.areaSeed = terrain.areaSeed;
    state.bossId = null;
    state.bossEngagedFor = 0;
  }

  const p = tick.player;
  if (state.alive && !p.isAlive) playSfx("PLAYER_DIE");
  else if (!state.alive && p.isAlive) playSfx("RESPAWN");
  else if (p.isAlive && p.health < state.health - Math.max(1, p.maxHealth * 0.01)) playSfx("PLAYER_HURT");
  state.alive = p.isAlive;
  state.health = p.health;

  const gold = tick.groundLoot.reduce((n, g) => n + (isGold(g.category, g.baseItemId) ? 1 : 0), 0);
  if (gold < state.goldCount) playSfx("GOLD");
  state.goldCount = gold;

  const boss = selectVisibleBoss(tick.monsters, p.position, state.bossId);
  const engaged = !!boss;
  if (engaged && boss) {
    if (state.bossId !== boss.id) {
      state.bossId = boss.id;
      state.bossEngagedFor = 0;
    }
    state.bossEngagedFor += dt;
  } else {
    state.bossId = null;
    state.bossEngagedFor = 0;
  }

  let music: MusicId;
  if (musicOverride) {
    music = musicOverride;
  } else if (engaged && boss) {
    const lastPhase = (boss.bossMaxPhases ?? 0) > 1 && boss.bossPhase >= (boss.bossMaxPhases ?? 0);
    music = boss.bossIsEnraged || lastPhase ? "climax" : state.bossEngagedFor < BOSS_INTRO_SECONDS ? "boss_intro" : "boss";
  } else {
    music = tileset === "hub" ? "title" : "explore";
  }
  playMusic(music);
  playAmbienceBed(profile.ambience);
}

export function playFootstep(heavy = false): void {
  if (heavy) {
    playSfx("BOSS_STEP");
    return;
  }
  const { cue, rate, gain } = BIOME_AUDIO_PROFILES[state.biome].footstep;
  const baseGain = resolveCue(cue)?.gain ?? gain;
  playSfx(cue, baseGain > 0 ? gain / baseGain : 1, rate);
}

export function playImpact(damageType: string, crit: boolean): void {
  if (crit) playSfx("IMPACT_CRIT");
  else if (damageType === "Cold") playSfx("IMPACT_COLD");
  else if (damageType === "Lightning") playSfx("IMPACT_SHOCK");
  else if (damageType === "Physical") playSfx("IMPACT");
  else playSfx("IMPACT_MAGIC");
}

/** Leaving the world (roster, login): drop the area loops back to the title theme. */
export function enterMenuAudio(): void {
  state.areaSeed = null;
  state.inWorldSeconds = 0;
  playMusic("title");
  playAmbienceBed(null);
}

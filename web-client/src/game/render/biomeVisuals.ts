import { BIOME_ATMOSPHERE_TOKENS, getCanvasTheme, type BiomeAtmosphereTokens } from "./themeTokens";

export type BiomeProfileKey =
  | "fields"
  | "glass_march"
  | "frost"
  | "fen"
  | "chasm"
  | "keep"
  | "caldera"
  | "crypt"
  | "spear_pass"
  | "hub";

export type DecorFamily = "pebble" | "crack" | "tuft" | "bone" | "frost" | "moss";

export interface BiomeVisualProfile {
  key: BiomeProfileKey;
  sunDx: number;
  sunDy: number;
  shadowLengthMult: number;
  voidMistDensity: number;
  voidMistRadiusTiles: number;
  wispSpeed: number;
  wispOpacity: number;
  primaryDecor: DecorFamily;
  secondaryDecor: DecorFamily;
  tertiaryDecor: DecorFamily;
  ambientKind: "ash" | "sand" | "frost" | "fog" | "storm" | "chasm" | "hub";
  tokens: BiomeAtmosphereTokens;
}

export const ALL_BIOME_PROFILES: readonly BiomeProfileKey[] = [
  "fields",
  "glass_march",
  "frost",
  "fen",
  "chasm",
  "keep",
  "caldera",
  "crypt",
  "spear_pass",
  "hub",
];

export const BIOME_VISUAL_PROFILES: Record<BiomeProfileKey, BiomeVisualProfile> = {
  fields: {
    key: "fields",
    sunDx: 0.78,
    sunDy: 0.34,
    shadowLengthMult: 1.05,
    voidMistDensity: 0.75,
    voidMistRadiusTiles: 2.8,
    wispSpeed: 0.055,
    wispOpacity: 0.18,
    primaryDecor: "crack",
    secondaryDecor: "pebble",
    tertiaryDecor: "tuft",
    ambientKind: "ash",
    tokens: BIOME_ATMOSPHERE_TOKENS.fields,
  },
  glass_march: {
    key: "glass_march",
    sunDx: 0.92,
    sunDy: 0.30,
    shadowLengthMult: 1.25,
    voidMistDensity: 0.70,
    voidMistRadiusTiles: 3.1,
    wispSpeed: 0.085,
    wispOpacity: 0.24,
    primaryDecor: "pebble",
    secondaryDecor: "bone",
    tertiaryDecor: "crack",
    ambientKind: "sand",
    tokens: BIOME_ATMOSPHERE_TOKENS.glass_march,
  },
  frost: {
    key: "frost",
    sunDx: -0.72,
    sunDy: 0.42,
    shadowLengthMult: 1.12,
    voidMistDensity: 0.85,
    voidMistRadiusTiles: 3.4,
    wispSpeed: 0.095,
    wispOpacity: 0.26,
    primaryDecor: "frost",
    secondaryDecor: "pebble",
    tertiaryDecor: "crack",
    ambientKind: "frost",
    tokens: BIOME_ATMOSPHERE_TOKENS.frost,
  },
  fen: {
    key: "fen",
    sunDx: 0.56,
    sunDy: 0.46,
    shadowLengthMult: 0.92,
    voidMistDensity: 0.92,
    voidMistRadiusTiles: 3.5,
    wispSpeed: 0.032,
    wispOpacity: 0.22,
    primaryDecor: "moss",
    secondaryDecor: "tuft",
    tertiaryDecor: "pebble",
    ambientKind: "fog",
    tokens: BIOME_ATMOSPHERE_TOKENS.fen,
  },
  chasm: {
    key: "chasm",
    sunDx: -0.82,
    sunDy: 0.36,
    shadowLengthMult: 1.18,
    voidMistDensity: 1.0,
    voidMistRadiusTiles: 3.8,
    wispSpeed: 0.048,
    wispOpacity: 0.24,
    primaryDecor: "crack",
    secondaryDecor: "bone",
    tertiaryDecor: "pebble",
    ambientKind: "chasm",
    tokens: BIOME_ATMOSPHERE_TOKENS.chasm,
  },
  keep: {
    key: "keep",
    sunDx: 0.68,
    sunDy: 0.44,
    shadowLengthMult: 1.08,
    voidMistDensity: 0.72,
    voidMistRadiusTiles: 2.8,
    wispSpeed: 0.06,
    wispOpacity: 0.16,
    primaryDecor: "pebble",
    secondaryDecor: "crack",
    tertiaryDecor: "bone",
    ambientKind: "storm",
    tokens: BIOME_ATMOSPHERE_TOKENS.keep,
  },
  caldera: {
    key: "caldera",
    sunDx: 0.86,
    sunDy: 0.28,
    shadowLengthMult: 1.16,
    voidMistDensity: 0.86,
    voidMistRadiusTiles: 3.2,
    wispSpeed: 0.068,
    wispOpacity: 0.22,
    primaryDecor: "crack",
    secondaryDecor: "pebble",
    tertiaryDecor: "bone",
    ambientKind: "ash",
    tokens: BIOME_ATMOSPHERE_TOKENS.caldera,
  },
  crypt: {
    key: "crypt",
    sunDx: -0.64,
    sunDy: 0.40,
    shadowLengthMult: 1.04,
    voidMistDensity: 0.90,
    voidMistRadiusTiles: 3.2,
    wispSpeed: 0.028,
    wispOpacity: 0.19,
    primaryDecor: "bone",
    secondaryDecor: "moss",
    tertiaryDecor: "crack",
    ambientKind: "fog",
    tokens: BIOME_ATMOSPHERE_TOKENS.crypt,
  },
  spear_pass: {
    key: "spear_pass",
    sunDx: 0.74,
    sunDy: 0.36,
    shadowLengthMult: 1.14,
    voidMistDensity: 0.78,
    voidMistRadiusTiles: 3.0,
    wispSpeed: 0.072,
    wispOpacity: 0.20,
    primaryDecor: "pebble",
    secondaryDecor: "tuft",
    tertiaryDecor: "bone",
    ambientKind: "storm",
    tokens: BIOME_ATMOSPHERE_TOKENS.spear_pass,
  },
  hub: {
    key: "hub",
    sunDx: 0.62,
    sunDy: 0.38,
    shadowLengthMult: 0.95,
    voidMistDensity: 0.60,
    voidMistRadiusTiles: 2.6,
    wispSpeed: 0.036,
    wispOpacity: 0.15,
    primaryDecor: "pebble",
    secondaryDecor: "moss",
    tertiaryDecor: "tuft",
    ambientKind: "hub",
    tokens: BIOME_ATMOSPHERE_TOKENS.hub,
  },
};

export function resolveBiomeProfile(areaId?: string, tileset?: string): BiomeProfileKey {
  switch (areaId) {
    case "AR10":
      return "frost";
    case "AR12":
      return "fen";
    case "AR13":
      return "chasm";
    case "AR05":
    case "AR14":
      return "glass_march";
    case "AR08":
    case "AR11":
      return "spear_pass";
    case "AR04":
    case "AR15":
    case "AR16":
      return "hub";
    case "AR06":
      return "caldera";
    case "AR02":
    case "AR07":
      return "crypt";
    case "AR03":
      return "keep";
    default:
      break;
  }

  switch (tileset) {
    case "frost":
      return "frost";
    case "fen":
      return "fen";
    case "chasm":
      return "chasm";
    case "glass_march":
      return "glass_march";
    case "spear_pass":
      return "spear_pass";
    case "crypt":
      return "crypt";
    case "keep":
      return "keep";
    case "caldera":
      return "caldera";
    case "hub":
      return "hub";
    default:
      return "fields";
  }
}

/**
 * Draws a tight contact AO ellipse plus a skewed directional cast shadow aligned to the biome's sun vector.
 * Uses only beginPath/ellipse/fill for minimal mock Canvas compatibility.
 */
export function drawDirectionalShadow(
  ctx: CanvasRenderingContext2D,
  footX: number,
  footY: number,
  baseRx: number,
  baseRy: number,
  heightPx: number,
  biome: BiomeProfileKey,
  zoom: number,
  alpha = 1
): void {
  const theme = getCanvasTheme();
  const profile = BIOME_VISUAL_PROFILES[biome] ?? BIOME_VISUAL_PROFILES.fields;
  const castLen = Math.max(0, heightPx) * profile.shadowLengthMult * 0.52;
  const offsetX = profile.sunDx * castLen * 0.58;
  const offsetY = profile.sunDy * castLen * 0.42;
  const castRx = baseRx * (0.95 + Math.min(0.9, castLen / Math.max(12, baseRx * 2.2)));
  const castRy = Math.max(baseRy * 0.88, baseRy * (0.9 + Math.min(0.45, Math.abs(offsetY) / Math.max(8, baseRy * 2.4))));
  const tilt = Math.atan2(profile.sunDy, profile.sunDx) * 0.35;

  if (typeof document !== "undefined" && typeof ctx.drawImage === "function") {
    const sprite = getShadowBlobCanvas();
    if (sprite) {
      ctx.save();
      ctx.globalAlpha = alpha * 0.22;
      ctx.drawImage(sprite, footX + offsetX - castRx, footY + offsetY - 1.5 * zoom - castRy, castRx * 2, castRy * 2);
      ctx.globalAlpha = alpha * 0.34;
      ctx.drawImage(sprite, footX - baseRx * 0.82, footY - 1.2 * zoom - baseRy * 0.72, baseRx * 1.64, baseRy * 1.44);
      ctx.restore();
      return;
    }
  }

  ctx.save();
  ctx.fillStyle = theme.shadowInk;

  // Elongated directional cast shadow
  ctx.globalAlpha = alpha * 0.22;
  ctx.beginPath();
  ctx.ellipse(footX + offsetX, footY + offsetY - 1.5 * zoom, castRx, castRy, tilt, 0, Math.PI * 2);
  ctx.fill();

  // Tight grounded contact ambient occlusion under base
  ctx.globalAlpha = alpha * 0.34;
  ctx.beginPath();
  ctx.ellipse(footX, footY - 1.2 * zoom, baseRx * 0.82, baseRy * 0.72, 0, 0, Math.PI * 2);
  ctx.fill();
  ctx.restore();
}

let shadowBlobCanvas: HTMLCanvasElement | null = null;
function getShadowBlobCanvas(): HTMLCanvasElement | null {
  if (shadowBlobCanvas) return shadowBlobCanvas;
  if (typeof document === "undefined") return null;
  const canvas = document.createElement("canvas");
  canvas.width = 64;
  canvas.height = 64;
  const ctx = canvas.getContext("2d");
  if (!ctx || typeof ctx.createRadialGradient !== "function") return null;
  const gradient = ctx.createRadialGradient(32, 32, 3, 32, 32, 32);
  gradient.addColorStop(0, "rgba(0,0,0,0.72)");
  gradient.addColorStop(0.52, "rgba(0,0,0,0.34)");
  gradient.addColorStop(1, "rgba(0,0,0,0)");
  ctx.fillStyle = gradient;
  ctx.fillRect(0, 0, 64, 64);
  shadowBlobCanvas = canvas;
  return canvas;
}

const skirtBlobCache = new Map<string, HTMLCanvasElement>();
function getSkirtBlobCanvas(tint: string): HTMLCanvasElement | null {
  const hit = skirtBlobCache.get(tint);
  if (hit) return hit;
  if (typeof document === "undefined") return null;
  const canvas = document.createElement("canvas");
  canvas.width = 64;
  canvas.height = 64;
  const g = canvas.getContext("2d");
  if (!g || typeof g.createRadialGradient !== "function") return null;
  const grad = g.createRadialGradient(32, 32, 4, 32, 32, 32);
  grad.addColorStop(0, tint);
  grad.addColorStop(1, "rgba(0,0,0,0)");
  g.fillStyle = grad;
  g.fillRect(0, 0, 64, 64);
  skirtBlobCache.set(tint, canvas);
  return canvas;
}

/**
 * Draws a soft feathered ground-blend skirt under large props and landmarks so bases settle into the terrain.
 */
export function drawGroundSkirt(
  ctx: CanvasRenderingContext2D,
  footX: number,
  footY: number,
  rx: number,
  ry: number,
  biome: BiomeProfileKey,
  alpha = 1
): void {
  const profile = BIOME_VISUAL_PROFILES[biome] ?? BIOME_VISUAL_PROFILES.fields;
  if (typeof document !== "undefined" && typeof ctx.drawImage === "function") {
    const sprite = getSkirtBlobCanvas(profile.tokens.skirtTint);
    if (sprite) {
      ctx.save();
      ctx.globalAlpha = alpha;
      ctx.drawImage(sprite, footX - rx, footY - ry, rx * 2, ry * 2);
      ctx.restore();
      return;
    }
  }
  if (typeof ctx.createRadialGradient !== "function") return;
  const maxR = Math.max(1, rx);
  ctx.save();
  ctx.globalAlpha = alpha;
  ctx.translate(footX, footY);
  ctx.scale(1, Math.max(0.25, ry / maxR));
  const g = ctx.createRadialGradient(0, 0, maxR * 0.12, 0, 0, maxR);
  g.addColorStop(0, profile.tokens.skirtTint);
  g.addColorStop(1, "rgba(0,0,0,0)");
  ctx.fillStyle = g;
  ctx.beginPath();
  ctx.arc(0, 0, maxR, 0, Math.PI * 2);
  ctx.fill();
  ctx.restore();
}

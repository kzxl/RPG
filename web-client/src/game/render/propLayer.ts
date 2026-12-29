import type { MapBreakableDto, MapPropDto, MapTerrainSnapshot, Vec2Dto } from "../../api/types";
import { getPropImage } from "../assetLoader";
import type { GameSettings } from "../gameSettings";
import { drawDirectionalShadow, drawGroundSkirt, resolveBiomeProfile, type BiomeProfileKey } from "./biomeVisuals";
import { getCanvasTheme } from "./themeTokens";

const propGlowCache = new Map<string, HTMLCanvasElement>();
function getPropGlowCanvas(color: string): HTMLCanvasElement | null {
  const hit = propGlowCache.get(color);
  if (hit) return hit;
  if (typeof document === "undefined") return null;
  const c = document.createElement("canvas");
  c.width = 64;
  c.height = 64;
  const g = c.getContext("2d");
  if (!g || typeof g.createRadialGradient !== "function") return null;
  const grad = g.createRadialGradient(32, 32, 0, 32, 32, 32);
  grad.addColorStop(0, color);
  grad.addColorStop(0.45, color);
  grad.addColorStop(1, "rgba(0,0,0,0)");
  g.fillStyle = grad;
  g.fillRect(0, 0, 64, 64);
  propGlowCache.set(color, c);
  return c;
}

export interface FlamePropSpec {
  /** Normalized flame anchor X offset from sprite center (in units of prop draw size). */
  readonly offsetX: number;
  /** Flame height above foot `sp.y` (in units of prop draw size). */
  readonly heightAboveFoot: number;
  /** Base glow radius (in units of prop draw size). */
  readonly radius: number;
  readonly coreColor: string;
  readonly haloColor: string;
  readonly flickerSpeed: number;
}

/** Braziers and sanctuary lantern live flame anchors & colors (measured from imported P1 sprites). */
export const FLAME_PROP_SPECS: Readonly<Record<string, FlamePropSpec>> = {
  PROP_EMBER_BRAZIER: {
    offsetX: 0.0,
    heightAboveFoot: 0.49,
    radius: 0.23,
    coreColor: "#fff0b8",
    haloColor: "#ff8c2e",
    flickerSpeed: 8.5,
  },
  PROP_IRON_BRAZIER: {
    offsetX: -0.01,
    heightAboveFoot: 0.50,
    radius: 0.22,
    coreColor: "#d6fff6",
    haloColor: "#38d6b8",
    flickerSpeed: 8.1,
  },
  PROP_FROST_BRAZIER: {
    offsetX: 0.0,
    heightAboveFoot: 0.47,
    radius: 0.22,
    coreColor: "#e6f8ff",
    haloColor: "#6cc8ff",
    flickerSpeed: 7.4,
  },
  PROP_SANCTUARY_LANTERN: {
    offsetX: -0.10,
    heightAboveFoot: 0.36,
    radius: 0.19,
    coreColor: "#fff2c6",
    haloColor: "#f0a944",
    flickerSpeed: 6.2,
  },
};

const LUMINOUS_PROPS = new Set([
  "PROP_EMBER_BRAZIER",
  "PROP_IRON_BRAZIER",
  "PROP_SANCTUARY_LANTERN",
  "PROP_WARD_PYLON",
  "PROP_CRATER_SHARD",
  "PROP_OBSIDIAN_SPIRE",
  "PROP_FROST_BRAZIER", "PROP_ACID_VENT", "PROP_CHASM_CRYSTAL", "PROP_DEEP_OBELISK", "PROP_ICE_SPIRE", "PROP_FROZEN_SHARD",
]);

function drawFallback(ctx: CanvasRenderingContext2D, prop: MapPropDto, x: number, footY: number, size: number): void {
  const theme = getCanvasTheme();
  const type = prop.propType.toLowerCase();
  ctx.save();
  ctx.lineWidth = Math.max(1, size * 0.035);
  ctx.strokeStyle = theme.borderSubtle;
  ctx.fillStyle = theme.bgSurface;
  ctx.beginPath();
  if (type.includes("boulder") || type.includes("rock")) {
    ctx.ellipse(x, footY - size * 0.24, size * 0.34, size * 0.24, 0, Math.PI, Math.PI * 2);
    ctx.lineTo(x + size * 0.3, footY - size * 0.14);
    ctx.lineTo(x + size * 0.16, footY);
    ctx.lineTo(x - size * 0.25, footY);
    ctx.closePath();
    ctx.fill();
    ctx.stroke();
  } else if (type.includes("brazier") || type.includes("lantern") || type.includes("pylon")) {
    ctx.moveTo(x - size * 0.22, footY - size * 0.16);
    ctx.lineTo(x - size * 0.13, footY - size * 0.62);
    ctx.lineTo(x + size * 0.13, footY - size * 0.62);
    ctx.lineTo(x + size * 0.22, footY - size * 0.16);
    ctx.closePath();
    ctx.fill();
    ctx.stroke();
    ctx.fillStyle = /FROST|ICE/.test(prop.propType) ? theme.frostGlow : /ACID/.test(prop.propType) ? theme.acidGlow : /CHASM|OBSIDIAN/.test(prop.propType) ? theme.chasmGlow : theme.flameCrystal;
    ctx.beginPath();
    ctx.arc(x, footY - size * 0.7, size * 0.11, 0, Math.PI * 2);
    ctx.fill();
  } else {
    ctx.moveTo(x - size * 0.25, footY);
    ctx.lineTo(x - size * 0.2, footY - size * 0.62);
    ctx.lineTo(x, footY - size * 0.82);
    ctx.lineTo(x + size * 0.2, footY - size * 0.62);
    ctx.lineTo(x + size * 0.25, footY);
    ctx.closePath();
    ctx.fill();
    ctx.stroke();
  }
  ctx.restore();
}

/** Draws a small live flickering flame glow (cached sprite, animated scale/alpha) at the flame's real height. */
function drawFlameFlicker(
  ctx: CanvasRenderingContext2D,
  spec: FlamePropSpec,
  prop: MapPropDto,
  sp: Vec2Dto,
  size: number,
  elapsed: number,
  alpha: number
): void {
  const seed = prop.position.x * 1.91 + prop.position.y * 3.17;
  const s1 = Math.sin(elapsed * spec.flickerSpeed + seed);
  const s2 = Math.sin(elapsed * (spec.flickerSpeed * 1.67) + seed * 1.9);
  const scaleX = 1 + s1 * 0.08 + s2 * 0.05;
  const scaleY = 1 + s1 * 0.12 - s2 * 0.06;
  const flickAlpha = 0.82 + s1 * 0.12 + s2 * 0.08;
  const fx = sp.x + spec.offsetX * size + s2 * size * 0.008;
  const fy = sp.y - spec.heightAboveFoot * size - Math.max(0, s1) * size * 0.012;
  const rx = size * spec.radius * scaleX;
  const ry = size * spec.radius * 1.18 * scaleY;

  const halo = typeof ctx.drawImage === "function" ? getPropGlowCanvas(spec.haloColor) : null;
  const core = typeof ctx.drawImage === "function" ? getPropGlowCanvas(spec.coreColor) : null;
  if (!halo || !core) return;
  ctx.save();
  ctx.globalCompositeOperation = "lighter";
  ctx.globalAlpha = Math.min(1, alpha * 0.42 * flickAlpha);
  ctx.drawImage(halo, fx - rx, fy - ry, rx * 2, ry * 2);
  const crx = rx * 0.52;
  const cry = ry * 0.58;
  ctx.globalAlpha = Math.min(1, alpha * 0.56 * flickAlpha);
  ctx.drawImage(core, fx - crx, fy - cry, crx * 2, cry * 2);
  ctx.restore();
}

export function drawSingleProp(
  ctx: CanvasRenderingContext2D,
  prop: MapPropDto,
  sp: Vec2Dto,
  elapsed: number,
  settings: GameSettings,
  zoom: number,
  alpha = 1,
  biomeProfile: BiomeProfileKey = "fields"
): void {
  const theme = getCanvasTheme();
  const size = 56 * prop.scale * zoom;
  const flameSpec = FLAME_PROP_SPECS[prop.propType];
  ctx.save();
  ctx.globalAlpha = alpha;
  if (prop.scale >= 0.85) {
    drawGroundSkirt(ctx, sp.x, sp.y - size * 0.03, size * 0.56, size * 0.23, biomeProfile, alpha * 0.72);
  }
  if (settings.showShadows) {
    drawDirectionalShadow(ctx, sp.x, sp.y, size * 0.36, size * 0.13, size * 0.78, biomeProfile, zoom, alpha);
  }
  if (!flameSpec && LUMINOUS_PROPS.has(prop.propType)) {
    const col = /FROST|ICE/.test(prop.propType)
      ? theme.frostGlow
      : /ACID/.test(prop.propType)
        ? theme.acidGlow
        : /CHASM|OBSIDIAN|DEEP/.test(prop.propType)
          ? theme.chasmGlow
          : /WARD/.test(prop.propType)
            ? theme.damageLightning
            : theme.flameCrystal;
    const r = size * 0.54;
    const glowSprite = typeof ctx.drawImage === "function" ? getPropGlowCanvas(col) : null;
    if (glowSprite) {
      ctx.globalAlpha = alpha * 0.16 * (0.85 + Math.sin(elapsed * 2.4 + sp.x) * 0.15);
      ctx.drawImage(glowSprite, sp.x - r, sp.y - size * 0.36 - r, r * 2, r * 2);
      ctx.globalAlpha = alpha;
    } else if (typeof ctx.createRadialGradient === "function") {
      const g = ctx.createRadialGradient(sp.x, sp.y - size * 0.36, 0, sp.x, sp.y - size * 0.36, r);
      g.addColorStop(0, col);
      g.addColorStop(1, "transparent");
      ctx.globalAlpha = alpha * 0.16 * (0.85 + Math.sin(elapsed * 2.4 + sp.x) * 0.15);
      ctx.fillStyle = g;
      ctx.beginPath();
      ctx.arc(sp.x, sp.y - size * 0.36, r, 0, Math.PI * 2);
      ctx.fill();
      ctx.globalAlpha = alpha;
    }
  }
  ctx.globalAlpha = alpha;
  const image = getPropImage(prop.propType);
  if (image) ctx.drawImage(image, sp.x - size * 0.5, sp.y - size * 0.82, size, size);
  else drawFallback(ctx, prop, sp.x, sp.y, size);
  if (flameSpec && settings.vfxLevel !== "low") {
    drawFlameFlicker(ctx, flameSpec, prop, sp, size, elapsed, alpha);
  }
  ctx.restore();
}

export const BREAKABLE_BASE_SIZE = 44;

/** Visual draw-size multipliers for breakables (server collision/hit areas unchanged). */
export const BREAKABLE_SCALE_BY_TYPE: Readonly<Record<string, number>> = {
  BREAK_URN: 0.65,
  BREAK_CRATE: 0.75,
};

export function getBreakableDrawSize(breakableType: string, zoom: number): number {
  const mult = BREAKABLE_SCALE_BY_TYPE[breakableType] ?? 1;
  return BREAKABLE_BASE_SIZE * mult * zoom;
}

export function drawBreakable(
  ctx: CanvasRenderingContext2D,
  b: MapBreakableDto,
  sp: Vec2Dto,
  settings: GameSettings,
  zoom: number,
  biomeProfile: BiomeProfileKey = "fields"
): void {
  const theme = getCanvasTheme();
  const img = getPropImage(b.breakableType);
  const size = getBreakableDrawSize(b.breakableType, zoom);
  if (b.isBroken) return;
  if (settings.showShadows) {
    drawDirectionalShadow(ctx, sp.x, sp.y, size * 0.34, size * 0.11, size * 0.62, biomeProfile, zoom, 0.95);
  }
  if (img) {
    ctx.drawImage(img, sp.x - size / 2, sp.y - size * 0.8, size, size);
    return;
  }
  ctx.save();
  ctx.fillStyle = theme.bgSurface;
  ctx.strokeStyle = theme.borderSubtle;
  ctx.lineWidth = 2 * zoom;
  ctx.beginPath();
  ctx.moveTo(sp.x, sp.y - size);
  ctx.lineTo(sp.x + size * 0.38, sp.y - size * 0.68);
  ctx.lineTo(sp.x + size * 0.3, sp.y);
  ctx.lineTo(sp.x - size * 0.3, sp.y);
  ctx.lineTo(sp.x - size * 0.38, sp.y - size * 0.68);
  ctx.closePath();
  ctx.fill();
  ctx.stroke();
  ctx.restore();
}

export function renderPropLayer(
  ctx: CanvasRenderingContext2D,
  width: number,
  height: number,
  elapsed: number,
  terrain: MapTerrainSnapshot,
  settings: GameSettings,
  cam: Vec2Dto,
  zoom: number,
  w2s: (pt: Vec2Dto, c: Vec2Dto) => Vec2Dto
): void {
  if (!terrain.props || terrain.props.length === 0) return;
  const props = [...terrain.props].sort((a, b) =>
    a.position.x + a.position.y - (b.position.x + b.position.y));
  const margin = 128 * zoom;
  const biomeProfile = resolveBiomeProfile(terrain.areaId, terrain.tileset);

  for (const prop of props) {
    const sp = w2s(prop.position, cam);
    if (sp.x < -margin || sp.x > width + margin || sp.y < -margin || sp.y > height + margin) continue;
    drawSingleProp(ctx, prop, sp, elapsed, settings, zoom, 1, biomeProfile);
  }
}

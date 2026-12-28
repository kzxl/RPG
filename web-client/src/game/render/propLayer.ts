import type { MapBreakableDto, MapPropDto, MapTerrainSnapshot, Vec2Dto } from "../../api/types";
import { getPropImage } from "../assetLoader";
import type { GameSettings } from "../gameSettings";
import { drawDirectionalShadow, drawGroundSkirt, resolveBiomeProfile, type BiomeProfileKey } from "./biomeVisuals";
import { getCanvasTheme } from "./themeTokens";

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
  ctx.save();
  ctx.globalAlpha = alpha;
  if (prop.scale >= 0.85) {
    drawGroundSkirt(ctx, sp.x, sp.y - size * 0.03, size * 0.56, size * 0.23, biomeProfile, alpha * 0.72);
  }
  if (settings.showShadows) {
    drawDirectionalShadow(ctx, sp.x, sp.y, size * 0.36, size * 0.13, size * 0.78, biomeProfile, zoom, alpha);
  }
  if (LUMINOUS_PROPS.has(prop.propType)) {
    const col = /FROST|ICE/.test(prop.propType)
      ? theme.frostGlow
      : /ACID/.test(prop.propType)
        ? theme.acidGlow
        : /CHASM|OBSIDIAN|DEEP/.test(prop.propType)
          ? theme.chasmGlow
          : /WARD/.test(prop.propType)
            ? theme.damageLightning
            : /SANCTUARY/.test(prop.propType)
              ? theme.interactableGold
              : theme.flameCrystal;
    const r = size * 0.72;
    if (typeof ctx.createRadialGradient === "function") {
      const g = ctx.createRadialGradient(sp.x, sp.y - size * 0.3, 0, sp.x, sp.y - size * 0.3, r);
      g.addColorStop(0, col);
      g.addColorStop(1, "transparent");
      ctx.globalAlpha = alpha * 0.18 * (0.85 + Math.sin(elapsed * 2.4 + sp.x) * 0.15);
      ctx.fillStyle = g;
      ctx.beginPath();
      ctx.arc(sp.x, sp.y - size * 0.3, r, 0, Math.PI * 2);
      ctx.fill();
      ctx.globalAlpha = alpha;
    }
  }
  ctx.globalAlpha = alpha;
  const image = getPropImage(prop.propType);
  if (image) ctx.drawImage(image, sp.x - size * 0.5, sp.y - size * 0.82, size, size);
  else drawFallback(ctx, prop, sp.x, sp.y, size);
  ctx.restore();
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
  const size = 44 * zoom;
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

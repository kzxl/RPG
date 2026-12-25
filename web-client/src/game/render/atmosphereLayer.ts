import type { MapTerrainSnapshot, Vec2Dto } from "../../api/types";
import type { GameSettings } from "../gameSettings";
import { BIOME_VISUAL_PROFILES, resolveBiomeProfile } from "./biomeVisuals";
import { getCanvasTheme } from "./themeTokens";

export interface AtmosphereLayerOptions {
  /** Skip 2D canvas motes when the GPU particle container renders motes instead. */
  suppressMotes?: boolean;
}

export function renderAtmosphereLayer(
  ctx: CanvasRenderingContext2D,
  width: number,
  height: number,
  elapsed: number,
  terrain: MapTerrainSnapshot,
  settings: GameSettings,
  cam: Vec2Dto = { x: 0, y: 0 },
  options?: AtmosphereLayerOptions
): void {
  const theme = getCanvasTheme();
  const profile = BIOME_VISUAL_PROFILES[resolveBiomeProfile(terrain.areaId, terrain.tileset)];
  const level = settings.vfxLevel;
  const moteCount = options?.suppressMotes ? 0 : level === "low" ? 12 : level === "medium" ? 28 : 48;
  const wispCount = level === "low" ? 4 : level === "medium" ? 10 : 18;
  const isStorm = profile.ambientKind === "storm";
  const isFrost = profile.ambientKind === "frost";
  const isFog = profile.ambientKind === "fog";
  const isChasm = profile.ambientKind === "chasm";
  const isHub = profile.ambientKind === "hub";
  const isSand = profile.ambientKind === "sand";

  // 1. Warm/cool directional key-light wash from biome sun side + cool corner shadow
  const hasRadialGradient = typeof ctx.createRadialGradient === "function";
  if (hasRadialGradient) {
    const keyX = profile.sunDx >= 0 ? width * 0.86 : width * 0.14;
    const keyY = width > 0 ? height * 0.12 : 0;
    const keyR = Math.max(width, height) * 0.72;
    const keyGrad = ctx.createRadialGradient(keyX, keyY, Math.min(width, height) * 0.08, keyX, keyY, keyR);
    keyGrad.addColorStop(0, profile.tokens.keyLight);
    keyGrad.addColorStop(1, profile.tokens.keyLightEdge);
    ctx.fillStyle = keyGrad;
    ctx.fillRect(0, 0, width, height);
  }

  // 2. Drifting translucent wind wisps (curling ground/air currents)
  if (wispCount > 0) {
    ctx.save();
    ctx.strokeStyle = profile.tokens.windWisp;
    ctx.lineWidth = level === "high" ? 1.6 : 1.1;
    const dir = profile.sunDx >= 0 ? 1 : -1;
    for (let i = 0; i < wispCount; i++) {
      const seed = (i + 1) * 37.13;
      const speed = profile.wispSpeed * (0.7 + ((i * 19) % 10) * 0.08);
      const t = (elapsed * speed + (seed % 1)) % 1;
      const baseX = dir > 0 ? (t * 1.35 - 0.18) * width : (1.18 - t * 1.35) * width;
      const baseY = ((i * 0.193 + 0.07) % 0.92 + 0.04) * height + Math.sin(elapsed * 0.9 + seed) * 18;
      const segLen = 58 + (i % 4) * 26;
      const fade = Math.sin(t * Math.PI);
      ctx.globalAlpha = fade * profile.wispOpacity * (level === "low" ? 0.55 : level === "medium" ? 0.8 : 1.0);
      ctx.beginPath();
      for (let s = 0; s <= 4; s++) {
        const u = s / 4;
        const wx = baseX + u * segLen * dir;
        const wy = baseY + Math.sin(u * Math.PI * 2 + elapsed * 2.2 + seed) * (isSand ? 5 : 9);
        if (s === 0) ctx.moveTo(wx, wy);
        else ctx.lineTo(wx, wy);
      }
      ctx.stroke();
    }
    ctx.restore();
  }

  // 3. Ambient biome motes / drifting haze / snow / ash
  ctx.save();
  const moteColor = isFrost ? theme.frostGlow : isChasm ? theme.chasmGlow : isHub ? theme.interactableGold : isSand ? theme.textGold : isStorm ? theme.textHighlight : isFog ? theme.resEs : theme.textMuted;
  ctx.fillStyle = moteColor;
  for (let i = 0; i < moteCount; i++) {
    const phase = (elapsed * (isFog ? 0.018 : isFrost ? 0.11 : isSand ? 0.08 : 0.045) + i * 0.618) % 1;
    const x = (i * 97.31 + phase * width * 1.2 - (cam.x - cam.y) * 1.4 + width * 4) % Math.max(1, width);
    const y = (i * 53.77 + (isFrost ? phase * height : Math.sin(elapsed * 0.35 + i) * 28) - (cam.x + cam.y) * 0.7 + height * 4) % Math.max(1, height);
    ctx.globalAlpha = (level === "low" ? 0.12 : 0.22) * (0.5 + Math.sin(elapsed + i) * 0.25);
    if (isFog || isChasm) {
      ctx.beginPath();
      ctx.ellipse(x, y, isChasm ? 30 : 25, isChasm ? 7 : 5, 0, 0, Math.PI * 2);
      ctx.fill();
    } else {
      ctx.beginPath();
      ctx.arc(x, y, isFrost ? 1.6 : isSand ? 1.2 : 1.0, 0, Math.PI * 2);
      ctx.fill();
    }
  }
  ctx.restore();

  // 4. Subtle storm sheet-lightning pulse
  if (isStorm) {
    ctx.save();
    ctx.globalAlpha = (0.022 + Math.max(0, Math.sin(elapsed * 1.7)) * 0.032) * (level === "high" ? 1 : 0.5);
    ctx.fillStyle = theme.textHighlight;
    ctx.fillRect(0, 0, width, height);
    ctx.restore();
  }

  // 5. Cool atmospheric depth vignette (opposite side tinted by biome coolFill)
  if (hasRadialGradient) {
    const g = ctx.createRadialGradient(
      width * 0.5,
      height * 0.5,
      Math.min(width, height) * 0.28,
      width * 0.5,
      height * 0.5,
      Math.max(width, height) * 0.78
    );
    g.addColorStop(0, "rgba(0,0,0,0)");
    g.addColorStop(1, profile.tokens.coolFill);
    ctx.fillStyle = g;
    ctx.fillRect(0, 0, width, height);
  }
}

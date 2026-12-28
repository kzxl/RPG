import { labelDistance } from "./worldLabels";
import type { Vec2Dto, WorldTickSnapshot } from "../../api/types";
import { getItemImage } from "../assetLoader";
import { getCachedItemDisplayName } from "../displayNames";
import type { GameSettings } from "../gameSettings";
import { evaluateGroundLoot } from "../lootFilter";
import type { UiLang } from "../../i18n/uiText";
import { spritePickRect, recordPickBox, paddedPickRect, type RenderState } from "./isoMath";
import { CANVAS_FONTS, getCanvasTheme } from "./themeTokens";

const MAX_LOOT_LABEL_TEXT_WIDTH = 220;

export function renderLootLayer(
  ctx: CanvasRenderingContext2D,
  tick: WorldTickSnapshot,
  state: RenderState,
  settings: GameSettings,
  cam: Vec2Dto,
  w2s: (pt: Vec2Dto, c: Vec2Dto) => Vec2Dto,
  dt = 0,
  lang: UiLang = "en"
): void {
  const theme = getCanvasTheme();
  const zoom = state.smoothZoom ?? settings.cameraZoom;
  const particles = settings.vfxLevel !== "low";
  const rarityColors: Record<string, string> = {
    Common: theme.interactableGold,
    Magic: theme.rarityMagic,
    Rare: theme.rarityRare,
    Unique: theme.rarityUnique,
  };

  state.lootFx.sync(tick.groundLoot, tick.visualPings);
  state.lootFx.update(dt);

  for (const loot of tick.groundLoot) {
    const evalRes = evaluateGroundLoot(loot, settings.lootFilter, settings.autoPickupFilter, state.altHeld);
    if (!evalRes.visible) continue;
    const pt = w2s(loot.position, cam);
    const col = evalRes.beamColor ?? rarityColors[loot.rarity] ?? theme.interactableGold;
    const drop = state.lootFx.dropPose(loot.itemInstanceId, loot.position, loot.rarity, col, zoom, particles);
    if (!drop.visible) continue;

    if (drop.settled > 0) {
      state.lootFx.drawIdleAura(ctx, loot.position, pt, loot.rarity, col, zoom, dt, particles);
    }

    if (evalRes.beamColor && drop.settled > 0 && (evalRes.highlight || loot.rarity === "Unique" || loot.rarity === "Rare")) {
      ctx.save();
      ctx.globalAlpha = (evalRes.category === "Unique" || evalRes.category === "FlameCrystal" ? 0.45 : 0.25) * drop.settled;
      const grad = ctx.createLinearGradient(pt.x, pt.y, pt.x, pt.y - 68 * zoom);
      grad.addColorStop(0, evalRes.beamColor);
      grad.addColorStop(1, "rgba(0,0,0,0)");
      ctx.fillStyle = grad;
      ctx.fillRect(pt.x - 3 * zoom, pt.y - 68 * zoom, 6 * zoom, 68 * zoom);
      ctx.restore();
    }

    const lift = Math.max(0, -drop.dy);
    const shadowK = 1 - Math.min(0.6, lift / (60 * zoom));
    ctx.save();
    ctx.globalAlpha = 0.4 * shadowK;
    ctx.fillStyle = getCanvasTheme().shadowInk;
    ctx.beginPath();
    ctx.ellipse(pt.x + drop.dx, pt.y, 9 * zoom * shadowK, 4 * zoom * shadowK, 0, 0, Math.PI * 2);
    ctx.fill();
    ctx.restore();

    const iconSize = 22 * zoom * drop.scale;
    const icon = getItemImage(loot.baseItemId, loot.uniqueId);
    recordPickBox(state, { kind: "loot", id: loot.itemInstanceId }, spritePickRect(icon ? { img: icon } : null,
      { x: pt.x + drop.dx - iconSize / 2, y: pt.y + drop.dy - iconSize, w: iconSize, h: iconSize }, 1, drop.rot));
    ctx.save();
    ctx.translate(pt.x + drop.dx, pt.y + drop.dy - iconSize * 0.5);
    ctx.rotate(drop.rot);
    if (icon) {
      ctx.drawImage(icon, -iconSize / 2, -iconSize / 2, iconSize, iconSize);
    } else {
      ctx.fillStyle = col;
      ctx.beginPath();
      ctx.moveTo(0, -iconSize * 0.4);
      ctx.lineTo(iconSize * 0.3, 0);
      ctx.lineTo(0, iconSize * 0.4);
      ctx.lineTo(-iconSize * 0.3, 0);
      ctx.closePath();
      ctx.fill();
    }
    ctx.restore();

    const isHighRarity = loot.rarity === "Rare" || loot.rarity === "Unique";
    const displayLabel = getCachedItemDisplayName(loot.itemInstanceId, lang, loot.nameParts, loot.displayName);
    ctx.font = isHighRarity
      ? CANVAS_FONTS.display(11, 600)
      : CANVAS_FONTS.ui(10, 600);
    const measuredW = Math.ceil(ctx.measureText(displayLabel).width);
    const textW = Math.min(MAX_LOOT_LABEL_TEXT_WIDTH, measuredW);
    const font = ctx.font;
    const boxW = Math.max(96, textW + 30);
    const boxH = 20;
    if (drop.settled <= 0) continue;
    const isHovered = state.hoveredPick?.kind === "loot" && state.hoveredPick.id === loot.itemInstanceId;
    const y = pt.y - 27 * zoom - boxH + (1 - drop.settled) * 6;
    state.worldLabels.push({ id: `loot:${loot.itemInstanceId}`, uncapped: true, distance: labelDistance(tick.player.position, loot.position), x: pt.x - boxW / 2, y, w: boxW, h: boxH, draw: rect => {
      recordPickBox(state, { kind: "loot", id: loot.itemInstanceId, label: true }, paddedPickRect(rect));
      ctx.save();
      ctx.globalAlpha = drop.settled;
      ctx.font = font;
      ctx.fillStyle = isHovered ? "rgba(43,35,22,0.98)" : "rgba(23,20,17,0.94)";
      ctx.strokeStyle = isHovered ? theme.textHighlight : col;
      ctx.lineWidth = isHovered ? 2.4 : evalRes.highlight ? 2 : 1.3;
      ctx.fillRect(rect.x, rect.y, rect.w, rect.h);
      ctx.strokeRect(rect.x, rect.y, rect.w, rect.h);
      ctx.strokeStyle = "rgba(255,232,184,0.18)";
      ctx.lineWidth = 1;
      ctx.beginPath();
      ctx.moveTo(rect.x + 1, rect.y + 1.5);
      ctx.lineTo(rect.x + rect.w - 1, rect.y + 1.5);
      ctx.stroke();
      if (icon) ctx.drawImage(icon, rect.x + 4, rect.y + 2, 16, 16);
      ctx.fillStyle = isHovered ? theme.textHighlight : col;
      ctx.textAlign = "left";
      ctx.fillText(displayLabel, rect.x + 23, rect.y + 13, MAX_LOOT_LABEL_TEXT_WIDTH);
      ctx.restore();
    } });
  }

  state.lootFx.drawEffects(ctx, (p) => w2s(p, cam), zoom);
}

import type { MapTerrainSnapshot, NpcDto, Vec2Dto, WorldTickSnapshot } from "../api/types";
import { getGameSettings, type GameSettings } from "./gameSettings";
import { flushWorldUiOverlay, renderEntityLayer } from "./render/entityLayer";
import { renderLightingLayer } from "./render/lightingLayer";
import {
  ISO_HALF_H,
  ISO_HALF_W,
  createRenderState,
  decodeBase64Bytes,
  findInteractiveHitboxAtScreen,
  findLootHitboxAtScreen,
  findMonsterAtWorld,
  findNpcAtWorld,
  findNpcHitboxAtScreen,
  getCameraCenter,
  hitTestRect,
  predictPlayerPosition,
  resolvePointerFocus,
  screenToWorld,
  worldToScreen,
  type InteractiveHitbox,
  type LootHitbox,
  type NpcHitbox,
  type PointerFocusResult,
  type RenderState,
} from "./render/isoMath";
import { renderLootLayer } from "./render/lootLayer";
import { renderClientDecor } from "./render/clientDecor";
import { renderAtmosphereLayer } from "./render/atmosphereLayer";
import { PALETTES, renderTerrainLayer } from "./render/terrainLayer";
import { CANVAS_FONTS, getCanvasTheme } from "./render/themeTokens";
import { SkillVfxSystem } from "./skillVfx";
import { EntityAnimator } from "./render/entityAnimator";
import { LootFx } from "./render/lootFx";
import { MotionFx } from "./render/motionFx";
import { pixelFx } from "./render/pixelFx";

export {
  ISO_HALF_H,
  ISO_HALF_W,
  createRenderState,
  decodeBase64Bytes,
  findInteractiveHitboxAtScreen,
  findLootHitboxAtScreen,
  findMonsterAtWorld,
  findNpcAtWorld,
  findNpcHitboxAtScreen,
  getCameraCenter,
  hitTestRect,
  resolvePointerFocus,
  screenToWorld,
  worldToScreen,
};
export type { InteractiveHitbox, LootHitbox, NpcHitbox, PointerFocusResult, RenderState };

export function renderArena(
  ctx: CanvasRenderingContext2D,
  width: number,
  height: number,
  dt: number,
  elapsed: number,
  terrain: MapTerrainSnapshot | null,
  tick: WorldTickSnapshot | null,
  state: RenderState,
  settingsOverride?: GameSettings,
  npcs: readonly NpcDto[] = [],
  npcQuestMarkers?: Readonly<Record<string, string>>,
  uiOverlayCtx?: CanvasRenderingContext2D | null,
  suppressCanvasMotes = false
): void {
  const settings = settingsOverride ?? getGameSettings();
  if (state.lastSeed !== terrain?.areaSeed || state.smoothZoom === null) state.smoothZoom = settings.cameraZoom;
  else {
    state.smoothZoom += (settings.cameraZoom - state.smoothZoom) * (1 - Math.exp(-16 * dt));
    if (Math.abs(state.smoothZoom - settings.cameraZoom) < 0.0005) state.smoothZoom = settings.cameraZoom;
  }
  const zoom = state.smoothZoom;
  const pitch = settings.isoPitch;
  const halfW = ISO_HALF_W * zoom;
  const halfH = halfW * pitch;
  const w2s = (pt: Vec2Dto, c: Vec2Dto) => worldToScreen(pt, c, width, height, zoom, pitch);

  const tilesetKey = terrain?.tileset ?? "fields";
  const pal = (terrain?.areaId && PALETTES[terrain.areaId]) || PALETTES[tilesetKey] || PALETTES.fields;

  ctx.fillStyle = pal.bg;
  ctx.fillRect(0, 0, width, height);

  if (!terrain || !tick) {
    state.lootHitboxes = [];
    state.npcHitboxes = [];
    state.interactiveHitboxes = [];
    state.exitPortalHitbox = null;
    state.hoveredLootId = null;
    state.hoveredNpcId = null;
    state.hoveredInteractiveId = null;
    state.hoveredPortal = false;
    state.hoveredTargetId = null;
    const theme = getCanvasTheme();
    ctx.fillStyle = theme.textMuted;
    ctx.font = CANVAS_FONTS.display(15, 600);
    ctx.textAlign = "center";
    ctx.fillText("Connecting to world instance...", width * 0.5, height * 0.5);
    return;
  }

  if (state.lastSeed !== terrain.areaSeed) {
    state.decodedTiles = decodeBase64Bytes(terrain.tilesBase64);
    state.lastSeed = terrain.areaSeed;
    state.smoothPlayer = { ...tick.player.position };
    state.smoothCamera = { ...tick.player.position };
    state.lastTickRef = tick;
    state.lastTickTimeMs = performance.now();
    state.smoothMonsters.clear();
    state.smoothOthers.clear();
    state.hoveredTargetId = null;
    state.hoveredLootId = null;
    state.hoveredNpcId = null;
    state.hoveredInteractiveId = null;
    state.hoveredPortal = false;
    state.selectedTargetId = null;
    state.lootHitboxes = [];
    state.npcHitboxes = [];
    state.interactiveHitboxes = [];
    state.exitPortalHitbox = null;
    state.vfx = new SkillVfxSystem();
    state.anim = new EntityAnimator();
    state.motionFx = new MotionFx();
    state.lootFx = new LootFx();
    state.brokenBreakableIds.clear();
    state.seenUnbrokenBreakableIds.clear();
    state.debrisParticles = [];
    pixelFx.reset();
  }

  state.vfx.ingest(tick.visualPings);
  state.vfx.update(dt);

  const serverPos = tick.player.position;
  const nowMs = performance.now();
  if (state.lastTickRef !== tick) {
    state.lastTickRef = tick;
    state.lastTickTimeMs = nowMs;
  }

  const camRate = settings.cameraSmoothing === "instant" ? 40 : settings.cameraSmoothing === "cinematic" ? 5 : 11;
  const playerAlpha = 1 - Math.exp(-18 * dt);
  const camAlpha = 1 - Math.exp(-camRate * dt);
  const entityAlpha = 1 - Math.exp(-14 * dt);

  const moveTarget = tick.player.isAlive ? tick.player.moveTarget : null;
  const moveSpeed = tick.player.moveSpeedMeters ?? 4;
  const predicted = predictPlayerPosition(serverPos, moveTarget, moveSpeed, (nowMs - state.lastTickTimeMs) / 1000);

  if (!state.smoothPlayer || Math.hypot(state.smoothPlayer.x - serverPos.x, state.smoothPlayer.y - serverPos.y) > 6) {
    state.smoothPlayer = { ...serverPos };
    state.smoothCamera = { ...serverPos };
  } else if (moveTarget) {
    // Step at exactly the server speed every frame, then bleed off drift so snapshot jitter never shows up as speed jitter.
    const p = state.smoothPlayer;
    const stepped = predictPlayerPosition(p, moveTarget, moveSpeed, dt);
    const correction = 1 - Math.exp(-5 * dt);
    p.x = stepped.x + (predicted.x - stepped.x) * correction;
    p.y = stepped.y + (predicted.y - stepped.y) * correction;
  } else {
    state.smoothPlayer.x += (predicted.x - state.smoothPlayer.x) * playerAlpha;
    state.smoothPlayer.y += (predicted.y - state.smoothPlayer.y) * playerAlpha;
  }

  let camTargetX = state.smoothPlayer.x;
  let camTargetY = state.smoothPlayer.y;
  if (settings.cursorLookAhead > 0 && state.pointerScreen) {
    const nx = (state.pointerScreen.x / Math.max(1, width)) * 2 - 1;
    const ny = (state.pointerScreen.y / Math.max(1, height)) * 2 - 1;
    const strength = settings.cursorLookAhead * 6.0;
    camTargetX += (nx + ny) * 0.5 * strength;
    camTargetY += (ny - nx) * 0.5 * strength;
  }

  if (!state.smoothCamera) {
    state.smoothCamera = { x: camTargetX, y: camTargetY };
  } else {
    state.smoothCamera.x += (camTargetX - state.smoothCamera.x) * camAlpha;
    state.smoothCamera.y += (camTargetY - state.smoothCamera.y) * camAlpha;
  }

  let critCount = 0;
  for (const fn of tick.floatingNumbers) if (fn.isCritical && (fn.delaySeconds ?? 0) <= 0) critCount++;
  // Unified screen shake: every shake source feeds SkillVfxSystem trauma (single camera offset below).
  if (critCount > state.lastCritCount && settings.screenShake > 0) {
    state.vfx.addTrauma(0.32);
  }
  state.lastCritCount = critCount;
  // Legacy timer kept decaying for compatibility; it no longer drives a separate camera jitter.
  if (state.shakeTimer > 0) state.shakeTimer = Math.max(0, state.shakeTimer - dt);
  const cam: Vec2Dto = getCameraCenter(state, tick);
  if (state.pointerScreen) {
    state.hoverWorld = screenToWorld(state.pointerScreen.x, state.pointerScreen.y, cam, width, height, zoom, pitch);
  }
  // Unified hitstop: world actors/animator/debris/motionFx slow down with VFX; camera and VFX stay on real dt.
  const simDt = dt * state.vfx.timeScale;

  const aliveIds = state.aliveMonsterIds;
  aliveIds.clear();
  for (const m of tick.monsters) {
    aliveIds.add(m.id);
    const prev = state.smoothMonsters.get(m.id);
    if (!prev) {
      state.smoothMonsters.set(m.id, { ...m.position });
    } else {
      prev.x += (m.position.x - prev.x) * entityAlpha;
      prev.y += (m.position.y - prev.y) * entityAlpha;
    }
  }
  for (const id of state.smoothMonsters.keys()) {
    if (!aliveIds.has(id)) state.smoothMonsters.delete(id);
  }
  if (state.selectedTargetId && !aliveIds.has(state.selectedTargetId)) {
    state.selectedTargetId = null;
  }

  const otherIds = state.aliveOtherIds;
  otherIds.clear();
  for (const o of tick.otherPlayers ?? []) {
    otherIds.add(o.characterId);
    const prev = state.smoothOthers.get(o.characterId);
    if (!prev) {
      state.smoothOthers.set(o.characterId, { ...o.position });
    } else {
      prev.x += (o.position.x - prev.x) * entityAlpha;
      prev.y += (o.position.y - prev.y) * entityAlpha;
    }
  }
  for (const id of state.smoothOthers.keys()) {
    if (!otherIds.has(id)) state.smoothOthers.delete(id);
  }

  const vfxShakeX = state.vfx.shake.x * settings.screenShake;
  const vfxShakeY = state.vfx.shake.y * settings.screenShake;
  ctx.save();
  ctx.translate(vfxShakeX, vfxShakeY);
  renderTerrainLayer(ctx, width, height, elapsed, terrain, tick, state, settings, cam, halfW, halfH, pal, tilesetKey, npcs, w2s);
  renderClientDecor(ctx,width,height,elapsed,terrain,state.decodedTiles,cam,zoom,w2s);
  const toScreen = (p: Vec2Dto) => w2s(p, cam);
  pixelFx.loop("portal", settings.vfxLevel !== "low" && tick.isExitUnlocked ? terrain.exitPortalPosition : null);
  pixelFx.update(dt);
  pixelFx.draw(ctx, toScreen, zoom, "ground");
  renderLootLayer(ctx, tick, state, settings, cam, w2s, dt);
  renderEntityLayer(ctx, width, height, simDt, elapsed, tick, state, settings, cam, halfW, halfH, pal, npcs, npcQuestMarkers, w2s, terrain, true);
  pixelFx.draw(ctx, toScreen, zoom, "overlay");
  renderLightingLayer(ctx, width, height, elapsed, terrain, tick, state, settings, cam, zoom, halfW, halfH, w2s);
  renderAtmosphereLayer(ctx, width, height, elapsed, terrain, settings, cam, suppressCanvasMotes ? { suppressMotes: true } : undefined);
  // Deferred World-UI (x-ray, HP bars, names, cast bars, damage numbers) stays unaffected by lighting/vignette.
  if (uiOverlayCtx) {
    uiOverlayCtx.clearRect(0, 0, width, height);
    uiOverlayCtx.save();
    uiOverlayCtx.translate(vfxShakeX, vfxShakeY);
    flushWorldUiOverlay(uiOverlayCtx, width, height, tick, state, settings, cam, w2s);
    uiOverlayCtx.restore();
  } else {
    flushWorldUiOverlay(ctx, width, height, tick, state, settings, cam, w2s);
  }
  ctx.restore();
}

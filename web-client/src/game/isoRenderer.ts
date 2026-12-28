import type { MapTerrainSnapshot, NpcDto, Vec2Dto, WorldTickSnapshot } from "../api/types";
import { t, type UiLang } from "../i18n/uiText";
import { getGameSettings, type GameSettings } from "./gameSettings";
import { flushWorldUiOverlay, renderEntityLayer } from "./render/entityLayer";
import { renderLightingLayer, renderTownFloorPreShade } from "./render/lightingLayer";
import {
  CAMERA_LOOK_AHEAD_METERS,
  ISO_HALF_H,
  ISO_HALF_W,
  addCameraKick,
  createRenderState,
  decodeBase64Bytes,
  getCameraCenter,
  isReducedMotionPreferred,
  predictPlayerPosition,
  pickAt,
  refreshHover,
  screenToWorld,
  stepCameraKick,
  stepCameraLookAhead,
  worldToScreen,
  type PickBox,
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
  getCameraCenter,
  screenToWorld,
  worldToScreen,
  pickAt,
  refreshHover,
};
export type { PickBox, RenderState };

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
  lang: UiLang = "en",
  suppressCanvasMotes = false
): void {
  state.pickBoxes.length = 0;
  state.worldLabels.length = 0;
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
    state.hoveredTargetId = null;
    const theme = getCanvasTheme();
    ctx.fillStyle = theme.textMuted;
    ctx.font = CANVAS_FONTS.display(15, 600);
    ctx.textAlign = "center";
    ctx.fillText(t(lang, "connectingWorldInstance"), width * 0.5, height * 0.5);
    refreshHover(state);
    return;
  }

  if (state.lastSeed !== terrain.areaSeed) {
    state.decodedTiles = decodeBase64Bytes(terrain.tilesBase64);
    state.lastSeed = terrain.areaSeed;
    state.smoothPlayer = { ...tick.player.position };
    state.smoothCamera = { ...tick.player.position };
    state.lookAhead.x = 0;
    state.lookAhead.y = 0;
    state.lookAheadVel.x = 0;
    state.lookAheadVel.y = 0;
    state.kickX = 0;
    state.kickY = 0;
    state.kickVelX = 0;
    state.kickVelY = 0;
    state.kickActiveTimer = 0;
    state.moveMarkerPos = null;
    state.moveMarkerAge = 1;
    state.lastMoveTarget = null;
    state.lastMarkerElapsed = null;
    state.lastPlayerHealth = tick.player.health;
    state.lastTickRef = tick;
    state.lastTickTimeMs = performance.now();
    state.smoothMonsters.clear();
    state.smoothOthers.clear();
    state.hoveredTargetId = null;
    state.hoveredPick = null;
    state.selectedTargetId = null;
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

  const reducedMotion = isReducedMotionPreferred();
  const instantCamera = settings.cameraSmoothing === "instant";
  const lookAheadDisabled = instantCamera || reducedMotion;
  let laTargetX = 0;
  let laTargetY = 0;
  if (!lookAheadDisabled && moveTarget && tick.player.isAlive) {
    const dx = moveTarget.x - state.smoothPlayer.x;
    const dy = moveTarget.y - state.smoothPlayer.y;
    const dist = Math.hypot(dx, dy);
    if (dist > 0.12) {
      const strength = CAMERA_LOOK_AHEAD_METERS * Math.min(1, dist / 1.2);
      laTargetX = (dx / dist) * strength;
      laTargetY = (dy / dist) * strength;
    }
  }
  const laOmega = settings.cameraSmoothing === "cinematic" ? 4.2 : 6.5;
  stepCameraLookAhead(state, laTargetX, laTargetY, dt, laOmega, lookAheadDisabled);

  let camTargetX = state.smoothPlayer.x + state.lookAhead.x;
  let camTargetY = state.smoothPlayer.y + state.lookAhead.y;
  if (!lookAheadDisabled && settings.cursorLookAhead > 0 && state.pointerScreen) {
    const nx = (state.pointerScreen.x / Math.max(1, width)) * 2 - 1;
    const ny = (state.pointerScreen.y / Math.max(1, height)) * 2 - 1;
    const strength = settings.cursorLookAhead * 6.0;
    camTargetX += (nx + ny) * 0.5 * strength;
    camTargetY += (ny - nx) * 0.5 * strength;
  }

  if (!state.smoothCamera || instantCamera) {
    state.smoothCamera = { x: camTargetX, y: camTargetY };
  } else {
    state.smoothCamera.x += (camTargetX - state.smoothCamera.x) * camAlpha;
    state.smoothCamera.y += (camTargetY - state.smoothCamera.y) * camAlpha;
  }

  let critCount = 0;
  let latestCritPos: Vec2Dto | null = null;
  for (let i = 0; i < tick.floatingNumbers.length; i++) {
    const fn = tick.floatingNumbers[i];
    if (fn.isCritical && (fn.delaySeconds ?? 0) <= 0) {
      critCount++;
      latestCritPos = fn.position;
    }
  }
  // Directional camera kick along hit vector on crits and boss hits (state.vfx.addTrauma stays usable for other callers).
  if (critCount > state.lastCritCount && settings.screenShake > 0) {
    const p = state.smoothPlayer;
    let dx = latestCritPos ? latestCritPos.x - p.x : 1;
    let dy = latestCritPos ? latestCritPos.y - p.y : 0;
    if (Math.hypot(dx, dy) < 1e-3) { dx = 1; dy = 0; }
    addCameraKick(state, dx - dy, (dx + dy) * pitch, 9.5);
  }
  state.lastCritCount = critCount;

  if (state.lastPlayerHealth !== null && tick.player.health < state.lastPlayerHealth - 0.5 && settings.screenShake > 0) {
    let nearestBoss: Vec2Dto | null = null;
    let nearestSq = Infinity;
    const p = state.smoothPlayer;
    for (let i = 0; i < tick.monsters.length; i++) {
      const m = tick.monsters[i];
      if (m.kind !== "Boss" || m.health <= 0) continue;
      const mp = state.smoothMonsters.get(m.id) ?? m.position;
      const dSq = (p.x - mp.x) * (p.x - mp.x) + (p.y - mp.y) * (p.y - mp.y);
      if (dSq < nearestSq) { nearestSq = dSq; nearestBoss = mp; }
    }
    if (nearestBoss) {
      const dx = p.x - nearestBoss.x;
      const dy = p.y - nearestBoss.y;
      addCameraKick(state, dx - dy, (dx + dy) * pitch, 11.5);
    }
  }
  state.lastPlayerHealth = tick.player.health;
  stepCameraKick(state, dt);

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

  const shakeScale = reducedMotion ? 0 : settings.screenShake;
  const traumaWeight = state.kickActiveTimer > 0 ? 0 : 1;
  const vfxShakeX = (state.kickX + state.vfx.shake.x * traumaWeight) * shakeScale;
  const vfxShakeY = (state.kickY + state.vfx.shake.y * traumaWeight) * shakeScale;
  state.pickOffset = { x: vfxShakeX, y: vfxShakeY };
  ctx.save();
  ctx.translate(vfxShakeX, vfxShakeY);
  renderTerrainLayer(ctx, width, height, elapsed, terrain, tick, state, settings, cam, halfW, halfH, pal, tilesetKey, npcs, w2s, lang);
  renderClientDecor(ctx,width,height,elapsed,terrain,state.decodedTiles,cam,zoom,w2s);
  renderTownFloorPreShade(ctx, width, height, elapsed, terrain, tick, state, settings, cam, zoom, halfW, halfH, w2s);
  const toScreen = (p: Vec2Dto) => w2s(p, cam);
  pixelFx.loop("portal", settings.vfxLevel !== "low" && tick.isExitUnlocked ? terrain.exitPortalPosition : null);
  pixelFx.update(dt);
  pixelFx.draw(ctx, toScreen, zoom, "ground");
  renderLootLayer(ctx, tick, state, settings, cam, w2s, dt, lang);
  renderEntityLayer(ctx, width, height, simDt, elapsed, tick, state, settings, cam, halfW, halfH, pal, npcs, npcQuestMarkers, w2s, terrain, true, lang);
  pixelFx.draw(ctx, toScreen, zoom, "overlay");
  renderLightingLayer(ctx, width, height, elapsed, terrain, tick, state, settings, cam, zoom, halfW, halfH, w2s);
  renderAtmosphereLayer(ctx, width, height, elapsed, terrain, settings, cam, {
    suppressMotes: suppressCanvasMotes,
    tiles: state.decodedTiles,
    halfW,
    halfH,
    w2s,
  });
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
  refreshHover(state);
}

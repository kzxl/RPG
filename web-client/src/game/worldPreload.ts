import type { EnterWorldResponse } from "../api/types";
import { getAllPaintedFxUrls, getAnimationUrl, getImageUrlForAsset, heroAnimationId, preloadImages } from "./assetLoader";
import { resolveBiomeProfile } from "./render/biomeVisuals";
import { getVfxSheetEntry, loadPaintedFxManifest, loadSheetsManifest } from "./render/spriteSheetRegistry";
import { defaultPreloadList, preloadAudio } from "./soundEngine";

const SHARED_TILES = [
  "TILE_FLOOR_ALT_FIELDS", "TILE_FLOOR_ALT_CRYPT", "TILE_FLOOR_ALT_KEEP", "TILE_WALL_BRICK", "TILE_WALL_STONE",
  "TILE_SECRET_WALL", "TILE_BOSS_DOOR", "TILE_WATER", "TILE_BRIDGE",
];
const SHARED_PROPS = ["PROP_WAYPOINT", "PROP_PORTAL_OPEN", "PROP_PORTAL_LOCKED"];

/** Warms the image + audio caches for the area being entered; reports 0..1 progress. */
export async function preloadWorld(session: EnterWorldResponse, onProgress: (fraction: number) => void): Promise<void> {
  await Promise.all([
    loadSheetsManifest().catch(() => undefined),
    loadPaintedFxManifest().catch(() => undefined),
  ]);
  const { mapTerrain, worldTick } = session;
  const biomeKey = resolveBiomeProfile(mapTerrain.areaId, mapTerrain.tileset);
  const vfxEntry = getVfxSheetEntry("VFX_COMBAT");
  const images = [
    getImageUrlForAsset("tileset", mapTerrain.areaId),
    getImageUrlForAsset("biomeGround", biomeKey),
    ...[0, 1, 2].map((v) => getImageUrlForAsset("biomeCliff", `${biomeKey}_${v}`)),
    ...(mapTerrain.scenes ?? []).map((s) => getImageUrlForAsset("landmark", s.sceneKind)),
    ...SHARED_TILES.map((id) => getImageUrlForAsset("tileset", id)),
    ...SHARED_PROPS.map((id) => getImageUrlForAsset("prop", id)),
    ...(vfxEntry ? [vfxEntry.url] : []),
    ...getAllPaintedFxUrls(),
    getAnimationUrl(heroAnimationId(worldTick.player.archetype)),
    ...worldTick.monsters.map((m) => getAnimationUrl(m.templateId)),
    ...worldTick.monsters.map((m) => getImageUrlForAsset("combatant", m.templateId)),
    ...worldTick.otherPlayers.map((o) => getAnimationUrl(heroAnimationId(o.archetype))),
  ];
  const audio = defaultPreloadList();
  const total = new Set(images).size + audio.length;
  let imagesDone = 0;
  let audioDone = 0;
  const report = () => onProgress(Math.min(1, (imagesDone + audioDone) / Math.max(1, total)));

  await Promise.all([
    preloadImages(images, () => {
      imagesDone++;
      report();
    }),
    preloadAudio(audio, (loaded) => {
      audioDone = loaded;
      report();
    }),
  ]);
}

import type { MapTerrainSnapshot, NpcDto, WorldTickSnapshot } from "../api/types";
import { classifyGroundLoot } from "./lootFilter";
import { decodeBase64Bytes } from "./render/isoMath";
import { CANVAS_FONTS, getCanvasTheme } from "./render/themeTokens";

export const SIGHT_RADIUS = 13.5;

let cachedSeed = -1;
let cachedTiles: Uint8Array | null = null;
let cachedExploredB64: string | null = null;
let cachedExplored: Uint8Array | null = null;
let cachedTerrainCanvas: HTMLCanvasElement | null = null;
let cachedTerrainKey = "";

function isBitSet(bits: Uint8Array | null, idx: number): boolean {
  if (!bits) return false;
  const byteIdx = idx >> 3;
  if (byteIdx >= bits.length) return false;
  return (bits[byteIdx] & (1 << (idx & 7))) !== 0;
}

export function isTownArea(terrainOrId: MapTerrainSnapshot | string): boolean {
  const areaId = typeof terrainOrId === "string" ? terrainOrId : terrainOrId.areaId;
  return typeof terrainOrId !== "string" && terrainOrId.isTown != null ? terrainOrId.isTown : ["AR04", "AR15", "AR16"].includes(areaId);
}

export function isWorldExplored(terrain: MapTerrainSnapshot, explored: Uint8Array | null, wx: number, wy: number): boolean {
  if (isTownArea(terrain)) return true;
  if (!explored) return false;
  const gx = Math.floor(wx) - terrain.originX;
  const gy = Math.floor(wy) - terrain.originY;
  return gx >= 0 && gx < terrain.width && gy >= 0 && gy < terrain.height && isBitSet(explored, gy * terrain.width + gx);
}

export function isWithinSight(tick: WorldTickSnapshot, wx: number, wy: number, radiusMeters: number): boolean {
  const radiusSquared = radiusMeters * radiusMeters;
  const inRange = (position: { x: number; y: number }) => {
    const dx = wx - position.x;
    const dy = wy - position.y;
    return dx * dx + dy * dy <= radiusSquared;
  };
  return inRange(tick.player.position) || (tick.otherPlayers ?? []).some((ally) => ally.isAlive && inRange(ally.position));
}

function drawStaticTerrain(
  ctx: CanvasRenderingContext2D,
  terrain: MapTerrainSnapshot,
  tiles: Uint8Array,
  explored: Uint8Array | null,
  isBossDoorLocked: boolean,
  scale: number,
  offX: number,
  offY: number,
  playerPos: { x: number; y: number }
): void {
  const theme = getCanvasTheme();
  const cellSize = Math.max(1, scale);
  for (let y = 0; y < terrain.height; y++) {
    for (let x = 0; x < terrain.width; x++) {
      const idx = y * terrain.width + x;
      const tile = tiles[idx];
      if (tile === 0) continue;
      if (explored && !isBitSet(explored, idx)) continue;
      if (!explored && !isTownArea(terrain)) {
        const dx = terrain.originX + x + 0.5 - playerPos.x;
        const dy = terrain.originY + y + 0.5 - playerPos.y;
        if (dx * dx + dy * dy > 13 * 13) continue;
      }

      if (tile === 2 || tile === 6) ctx.fillStyle = theme.minimapWall;
      else if (tile === 3) ctx.fillStyle = theme.minimapWater;
      else if (tile === 4) ctx.fillStyle = theme.minimapBridge;
      else if (tile === 5) ctx.fillStyle = isBossDoorLocked ? theme.resHealth : theme.beneficialTeal;
      else if (tile === 7) ctx.fillStyle = theme.tileRoad;
      else if (tile === 8) ctx.fillStyle = theme.tileSanctum;
      else if (tile === 9) ctx.fillStyle = theme.tileShallowWater;
      else ctx.fillStyle = theme.minimapFloor;

      ctx.fillRect(offX + x * scale, offY + y * scale, cellSize, cellSize);
    }
  }
}

export function renderMinimap(
  ctx: CanvasRenderingContext2D,
  width: number,
  height: number,
  terrain: MapTerrainSnapshot | null,
  tick: WorldTickSnapshot | null,
  npcs: readonly NpcDto[] = [],
  npcQuestMarkers?: Readonly<Record<string, string>>
): void {
  const theme = getCanvasTheme();
  ctx.fillStyle = theme.bgCanvas;
  ctx.fillRect(0, 0, width, height);
  if (!terrain || !tick || terrain.width <= 0 || terrain.height <= 0) return;

  if (cachedSeed !== terrain.areaSeed) {
    cachedSeed = terrain.areaSeed;
    cachedTiles = decodeBase64Bytes(terrain.tilesBase64);
    cachedExploredB64 = null;
    cachedExplored = null;
    cachedTerrainKey = "";
  }

  if (tick.exploredBase64 && tick.exploredBase64 !== cachedExploredB64) {
    cachedExploredB64 = tick.exploredBase64;
    cachedExplored = decodeBase64Bytes(tick.exploredBase64);
    cachedTerrainKey = "";
  }

  const scale = Math.min(width / terrain.width, height / terrain.height);
  const offX = (width - terrain.width * scale) * 0.5;
  const offY = (height - terrain.height * scale) * 0.5;

  if (cachedTiles) {
    const pendingVisionCell = !cachedExplored && !isTownArea(terrain)
      ? `|${Math.floor(tick.player.position.x)},${Math.floor(tick.player.position.y)}`
      : "";
    const key = `${terrain.areaSeed}|${cachedExploredB64 ?? ""}${pendingVisionCell}|${tick.isBossDoorLocked ? 1 : 0}|${width}x${height}`;
    if (typeof document !== "undefined") {
      if (!cachedTerrainCanvas || cachedTerrainKey !== key) {
        const off = cachedTerrainCanvas ?? document.createElement("canvas");
        off.width = width;
        off.height = height;
        const octx = off.getContext("2d");
        if (octx) {
          octx.clearRect(0, 0, width, height);
          drawStaticTerrain(octx, terrain, cachedTiles, cachedExplored, tick.isBossDoorLocked, scale, offX, offY, tick.player.position);
          cachedTerrainCanvas = off;
          cachedTerrainKey = key;
        }
      }
      if (cachedTerrainCanvas) {
        ctx.drawImage(cachedTerrainCanvas, 0, 0);
      }
    } else {
      drawStaticTerrain(ctx, terrain, cachedTiles, cachedExplored, tick.isBossDoorLocked, scale, offX, offY, tick.player.position);
    }
  }

  const toMini = (wx: number, wy: number) => ({
    x: offX + (wx - terrain.originX) * scale,
    y: offY + (wy - terrain.originY) * scale,
  });
  const isHub = isTownArea(terrain);
  const isVisibleMarker = (wx: number, wy: number) => isWorldExplored(terrain, cachedExplored, wx, wy) || (!cachedExplored && !isHub && isWithinSight(tick, wx, wy, 13));

  // Checkpoint waypoint marker
  const cp = toMini(terrain.activeCheckpoint.x, terrain.activeCheckpoint.y);
  ctx.fillStyle = theme.resEs;
  ctx.beginPath();
  ctx.arc(cp.x, cp.y, 2.6, 0, Math.PI * 2);
  ctx.fill();

  // Interactive stations and shrines
  for (const obj of tick.interactives) {
    if (!isVisibleMarker(obj.position.x, obj.position.y)) continue;
    if (obj.isActivated) continue;
    const ip = toMini(obj.position.x, obj.position.y);
    ctx.fillStyle = obj.isCorruptedShrine ? theme.dotViolet : /ambush|beacon/i.test(`${obj.id} ${obj.kind}`) ? theme.ambushBeacon : obj.kind === "Wellspring" ? theme.resEs : theme.interactableGold;
    ctx.fillRect(ip.x - 1.8, ip.y - 1.8, 3.6, 3.6);
  }

  // High-tier ground loot blips
  for (const g of tick.groundLoot) {
    const cat = classifyGroundLoot(g);
    if (cat === "Unique" || cat === "FlameCrystal" || cat === "AshmarkedRelic" || g.rarity === "Rare") {
      if (!isVisibleMarker(g.position.x, g.position.y)) continue;
      const lp = toMini(g.position.x, g.position.y);
      ctx.fillStyle =
        cat === "Unique"
          ? theme.rarityUnique
          : cat === "FlameCrystal"
            ? theme.flameCrystal
            : cat === "AshmarkedRelic"
              ? theme.beneficialTeal
              : theme.rarityRare;
      ctx.beginPath();
      ctx.arc(lp.x, lp.y, cat === "Unique" || cat === "FlameCrystal" ? 2.4 : 1.7, 0, Math.PI * 2);
      ctx.fill();
    }
  }

  if (terrain.exitPortalPosition && (isHub || isVisibleMarker(terrain.exitPortalPosition.x, terrain.exitPortalPosition.y))) {
    const e = toMini(terrain.exitPortalPosition.x, terrain.exitPortalPosition.y);
    ctx.fillStyle = tick.isExitUnlocked ? theme.interactableGold : theme.telegraphDanger;
    ctx.fillRect(e.x - 2.5, e.y - 2.5, 5, 5);
  }

  // NPCs + quest markers
  for (const npc of npcs) {
    const np = toMini(npc.worldX, npc.worldY);
    const q = npcQuestMarkers?.[npc.id];
    ctx.fillStyle = q === "TurnIn" ? theme.questTurnIn : q === "Available" ? theme.questAvailable : theme.textGold;
    ctx.beginPath();
    ctx.arc(np.x, np.y, 2.3, 0, Math.PI * 2);
    ctx.fill();
    if (q === "TurnIn" || q === "Available") {
      ctx.font = CANVAS_FONTS.ui(9, 800);
      ctx.textAlign = "center";
      ctx.fillText(q === "TurnIn" ? "?" : "!", np.x, np.y - 4);
    }
  }

  for (const m of tick.monsters) {
    const visible = m.kind === "Boss"
      ? (cachedExplored ? isWorldExplored(terrain, cachedExplored, m.position.x, m.position.y) : isWithinSight(tick, m.position.x, m.position.y, 13))
      : (isHub || (cachedExplored
        ? isWorldExplored(terrain, cachedExplored, m.position.x, m.position.y) && isWithinSight(tick, m.position.x, m.position.y, 16)
        : isWithinSight(tick, m.position.x, m.position.y, 13)));
    if (!visible) continue;
    const mp = toMini(m.position.x, m.position.y);
    const isBoss = m.kind === "Boss";
    const isRare = m.rarity === "Rare" || m.kind === "EliteMonster";
    const isMagic = !isRare && m.rarity === "Magic";
    const size = isBoss ? 5 : isRare ? 4 : isMagic ? 3.5 : 2.5;
    ctx.fillStyle = isBoss ? theme.bossMinimap : isRare ? theme.rarityRare : isMagic ? theme.rarityMagic : theme.resHealth;
    ctx.fillRect(
      mp.x - size / 2,
      mp.y - size / 2,
      size,
      size
    );
  }

  for (const o of tick.otherPlayers ?? []) {
    const op = toMini(o.position.x, o.position.y);
    ctx.fillStyle = theme.allyCyan;
    ctx.beginPath();
    ctx.arc(op.x, op.y, 3, 0, Math.PI * 2);
    ctx.fill();
    ctx.fillStyle = theme.textPrimary;
    ctx.beginPath();
    ctx.arc(op.x, op.y, 1.1, 0, Math.PI * 2);
    ctx.fill();
  }

  const p = toMini(tick.player.position.x, tick.player.position.y);
  if (!isHub) {
    ctx.save();
    ctx.globalAlpha = 0.2;
    ctx.strokeStyle = theme.beneficialTeal;
    ctx.lineWidth = 1;
    ctx.beginPath();
    ctx.arc(p.x, p.y, 13 * scale, 0, Math.PI * 2);
    ctx.stroke();
    ctx.restore();
  }
  ctx.fillStyle = theme.beneficialTeal;
  ctx.beginPath();
  ctx.arc(p.x, p.y, 3, 0, Math.PI * 2);
  ctx.fill();
}

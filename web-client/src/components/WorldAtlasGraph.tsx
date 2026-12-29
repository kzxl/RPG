import { useMemo, useRef, useState, type KeyboardEvent } from "react";
import { Compass, HelpCircle, Lock, Shield, Skull, Users } from "lucide-react";
import type { CatalogResponse, PartyMemberDto } from "../api/types";
import { getBiomeLabel } from "../game/displayNames";
import { t, tServer, type UiLang } from "../i18n/uiText";
import { FallbackImage, WORLD_MAP_SOURCES } from "./FallbackImage";
import { useReducedEffects } from "./CharacterSelectScreen";

export type AtlasFilter = "all" | "campaign" | "endgame" | "bosses";

type AtlasMap = CatalogResponse["maps"][number];

export interface WorldAtlasGraphProps {
  maps: CatalogResponse["maps"];
  selectedAreaId: string;
  currentAreaId: string;
  unlockedWaypointIds: string[];
  clearedAreaIds: string[];
  playerLevel: number;
  areaPopulation: Record<string, number>;
  partyMembers: PartyMemberDto[];
  filter: AtlasFilter;
  searchTerm: string;
  lang: UiLang;
  onSelectArea: (areaId: string) => void;
  onNodeContextMenu?: (areaId: string, clientX: number, clientY: number) => void;
  /** Areas targeted by an active/tracked quest; each gets an indicator pin above its node. */
  questTargetAreaIds?: readonly string[];
  /** Area currently being zoomed into during a travel transition. */
  travelingToAreaId?: string | null;
}

const TOWN_AREA_IDS = ["AR04", "AR15", "AR16"];
const ACTIVE_QUEST_STATUSES = new Set(["Active", "ReadyToTurnIn"]);

function isTownMap(m: AtlasMap): boolean {
  return Boolean(m.isHub || TOWN_AREA_IDS.includes(m.id));
}

/**
 * Target areas of in-progress quests (Active / ReadyToTurnIn) plus an optional tracked quest target,
 * de-duplicated in first-seen order.
 */
export function deriveQuestPinAreaIds(
  quests: ReadonlyArray<{ status: string; targetAreaId?: string | null }> | undefined,
  trackedTargetAreaId?: string | null
): string[] {
  const out: string[] = [];
  const add = (id: string | null | undefined) => {
    if (id && !out.includes(id)) out.push(id);
  };
  add(trackedTargetAreaId);
  for (const q of quests ?? []) if (ACTIVE_QUEST_STATUSES.has(q.status)) add(q.targetAreaId);
  return out;
}

/** Teardrop map-pin path whose tip touches (x, tipY); the head floats above the medallion. */
export function questPinPath(x: number, tipY: number): string {
  const r = 5;
  const cy = tipY - 9;
  return `M ${x} ${tipY} L ${x - r * 0.8} ${cy + r * 0.6} A ${r} ${r} 0 1 1 ${x + r * 0.8} ${cy + r * 0.6} Z`;
}

/**
 * Canonical percentage coordinates on the 16:9 WORLD_MAP art (0..100 X, 0..100 Y),
 * matching the painted landmarks directly.
 */
export const ATLAS_NODE_POSITIONS: Readonly<Record<string, { x: number; y: number }>> = {
  AR01: { x: 9, y: 80 },
  AR02: { x: 12.5, y: 26 },
  AR03: { x: 50, y: 17 },
  AR04: { x: 14, y: 54 },
  AR05: { x: 33, y: 60 },
  AR06: { x: 30.5, y: 33 },
  AR07: { x: 53, y: 63 },
  AR08: { x: 51, y: 41 },
  AR09: { x: 84, y: 19 },
  AR10: { x: 69, y: 55 },
  AR11: { x: 66, y: 76 },
  AR12: { x: 82, y: 72 },
  AR13: { x: 88, y: 47 },
  AR14: { x: 92, y: 86 },
  AR15: { x: 27, y: 84 },
  AR16: { x: 69, y: 36 },
};

export interface AtlasLabelLayout {
  placement: "bottom" | "top";
  align: "center" | "left" | "right";
}

/**
 * Per-node label placement overrides so edge labels never clip and AR01 stays
 * clear of the bottom-left Legend control and AR15 in both EN and VI.
 */
export const ATLAS_LABEL_LAYOUT: Readonly<Record<string, AtlasLabelLayout>> = {
  AR01: { placement: "top", align: "left" },
  AR02: { placement: "bottom", align: "left" },
  AR04: { placement: "bottom", align: "left" },
  AR09: { placement: "bottom", align: "right" },
  AR13: { placement: "bottom", align: "right" },
  AR14: { placement: "bottom", align: "right" },
};

const DEFAULT_LABEL_LAYOUT: AtlasLabelLayout = { placement: "bottom", align: "center" };

const SVG_W = 1600;
const SVG_H = 900;

const FALLBACK_LINKS: Array<readonly [string, string]> = [
  ["AR01", "AR04"],
  ["AR04", "AR05"],
  ["AR05", "AR06"],
  ["AR06", "AR04"],
  ["AR04", "AR02"],
  ["AR02", "AR07"],
  ["AR07", "AR08"],
  ["AR08", "AR03"],
  ["AR03", "AR04"],
  ["AR04", "AR09"],
  ["AR09", "AR10"],
  ["AR09", "AR11"],
  ["AR09", "AR12"],
  ["AR09", "AR13"],
  ["AR10", "AR14"],
  ["AR11", "AR14"],
  ["AR12", "AR14"],
  ["AR13", "AR14"],
  ["AR14", "AR04"],
  ["AR04", "AR15"], ["AR15", "AR02"], ["AR15", "AR07"], ["AR15", "AR08"],
  ["AR04", "AR16"], ["AR16", "AR08"], ["AR16", "AR03"], ["AR16", "AR09"], ["AR16", "AR10"],
];

function isPinnacle(m: AtlasMap): boolean {
  return m.isPinnacle ?? m.id === "AR14";
}

function clampPct(v: number, min: number, max: number): number {
  return Math.max(min, Math.min(max, v));
}

function resolvePositions(maps: AtlasMap[]): Record<string, { x: number; y: number }> {
  const positions: Record<string, { x: number; y: number }> = {};
  let extra = 0;
  for (const m of maps) {
    const tablePos = ATLAS_NODE_POSITIONS[m.id];
    if (tablePos) {
      positions[m.id] = tablePos;
      continue;
    }
    if (typeof m.atlasX === "number" && typeof m.atlasY === "number" && (m.atlasX > 0 || m.atlasY > 0)) {
      positions[m.id] = {
        x: clampPct((m.atlasX / 580) * 100, 8, 92),
        y: clampPct((m.atlasY / 430) * 100, 12, 86),
      };
      continue;
    }
    const col = extra % 5;
    const row = Math.floor(extra / 5);
    extra += 1;
    positions[m.id] = {
      x: clampPct(14 + col * 18, 10, 90),
      y: clampPct(84 - row * 16, 16, 86),
    };
  }
  return positions;
}

export function buildAtlasEdges(maps: AtlasMap[]): Array<readonly [string, string]> {
  const ids = new Set(maps.map((m) => m.id));
  const seen = new Set<string>();
  const edges: Array<readonly [string, string]> = [];
  const stranded: string[] = [];
  function add(a: string, b: string) {
    if (a === b || !ids.has(a) || !ids.has(b)) return;
    const key = a < b ? `${a}|${b}` : `${b}|${a}`;
    if (seen.has(key)) return;
    seen.add(key);
    edges.push([a, b]);
  }
  for (const m of maps) {
    const exits = m.exits ?? [];
    if (exits.length === 0) stranded.push(m.id);
    else for (const exit of exits) add(m.id, exit);
  }
  for (const [a, b] of FALLBACK_LINKS) {
    if (edges.length === 0 || stranded.includes(a) || stranded.includes(b)) add(a, b);
  }
  return edges;
}

/** Shortest node sequence from `fromId` to `toId` along undirected atlas roads. */
export function findAtlasRoute(
  edges: ReadonlyArray<readonly [string, string]>,
  fromId: string,
  toId: string
): string[] {
  if (!fromId || !toId || fromId === toId) return [];
  const adj = new Map<string, string[]>();
  for (const [a, b] of edges) {
    if (!adj.has(a)) adj.set(a, []);
    if (!adj.has(b)) adj.set(b, []);
    adj.get(a)!.push(b);
    adj.get(b)!.push(a);
  }
  const visited = new Set<string>([fromId]);
  const parent = new Map<string, string>();
  const queue: string[] = [fromId];
  while (queue.length > 0) {
    const curr = queue.shift()!;
    if (curr === toId) {
      const path: string[] = [];
      let node: string | undefined = toId;
      while (node) {
        path.push(node);
        node = parent.get(node);
      }
      return path.reverse();
    }
    for (const next of adj.get(curr) ?? []) {
      if (visited.has(next)) continue;
      visited.add(next);
      parent.set(next, curr);
      queue.push(next);
    }
  }
  return [];
}

/**
 * Finds the nearest neighboring area medallion in the pressed arrow-key direction.
 * Exported so keyboard reachability across all 16 areas can be verified directly.
 */
export function findDirectionalAtlasTarget(
  positions: Readonly<Record<string, { x: number; y: number }>>,
  areaIds: readonly string[],
  fromId: string,
  key: string
): string | null {
  const dir =
    key === "ArrowRight"
      ? { x: 1, y: 0 }
      : key === "ArrowLeft"
        ? { x: -1, y: 0 }
        : key === "ArrowDown"
          ? { x: 0, y: 1 }
          : key === "ArrowUp"
            ? { x: 0, y: -1 }
            : null;
  if (!dir) return null;
  const origin = positions[fromId];
  if (!origin) return null;

  let bestId: string | null = null;
  let bestScore = Infinity;
  for (const id of areaIds) {
    if (id === fromId) continue;
    const pos = positions[id];
    if (!pos) continue;
    const dx = pos.x - origin.x;
    const dy = pos.y - origin.y;
    const proj = dx * dir.x + dy * dir.y;
    if (proj <= 1) continue;
    const perp = Math.abs(dx * -dir.y + dy * dir.x);
    const score = proj + perp * 2.1;
    if (score < bestScore) {
      bestScore = score;
      bestId = id;
    }
  }
  return bestId;
}

function edgeKey(a: string, b: string): string {
  return a < b ? `${a}|${b}` : `${b}|${a}`;
}

function buildCurvedRoadPath(
  a: { x: number; y: number },
  b: { x: number; y: number },
  bendSign: number
): string {
  const x1 = (a.x / 100) * SVG_W;
  const y1 = (a.y / 100) * SVG_H;
  const x2 = (b.x / 100) * SVG_W;
  const y2 = (b.y / 100) * SVG_H;
  const dx = x2 - x1;
  const dy = y2 - y1;
  const dist = Math.hypot(dx, dy) || 1;
  const offset = Math.min(54, Math.max(16, dist * 0.14)) * bendSign;
  const cx = (x1 + x2) / 2 - (dy / dist) * offset;
  const cy = (y1 + y2) / 2 + (dx / dist) * offset;
  return `M ${x1.toFixed(1)} ${y1.toFixed(1)} Q ${cx.toFixed(1)} ${cy.toFixed(1)} ${x2.toFixed(1)} ${y2.toFixed(1)}`;
}

function levelClass(recommendedLevel: number, playerLevel: number): string {
  const delta = recommendedLevel - playerLevel;
  if (delta <= -3) return "level-easy";
  if (delta >= 3) return "level-danger";
  return "level-match";
}

function getLocalizedMapName(m: AtlasMap, lang: UiLang): string {
  const key = m.nameKey ?? `loc.map.${m.id.toLowerCase()}.name`;
  return tServer(lang, key, m.name);
}

function matchesAtlas(m: AtlasMap, filter: AtlasFilter, searchTerm: string, lang: UiLang): boolean {
  if (filter === "campaign" && m.kind !== "Campaign" && m.kind !== "Dungeon") return false;
  if (filter === "endgame" && m.kind !== "EndgameMap") return false;
  if (filter === "bosses" && !m.bossId) return false;
  const term = searchTerm.trim().toLowerCase();
  if (!term) return true;
  const shown = getLocalizedMapName(m, lang).toLowerCase();
  return (
    m.id.toLowerCase().includes(term) ||
    shown.includes(term) ||
    m.name.toLowerCase().includes(term) ||
    m.tileset.toLowerCase().includes(term) ||
    getBiomeLabel(m.tileset, lang).toLowerCase().includes(term)
  );
}

export function WorldAtlasGraph(props: WorldAtlasGraphProps) {
  const {
    maps,
    selectedAreaId,
    currentAreaId,
    unlockedWaypointIds,
    clearedAreaIds,
    playerLevel,
    areaPopulation,
    partyMembers,
    filter,
    searchTerm,
    lang,
    onSelectArea,
    onNodeContextMenu,
    questTargetAreaIds,
    travelingToAreaId = null,
  } = props;

  const [legendOpen, setLegendOpen] = useState(false);
  const reducedEffects = useReducedEffects();
  const buttonRefs = useRef<Record<string, HTMLButtonElement | null>>({});

  const positions = useMemo(() => resolvePositions(maps), [maps]);
  const edges = useMemo(() => buildAtlasEdges(maps), [maps]);
  const unlockedIds = useMemo(() => new Set(unlockedWaypointIds), [unlockedWaypointIds]);
  const clearedIds = useMemo(() => new Set(clearedAreaIds), [clearedAreaIds]);
  const partyAreas = useMemo(() => new Set(partyMembers.map((pm) => pm.areaId)), [partyMembers]);
  const questAreas = useMemo(() => new Set(questTargetAreaIds ?? []), [questTargetAreaIds]);

  const routeTargetId = travelingToAreaId || selectedAreaId;
  const routeNodeIds = useMemo(
    () => findAtlasRoute(edges, currentAreaId, routeTargetId),
    [edges, currentAreaId, routeTargetId]
  );

  const routeEdgeKeys = useMemo(() => {
    const keys = new Set<string>();
    for (let i = 0; i < routeNodeIds.length - 1; i++) {
      keys.add(edgeKey(routeNodeIds[i], routeNodeIds[i + 1]));
    }
    return keys;
  }, [routeNodeIds]);

  const routeSegments = useMemo(() => {
    const segments: Array<{ key: string; d: string }> = [];
    for (let i = 0; i < routeNodeIds.length - 1; i++) {
      const from = routeNodeIds[i];
      const to = routeNodeIds[i + 1];
      const a = positions[from];
      const b = positions[to];
      if (!a || !b) continue;
      const canonicalFlip = from < to ? 1 : -1;
      const hashSign = (from.charCodeAt(from.length - 1) + to.charCodeAt(to.length - 1)) % 2 === 0 ? 1 : -1;
      segments.push({
        key: `route-${from}-${to}`,
        d: buildCurvedRoadPath(a, b, hashSign * canonicalFlip),
      });
    }
    return segments;
  }, [routeNodeIds, positions]);

  // Show the full 16:9 painted map cleanly at rest so edge labels never clip;
  // zoom smoothly into the destination landmark during travel transitions.
  const focusPos = positions[routeTargetId] ?? { x: 50, y: 50 };
  const isTravelZoom = Boolean(travelingToAreaId) && !reducedEffects;
  const zoomScale = isTravelZoom ? 1.32 : 1;
  const panX = isTravelZoom ? clampPct((50 - focusPos.x) * 0.7, -11.5, 11.5) : 0;
  const panY = isTravelZoom ? clampPct((50 - focusPos.y) * 0.7, -11.5, 11.5) : 0;

  const legend = [
    { label: t(lang, "current"), cls: "legend-current" },
    { label: t(lang, "atlasUnlocked"), cls: "legend-unlocked" },
    { label: t(lang, "locked"), cls: "legend-locked" },
    { label: t(lang, "bossActive"), cls: "legend-boss-active" },
    { label: t(lang, "bossCleared"), cls: "legend-boss-cleared" },
    { label: t(lang, "zoneQuestHere"), cls: "legend-quest" },
    { label: t(lang, "party"), cls: "legend-party" },
    { label: t(lang, "pinnacle"), cls: "legend-pinnacle" },
  ];

  function handleNodeArrowKey(e: KeyboardEvent<HTMLButtonElement>, areaId: string) {
    const bestId = findDirectionalAtlasTarget(
      positions,
      maps.map((m) => m.id),
      areaId,
      e.key
    );
    if (bestId) {
      e.preventDefault();
      onSelectArea(bestId);
      buttonRefs.current[bestId]?.focus();
    }
  }

  return (
    <div
      className={[
        "atlas-canvas-wrap",
        isTravelZoom ? "is-travel-zoom" : "",
        reducedEffects ? "is-reduced-effects" : "",
      ]
        .filter(Boolean)
        .join(" ")}
    >
      <div className="atlas-backdrop" aria-hidden="true">
        <FallbackImage
          className="atlas-backdrop-image"
          sources={WORLD_MAP_SOURCES}
          alt=""
          aria-hidden="true"
        />
        <div className="atlas-backdrop-scrim" />
      </div>

      <div className="atlas-stage" role="region" aria-label={t(lang, "worldAtlas")}>
        <div
          className={`atlas-viewport ${isTravelZoom ? "is-traveling" : ""}`}
          style={{
            transform: `translate3d(${panX.toFixed(2)}%, ${panY.toFixed(2)}%, 0) scale(${zoomScale})`,
          }}
        >
          <FallbackImage
            className="atlas-bg-image"
            sources={WORLD_MAP_SOURCES}
            alt=""
            aria-hidden="true"
          />
          <div className="atlas-bg-vignette" aria-hidden="true" />

          <svg
            className="atlas-roads-svg"
            viewBox={`0 0 ${SVG_W} ${SVG_H}`}
            preserveAspectRatio="none"
            aria-hidden="true"
          >
            {edges.map(([from, to]) => {
              const a = positions[from];
              const b = positions[to];
              if (!a || !b) return null;
              const hashSign = (from.charCodeAt(from.length - 1) + to.charCodeAt(to.length - 1)) % 2 === 0 ? 1 : -1;
              const d = buildCurvedRoadPath(a, b, hashSign);
              const isSelectedAdj = from === selectedAreaId || to === selectedAreaId;
              const isOnRoute = routeEdgeKeys.has(edgeKey(from, to));
              const open = unlockedIds.has(from) && unlockedIds.has(to);
              return (
                <path
                  key={`${from}|${to}`}
                  d={d}
                  className={[
                    "atlas-road",
                    open ? "unlocked" : "",
                    isSelectedAdj ? "is-adjacent" : "",
                    isOnRoute ? "is-route" : "",
                  ]
                    .filter(Boolean)
                    .join(" ")}
                />
              );
            })}

            {routeSegments.map((seg) => (
              <g key={seg.key} className={`atlas-route-group ${isTravelZoom ? "is-traveling" : ""}`}>
                <path d={seg.d} className="atlas-route-glow" />
                <path d={seg.d} className="atlas-route-flow" />
              </g>
            ))}
          </svg>

          {maps.map((m) => {
            const pos = positions[m.id];
            if (!pos) return null;
            const unlocked = unlockedIds.has(m.id);
            const isCurrent = m.id === currentAreaId;
            const selected = m.id === selectedAreaId;
            const partyHere = partyAreas.has(m.id);
            const cleared = clearedIds.has(m.id);
            const online = areaPopulation[m.id] ?? 0;
            const dimmed = !matchesAtlas(m, filter, searchTerm, lang);
            const displayName = getLocalizedMapName(m, lang);
            const questHere = questAreas.has(m.id);
            const labelLayout = ATLAS_LABEL_LAYOUT[m.id] ?? DEFAULT_LABEL_LAYOUT;

            const ariaLabel = [
              displayName,
              questHere ? t(lang, "zoneQuestHere") : "",
              `${t(lang, "area")} Lv.${m.recommendedLevel}`,
              isPinnacle(m) && m.bossId ? t(lang, "pinnacle") : "",
              isCurrent ? t(lang, "here") : "",
              !unlocked ? t(lang, "locked") : "",
              partyHere ? t(lang, "partyHere") : "",
              m.bossId ? (cleared ? t(lang, "bossCleared") : t(lang, "bossActive")) : "",
            ]
              .filter(Boolean)
              .join(" - ");

            // Primary state for the compact 18-20px seal inside the label strip.
            const sealState = isCurrent
              ? "current"
              : !unlocked
                ? "locked"
                : questHere
                  ? "quest"
                  : m.bossId
                    ? cleared
                      ? "boss-cleared"
                      : "boss-active"
                    : partyHere
                      ? "party"
                      : "unlocked";

            const sealClass = [
              "atlas-state-seal",
              `is-${sealState}`,
              isPinnacle(m) ? "pinnacle" : "",
              isTownMap(m) ? "town" : "",
            ]
              .filter(Boolean)
              .join(" ");

            const labelClass = [
              "atlas-place-label",
              `is-place-${labelLayout.placement}`,
              `is-align-${labelLayout.align}`,
            ].join(" ");

            return (
              <button
                key={m.id}
                ref={(el) => {
                  buttonRefs.current[m.id] = el;
                }}
                type="button"
                className={`atlas-node-hit${dimmed ? " dimmed" : ""}`}
                data-locked={!unlocked ? "true" : undefined}
                data-selected={selected ? "true" : undefined}
                data-current={isCurrent ? "true" : undefined}
                aria-label={ariaLabel}
                aria-pressed={selected}
                title={`${displayName} (Lv.${m.recommendedLevel})`}
                style={{ left: `${pos.x}%`, top: `${pos.y}%` }}
                onClick={() => onSelectArea(m.id)}
                onContextMenu={(event) => {
                  if (!onNodeContextMenu) return;
                  event.preventDefault();
                  onNodeContextMenu(m.id, event.clientX, event.clientY);
                }}
                onKeyDown={(event) => handleNodeArrowKey(event, m.id)}
              >
                {/* Invisible hit area over the painted landmark with subtle diegetic state effects */}
                {!unlocked && <span className="atlas-place-veil" aria-hidden="true" />}
                <span className="atlas-place-glow" aria-hidden="true" />
                {selected && <span className="atlas-ground-ring" aria-hidden="true" />}
                {isCurrent && <span className="atlas-current-pulse" aria-hidden="true" />}

                {/* Compact label strip with 19px state seal + name + small level */}
                <span className={labelClass}>
                  <span className={sealClass} aria-hidden="true">
                    {sealState === "current" ? (
                      <Compass size={11} />
                    ) : sealState === "locked" ? (
                      <Lock size={10} />
                    ) : sealState === "quest" ? (
                      <span className="atlas-seal-bang">!</span>
                    ) : sealState === "boss-active" ? (
                      <Skull size={10} />
                    ) : sealState === "boss-cleared" ? (
                      <Shield size={10} />
                    ) : sealState === "party" ? (
                      <Users size={10} />
                    ) : (
                      <span className="atlas-seal-diamond" />
                    )}
                    {questHere && sealState !== "quest" && (
                      <span className="atlas-seal-pip is-quest" />
                    )}
                    {partyHere && sealState !== "party" && (
                      <span className="atlas-seal-pip is-party" />
                    )}
                  </span>

                  <span className="atlas-label-text">
                    <span className="atlas-place-name">{displayName}</span>
                    <span className="atlas-place-sub tabular">
                      <span className={`atlas-place-level ${levelClass(m.recommendedLevel, playerLevel)}`}>
                        Lv.{m.recommendedLevel}
                      </span>
                      {online > 0 && <span className="atlas-place-pop">· {online}</span>}
                    </span>
                  </span>
                </span>
              </button>
            );
          })}
        </div>

        {/* Legend Popover Toggle in Bottom-Left Corner */}
        <div className="atlas-legend-anchor">
          <button
            type="button"
            className={`btn btn-sm atlas-legend-btn ${legendOpen ? "active" : ""}`}
            aria-expanded={legendOpen}
            aria-controls="atlas-legend-popover"
            onClick={() => setLegendOpen((v) => !v)}
          >
            <HelpCircle size={13} />
            <span>{t(lang, "atlasLegend")}</span>
          </button>

          {legendOpen && (
            <div id="atlas-legend-popover" className="atlas-legend-popover" role="region" aria-label={t(lang, "atlasLegend")}>
              {legend.map((item) => (
                <span key={item.label} className="atlas-legend-item">
                  <span aria-hidden="true" className={`atlas-legend-dot ${item.cls}`} />
                  <span>{item.label}</span>
                </span>
              ))}
            </div>
          )}
        </div>
      </div>
    </div>
  );
}

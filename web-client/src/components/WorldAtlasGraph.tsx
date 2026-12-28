import { useMemo } from "react";
import type { CatalogResponse, PartyMemberDto } from "../api/types";
import { getBiomeLabel } from "../game/displayNames";
import { t, tServer, type UiLang } from "../i18n/uiText";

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

/** Teardrop map-pin path whose tip touches (x, tipY); the head floats above the node box. */
export function questPinPath(x: number, tipY: number): string {
  const r = 5;
  const cy = tipY - 9;
  return `M ${x} ${tipY} L ${x - r * 0.8} ${cy + r * 0.6} A ${r} ${r} 0 1 1 ${x + r * 0.8} ${cy + r * 0.6} Z`;
}

const NODE_W = 86;
const NODE_H = 42;
const VIEW_W = 580;
const GRID_COLS = 5;
const GRID_ORIGIN_X = 68;
const GRID_ORIGIN_Y = 408;
const GRID_STEP_X = 114;
const GRID_STEP_Y = 46;

const FIXED_CENTERS: Record<string, { x: number; y: number }> = {
  AR01: { x: 64, y: 100 },
  AR02: { x: 168, y: 100 },
  AR03: { x: 292, y: 118 },
  AR04: { x: 198, y: 215 },
  AR15: { x: 120, y: 174 },
  AR16: { x: 348, y: 166 },
  AR05: { x: 70, y: 292 },
  AR06: { x: 168, y: 352 },
  AR07: { x: 264, y: 326 },
  AR08: { x: 318, y: 236 },
  AR09: { x: 404, y: 88 },
  AR10: { x: 440, y: 174 },
  AR11: { x: 440, y: 266 },
  AR12: { x: 526, y: 134 },
  AR13: { x: 526, y: 304 },
  AR14: { x: 404, y: 354 },
};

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

function resolveCenters(maps: AtlasMap[]): Record<string, { x: number; y: number }> {
  const centers: Record<string, { x: number; y: number }> = {};
  let extra = 0;
  for (const m of maps) {
    if (typeof m.atlasX === "number" && typeof m.atlasY === "number" && (m.atlasX > 0 || m.atlasY > 0)) {
      centers[m.id] = { x: m.atlasX, y: m.atlasY };
      continue;
    }
    const fixed = FIXED_CENTERS[m.id];
    if (fixed) {
      centers[m.id] = fixed;
      continue;
    }
    const col = extra % GRID_COLS;
    const row = Math.floor(extra / GRID_COLS);
    extra += 1;
    centers[m.id] = {
      x: Math.min(VIEW_W - NODE_W / 2 - 2, GRID_ORIGIN_X + col * GRID_STEP_X),
      y: Math.max(NODE_H / 2 + 2, GRID_ORIGIN_Y - row * GRID_STEP_Y),
    };
  }
  return centers;
}

function buildEdges(maps: AtlasMap[]): Array<readonly [string, string]> {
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

function truncateLine(line: string, maxChars: number): string {
  return line.length > maxChars ? `${line.slice(0, maxChars - 1)}…` : line;
}

function splitNameLines(name: string): [string, string | null] {
  const trimmed = name.trim();
  const maxPerLine = 13;
  if (trimmed.length <= maxPerLine) return [trimmed, null];
  const words = trimmed.split(/\s+/);
  let line1 = "";
  let line2 = "";
  for (const w of words) {
    if (!line2 && (line1.length === 0 || `${line1} ${w}`.length <= maxPerLine)) {
      line1 = line1 ? `${line1} ${w}` : w;
    } else {
      line2 = line2 ? `${line2} ${w}` : w;
    }
  }
  return [truncateLine(line1, maxPerLine), line2 ? truncateLine(line2, maxPerLine) : null];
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
  } = props;

  const centers = useMemo(() => resolveCenters(maps), [maps]);
  const edges = useMemo(() => buildEdges(maps), [maps]);
  const unlockedIds = useMemo(() => new Set(unlockedWaypointIds), [unlockedWaypointIds]);
  const clearedIds = useMemo(() => new Set(clearedAreaIds), [clearedAreaIds]);
  const partyAreas = useMemo(() => new Set(partyMembers.map((pm) => pm.areaId)), [partyMembers]);
  const questAreas = useMemo(() => new Set(questTargetAreaIds ?? []), [questTargetAreaIds]);

  const regionLabels = [
    { x: 198, y: 178, label: t(lang, "regionHub") },
    { x: 152, y: 58, label: t(lang, "regionCampaign") },
    { x: 408, y: 46, label: t(lang, "regionEndgame") },
    { x: 526, y: 92, label: t(lang, "regionPinnacle") },
  ];

  const legend = [
    { label: t(lang, "current"), cls: "legend-current" },
    { label: t(lang, "party"), cls: "legend-party" },
    { label: t(lang, "bossActive"), cls: "legend-boss-active" },
    { label: t(lang, "bossCleared"), cls: "legend-boss-cleared" },
    { label: t(lang, "pinnacle"), cls: "legend-pinnacle" },
    { label: t(lang, "locked"), cls: "legend-locked" },
  ];

  return (
    <div className="atlas-canvas-wrap">
      <svg className="atlas-svg" viewBox={`0 0 ${VIEW_W} 430`} role="img" aria-label={t(lang, "worldAtlas")}>
        <defs>
          <radialGradient id="atlasVignette" cx="50%" cy="50%" r="65%">
            <stop offset="0%" stopColor="var(--bg-canvas)" stopOpacity="0.28" />
            <stop offset="68%" stopColor="var(--bg-canvas)" stopOpacity="0.52" />
            <stop offset="100%" stopColor="var(--bg-canvas)" stopOpacity="0.82" />
          </radialGradient>
        </defs>
        <image
          className="atlas-bg-image"
          href="/assets/ui/UI_WORLD_ATLAS_MAP.png"
          x="0"
          y="0"
          width={VIEW_W}
          height="430"
          preserveAspectRatio="xMidYMid slice"
        />
        <rect x="0" y="0" width={VIEW_W} height="430" fill="url(#atlasVignette)" pointerEvents="none" />
        {regionLabels.map((region) => (
          <text key={region.label} className="atlas-region-label" x={region.x} y={region.y} textAnchor="middle">
            {region.label}
          </text>
        ))}

        {edges.map(([from, to]) => {
          const a = centers[from];
          const b = centers[to];
          if (!a || !b) return null;
          const open = unlockedIds.has(from) && unlockedIds.has(to);
          return (
            <line key={`${from}|${to}`} className={`atlas-edge${open ? " unlocked" : ""}`} x1={a.x} y1={a.y} x2={b.x} y2={b.y} />
          );
        })}

        {maps.map((m) => {
          const c = centers[m.id];
          if (!c) return null;
          const unlocked = unlockedIds.has(m.id);
          const isCurrent = m.id === currentAreaId;
          const selected = m.id === selectedAreaId;
          const partyHere = partyAreas.has(m.id);
          const cleared = clearedIds.has(m.id);
          const online = areaPopulation[m.id] ?? 0;
          const dimmed = !matchesAtlas(m, filter, searchTerm, lang);
          const displayName = getLocalizedMapName(m, lang);
          const [line1, line2] = splitNameLines(displayName);
          const questHere = questAreas.has(m.id);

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

          return (
            <g
              key={m.id}
              role="button"
              tabIndex={0}
              className={`atlas-node-hit${dimmed ? " dimmed" : ""}`}
              aria-label={ariaLabel}
              onClick={() => onSelectArea(m.id)}
              onContextMenu={(event) => {
                if (!onNodeContextMenu) return;
                event.preventDefault();
                onNodeContextMenu(m.id, event.clientX, event.clientY);
              }}
              onKeyDown={(event) => {
                if (event.key !== "Enter" && event.key !== " ") return;
                event.preventDefault();
                onSelectArea(m.id);
              }}
            >
              <title>{`${displayName} (Lv.${m.recommendedLevel})`}</title>
              <rect
                className={[
                  "atlas-node-box",
                  unlocked ? "unlocked" : "",
                  isPinnacle(m) ? "pinnacle" : "",
                  isTownMap(m) ? "town" : "",
                  questHere ? "quest-target" : "",
                  isCurrent ? "current" : "",
                  selected ? "selected" : "",
                ]
                  .filter(Boolean)
                  .join(" ")}
                x={c.x - NODE_W / 2}
                y={c.y - NODE_H / 2}
                width={NODE_W}
                height={NODE_H}
                rx="6"
              />
              {questHere && (
                <g className="atlas-quest-pin" aria-hidden="true">
                  <path
                    d={questPinPath(c.x, c.y - NODE_H / 2)}
                    fill="var(--text-gold)"
                    stroke="var(--bg-canvas)"
                    strokeWidth="1"
                  />
                  <text x={c.x} y={c.y - NODE_H / 2 - 7} textAnchor="middle" fontSize="7" fontWeight="800" fill="var(--bg-canvas)">
                    !
                  </text>
                </g>
              )}
              {partyHere && <circle cx={c.x - NODE_W / 2 + 7} cy={c.y - NODE_H / 2 + 7} r="3.2" fill="var(--text-gold)" />}
              {m.bossId && (
                <circle
                  cx={c.x + NODE_W / 2 - 7}
                  cy={c.y - NODE_H / 2 + 7}
                  r="3.2"
                  fill={cleared ? "var(--text-success)" : "var(--text-danger)"}
                />
              )}
              <text x={c.x} y={c.y - (line2 ? 7 : 3)} textAnchor="middle" fontSize="8.5" fontWeight="600" fill="var(--text-primary)">
                {line1}
              </text>
              {line2 && (
                <text x={c.x} y={c.y + 3} textAnchor="middle" fontSize="8" fill="var(--text-secondary)">
                  {line2}
                </text>
              )}
              <text className={levelClass(m.recommendedLevel, playerLevel)} fill="currentColor" x={c.x} y={c.y + 15} textAnchor="middle" fontSize="8.5" fontWeight="700">
                Lv.{m.recommendedLevel}
              </text>
              {online > 0 && (
                <text x={c.x + NODE_W / 2 - 5} y={c.y + NODE_H / 2 - 4} textAnchor="end" fontSize="8" fill="var(--text-primary)">
                  {online}
                </text>
              )}
            </g>
          );
        })}
      </svg>

      <div className="atlas-legend">
        {legend.map((item) => (
          <span key={item.label} className="inline-icon-row">
            <span aria-hidden="true" className={`atlas-legend-dot ${item.cls}`} />
            {item.label}
          </span>
        ))}
      </div>
    </div>
  );
}

import { useMemo, useState } from "react";
import { api } from "../api/client";
import type { CatalogResponse, InventoryAndBuildSnapshot } from "../api/types";
import { getImageUrlForAsset, getSupportUrl } from "../game/assetLoader";
import {
  getDamageTypeLabel,
  getFishboneNodeDescription,
  getFishboneNodeName,
  getSkillDescription,
  getSkillDisplayName,
  getSupportDescription,
  getSupportDisplayName,
  isSupportCompatibleWithSkill,
} from "../game/displayNames";
import { formatApiError, formatStatusToast, type UiLang, t } from "../i18n/uiText";
import { PassiveTreeCanvas } from "./PassiveTreeCanvas";

type Passive = CatalogResponse["passiveNodes"][number];
type Fishbone = CatalogResponse["fishboneNodes"][number];

const SLOTS_8 = [1, 2, 3, 4, 5, 6, 7, 8] as const;

// ---------------------------------------------------------------- Fishbone SVG connectors

type FishboneLane = "UpperBranch" | "CenterTrunk" | "LowerBranch";
type FishboneLayoutNode = Pick<Fishbone, "id" | "lane" | "columnIndex" | "parentNodeId" | "exclusiveWithNodeId">;

export const FISHBONE_SVG = { padX: 22, colStep: 64, laneStep: 30, padY: 16, nodeR: 7 } as const;

const LANE_ROW: Record<FishboneLane, number> = { UpperBranch: 0, CenterTrunk: 1, LowerBranch: 2 };

/** Diagram-space center of a Fishbone node: x by column, y by lane (upper / trunk / lower). */
export function fishboneNodePosition(node: Pick<Fishbone, "lane" | "columnIndex">): { x: number; y: number } {
  const row = LANE_ROW[node.lane as FishboneLane] ?? 1;
  const col = Math.max(0, node.columnIndex || 0);
  return { x: FISHBONE_SVG.padX + col * FISHBONE_SVG.colStep, y: FISHBONE_SVG.padY + row * FISHBONE_SVG.laneStep };
}

export interface FishboneConnector {
  kind: "parent" | "exclusive";
  key: string;
  fromId: string;
  toId: string;
  x1: number;
  y1: number;
  x2: number;
  y2: number;
  /** parent: both ends ranked; exclusive: one side is ranked (the other is locked out). */
  active: boolean;
}

/**
 * Connector lines for one core's Fishbone: solid parent→child prerequisite links and dashed
 * mutual-exclusion links (one per unordered pair). Links to nodes outside `nodes` are skipped.
 */
export function buildFishboneConnectors(nodes: readonly FishboneLayoutNode[], ranks: Readonly<Record<string, number>>): FishboneConnector[] {
  const byId = new Map(nodes.map((n) => [n.id, n]));
  const out: FishboneConnector[] = [];
  const seenExclusive = new Set<string>();
  const ranked = (id: string) => (ranks[id] ?? 0) > 0;
  for (const n of nodes) {
    const to = fishboneNodePosition(n);
    const parent = n.parentNodeId ? byId.get(n.parentNodeId) : undefined;
    if (parent && parent.id !== n.id) {
      const from = fishboneNodePosition(parent);
      out.push({ kind: "parent", key: `p:${parent.id}>${n.id}`, fromId: parent.id, toId: n.id, x1: from.x, y1: from.y, x2: to.x, y2: to.y, active: ranked(parent.id) && ranked(n.id) });
    }
    const other = n.exclusiveWithNodeId ? byId.get(n.exclusiveWithNodeId) : undefined;
    if (other && other.id !== n.id) {
      const pairKey = n.id < other.id ? `${n.id}|${other.id}` : `${other.id}|${n.id}`;
      if (!seenExclusive.has(pairKey)) {
        seenExclusive.add(pairKey);
        const b = fishboneNodePosition(other);
        out.push({ kind: "exclusive", key: `x:${pairKey}`, fromId: n.id, toId: other.id, x1: to.x, y1: to.y, x2: b.x, y2: b.y, active: ranked(n.id) !== ranked(other.id) });
      }
    }
  }
  return out;
}

function FishboneConnectorMap({ nodes, ranks, label, lang }: { nodes: Fishbone[]; ranks: Record<string, number>; label: string; lang: UiLang }) {
  const connectors = useMemo(() => buildFishboneConnectors(nodes, ranks), [nodes, ranks]);
  if (nodes.length === 0) return null;
  const maxCol = nodes.reduce((m, n) => Math.max(m, n.columnIndex || 0), 0);
  const width = FISHBONE_SVG.padX * 2 + maxCol * FISHBONE_SVG.colStep;
  const height = FISHBONE_SVG.padY * 2 + 2 * FISHBONE_SVG.laneStep;
  const trunkY = FISHBONE_SVG.padY + FISHBONE_SVG.laneStep;
  return (
    <svg className="fishbone-connector-map" viewBox={`0 0 ${width} ${height}`} role="img" aria-label={label} preserveAspectRatio="xMinYMid meet" style={{ display: "block", width: "100%", maxHeight: 96 }}>
      <line x1={FISHBONE_SVG.padX / 2} y1={trunkY} x2={width - FISHBONE_SVG.padX / 2} y2={trunkY} stroke="var(--border-subtle)" strokeWidth="1" opacity="0.5" />
      {connectors.map((c) => (
        <line
          key={c.key}
          className={`fishbone-link ${c.kind}${c.active ? " active" : ""}`}
          x1={c.x1}
          y1={c.y1}
          x2={c.x2}
          y2={c.y2}
          stroke={c.kind === "exclusive" ? "var(--text-danger)" : c.active ? "var(--border-gold)" : "var(--border-strong)"}
          strokeWidth={c.kind === "exclusive" ? 1.2 : c.active ? 2.2 : 1.6}
          strokeDasharray={c.kind === "exclusive" ? "4 3" : undefined}
          strokeLinecap="round"
          opacity={c.kind === "exclusive" && !c.active ? 0.6 : 1}
        />
      ))}
      {nodes.map((n) => {
        const p = fishboneNodePosition(n);
        const rank = ranks[n.id] ?? 0;
        return (
          <g key={n.id}>
            <title>{`${getFishboneNodeName(n, lang)} ${rank}/${n.maxRank}`}</title>
            <circle
              cx={p.x}
              cy={p.y}
              r={FISHBONE_SVG.nodeR}
              fill={rank > 0 ? "var(--text-gold)" : "var(--bg-elevated)"}
              stroke={rank >= n.maxRank ? "var(--interactable-gold)" : "var(--border-gold)"}
              strokeWidth="1.4"
            />
          </g>
        );
      })}
    </svg>
  );
}

function sameStringSet(a: string[], b: string[]): boolean {
  if (a.length !== b.length) return false;
  const setA = new Set(a);
  return b.every((item) => setA.has(item));
}

export function PassiveTreeGraph({
  nodes,
  allocatedIds,
  unspentPoints,
  totalPointsEarned,
  characterLevel,
  busy,
  onAllocate,
  onRefund,
  onUndo,
  lang = "en",
}: {
  nodes: Passive[];
  allocatedIds: string[];
  unspentPoints: number;
  totalPointsEarned?: number;
  characterLevel?: number;
  busy: boolean;
  onAllocate: (id: string) => void;
  onRefund?: (id: string) => void;
  onUndo?: () => void;
  lang?: UiLang;
}) {
  return (
    <PassiveTreeCanvas
      nodes={nodes}
      allocatedIds={allocatedIds}
      unspentPoints={unspentPoints}
      totalPointsEarned={totalPointsEarned}
      characterLevel={characterLevel}
      busy={busy}
      onAllocate={onAllocate}
      onRefund={onRefund}
      onUndo={onUndo}
      lang={lang}
    />
  );
}

export function FishboneTreeGraph({
  nodes,
  ranks,
  busy,
  onRankUp,
  onRefund,
  catalog,
  lang = "en",
}: {
  nodes: Fishbone[];
  ranks: Record<string, number>;
  busy: boolean;
  onRankUp: (id: string) => void;
  onRefund: (id: string) => void;
  catalog?: CatalogResponse | null;
  lang?: UiLang;
}) {
  const cores = useMemo(() => [...new Set(nodes.map((n) => n.coreSkillId))], [nodes]);
  const [core, setCore] = useState(cores[0] ?? "");
  const activeCore = cores.includes(core) ? core : cores[0];
  const visible = useMemo(
    () =>
      nodes
        .filter((n) => n.coreSkillId === activeCore)
        .sort((a, b) => a.columnIndex - b.columnIndex || a.lane.localeCompare(b.lane)),
    [activeCore, nodes]
  );

  const laneLabel = (lane: "UpperBranch" | "CenterTrunk" | "LowerBranch") => {
    if (lane === "UpperBranch") return t(lang, "upperBranch");
    if (lane === "CenterTrunk") return t(lang, "centerTrunk");
    return t(lang, "lowerBranch");
  };

  return (
    <section className="tree-section">
      <div className="filter-pills">
        {cores.map((id) => {
          const coreNodes = nodes.filter((n) => n.coreSkillId === id);
          const curRank = coreNodes.reduce((sum, n) => sum + (ranks[n.id] ?? 0), 0);
          const maxRank = coreNodes.reduce((sum, n) => sum + n.maxRank, 0);
          return (
            <button
              type="button"
              className={`filter-pill char-fishbone-core-pill ${id === activeCore ? "active" : ""}`}
              key={id}
              onClick={() => setCore(id)}
            >
              <img src={getImageUrlForAsset("skill", id)} alt="" className="inline-currency-icon" />
              <span>{getSkillDisplayName(id, catalog, lang)}</span>
              <span className="char-fishbone-rank-badge">{curRank}/{maxRank}</span>
            </button>
          );
        })}
      </div>

      <FishboneConnectorMap nodes={visible} ranks={ranks} label={getSkillDisplayName(activeCore ?? "", catalog, lang)} lang={lang} />

      <div className="fishbone-lanes">
        {(["UpperBranch", "CenterTrunk", "LowerBranch"] as const).map((lane) => {
          const laneNodes = visible.filter((n) => n.lane === lane);
          if (laneNodes.length === 0) return null;
          return (
            <div key={lane} className="fishbone-lane-row">
              <div className="fishbone-lane-label">{laneLabel(lane)}</div>
              <div className="fishbone-lane-cards">
                {laneNodes.map((n) => {
                  const rank = ranks[n.id] ?? 0;
                  const parentMissing = Boolean(n.parentNodeId && (ranks[n.parentNodeId] ?? 0) <= 0);
                  const exclusiveTaken = Boolean(n.exclusiveWithNodeId && (ranks[n.exclusiveWithNodeId] ?? 0) > 0);
                  const rankUpReason =
                    rank >= n.maxRank
                      ? t(lang, "maxRankReached")
                      : exclusiveTaken
                        ? t(lang, "exclusiveBlocked")
                        : parentMissing
                          ? t(lang, "prereqRequired")
                          : null;
                  const refundReason = rank <= 0 ? t(lang, "noRanksToRefund") : null;
                  const pipCount = Math.min(n.maxRank, 8);
                  const nodeName = getFishboneNodeName(n, lang);
                  const nodeDesc = getFishboneNodeDescription(n, lang);
                  return (
                    <article key={n.id} className={`node-card fishbone-card ${rank > 0 ? "allocated" : ""}`}>
                      <div className="char-fishbone-card-head">
                        <strong className="small-label">{nodeName}</strong>
                        <span className="badge tabular">{rank}/{n.maxRank}</span>
                      </div>

                      <div className="char-fishbone-pips" aria-hidden="true">
                        {Array.from({ length: pipCount }).map((_, idx) => (
                          <span
                            key={idx}
                            className={`char-fishbone-pip ${idx < rank ? "filled" : ""}`}
                          />
                        ))}
                      </div>

                      <div className="muted tiny-label">{nodeDesc}</div>

                      {(parentMissing || exclusiveTaken) && (
                        <div className="char-fishbone-meta">
                          {exclusiveTaken && (
                            <span className="char-status-pill warn">{t(lang, "exclusiveBlocked")}</span>
                          )}
                          {!exclusiveTaken && parentMissing && (
                            <span className="char-status-pill">{t(lang, "prereqRequired")}</span>
                          )}
                        </div>
                      )}

                      <div className="fishbone-actions">
                        <button
                          className="btn btn-primary btn-sm"
                          type="button"
                          disabled={busy || rankUpReason !== null}
                          title={rankUpReason ?? t(lang, "rankUp")}
                          onClick={() => onRankUp(n.id)}
                        >
                          {t(lang, "rankUp")}
                        </button>
                        <button
                          className="btn btn-sm"
                          type="button"
                          disabled={busy || refundReason !== null}
                          title={refundReason ?? t(lang, "refund")}
                          onClick={() => onRefund(n.id)}
                        >
                          {t(lang, "refund")}
                        </button>
                      </div>
                    </article>
                  );
                })}
              </div>
            </div>
          );
        })}
      </div>
    </section>
  );
}

export function SkillBarCustomizer({
  instanceId,
  build,
  catalog,
  busy,
  onBuildUpdated,
  onError,
  lang = "en",
}: {
  instanceId: string;
  build: InventoryAndBuildSnapshot;
  catalog: CatalogResponse;
  busy: boolean;
  onBuildUpdated: (build: InventoryAndBuildSnapshot, toast: string) => void;
  onError: (message: string) => void;
  lang?: UiLang;
}) {
  const [drafts, setDrafts] = useState<Record<number, { skill: string; supports: string[] }>>({});
  const update = (slot: number, value: { skill: string; supports: string[] }) =>
    setDrafts((d) => ({ ...d, [slot]: value }));

  return (
    <div className="skill-customizer-grid">
      {SLOTS_8.map((slot) => {
        const saved = build.skillBar.find((s) => s.slotIndex === slot);
        const draft = drafts[slot] ?? { skill: saved?.skillId ?? "", supports: saved?.supportIds ?? [] };
        const selectedSkillDef = catalog.skills.find((s) => s.id === draft.skill);
        const selectedSkillName = selectedSkillDef
          ? getSkillDisplayName(selectedSkillDef.id, catalog, lang)
          : draft.skill;
        const selectedSkillDesc = selectedSkillDef
          ? getSkillDescription(selectedSkillDef.id, catalog, lang)
          : "";
        const isDirty =
          draft.skill !== (saved?.skillId ?? "") ||
          !sameStringSet(draft.supports, saved?.supportIds ?? []);
        const canSave = Boolean(draft.skill) && isDirty && !busy;
        const saveDisabledTitle = !draft.skill
          ? t(lang, "noSkillEquipped")
          : !isDirty
            ? t(lang, "saveUpToDate")
            : t(lang, "saveSlot");

        return (
          <article className={`char-skill-card ${isDirty ? "unsaved" : ""}`} key={slot}>
            <div className="char-skill-head">
              <span className="char-skill-slot-pill">{slot}</span>
              <div className="char-skill-icon-wrap">
                {draft.skill ? (
                  <img
                    src={getImageUrlForAsset("skill", draft.skill)}
                    alt={selectedSkillName}
                    className="char-skill-icon"
                  />
                ) : (
                  <span className="tiny-label muted">-</span>
                )}
              </div>
              <select
                className="input skill-select"
                value={draft.skill}
                disabled={busy}
                aria-label={`${t(lang, "keySkill")} ${slot}`}
                onChange={(e) => {
                  const nextSkillId = e.target.value;
                  const nextSkill = catalog.skills.find((s) => s.id === nextSkillId);
                  const validSupports = draft.supports.filter((supId) => {
                    const sup = catalog.supports.find((x) => x.id === supId);
                    return sup ? isSupportCompatibleWithSkill(nextSkill, sup, lang).compatible : false;
                  });
                  update(slot, { skill: nextSkillId, supports: validSupports });
                }}
              >
                <option value="">{t(lang, "chooseSkill")}</option>
                {catalog.skills
                  .filter((s) => build.unlockedSkillIds.includes(s.id))
                  .map((s) => (
                    <option key={s.id} value={s.id}>{getSkillDisplayName(s.id, catalog, lang)}</option>
                  ))}
              </select>
              {isDirty && (
                <span className="char-unsaved-dot" title={t(lang, "unsavedChanges")} aria-label={t(lang, "unsavedChanges")} />
              )}
              <button
                className="btn btn-primary btn-sm"
                type="button"
                disabled={!canSave}
                title={saveDisabledTitle}
                onClick={() =>
                  void api
                    .assignSkillSlot(instanceId, slot, draft.skill, draft.supports)
                    .then((r) => onBuildUpdated(r.build, formatStatusToast(lang, r.messageStructured, r.message)))
                    .catch((e: unknown) => onError(formatApiError(lang, e, "errSaveSkillSlot")))
                }
              >
                {t(lang, "saveSlot")}
              </button>
            </div>

            {selectedSkillDef && (
              <>
                {selectedSkillDesc && <div className="muted tiny-label">{selectedSkillDesc}</div>}
                <div className="char-skill-meta-row">
                  <span className="char-skill-dmg-pill">
                    {getDamageTypeLabel(selectedSkillDef.damageType, lang)}
                  </span>
                  <span className="char-skill-stat">
                    <span className="muted">{t(lang, "costLabel")}:</span>
                    <strong>{saved?.skillId === draft.skill ? saved.manaCost : selectedSkillDef.resourceCost}</strong>
                  </span>
                  <span className="char-skill-stat">
                    <span className="muted">{t(lang, "cooldownLabel")}:</span>
                    <strong>{(saved?.skillId === draft.skill ? saved.cooldownSeconds : selectedSkillDef.cooldown).toFixed(1)}s</strong>
                  </span>
                  {saved?.skillId === draft.skill && (
                    <span className="char-skill-stat">
                      <span className="muted">DPS:</span>
                      <strong>{Math.round(saved.estimatedDps)}</strong>
                    </span>
                  )}
                </div>
              </>
            )}

            <div className="char-skill-links-head">
              <span>{t(lang, "linksLabel")}</span>
              <span className="tabular">{draft.supports.length}/3</span>
            </div>

            <div className="support-chip-grid">
              {catalog.supports
                .filter((s) => build.unlockedSupportIds.includes(s.id))
                .map((sup) => {
                  const checked = draft.supports.includes(sup.id);
                  const compat = isSupportCompatibleWithSkill(selectedSkillDef, sup, lang);
                  const disabled = busy || (!checked && (draft.supports.length >= 3 || !compat.compatible));
                  const supName = getSupportDisplayName(sup.id, catalog, lang);
                  const supDesc = getSupportDescription(sup.id, catalog, lang);
                  return (
                    <button
                      key={sup.id}
                      type="button"
                      disabled={disabled}
                      title={compat.compatible ? (supDesc ? `${supName} — ${supDesc}` : supName) : compat.reason}
                      className={`support-toggle-btn ${checked ? "active" : ""} ${!compat.compatible ? "incompatible" : ""}`}
                      onClick={() =>
                        update(slot, {
                          ...draft,
                          supports: checked
                            ? draft.supports.filter((id) => id !== sup.id)
                            : [...draft.supports, sup.id],
                        })
                      }
                    >
                      <img src={getSupportUrl(sup.id)} alt="" className="support-mini-icon" />
                      <span>{supName}</span>
                    </button>
                  );
                })}
            </div>
          </article>
        );
      })}
    </div>
  );
}

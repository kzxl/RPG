import { useEffect, useMemo, useRef, useState } from "react";
import {
  Activity,
  Award,
  BookOpen,
  GitBranch,
  MapPin,
  Network,
  Pause,
  ScrollText,
  Shield,
  Swords,
  X,
} from "lucide-react";
import { api } from "../api/client";
import type { CatalogResponse, InventoryAndBuildSnapshot, PlayerTickDto, StatusToastDto } from "../api/types";
import { getHeroPortraitUrl } from "../game/assetLoader";
import { computeCombatSummary, computeXpProgress } from "../game/characterStatsView";
import { getCurrencyDisplayName } from "../game/currencyDisplay";
import { getArchetypeLabel, getAreaDisplayName, getQuestStatusLabel } from "../game/displayNames";
import { useDialogA11y } from "../hooks/useDialogA11y";
import { formatApiError, formatStatusToast, t, tServer, type UiLang } from "../i18n/uiText";
import { BestiaryCodexPanel } from "./BestiaryCodexPanel";
import type { StoryChapterDef } from "../game/story/actChapters";
import { CharacterStatsTab } from "./CharacterStatsTab";
import { FishboneTreeGraph, PassiveTreeGraph, SkillBarCustomizer } from "./SkillTreeGraph";

type CharTab = "stats" | "passives" | "fishbone" | "skills" | "quests" | "codex";
type QuestFilter = "all" | "active" | "completed";

interface Props {
  instanceId: string;
  build: InventoryAndBuildSnapshot;
  catalog: CatalogResponse | null;
  livePlayer?: PlayerTickDto | null;
  isPaused?: boolean;
  dock?: "left" | "right";
  dualMode?: boolean;
  onBuildUpdated: (build: InventoryAndBuildSnapshot, toast: string) => void;
  onClose: () => void;
  lang?: UiLang;
  initialTab?: CharTab;
  onReplayChapter?: (chapter: StoryChapterDef) => void;
}

export function CharacterDrawer({
  instanceId,
  build,
  catalog,
  livePlayer,
  isPaused = false,
  dock,
  dualMode = false,
  onBuildUpdated,
  onClose,
  lang = "en",
  initialTab = "stats",
  onReplayChapter,
}: Props) {
  const [tab, setTab] = useState<CharTab>(initialTab);
  const [questFilter, setQuestFilter] = useState<QuestFilter>("all");
  const [portraitFailed, setPortraitFailed] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const panelRef = useRef<HTMLDivElement | null>(null);

  useEffect(() => {
    setTab(initialTab);
  }, [initialTab]);

  useEffect(() => {
    setPortraitFailed(false);
  }, [build.archetype]);

  useDialogA11y(panelRef, onClose, !dualMode);

  async function run(
    fn: () => Promise<{ message: string; messageStructured?: StatusToastDto | null; build: InventoryAndBuildSnapshot }>
  ) {
    setBusy(true);
    setError(null);
    try {
      const res = await fn();
      onBuildUpdated(res.build, formatStatusToast(lang, res.messageStructured, res.message));
    } catch (err) {
      setError(formatApiError(lang, err, "errActionFailed"));
    } finally {
      setBusy(false);
    }
  }

  async function applyAttributes(pending: { str: number; dex: number; int: number }) {
    const entries = (["str", "dex", "int"] as const)
      .map((attr) => ({ attr, points: Math.floor(pending[attr]) }))
      .filter((entry) => entry.points > 0);
    if (entries.length === 0) return;

    setBusy(true);
    setError(null);
    try {
      let latestBuild: InventoryAndBuildSnapshot | null = null;
      let latestToast = "";
      for (const entry of entries) {
        const res = await api.allocateAttribute(instanceId, entry.attr, entry.points);
        latestBuild = res.build;
        latestToast = formatStatusToast(lang, res.messageStructured, res.message);
      }
      if (latestBuild) {
        const summaryToast =
          entries.length === 1
            ? latestToast
            : entries
                .map((e) =>
                  formatStatusToast(
                    lang,
                    {
                      messageKey: "toast.attr.allocated",
                      args: [
                        { value: String(e.points) },
                        { value: e.attr.toUpperCase() },
                      ],
                    },
                    `+${e.points} ${e.attr.toUpperCase()}`
                  )
                )
                .join(" · ");
        onBuildUpdated(latestBuild, summaryToast);
      }
    } catch (err) {
      setError(formatApiError(lang, err, "errActionFailed"));
    } finally {
      setBusy(false);
    }
  }

  const d = build.derivedStats;
  const summary = useMemo(() => computeCombatSummary(build), [build]);
  const xpProgress = computeXpProgress(livePlayer);
  const areaLabel = getAreaDisplayName(build.currentAreaId, catalog, lang);
  const loreCount = (build.unlockedLoreIds ?? []).length;
  const achCount = (build.unlockedAchievementIds ?? []).length;

  const filteredQuests = useMemo(() => {
    const all = build.quests ?? [];
    if (questFilter === "active") {
      return all.filter((q) => q.status === "Active" || q.status === "InProgress" || q.status === "ReadyToTurnIn");
    }
    if (questFilter === "completed") {
      return all.filter((q) => q.status === "Completed");
    }
    return all;
  }, [build.quests, questFilter]);

  const tabs = [
    {
      id: "stats" as const,
      icon: Activity,
      label: t(lang, "stats"),
      badge: build.unspentAttributePoints > 0 ? build.unspentAttributePoints : null,
      alert: build.unspentAttributePoints > 0,
    },
    {
      id: "passives" as const,
      icon: GitBranch,
      label: t(lang, "passives"),
      badge: build.unspentPassivePoints > 0 ? build.unspentPassivePoints : null,
      alert: build.unspentPassivePoints > 0,
    },
    { id: "fishbone" as const, icon: Network, label: t(lang, "fishbone"), badge: null, alert: false },
    { id: "skills" as const, icon: Swords, label: t(lang, "skills"), badge: null, alert: false },
    {
      id: "quests" as const,
      icon: ScrollText,
      label: t(lang, "questsTab"),
      badge: summary.questCounts.active > 0 ? summary.questCounts.active : null,
      alert: summary.questCounts.ready > 0,
    },
    { id: "codex" as const, icon: BookOpen, label: t(lang, "codexTab"), badge: null, alert: false },
  ];

  const renderCatalogSkeleton = () => (
    <div className="char-section" aria-label={t(lang, "loadingCatalog")}>
      <div className="char-section-meta">{t(lang, "loadingCatalog")}...</div>
      <div className="char-skeleton-grid">
        <div className="char-skeleton-block" />
        <div className="char-skeleton-block" />
        <div className="char-skeleton-block" />
        <div className="char-skeleton-block" />
      </div>
    </div>
  );

  return (
    <div className={`drawer-backdrop${dock ? ` dock-${dock}` : ""}`} onClick={onClose}>
      <div
        ref={panelRef}
        className={`drawer-panel char-drawer-panel${tab === "passives" || tab === "fishbone" ? " is-wide" : ""}${dualMode ? " dual-pane" : ""}`}
        role="dialog"
        aria-modal="true"
        aria-label={build.characterName}
        onClick={(e) => e.stopPropagation()}
      >
        {/* ── Dossier Header ── */}
        <header className="char-header">
          <div className="char-header-main">
            <div className="char-portrait-frame">
              {portraitFailed ? (
                <Shield size={22} className="char-portrait-fallback" aria-hidden="true" />
              ) : (
                <img
                  src={getHeroPortraitUrl(build.archetype)}
                  alt={build.characterName}
                  className="char-portrait-img"
                  onError={() => setPortraitFailed(true)}
                />
              )}
              <span className="char-level-pill">Lv.{build.level}</span>
            </div>

            <div className="char-identity">
              <h2 className="char-name">{build.characterName}</h2>
              <div className="char-subtitle">
                <span>{getArchetypeLabel(build.archetype, lang)}</span>
                <span className="inline-icon-row">
                  <MapPin size={12} aria-hidden="true" />
                  {areaLabel}
                </span>
                {isPaused && (
                  <span className="char-status-pill ok">
                    <Pause size={11} aria-hidden="true" />
                    {t(lang, "gamePaused")}
                  </span>
                )}
              </div>
            </div>

            <button
              type="button"
              className="btn btn-icon"
              onClick={onClose}
              aria-label={t(lang, "close")}
            >
              <X size={16} aria-hidden="true" />
            </button>
          </div>

          {xpProgress && (
            <div className="char-xp-row">
              <span className="char-xp-label">
                {t(lang, "xpLabel")} {xpProgress.percent}%
              </span>
              <div className="char-xp-track">
                <div
                  className="char-xp-fill"
                  style={{ transform: `scaleX(${xpProgress.ratio})` }}
                />
              </div>
              <span className="char-xp-label">
                {xpProgress.current.toLocaleString()} / {xpProgress.required.toLocaleString()}
              </span>
            </div>
          )}
        </header>

        <div className="drawer-body char-drawer-body">
          {/* ── Progression & Combat Status Strip ── */}
          <div className="char-status-strip">
            <div className="char-unspent-group">
              {tab !== "stats" && build.unspentAttributePoints > 0 && (
                <button
                  type="button"
                  className="char-callout-btn has-points"
                  onClick={() => setTab("stats")}
                >
                  <Activity size={13} aria-hidden="true" />
                  {t(lang, "unspentAttrShort")}: {build.unspentAttributePoints}
                </button>
              )}
              <button
                type="button"
                className={`char-callout-btn passive ${build.unspentPassivePoints > 0 ? "has-points" : ""}`}
                onClick={() => setTab("passives")}
              >
                <GitBranch size={13} aria-hidden="true" />
                {t(lang, "unspentPassiveShort")}: {build.unspentPassivePoints}
              </button>
            </div>

            <div className="char-quick-vitals">
              <span className="char-quick-kv">
                <span className="char-quick-kv-label">{t(lang, "ehpShort")}</span>
                <span className="char-quick-kv-val">{summary.effectiveHp}</span>
              </span>
              <span className="char-quick-kv">
                <span className="char-quick-kv-label">DPS</span>
                <span className="char-quick-kv-val">
                  {summary.primarySkill ? Math.round(summary.primarySkill.estimatedDps) : "-"}
                </span>
              </span>
              <span className="char-quick-kv" title={`${t(lang, "statArmour")}: ${d.armour} (~${summary.physicalDrPct.toFixed(1)}% ${t(lang, "statPhysDrShort")})`}>
                <span className="char-quick-kv-label">{t(lang, "statPhysDrShort")}</span>
                <span className="char-quick-kv-val">{summary.physicalDrPct.toFixed(0)}%</span>
              </span>
              <span className="char-quick-kv">
                <span className="char-quick-kv-label">{t(lang, "critShort")}</span>
                <span className="char-quick-kv-val">{d.critChance.toFixed(1)}%</span>
              </span>
            </div>
          </div>

          {/* ── Tab Bar ── */}
          <div className="char-tabs" role="tablist" aria-label={build.characterName}>
            {tabs.map(({ id, icon: Icon, label, badge, alert }) => (
              <button
                key={id}
                id={`char-tab-${id}`}
                type="button"
                role="tab"
                aria-selected={tab === id}
                aria-controls={`char-tabpanel-${id}`}
                className={`char-tab ${tab === id ? "active" : ""}`}
                onClick={() => setTab(id)}
              >
                <Icon size={16} aria-hidden="true" />
                <span>{label}</span>
                {badge !== null && (
                  <span className={`char-tab-badge ${alert ? "alert" : ""}`}>{badge}</span>
                )}
              </button>
            ))}
          </div>

          {error && (
            <div className="char-error-banner" role="alert">
              <span>{error}</span>
              <button
                type="button"
                className="char-error-dismiss"
                aria-label={t(lang, "dismissError")}
                onClick={() => setError(null)}
              >
                <X size={14} aria-hidden="true" />
              </button>
            </div>
          )}

          {/* ── Active Tab Panel ── */}
          <div
            id={`char-tabpanel-${tab}`}
            role="tabpanel"
            aria-labelledby={`char-tab-${tab}`}
          >
            {tab === "stats" && (
              <CharacterStatsTab
                build={build}
                livePlayer={livePlayer}
                busy={busy}
                lang={lang}
                onApplyAttributes={applyAttributes}
              />
            )}

            {tab === "passives" &&
              (catalog ? (
                <PassiveTreeGraph
                  lang={lang}
                  nodes={catalog.passiveNodes}
                  allocatedIds={build.allocatedPassiveIds}
                  unspentPoints={build.unspentPassivePoints}
                  totalPointsEarned={build.totalPassivePointsEarned}
                  characterLevel={build.level}
                  busy={busy}
                  onAllocate={(id) => void run(() => api.allocatePassive(instanceId, id))}
                  onRefund={(id) => void run(() => api.refundPassive(instanceId, id))}
                  onUndo={() => void run(() => api.undoPassive(instanceId))}
                />
              ) : (
                renderCatalogSkeleton()
              ))}

            {tab === "fishbone" &&
              (catalog ? (
                <FishboneTreeGraph
                  lang={lang}
                  catalog={catalog}
                  nodes={catalog.fishboneNodes}
                  ranks={build.fishboneNodeRanks}
                  busy={busy}
                  onRankUp={(id) => void run(() => api.allocateFishbone(instanceId, id))}
                  onRefund={(id) => void run(() => api.refundFishbone(instanceId, id))}
                />
              ) : (
                renderCatalogSkeleton()
              ))}

            {tab === "skills" &&
              (catalog ? (
                <SkillBarCustomizer
                  lang={lang}
                  instanceId={instanceId}
                  build={build}
                  catalog={catalog}
                  busy={busy}
                  onBuildUpdated={onBuildUpdated}
                  onError={setError}
                />
              ) : (
                renderCatalogSkeleton()
              ))}

            {tab === "codex" && (
              <BestiaryCodexPanel
                lang={lang}
                build={build}
                catalog={catalog}
                onReplayChapter={onReplayChapter}
              />
            )}

            {tab === "quests" && (
              <section className="char-section">
                <div className="char-quest-toolbar">
                  <h3 className="char-section-title">{t(lang, "questJournal")}</h3>
                  <div className="filter-pills">
                    <button
                      type="button"
                      className={`filter-pill ${questFilter === "all" ? "active" : ""}`}
                      onClick={() => setQuestFilter("all")}
                    >
                      {t(lang, "questFilterAll")} ({summary.questCounts.total})
                    </button>
                    <button
                      type="button"
                      className={`filter-pill ${questFilter === "active" ? "active" : ""}`}
                      onClick={() => setQuestFilter("active")}
                    >
                      {t(lang, "questFilterActive")} ({summary.questCounts.active})
                    </button>
                    <button
                      type="button"
                      className={`filter-pill ${questFilter === "completed" ? "active" : ""}`}
                      onClick={() => setQuestFilter("completed")}
                    >
                      {t(lang, "questFilterDone")} ({summary.questCounts.completed})
                    </button>
                  </div>
                </div>

                {(!build.quests || build.quests.length === 0) ? (
                  <div className="char-empty-state">
                    <ScrollText size={24} className="char-empty-icon" aria-hidden="true" />
                    <span>{t(lang, "noQuestsYet")}</span>
                  </div>
                ) : filteredQuests.length === 0 ? (
                  <div className="char-empty-state">
                    <ScrollText size={24} className="char-empty-icon" aria-hidden="true" />
                    <span>{t(lang, "noMatchingQuests")}</span>
                  </div>
                ) : (
                  <div className="node-list">
                    {filteredQuests.map((q) => {
                      const statusClass =
                        q.status === "ReadyToTurnIn"
                          ? "status-ready"
                          : q.status === "Completed"
                            ? "status-completed"
                            : q.status === "Active" || q.status === "InProgress"
                              ? "status-active"
                              : "";
                      return (
                        <div key={q.id} className={`char-quest-card ${statusClass}`}>
                          <div className="drawer-section-head">
                            <strong className={`quest-title ${q.status === "Completed" ? "completed" : ""}`}>
                              {q.titleKey ? tServer(lang, q.titleKey, q.title) : q.title}
                            </strong>
                            <span className="badge">{getQuestStatusLabel(q.status, lang)}</span>
                          </div>
                          <div className="muted small-label">
                            {q.summaryKey ? tServer(lang, q.summaryKey, q.summary) : q.summary}
                          </div>

                          {q.objectives.map((obj) => {
                            const ratio =
                              obj.requiredCount > 0
                                ? Math.max(0, Math.min(1, obj.currentCount / obj.requiredCount))
                                : 0;
                            return (
                              <div key={obj.id} className="char-quest-obj">
                                <div className="char-quest-obj-head">
                                  <span>
                                    {obj.optional ? `[${t(lang, "optionalTag")}] ` : ""}
                                    {obj.descriptionKey ? tServer(lang, obj.descriptionKey, obj.description) : obj.description}
                                  </span>
                                  <span className={obj.completed ? "quest-obj-done" : "muted"}>
                                    {obj.currentCount}/{obj.requiredCount}
                                  </span>
                                </div>
                                <div className="char-quest-progress-track">
                                  <div
                                    className={`char-quest-progress-fill ${obj.completed ? "done" : ""}`}
                                    style={{ transform: `scaleX(${ratio})` }}
                                  />
                                </div>
                              </div>
                            );
                          })}

                          <div className="char-quest-footer">
                            <div className="char-quest-rewards">
                              <span className="badge tabular">+{q.rewardXp} XP</span>
                              {q.rewardFlameDust > 0 && (
                                <span className="badge tabular">+{q.rewardFlameDust} {getCurrencyDisplayName("CUR_FLAME_DUST", lang)}</span>
                              )}
                              {q.targetAreaId && (
                                <span className="char-status-pill">
                                  <MapPin size={10} aria-hidden="true" />
                                  {getAreaDisplayName(q.targetAreaId, catalog, lang)}
                                </span>
                              )}
                            </div>
                            {q.status === "Available" && !q.giverNpcId && (
                              <button
                                type="button"
                                className="btn btn-sm btn-primary"
                                disabled={busy}
                                title={busy ? t(lang, "loadingCatalog") : t(lang, "accept")}
                                onClick={() => void run(() => api.acceptQuest(instanceId, q.id))}
                              >
                                {t(lang, "accept")}
                              </button>
                            )}
                          </div>
                        </div>
                      );
                    })}
                  </div>
                )}

                <div className="char-lore-summary-strip">
                  <div className="inline-icon-row">
                    <span className="badge inline-icon-row tabular">
                      <BookOpen size={12} aria-hidden="true" />
                      {t(lang, "loreLabel")}: {loreCount}
                    </span>
                    <span className="badge inline-icon-row tabular">
                      <Award size={12} aria-hidden="true" />
                      {t(lang, "achievementsLabel")}: {achCount}
                    </span>
                  </div>
                  <button
                    type="button"
                    className="btn btn-sm"
                    onClick={() => setTab("codex")}
                  >
                    {t(lang, "openCodex")}
                  </button>
                </div>
              </section>
            )}
          </div>
        </div>
      </div>
    </div>
  );
}

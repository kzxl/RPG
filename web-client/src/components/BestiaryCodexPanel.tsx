import { useMemo, useState } from "react";
import { Award, BookOpen, CheckCircle2, Film, Lock, Map as MapIcon, Play, Skull } from "lucide-react";
import type { CatalogResponse, InventoryAndBuildSnapshot } from "../api/types";
import { getImageUrlForAsset, getPortraitUrl } from "../game/assetLoader";
import {
  getAchievementCategoryLabel,
  getDamageTypeLabel,
  getIntelBonusLabel,
  getIntelLevelLabel,
  getLoreKindLabel,
  getLoreUnlockHint,
  getMonsterKindLabel,
} from "../game/displayNames";
import { isChapterUnlocked, STORY_CHAPTERS, type StoryChapterDef } from "../game/story/actChapters";
import { formatLoreUnlockHint, t, tServer, type UiLang } from "../i18n/uiText";

export { formatLoreUnlockHint };

type CodexTab = "bestiary" | "lore" | "achievements";
type LoreFilter = "All" | "Area" | "Boss" | "Monster" | "Faction" | "LoreFragment";

interface Props {
  lang: UiLang;
  build: InventoryAndBuildSnapshot;
  catalog: CatalogResponse | null;
  onReplayChapter?: (chapter: StoryChapterDef) => void;
  /** Opens the Waygate Atlas focused on an area; defaults to broadcasting `OPEN_ATLAS_AREA_EVENT`. */
  onOpenAtlasArea?: (areaId: string) => void;
}

const LORE_FILTERS: LoreFilter[] = ["All", "Area", "Boss", "Monster", "Faction", "LoreFragment"];
const KILL_MILESTONES = [5, 20, 50] as const;

/** Lore Codex reward milestones (unlocked entry counts). */
export const LORE_CODEX_MILESTONES = [5, 10, 20, 25, 35, 50] as const;

/** Window event used when no explicit atlas callback is wired through the drawer chain. */
export const OPEN_ATLAS_AREA_EVENT = "ashwalker:open-atlas-area";

export interface LoreMilestoneProgress {
  unlocked: number;
  reached: number[];
  /** Next milestone to reach, or `null` when all are reached. */
  next: number | null;
  /** Last reached milestone (0 when none). */
  previous: number;
  /** Progress from `previous` toward `next` in [0, 1]; 1 when all milestones are reached. */
  segmentRatio: number;
  /** Overall progress toward the final milestone in [0, 1]. */
  overallRatio: number;
}

export function computeLoreMilestoneProgress(
  unlockedCount: number,
  milestones: readonly number[] = LORE_CODEX_MILESTONES
): LoreMilestoneProgress {
  const unlocked = Number.isFinite(unlockedCount) ? Math.max(0, Math.floor(unlockedCount)) : 0;
  const sorted = [...milestones].sort((a, b) => a - b);
  const reached = sorted.filter((m) => unlocked >= m);
  const next = sorted.find((m) => unlocked < m) ?? null;
  const previous = reached.length > 0 ? reached[reached.length - 1] : 0;
  const final = sorted[sorted.length - 1] ?? 0;
  const segmentRatio = next === null ? 1 : Math.max(0, Math.min(1, (unlocked - previous) / (next - previous)));
  const overallRatio = final > 0 ? Math.min(1, unlocked / final) : 1;
  return { unlocked, reached, next, previous, segmentRatio, overallRatio };
}

function broadcastOpenAtlasArea(areaId: string): void {
  if (typeof window === "undefined") return;
  window.dispatchEvent(new CustomEvent<string>(OPEN_ATLAS_AREA_EVENT, { detail: areaId }));
}

export function BestiaryCodexPanel({ lang, build, catalog, onReplayChapter, onOpenAtlasArea }: Props) {
  const openAtlasArea = onOpenAtlasArea ?? broadcastOpenAtlasArea;
  const [subTab, setSubTab] = useState<CodexTab>("bestiary");
  const [loreFilter, setLoreFilter] = useState<LoreFilter>("All");
  const [searchQuery, setSearchQuery] = useState("");
  const [fallbackIds, setFallbackIds] = useState<Record<string, boolean>>({});

  const bestiaryMap = useMemo(() => {
    const map = new Map<string, NonNullable<InventoryAndBuildSnapshot["bestiaryEntries"]>[number]>();
    for (const entry of build.bestiaryEntries ?? []) {
      map.set(entry.monsterId, entry);
    }
    return map;
  }, [build.bestiaryEntries]);

  const unlockedLore = useMemo(() => new Set(build.unlockedLoreIds ?? []), [build.unlockedLoreIds]);
  const unlockedAch = useMemo(() => new Set(build.unlockedAchievementIds ?? []), [build.unlockedAchievementIds]);
  const loreMilestones = useMemo(() => computeLoreMilestoneProgress(unlockedLore.size), [unlockedLore]);

  const q = searchQuery.trim().toLowerCase();

  const allMonsters = useMemo(() => catalog?.monsters ?? [], [catalog?.monsters]);
  const monsters = useMemo(() => {
    if (!q) return allMonsters;
    return allMonsters.filter((mon) => {
      const name = tServer(lang, mon.nameKey, mon.name).toLowerCase();
      return (
        name.includes(q) ||
        mon.name.toLowerCase().includes(q) ||
        mon.kind.toLowerCase().includes(q) ||
        mon.id.toLowerCase().includes(q)
      );
    });
  }, [allMonsters, lang, q]);

  const allLore = useMemo(() => catalog?.loreEntries ?? [], [catalog?.loreEntries]);
  const loreEntries = useMemo(() => {
    return allLore.filter((l) => {
      if (loreFilter !== "All" && l.kind !== loreFilter) return false;
      if (!q) return true;
      const title = tServer(lang, l.nameKey, l.name).toLowerCase();
      return title.includes(q) || l.kind.toLowerCase().includes(q) || l.id.toLowerCase().includes(q);
    });
  }, [allLore, lang, loreFilter, q]);

  const allAchievements = useMemo(() => catalog?.achievements ?? [], [catalog?.achievements]);
  const achievements = useMemo(() => {
    if (!q) return allAchievements;
    return allAchievements.filter((ach) => {
      const title = tServer(lang, ach.nameKey, ach.name).toLowerCase();
      return title.includes(q) || ach.category.toLowerCase().includes(q);
    });
  }, [allAchievements, lang, q]);

  if (!catalog) {
    return (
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
  }

  function intelBonusText(intelLevel: string): string {
    return getIntelBonusLabel(intelLevel, lang);
  }

  function nextThreshold(kills: number): number {
    if (kills < 5) return 5;
    if (kills < 20) return 20;
    return 50;
  }

  const activeTotal =
    subTab === "bestiary"
      ? allMonsters.length
      : subTab === "lore"
        ? allLore.length
        : allAchievements.length;
  const activeUnlocked =
    subTab === "bestiary"
      ? bestiaryMap.size
      : subTab === "lore"
        ? unlockedLore.size
        : unlockedAch.size;
  const completionRatio = activeTotal > 0 ? Math.max(0, Math.min(1, activeUnlocked / activeTotal)) : 0;

  return (
    <section className="char-section">
      <div className="char-codex-toolbar">
        <div className="filter-pills">
          <button
            type="button"
            className={`filter-pill inline-icon-row ${subTab === "bestiary" ? "active" : ""}`}
            onClick={() => setSubTab("bestiary")}
          >
            <Skull size={13} aria-hidden="true" /> {t(lang, "bestiaryTab")} ({bestiaryMap.size}/{allMonsters.length})
          </button>
          <button
            type="button"
            className={`filter-pill inline-icon-row ${subTab === "lore" ? "active" : ""}`}
            onClick={() => setSubTab("lore")}
          >
            <BookOpen size={13} aria-hidden="true" /> {t(lang, "loreCodexTab")} ({unlockedLore.size}/{allLore.length})
          </button>
          <button
            type="button"
            className={`filter-pill inline-icon-row ${subTab === "achievements" ? "active" : ""}`}
            onClick={() => setSubTab("achievements")}
          >
            <Award size={13} aria-hidden="true" /> {t(lang, "achievementsLabel")} ({unlockedAch.size}/{allAchievements.length})
          </button>
        </div>

        <input
          type="search"
          className="input char-codex-search"
          value={searchQuery}
          aria-label={t(lang, "searchCodex")}
          placeholder={`${t(lang, "searchCodex")}...`}
          onChange={(e) => setSearchQuery(e.target.value)}
        />
      </div>

      <div className="char-codex-progress-wrap">
        <span className="char-section-meta">
          {activeUnlocked}/{activeTotal} ({Math.round(completionRatio * 100)}%)
        </span>
        <div className="char-codex-progress-track">
          <div
            className="char-codex-progress-fill"
            style={{ transform: `scaleX(${completionRatio})` }}
          />
        </div>
      </div>

      {subTab === "bestiary" &&
        (monsters.length === 0 ? (
          <div className="char-empty-state">
            <Skull size={24} className="char-empty-icon" aria-hidden="true" />
            <span>{t(lang, "noCodexMatches")}</span>
          </div>
        ) : (
          <div className="codex-grid">
            {monsters.map((mon) => {
              const entry = bestiaryMap.get(mon.id);
              const kills = entry?.killCount ?? 0;
              const intel = entry?.intelLevel ?? "None";
              const target = nextThreshold(kills);
              const pct = Math.min(1, kills / target);
              const portrait = fallbackIds[mon.id]
                ? getImageUrlForAsset("combatant", mon.id)
                : getPortraitUrl(mon.id);
              const resists = Object.entries(mon.resistances ?? {}).filter(([, val]) => Math.abs(val) > 0);
              const localizedName = tServer(lang, mon.nameKey, mon.name);

              return (
                <div key={mon.id} className={`node-card codex-card ${kills > 0 ? "unlocked" : ""}`}>
                  <div className="drawer-section-head">
                    <div className="inline-icon-row">
                      <img
                        src={portrait}
                        alt={localizedName}
                        className="codex-portrait"
                        onError={() => {
                          if (!fallbackIds[mon.id]) {
                            setFallbackIds((prev) => ({ ...prev, [mon.id]: true }));
                          }
                        }}
                      />
                      <div>
                        <div className="slot-item-name" title={localizedName}>{localizedName}</div>
                        <div className="tiny-label muted tabular">
                          {getMonsterKindLabel(mon.kind, lang)} · {kills} {t(lang, "killsLabel")}
                        </div>
                      </div>
                    </div>
                    <span className={`badge ${intel !== "None" ? "codex-intel-badge" : ""}`}>
                      {getIntelLevelLabel(intel, lang)}
                    </span>
                  </div>

                  <div className="char-codex-progress-track">
                    <div className="char-codex-progress-fill" style={{ transform: `scaleX(${pct})` }} />
                  </div>

                  <div className="drawer-section-head tiny-label muted tabular">
                    <span>{intelBonusText(intel)}</span>
                    <div className="char-codex-milestones">
                      {KILL_MILESTONES.map((step) => (
                        <span key={step} className={`char-codex-step ${kills >= step ? "done" : ""}`}>
                          {step}
                        </span>
                      ))}
                    </div>
                  </div>

                  {entry?.weaknessIntelUnlocked && resists.length > 0 && (
                    <div className="filter-pills">
                      {resists.map(([dt, val]) => (
                        <span key={dt} className="target-chip resist tabular">
                          {getDamageTypeLabel(dt, lang)} {Math.round(val)}%
                        </span>
                      ))}
                    </div>
                  )}
                </div>
              );
            })}
          </div>
        ))}

      {subTab === "lore" && (
        <>
          <div className="codex-chapters-strip">
            <div className="drawer-section-head">
              <span className="tiny-label muted inline-icon-row">
                <Film size={12} aria-hidden="true" />
                {t(lang, "storyChapters")}
              </span>
            </div>
            <div className="codex-chapters-grid">
              {STORY_CHAPTERS.map((chapter) => {
                const unlocked = isChapterUnlocked(chapter, build);
                return (
                  <div
                    key={chapter.id}
                    className={`codex-chapter-card ${unlocked ? "unlocked" : "locked"}`}
                  >
                    <div className="min-w-0">
                      <div className="small-label codex-chapter-title">{chapter.title[lang]}</div>
                      <div className="tiny-label muted">{chapter.subtitle[lang]}</div>
                    </div>
                    {unlocked && onReplayChapter ? (
                      <button
                        type="button"
                        className="btn btn-sm"
                        onClick={() => onReplayChapter(chapter)}
                      >
                        <Play size={11} aria-hidden="true" />
                        {t(lang, "replayCutscene")}
                      </button>
                    ) : (
                      <span className="badge inline-icon-row">
                        <Lock size={11} aria-hidden="true" />
                        {t(lang, "locked")}
                      </span>
                    )}
                  </div>
                );
              })}
            </div>
          </div>

          {catalog.acts && catalog.acts.length > 0 && (
            <div className="codex-chapters-strip">
              <div className="drawer-section-head">
                <span className="tiny-label muted inline-icon-row">
                  <BookOpen size={12} aria-hidden="true" />
                  {t(lang, "actsSectionTitle")}
                </span>
              </div>
              <div className="codex-chapters-grid">
                {catalog.acts.map((act) => {
                  const actCompleted = (build.completedActIds ?? []).includes(act.id);
                  const actTitle = tServer(lang, act.titleKey, act.title);
                  const actFlavor = tServer(lang, act.flavorKey, act.flavor);
                  return (
                    <div
                      key={act.id}
                      className={`codex-chapter-card ${actCompleted ? "unlocked" : ""}`}
                    >
                      <div className="min-w-0">
                        <div className="small-label codex-chapter-title">{actTitle}</div>
                        <div className="tiny-label muted">{actFlavor}</div>
                      </div>
                      {actCompleted && (
                        <CheckCircle2 size={14} className="quest-obj-done" aria-hidden="true" />
                      )}
                    </div>
                  );
                })}
              </div>
            </div>
          )}

          <div className="codex-chapters-strip" aria-label={t(lang, "loreMilestones")}>
            <div className="drawer-section-head tiny-label muted tabular">
              <span className="inline-icon-row">
                <Award size={12} aria-hidden="true" />
                {t(lang, "loreMilestones")}
              </span>
              <span>
                {loreMilestones.next === null
                  ? t(lang, "loreMilestoneAllDone")
                  : `${t(lang, "loreMilestoneNext")} ${loreMilestones.next} (${loreMilestones.unlocked}/${loreMilestones.next})`}
              </span>
            </div>
            <div
              className="char-codex-progress-track"
              role="progressbar"
              aria-valuemin={0}
              aria-valuemax={LORE_CODEX_MILESTONES[LORE_CODEX_MILESTONES.length - 1]}
              aria-valuenow={loreMilestones.unlocked}
            >
              <div
                className="char-codex-progress-fill"
                style={{ transform: `scaleX(${loreMilestones.overallRatio})` }}
              />
            </div>
            <div className="char-codex-milestones">
              {LORE_CODEX_MILESTONES.map((step) => (
                <span key={step} className={`char-codex-step ${loreMilestones.unlocked >= step ? "done" : ""}`}>
                  {step}
                </span>
              ))}
            </div>
          </div>

          <div className="filter-pills">
            {LORE_FILTERS.map((f) => (
              <button
                key={f}
                type="button"
                className={`filter-pill ${loreFilter === f ? "active" : ""}`}
                onClick={() => setLoreFilter(f)}
              >
                {getLoreKindLabel(f, lang)}
              </button>
            ))}
          </div>
          {loreEntries.length === 0 ? (
            <div className="char-empty-state">
              <BookOpen size={24} className="char-empty-icon" aria-hidden="true" />
              <span>{t(lang, "noCodexMatches")}</span>
            </div>
          ) : (
            <div className="node-list">
              {loreEntries.map((entry) => {
                const isUnlocked = unlockedLore.has(entry.id);
                const title = tServer(lang, entry.nameKey, entry.name);
                const body = tServer(lang, entry.bodyKey, entry.name);
                return (
                  <div key={entry.id} className={`node-card codex-lore-card ${isUnlocked ? "unlocked" : "locked"}`}>
                    <div className="drawer-section-head">
                      <strong className="small-label">{isUnlocked ? title : t(lang, "loreUndiscovered")}</strong>
                      <span className="badge inline-icon-row">
                        {isUnlocked ? <BookOpen size={11} aria-hidden="true" /> : <Lock size={11} aria-hidden="true" />}
                        {getLoreKindLabel(entry.kind, lang)}
                      </span>
                    </div>
                    {isUnlocked ? (
                      <p className="codex-lore-body small-label">{body}</p>
                    ) : (
                      <div className="drawer-section-head">
                        <p className="tiny-label muted no-margin">
                          {t(lang, "unlockHint")}: {getLoreUnlockHint(entry.unlockEvent, entry.unlockRefId, catalog, lang)}
                        </p>
                        {entry.unlockEvent === "AreaEntered" && entry.unlockRefId && (
                          <button
                            type="button"
                            className="btn btn-sm inline-icon-row"
                            onClick={() => openAtlasArea(entry.unlockRefId)}
                          >
                            <MapIcon size={11} aria-hidden="true" />
                            {t(lang, "viewOnAtlas")}
                          </button>
                        )}
                      </div>
                    )}
                  </div>
                );
              })}
            </div>
          )}
        </>
      )}

      {subTab === "achievements" &&
        (achievements.length === 0 ? (
          <div className="char-empty-state">
            <Award size={24} className="char-empty-icon" aria-hidden="true" />
            <span>{t(lang, "noCodexMatches")}</span>
          </div>
        ) : (
          <div className="node-list">
            {achievements.map((ach) => {
              const isUnlocked = unlockedAch.has(ach.id);
              const title = tServer(lang, ach.nameKey, ach.name);
              const desc = tServer(lang, ach.descriptionKey, ach.description);
              const reward = ach.rewardTextKey
                ? tServer(lang, ach.rewardTextKey, ach.rewardText)
                : ach.rewardText;
              return (
                <div key={ach.id} className={`node-card codex-lore-card ${isUnlocked ? "unlocked" : "locked"}`}>
                  <div className="drawer-section-head">
                    <strong className="small-label inline-icon-row">
                      {isUnlocked ? (
                        <CheckCircle2 size={14} className="quest-obj-done" aria-hidden="true" />
                      ) : (
                        <Lock size={13} className="muted" aria-hidden="true" />
                      )}
                      {ach.hidden && !isUnlocked ? t(lang, "hiddenAchievement") : title}
                    </strong>
                    <span className="badge">{getAchievementCategoryLabel(ach.category, lang)}</span>
                  </div>
                  <p className="tiny-label muted no-margin">
                    {ach.hidden && !isUnlocked ? t(lang, "discoverHint") : desc}
                  </p>
                  {reward && (!ach.hidden || isUnlocked) && (
                    <div className="tiny-label muted">
                      {t(lang, "rewardLabel")}: {reward}
                    </div>
                  )}
                </div>
              );
            })}
          </div>
        ))}
    </section>
  );
}

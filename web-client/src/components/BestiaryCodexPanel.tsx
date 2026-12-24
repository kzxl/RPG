import { useMemo, useState } from "react";
import { Award, BookOpen, CheckCircle2, Film, Lock, Play, Skull } from "lucide-react";
import type { CatalogResponse, InventoryAndBuildSnapshot } from "../api/types";
import { getImageUrlForAsset, getPortraitUrl } from "../game/assetLoader";
import { isChapterUnlocked, STORY_CHAPTERS, type StoryChapterDef } from "../game/story/actChapters";
import { t, tServer, type UiLang } from "../i18n/uiText";

type CodexTab = "bestiary" | "lore" | "achievements";
type LoreFilter = "All" | "Area" | "Boss" | "Monster" | "Faction" | "LoreFragment";

interface Props {
  lang: UiLang;
  build: InventoryAndBuildSnapshot;
  catalog: CatalogResponse | null;
  onReplayChapter?: (chapter: StoryChapterDef) => void;
}

const LORE_FILTERS: LoreFilter[] = ["All", "Area", "Boss", "Monster", "Faction", "LoreFragment"];
const KILL_MILESTONES = [5, 20, 50] as const;

export function BestiaryCodexPanel({ lang, build, catalog, onReplayChapter }: Props) {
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

  const q = searchQuery.trim().toLowerCase();

  const allMonsters = useMemo(() => catalog?.monsters ?? [], [catalog?.monsters]);
  const monsters = useMemo(() => {
    if (!q) return allMonsters;
    return allMonsters.filter((mon) => {
      const name = tServer(lang, mon.nameKey, mon.name).toLowerCase();
      return name.includes(q) || mon.kind.toLowerCase().includes(q) || mon.id.toLowerCase().includes(q);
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
    if (intelLevel === "Mastered") return "+5% inc / +2% more";
    if (intelLevel === "TacticsRevealed") return "+3% inc";
    return t(lang, "noBonusYet");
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
                        <div className="slot-item-name">{localizedName}</div>
                        <div className="tiny-label muted tabular">
                          {mon.kind} · {kills} {t(lang, "killsLabel")}
                        </div>
                      </div>
                    </div>
                    <span className={`badge ${intel !== "None" ? "codex-intel-badge" : ""}`}>{intel}</span>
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
                          {dt} {Math.round(val)}%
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

          <div className="filter-pills">
            {LORE_FILTERS.map((f) => (
              <button
                key={f}
                type="button"
                className={`filter-pill ${loreFilter === f ? "active" : ""}`}
                onClick={() => setLoreFilter(f)}
              >
                {f}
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
                      <strong className="small-label">{isUnlocked ? title : entry.id}</strong>
                      <span className="badge inline-icon-row">
                        {isUnlocked ? <BookOpen size={11} aria-hidden="true" /> : <Lock size={11} aria-hidden="true" />}
                        {entry.kind}
                      </span>
                    </div>
                    {isUnlocked ? (
                      <p className="codex-lore-body small-label">{body}</p>
                    ) : (
                      <p className="tiny-label muted no-margin">
                        {t(lang, "unlockHint")}: {entry.unlockEvent} ({entry.unlockRefId})
                      </p>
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
                    <span className="badge">{ach.category}</span>
                  </div>
                  <p className="tiny-label muted no-margin">
                    {ach.hidden && !isUnlocked ? t(lang, "discoverHint") : desc}
                  </p>
                </div>
              );
            })}
          </div>
        ))}
    </section>
  );
}

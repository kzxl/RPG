import { useEffect, useState } from "react";
import { ImmuneShieldIcon } from "../GameIcons";
import type { MonsterTickDto, Vec2Dto } from "../../api/types";
import { getImageUrlForAsset, getPortraitUrl } from "../../game/assetLoader";
import {
  BOSS_DISENGAGE_RADIUS_METERS,
  BOSS_NEAR_RADIUS_METERS,
  selectVisibleBoss,
} from "../../game/bossProximity";
import { getBossChoreographyLabel, getMonsterDisplayName, getStatusDisplayName } from "../../game/displayNames";
import { t, tServer, type UiLang } from "../../i18n/uiText";

export { BOSS_DISENGAGE_RADIUS_METERS, BOSS_NEAR_RADIUS_METERS, selectVisibleBoss };

interface Props {
  lang: UiLang;
  boss?: MonsterTickDto | null;
  monsters?: MonsterTickDto[];
  playerPosition?: Vec2Dto | null;
  focusedMonsterId?: string | null;
}

export function BossFrame({ lang, boss: bossProp, monsters, playerPosition, focusedMonsterId }: Props) {
  const [fallbackIds, setFallbackIds] = useState<Record<string, boolean>>({});
  const boss =
    bossProp !== undefined
      ? bossProp && bossProp.kind === "Boss" && bossProp.health > 0
        ? bossProp
        : null
      : monsters
        ? selectVisibleBoss(monsters, playerPosition, null, focusedMonsterId)
        : null;
  const bossId = boss?.id ?? null;
  const ratio = boss && boss.maxHealth > 0 ? Math.max(0, Math.min(1, boss.health / boss.maxHealth)) : 0;
  const [lagState, setLagState] = useState<{ id: string | null; ratio: number }>({ id: null, ratio: 0 });

  useEffect(() => {
    if (!bossId) {
      setLagState({ id: null, ratio: 0 });
      return;
    }
    setLagState((prev) => {
      if (prev.id !== bossId || ratio >= prev.ratio) {
        return { id: bossId, ratio };
      }
      return prev;
    });
    const timer = window.setTimeout(() => {
      setLagState({ id: bossId, ratio });
    }, 140);
    return () => window.clearTimeout(timer);
  }, [bossId, ratio]);

  if (!boss) return null;

  const phase = `P${Math.max(1, boss.bossPhase || 1)}`;
  const maxPhases = Math.max(1, boss.bossMaxPhases ?? 3);
  const lagRatio = lagState.id === bossId ? Math.max(ratio, lagState.ratio) : ratio;
  const portraitSrc = fallbackIds[boss.templateId]
    ? getImageUrlForAsset("combatant", boss.templateId)
    : getPortraitUrl(boss.templateId);

  const bossName = getMonsterDisplayName(boss, lang);
  const castRatio =
    boss.telegraphSkillName && (boss.telegraphRemainingSeconds ?? 0) > 0
      ? Math.max(0, Math.min(1, 1 - (boss.telegraphRemainingSeconds ?? 0) / Math.max(0.05, boss.telegraphTotalSeconds ?? 1)))
      : null;
  const castSkillLabel = boss.telegraphSkillName
    ? (boss.telegraphSkillNameKey
        ? tServer(lang, boss.telegraphSkillNameKey, boss.telegraphSkillName)
        : boss.telegraphSkillName)
    : null;

  return (
    <div className="boss-hud panel-ornate">
      <div className="boss-row">
        <img
          src={portraitSrc}
          alt={bossName}
          className="boss-portrait"
          onError={() => {
            if (!fallbackIds[boss.templateId]) {
              setFallbackIds((prev) => ({ ...prev, [boss.templateId]: true }));
            }
          }}
        />
        <div className="boss-body">
          <div className="boss-heading">
            <strong className="boss-name" title={bossName}>{bossName}</strong>
            <span className="badge tabular">Lv.{boss.level}</span>
            <span className="badge">{phase}/{maxPhases}</span>
            {boss.bossIsVulnerable && (
              <span className="badge boss-state-vulnerable">{t(lang, "bossVulnerable")}</span>
            )}
            {boss.bossIsEnraged && (
              <span className="badge boss-state-enraged">{t(lang, "bossEnraged")}</span>
            )}
            {boss.bossChoreographyState &&
              boss.bossChoreographyState !== "Combat" &&
              boss.bossChoreographyState !== "Vulnerable" &&
              boss.bossChoreographyState !== "Enraged" && (
                <span className="badge">{getBossChoreographyLabel(boss.bossChoreographyState, lang)}</span>
              )}
            {boss.isImmuneToDamage && (
              <span className="badge target-immune">
                <ImmuneShieldIcon size={12} /> {t(lang, "immune")}
              </span>
            )}
            <span className="boss-hp-text tabular">
              {Math.ceil(boss.health).toLocaleString()} / {Math.ceil(boss.maxHealth).toLocaleString()}
            </span>
          </div>
          <div className="boss-track">
            <span className="boss-track-lag" style={{ transform: `scaleX(${lagRatio})` }} />
            <span className="boss-track-fill" style={{ transform: `scaleX(${ratio})` }} />
            {Array.from({ length: Math.max(0, maxPhases - 1) }).map((_, idx) => (
              <i
                key={idx}
                className="boss-phase-tick"
                style={{ left: `${((idx + 1) / maxPhases) * 100}%` }}
              />
            ))}
          </div>
          {castRatio !== null && castSkillLabel && (
            <div className="boss-cast-bar">
              <span className="boss-cast-fill" style={{ transform: `scaleX(${castRatio})` }} />
              <span className="boss-cast-label">{t(lang, "castingLabel")}: {castSkillLabel}</span>
            </div>
          )}
          {(boss.activeStatuses?.length ?? 0) > 0 && (
            <div className="target-meta-row">
              {boss.activeStatuses?.slice(0, 5).map((st) => {
                const stName = getStatusDisplayName(st, lang);
                return (
                  <span key={st.statusId} className="target-chip status" title={stName}>
                    {stName} {st.remainingSeconds.toFixed(0)}s
                  </span>
                );
              })}
            </div>
          )}
        </div>
      </div>
    </div>
  );
}

import {
  Crosshair,
  Flame,
  FlaskConical,
  Heart,
  Orbit,
  Plus,
  Shield,
  Snowflake,
  Sparkles,
  Swords,
  Wind,
  Zap,
} from "lucide-react";
import type { InventoryAndBuildSnapshot, PlayerTickDto } from "../api/types";
import {
  PLAYER_RESISTANCE_CAP,
  computeAttributeContributions,
  computeAttributeShares,
  computeCombatSummary,
  getDamageToneClass,
} from "../game/characterStatsView";
import { getDamageTypeLabel } from "../game/displayNames";
import { t, type UiLang } from "../i18n/uiText";

interface Props {
  build: InventoryAndBuildSnapshot;
  livePlayer?: PlayerTickDto | null;
  busy: boolean;
  lang: UiLang;
  onAllocateAttribute: (attr: "str" | "dex" | "int", points: number) => void;
}

function renderDamageIcon(damageType: string) {
  const tone = getDamageToneClass(damageType);
  switch (tone) {
    case "dmg-fire":
      return <Flame size={14} className="dmg-icon-fire" aria-hidden="true" />;
    case "dmg-cold":
      return <Snowflake size={14} className="dmg-icon-cold" aria-hidden="true" />;
    case "dmg-lightning":
      return <Zap size={14} className="dmg-icon-lightning" aria-hidden="true" />;
    case "dmg-acid":
      return <FlaskConical size={14} className="dmg-icon-acid" aria-hidden="true" />;
    case "dmg-chaos":
      return <Orbit size={14} className="dmg-icon-chaos" aria-hidden="true" />;
    default:
      return <Shield size={14} className="dmg-icon-physical" aria-hidden="true" />;
  }
}

function clampRatio(current: number, max: number): number {
  if (max <= 0) return 0;
  return Math.max(0, Math.min(1, current / max));
}

export function CharacterStatsTab({ build, livePlayer, busy, lang, onAllocateAttribute }: Props) {
  const d = build.derivedStats;
  const contrib = computeAttributeContributions(d);
  const shares = computeAttributeShares(d);
  const summary = computeCombatSummary(build);
  const unspent = build.unspentAttributePoints;

  const attrCards = [
    {
      key: "str" as const,
      label: t(lang, "attrStrength"),
      short: "STR",
      value: d.strength,
      share: shares.strPct,
      icon: Swords,
      iconClass: "dmg-icon-fire",
      bonusLine: `+${contrib.str.bonusHp} HP · +${contrib.str.bonusPhysPct.toFixed(1)}% ${getDamageTypeLabel("Physical", lang)}`,
    },
    {
      key: "dex" as const,
      label: t(lang, "attrDexterity"),
      short: "DEX",
      value: d.dexterity,
      share: shares.dexPct,
      icon: Crosshair,
      iconClass: "dmg-icon-acid",
      bonusLine: `+${contrib.dex.bonusAcc} ${t(lang, "statAccuracy")} · +${contrib.dex.bonusEva} ${t(lang, "statEvasion")} · +${contrib.dex.bonusCritPct.toFixed(1)}% ${t(lang, "statCritChance")}`,
    },
    {
      key: "int" as const,
      label: t(lang, "attrIntelligence"),
      short: "INT",
      value: d.intelligence,
      share: shares.intPct,
      icon: Sparkles,
      iconClass: "dmg-icon-cold",
      bonusLine: `+${contrib.int.bonusMana} ${t(lang, "vitalMana")} · +${contrib.int.bonusEs} ES · +${contrib.int.bonusElemPct.toFixed(1)}% Elem`,
    },
  ];

  const hpMax = Math.round(livePlayer?.maxHealth ?? d.maxHealth);
  const hpCur = livePlayer ? Math.round(Math.max(0, livePlayer.health)) : hpMax;
  const mpMax = Math.round(livePlayer?.maxMana ?? d.maxMana);
  const mpCur = livePlayer ? Math.round(Math.max(0, livePlayer.mana)) : mpMax;
  const esMax = Math.round(livePlayer?.maxEnergyShield ?? d.maxEnergyShield);
  const esCur = livePlayer ? Math.round(Math.max(0, livePlayer.energyShield)) : esMax;

  const vitals = [
    {
      key: "hp",
      label: t(lang, "vitalHealth"),
      cur: hpCur,
      max: hpMax,
      ratio: clampRatio(hpCur, hpMax),
      icon: Heart,
      iconClass: "dmg-icon-fire",
    },
    {
      key: "mp",
      label: t(lang, "vitalMana"),
      cur: mpCur,
      max: mpMax,
      ratio: clampRatio(mpCur, mpMax),
      icon: Sparkles,
      iconClass: "dmg-icon-cold",
    },
    {
      key: "es",
      label: t(lang, "vitalEnergyShield"),
      cur: esCur,
      max: esMax,
      ratio: clampRatio(esCur, esMax),
      icon: Shield,
      iconClass: "dmg-icon-cold",
    },
  ];

  const moveSpeed = livePlayer?.moveSpeedMeters;

  return (
    <div className="char-section">
      {/* ── Attributes Deck ── */}
      <section className="char-section" aria-label={t(lang, "attributesLabel")}>
        <div className="char-section-head">
          <h3 className="char-section-title">{t(lang, "attributesLabel")}</h3>
          <span className="char-section-meta">
            {t(lang, "unspentAttrShort")}: {unspent}
          </span>
        </div>

        <div className="char-attr-split-wrap">
          <div className="char-attr-split-bar" aria-label={t(lang, "buildDistribution")}>
            <div className="char-attr-split-seg str" style={{ flexGrow: Math.max(shares.strPct, 1) }} />
            <div className="char-attr-split-seg dex" style={{ flexGrow: Math.max(shares.dexPct, 1) }} />
            <div className="char-attr-split-seg int" style={{ flexGrow: Math.max(shares.intPct, 1) }} />
          </div>
          <div className="char-attr-split-legend">
            <span className="char-attr-legend-item">
              <span className="char-legend-dot" />
              STR {shares.strPct}%
            </span>
            <span className="char-attr-legend-item">
              <span className="char-legend-dot available" />
              DEX {shares.dexPct}%
            </span>
            <span className="char-attr-legend-item">
              <span className="char-legend-dot" />
              INT {shares.intPct}%
            </span>
          </div>
        </div>

        <div className="char-attr-grid">
          {attrCards.map(({ key, label, value, icon: Icon, iconClass, bonusLine }) => {
            const disabledOne = busy || unspent < 1;
            const disabledFive = busy || unspent < 5;
            return (
              <div key={key} className={`char-attr-card ${key}`}>
                <div className="char-attr-head">
                  <span className="char-attr-label-row">
                    <Icon size={15} className={iconClass} aria-hidden="true" />
                    <span className="char-attr-label">{label}</span>
                  </span>
                  <span className="char-attr-value">{value}</span>
                </div>
                <div className="char-attr-bonus">{bonusLine}</div>
                <div className="char-attr-actions">
                  <button
                    type="button"
                    className="char-alloc-btn"
                    disabled={disabledOne}
                    aria-label={`${t(lang, "allocateOne")} ${label}`}
                    title={disabledOne ? t(lang, "noUnspentPoints") : `${t(lang, "allocateOne")} ${label}`}
                    onClick={() => onAllocateAttribute(key, 1)}
                  >
                    <Plus size={12} aria-hidden="true" />
                    +1
                  </button>
                  <button
                    type="button"
                    className="char-alloc-btn"
                    disabled={disabledFive}
                    aria-label={`${t(lang, "allocateFive")} ${label}`}
                    title={disabledFive ? t(lang, "needFivePoints") : `${t(lang, "allocateFive")} ${label}`}
                    onClick={() => onAllocateAttribute(key, 5)}
                  >
                    +5
                  </button>
                </div>
              </div>
            );
          })}
        </div>
      </section>

      {/* ── Vitals Pool Strip ── */}
      <section className="char-section" aria-label={t(lang, "vitalsCombat")}>
        <div className="char-section-head">
          <h3 className="char-section-title">{t(lang, "vitalsCombat")}</h3>
          <div className="char-vitals-meta">
            <span className="char-meta-pill">
              <Shield size={12} aria-hidden="true" />
              {t(lang, "vitalEhp")}: <strong>{summary.effectiveHp}</strong>
            </span>
            {typeof moveSpeed === "number" && moveSpeed > 0 && (
              <span className="char-meta-pill">
                <Wind size={12} aria-hidden="true" />
                {t(lang, "vitalMoveSpeed")}: <strong>{moveSpeed.toFixed(1)} m/s</strong>
              </span>
            )}
          </div>
        </div>

        <div className="char-vitals-strip">
          {vitals.map(({ key, label, cur, max, ratio, icon: Icon, iconClass }) => (
            <div key={key} className="char-vital-card">
              <div className="char-vital-head">
                <span className="char-vital-label">
                  <Icon size={13} className={iconClass} aria-hidden="true" />
                  {label}
                </span>
                <span className="char-vital-num">{livePlayer ? `${cur} / ${max}` : `${max}`}</span>
              </div>
              <div className="char-vital-bar-track">
                <div
                  className={`char-vital-bar-fill ${key}`}
                  style={{ transform: `scaleX(${ratio})` }}
                />
              </div>
            </div>
          ))}
        </div>

        {/* ── 2-Column Combat Ledger ── */}
        <div className="char-combat-grid">
          <div className="char-ledger-card">
            <div className="char-ledger-head">
              <Swords size={14} aria-hidden="true" />
              {t(lang, "offenseSection")}
            </div>
            <div className="char-ledger-row">
              <div className="char-ledger-label">
                <span>{t(lang, "statPrimaryDps")}</span>
                {summary.primarySkill && (
                  <span className="char-ledger-sub">{summary.primarySkill.skillName}</span>
                )}
              </div>
              <span className="char-ledger-value">
                {summary.primarySkill ? Math.round(summary.primarySkill.estimatedDps) : "-"}
              </span>
            </div>
            <div className="char-ledger-row">
              <span className="char-ledger-label">{t(lang, "statCritChance")}</span>
              <span className="char-ledger-value">{d.critChance.toFixed(1)}%</span>
            </div>
            <div className="char-ledger-row">
              <span className="char-ledger-label">{t(lang, "statCritMult")}</span>
              <span className="char-ledger-value">{(d.critMultiplier * 100).toFixed(0)}%</span>
            </div>
            <div className="char-ledger-row">
              <span className="char-ledger-label">{t(lang, "statAccuracy")}</span>
              <span className="char-ledger-value">{d.accuracy.toFixed(0)}</span>
            </div>
          </div>

          <div className="char-ledger-card">
            <div className="char-ledger-head">
              <Shield size={14} aria-hidden="true" />
              {t(lang, "defenseSection")}
            </div>
            <div className="char-ledger-row">
              <span className="char-ledger-label">{t(lang, "vitalEhp")}</span>
              <span className="char-ledger-value">{summary.effectiveHp}</span>
            </div>
            <div className="char-ledger-row">
              <span className="char-ledger-label">{t(lang, "statArmour")}</span>
              <span className="char-ledger-value">{d.armour}</span>
            </div>
            <div className="char-ledger-row">
              <span className="char-ledger-label">{t(lang, "statEvasion")}</span>
              <span className="char-ledger-value">{d.evasion.toFixed(0)}</span>
            </div>
            <div className="char-ledger-row">
              <span className="char-ledger-label">{t(lang, "statBlockChance")}</span>
              <span className="char-ledger-value">{d.blockChance.toFixed(1)}%</span>
            </div>
          </div>
        </div>
      </section>

      {/* ── Resistances Matrix ── */}
      <section className="char-section" aria-label={t(lang, "resistances")}>
        <div className="char-section-head">
          <h3 className="char-section-title">
            {t(lang, "resistances")} ({t(lang, "resCapLabel")} {PLAYER_RESISTANCE_CAP}%)
          </h3>
          <span className="char-section-meta">
            {summary.cappedResistCount}/{summary.orderedResistances.length} {t(lang, "resCappedSummary")} · {t(lang, "resAvgLabel")} {summary.avgResistance}%
          </span>
        </div>

        <div className="char-res-grid">
          {summary.orderedResistances.map((entry) => {
            const toneClass = getDamageToneClass(entry.key);
            const stateClass = entry.isNegative ? "negative" : entry.isCapped ? "capped" : "";
            return (
              <div key={entry.key} className={`char-res-card ${stateClass}`}>
                <div className="char-res-head">
                  <span className="char-res-name-row">
                    {renderDamageIcon(entry.key)}
                    <span>{getDamageTypeLabel(entry.key, lang)}</span>
                  </span>
                  <span className={`char-res-val ${stateClass}`}>
                    {entry.value.toFixed(0)}%
                  </span>
                </div>
                <div className="char-res-track">
                  <div className="char-res-tick" aria-hidden="true" />
                  <div
                    className={`char-res-fill ${entry.isNegative ? "negative" : toneClass}`}
                    style={{ transform: `scaleX(${entry.fillRatio})` }}
                  />
                </div>
                {(entry.isCapped || entry.isNegative) && (
                  <div className="char-res-head">
                    <span className="char-res-tag">
                      {entry.isNegative ? t(lang, "resVulnerableTag") : t(lang, "resCappedTag")}
                    </span>
                  </div>
                )}
              </div>
            );
          })}
        </div>
      </section>
    </div>
  );
}

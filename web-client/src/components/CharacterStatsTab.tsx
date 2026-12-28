import { useEffect, useMemo, useRef, useState } from "react";
import {
  Check,
  ChevronDown,
  ChevronUp,
  Crosshair,
  Flame,
  FlaskConical,
  Heart,
  Minus,
  Orbit,
  RotateCcw,
  Shield,
  SlidersHorizontal,
  Snowflake,
  Sparkles,
  Swords,
  Wind,
  Zap,
} from "lucide-react";
import type { DerivedStatsDto, InventoryAndBuildSnapshot, PlayerTickDto } from "../api/types";
import {
  CANONICAL_DAMAGE_ORDER,
  PLAYER_RESISTANCE_CAP,
  computeAttributeContributions,
  computeAttributeShares,
  computeCombatSummary,
  computeNextAttributeMilestone,
  computeStatDeltas,
  getDamageToneClass,
  previewAttributeAllocation,
  type PendingAttributes,
} from "../game/characterStatsView";
import { getDamageTypeLabel, getSkillSlotDisplayName, getStatusDisplayName } from "../game/displayNames";
import { t, type UiLang } from "../i18n/uiText";

interface Props {
  build: InventoryAndBuildSnapshot;
  livePlayer?: PlayerTickDto | null;
  busy: boolean;
  lang: UiLang;
  onApplyAttributes: (pending: PendingAttributes) => Promise<void>;
}

const STATS_DETAIL_STORAGE_KEY = "ashwalker_stats_details";
const EMPTY_PENDING: PendingAttributes = { str: 0, dex: 0, int: 0 };

function readStoredStatsDetails(): boolean {
  try {
    return typeof window !== "undefined" && window.localStorage?.getItem(STATS_DETAIL_STORAGE_KEY) === "1";
  } catch {
    return false;
  }
}

function writeStoredStatsDetails(enabled: boolean): void {
  try {
    if (typeof window !== "undefined") {
      window.localStorage?.setItem(STATS_DETAIL_STORAGE_KEY, enabled ? "1" : "0");
    }
  } catch {
    // ignore storage errors
  }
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

function formatDeltaBadge(value: number, suffix = ""): string {
  const sign = value > 0 ? "+" : "";
  return `${sign}${value}${suffix}`;
}

export function CharacterStatsTab({ build, livePlayer, busy, lang, onApplyAttributes }: Props) {
  const d = build.derivedStats;
  const unspent = build.unspentAttributePoints;

  const [pending, setPending] = useState<PendingAttributes>(EMPTY_PENDING);
  const [hoveredDelta, setHoveredDelta] = useState<{ attr: "str" | "dex" | "int"; amount: number } | null>(null);
  const [detailsPinned, setDetailsPinned] = useState<boolean>(() => readStoredStatsDetails());
  const [altHeld, setAltHeld] = useState(false);
  const [selectedSkillSlot, setSelectedSkillSlot] = useState<number | null>(null);
  const [deltas, setDeltas] = useState<Record<string, number>>({});

  const prevStatsRef = useRef<{ charId: string; stats: DerivedStatsDto } | null>(null);
  const deltaTimerRef = useRef<number | null>(null);

  const showDetails = detailsPinned || altHeld;

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Alt") setAltHeld(true);
    };
    const onKeyUp = (e: KeyboardEvent) => {
      if (e.key === "Alt") setAltHeld(false);
    };
    const onBlur = () => setAltHeld(false);
    window.addEventListener("keydown", onKeyDown);
    window.addEventListener("keyup", onKeyUp);
    window.addEventListener("blur", onBlur);
    return () => {
      window.removeEventListener("keydown", onKeyDown);
      window.removeEventListener("keyup", onKeyUp);
      window.removeEventListener("blur", onBlur);
    };
  }, []);

  useEffect(() => {
    setPending(EMPTY_PENDING);
    setHoveredDelta(null);
  }, [build.characterId, unspent]);

  useEffect(() => {
    const prev = prevStatsRef.current;
    if (!prev || prev.charId !== build.characterId) {
      prevStatsRef.current = { charId: build.characterId, stats: d };
      setDeltas({});
      return;
    }
    const nextDeltas = computeStatDeltas(prev.stats, d);
    prevStatsRef.current = { charId: build.characterId, stats: d };
    if (Object.keys(nextDeltas).length > 0) {
      setDeltas(nextDeltas);
      if (deltaTimerRef.current !== null) window.clearTimeout(deltaTimerRef.current);
      deltaTimerRef.current = window.setTimeout(() => {
        setDeltas({});
        deltaTimerRef.current = null;
      }, 1700);
    }
    return () => {
      if (deltaTimerRef.current !== null) {
        window.clearTimeout(deltaTimerRef.current);
        deltaTimerRef.current = null;
      }
    };
  }, [build.characterId, d]);

  const totalPending = pending.str + pending.dex + pending.int;
  const remainingUnspent = Math.max(0, unspent - totalPending);

  const effectivePending = useMemo<PendingAttributes>(() => {
    if (!hoveredDelta || hoveredDelta.amount <= 0) return pending;
    const clampedAdd = Math.min(hoveredDelta.amount, remainingUnspent);
    if (clampedAdd <= 0) return pending;
    return {
      ...pending,
      [hoveredDelta.attr]: pending[hoveredDelta.attr] + clampedAdd,
    };
  }, [pending, hoveredDelta, remainingUnspent]);

  const preview = useMemo(
    () => previewAttributeAllocation(d, build.level, effectivePending),
    [d, build.level, effectivePending]
  );

  const previewStats = useMemo<DerivedStatsDto>(
    () => ({
      ...d,
      strength: d.strength + pending.str,
      dexterity: d.dexterity + pending.dex,
      intelligence: d.intelligence + pending.int,
    }),
    [d, pending]
  );

  const contrib = useMemo(() => computeAttributeContributions(previewStats), [previewStats]);
  const shares = useMemo(() => computeAttributeShares(previewStats), [previewStats]);
  const summary = useMemo(() => computeCombatSummary(build), [build]);

  const sortedSkills = useMemo(
    () => [...build.skillBar].sort((a, b) => b.estimatedDps - a.estimatedDps),
    [build.skillBar]
  );
  const activeSkill = useMemo(() => {
    if (sortedSkills.length === 0) return null;
    if (selectedSkillSlot !== null) {
      const found = sortedSkills.find((s) => s.slotIndex === selectedSkillSlot);
      if (found) return found;
    }
    return sortedSkills[0];
  }, [sortedSkills, selectedSkillSlot]);

  function toggleDetails() {
    setDetailsPinned((prev) => {
      const next = !prev;
      writeStoredStatsDetails(next);
      return next;
    });
  }

  function stagePoints(attr: "str" | "dex" | "int", amount: number) {
    setPending((prev) => {
      const used = prev.str + prev.dex + prev.int;
      const room = Math.max(0, unspent - used);
      const add = Math.min(amount, room);
      if (add <= 0) return prev;
      return { ...prev, [attr]: prev[attr] + add };
    });
  }

  function unstagePoint(attr: "str" | "dex" | "int") {
    setPending((prev) => {
      if (prev[attr] <= 0) return prev;
      return { ...prev, [attr]: prev[attr] - 1 };
    });
  }

  async function commitPending() {
    if (totalPending <= 0 || busy) return;
    const toApply = { ...pending };
    setHoveredDelta(null);
    await onApplyAttributes(toApply);
  }

  const renderDelta = (key: string, suffix = "") => {
    const val = deltas[key];
    if (!val) return null;
    return (
      <span className={`char-delta-badge ${val > 0 ? "up" : "down"}`}>
        {formatDeltaBadge(val, suffix)}
      </span>
    );
  };

  const attrCards = [
    {
      key: "str" as const,
      label: t(lang, "attrStrength"),
      value: d.strength,
      staged: pending.str,
      baseVal: d.baseStrength ?? 0,
      icon: Swords,
      iconClass: "dmg-icon-fire",
      bonusLine: `+${contrib.str.bonusHp} HP · +${contrib.str.bonusPhysPct.toFixed(1)}% ${getDamageTypeLabel("Physical", lang)}`,
      milestoneReward: `+0.5% ${t(lang, "physShort")}`,
      deltaKey: "strength",
    },
    {
      key: "dex" as const,
      label: t(lang, "attrDexterity"),
      value: d.dexterity,
      staged: pending.dex,
      baseVal: d.baseDexterity ?? 0,
      icon: Crosshair,
      iconClass: "dmg-icon-acid",
      bonusLine: `+${contrib.dex.bonusAcc} ${t(lang, "statAccuracy")} · +${contrib.dex.bonusEva} ${t(lang, "statEvasion")} · +${contrib.dex.bonusCritPct.toFixed(1)}% ${t(lang, "statCritChance")}`,
      milestoneReward: `+0.2% ${t(lang, "critShort")}`,
      deltaKey: "dexterity",
    },
    {
      key: "int" as const,
      label: t(lang, "attrIntelligence"),
      value: d.intelligence,
      staged: pending.int,
      baseVal: d.baseIntelligence ?? 0,
      icon: Sparkles,
      iconClass: "dmg-icon-cold",
      bonusLine: `+${contrib.int.bonusMana} ${t(lang, "vitalMana")} · +${contrib.int.bonusEs} ${t(lang, "esShort")} · +${contrib.int.bonusElemPct.toFixed(1)}% ${t(lang, "elemShort")}`,
      milestoneReward: `+0.5% ${t(lang, "elemShort")}`,
      deltaKey: "intelligence",
    },
  ];

  const hpMax = Math.round(livePlayer?.maxHealth ?? d.maxHealth);
  const hpCur = livePlayer ? Math.round(Math.max(0, livePlayer.health)) : hpMax;
  const mpMax = Math.round(livePlayer?.maxMana ?? d.maxMana);
  const mpCur = livePlayer ? Math.round(Math.max(0, livePlayer.mana)) : mpMax;
  const esMax = Math.round(livePlayer?.maxEnergyShield ?? d.maxEnergyShield);
  const esCur = livePlayer ? Math.round(Math.max(0, livePlayer.energyShield)) : esMax;

  const inCombat = livePlayer?.inCombat ?? false;
  const hpRegenNow = inCombat ? (d.healthRegenInCombat ?? 0) : (d.healthRegenOutOfCombat ?? 0);
  const mpRegenNow = inCombat ? (d.manaRegenInCombat ?? 0) : (d.manaRegenOutOfCombat ?? 0);
  const esRecharging = livePlayer?.isEnergyShieldRecharging ?? false;

  const vitals = [
    {
      key: "hp",
      label: t(lang, "vitalHealth"),
      cur: hpCur,
      max: hpMax,
      ratio: clampRatio(hpCur, hpMax),
      icon: Heart,
      iconClass: "dmg-icon-fire",
      regenText: hpRegenNow > 0 ? `+${hpRegenNow.toFixed(1)}/s` : null,
      previewDelta: preview.hpDelta,
      deltaKey: "maxHealth",
      statusTag: null as string | null,
    },
    {
      key: "mp",
      label: t(lang, "vitalMana"),
      cur: mpCur,
      max: mpMax,
      ratio: clampRatio(mpCur, mpMax),
      icon: Sparkles,
      iconClass: "dmg-icon-cold",
      regenText: mpRegenNow > 0 ? `+${mpRegenNow.toFixed(1)}/s` : null,
      previewDelta: preview.manaDelta,
      deltaKey: "maxMana",
      statusTag: null as string | null,
    },
    {
      key: "es",
      label: t(lang, "vitalEnergyShield"),
      cur: esCur,
      max: esMax,
      ratio: clampRatio(esCur, esMax),
      icon: Shield,
      iconClass: "dmg-icon-cold",
      regenText: (d.energyShieldRechargePerSecond ?? 0) > 0 && esRecharging
        ? `+${(d.energyShieldRechargePerSecond ?? 0).toFixed(1)}/s`
        : null,
      previewDelta: preview.esDelta,
      deltaKey: "maxEnergyShield",
      statusTag: esRecharging ? t(lang, "statEsRecharging") : null,
    },
  ];

  const moveSpeed = livePlayer?.moveSpeedMeters;
  const activeStatuses = livePlayer?.activeStatuses ?? [];
  const blockEff = d.blockEffectiveness ?? 0;
  const estHitPct = d.estimatedHitChance ?? 100;
  const estEvadePct = d.estimatedEvadeChance ?? 0;
  const atkSpeed = d.attackSpeedMultiplier ?? 1;
  const spellSpeed = d.spellSpeedMultiplier ?? 1;
  const cdrPct = d.cooldownReductionPercent ?? 0;
  const costMult = d.resourceCostMultiplier ?? 1;
  const critAvoid = d.critAvoidance ?? 0;

  return (
    <div className="char-section">
      {/* ── Attributes Deck ── */}
      <section className="char-section" aria-label={t(lang, "attributesLabel")}>
        <div className="char-section-head">
          <h3 className="char-section-title">{t(lang, "attributesLabel")}</h3>
          <div className="char-attr-head-tools">
            <span className={`char-section-meta ${remainingUnspent > 0 ? "is-highlight" : ""}`}>
              {t(lang, "unspentAttrShort")}: {remainingUnspent}
              {totalPending > 0 ? ` (${t(lang, "pendingPointsLabel")}: +${totalPending})` : ""}
            </span>
            {totalPending > 0 && (
              <div className="char-pending-actions">
                <button
                  type="button"
                  className="char-pending-btn confirm"
                  disabled={busy}
                  onClick={() => void commitPending()}
                >
                  <Check size={12} aria-hidden="true" />
                  {t(lang, "applyAttributes")} (+{totalPending})
                </button>
                <button
                  type="button"
                  className="char-pending-btn"
                  disabled={busy}
                  onClick={() => setPending(EMPTY_PENDING)}
                >
                  <RotateCcw size={12} aria-hidden="true" />
                  {t(lang, "resetAttributes")}
                </button>
              </div>
            )}
          </div>
        </div>

        <div className="char-attr-split-wrap">
          <div className="char-attr-split-bar" aria-label={t(lang, "buildDistribution")}>
            <div className="char-attr-split-seg str" style={{ flexGrow: Math.max(shares.strPct, 1) }} />
            <div className="char-attr-split-seg dex" style={{ flexGrow: Math.max(shares.dexPct, 1) }} />
            <div className="char-attr-split-seg int" style={{ flexGrow: Math.max(shares.intPct, 1) }} />
          </div>
          <div className="char-attr-split-legend">
            <span className="char-attr-legend-item">
              <span className="char-attr-dot str" />
              STR {shares.strPct}%
            </span>
            <span className="char-attr-legend-item">
              <span className="char-attr-dot dex" />
              DEX {shares.dexPct}%
            </span>
            <span className="char-attr-legend-item">
              <span className="char-attr-dot int" />
              INT {shares.intPct}%
            </span>
          </div>
        </div>

        <div className="char-attr-grid">
          {attrCards.map(({ key, label, value, staged, baseVal, icon: Icon, iconClass, bonusLine, milestoneReward, deltaKey }) => {
            const totalWithStaged = value + staged;
            const milestone = computeNextAttributeMilestone(totalWithStaged);
            const gearBonus = baseVal > 0 ? Math.max(0, value - baseVal) : 0;
            const disabledAddOne = busy || remainingUnspent < 1;
            const disabledAddFive = busy || remainingUnspent < 5;
            const disabledMax = busy || remainingUnspent < 1;
            const breakdownTitle =
              baseVal > 0
                ? `${t(lang, "attrBaseLabel")}: ${baseVal} · ${t(lang, "attrBonusLabel")}: ${gearBonus}`
                : undefined;

            return (
              <div key={key} className={`char-attr-card ${key} ${staged > 0 ? "has-pending" : ""}`}>
                <div className="char-attr-head">
                  <span className="char-attr-label-row">
                    <Icon size={15} className={iconClass} aria-hidden="true" />
                    <span className="char-attr-label">{label}</span>
                  </span>
                  <span className="char-attr-value-wrap" title={breakdownTitle}>
                    <span className={`char-attr-value ${staged > 0 ? "is-preview" : ""}`}>
                      {totalWithStaged}
                    </span>
                    {staged > 0 && <span className="char-staged-pill">+{staged}</span>}
                    {renderDelta(deltaKey)}
                  </span>
                </div>

                {showDetails && baseVal > 0 && (
                  <div className="char-attr-breakdown">
                    {t(lang, "attrBaseLabel")} {baseVal} + {t(lang, "attrBonusLabel")} {gearBonus}
                  </div>
                )}

                <div className="char-attr-bonus">{bonusLine}</div>

                <div className="char-attr-milestone" title={`${t(lang, "attrMilestoneLabel")}: ${milestone.next} (${milestoneReward})`}>
                  <div className="char-attr-milestone-head">
                    <span>{t(lang, "attrMilestoneLabel")}: {milestone.current}/{milestone.next}</span>
                    <span className="char-attr-milestone-reward">{milestoneReward}</span>
                  </div>
                  <div className="char-attr-milestone-track">
                    <div
                      className={`char-attr-milestone-fill ${key}`}
                      style={{ transform: `scaleX(${milestone.progressRatio})` }}
                    />
                  </div>
                </div>

                <div className="char-attr-actions">
                  {staged > 0 && (
                    <button
                      type="button"
                      className="char-alloc-btn undo"
                      disabled={busy}
                      aria-label={`${t(lang, "allocateUndo")} ${label}`}
                      onClick={() => unstagePoint(key)}
                    >
                      <Minus size={11} aria-hidden="true" />
                    </button>
                  )}
                  <button
                    type="button"
                    className="char-alloc-btn"
                    disabled={disabledAddOne}
                    aria-label={`${t(lang, "allocateOne")} ${label}`}
                    title={disabledAddOne ? t(lang, "noUnspentPoints") : `${t(lang, "allocateOne")} ${label}`}
                    onMouseEnter={() => setHoveredDelta({ attr: key, amount: 1 })}
                    onMouseLeave={() => setHoveredDelta(null)}
                    onClick={() => stagePoints(key, 1)}
                  >
                    +1
                  </button>
                  <button
                    type="button"
                    className="char-alloc-btn"
                    disabled={disabledAddFive}
                    aria-label={`${t(lang, "allocateFive")} ${label}`}
                    title={disabledAddFive ? t(lang, "needFivePoints") : `${t(lang, "allocateFive")} ${label}`}
                    onMouseEnter={() => setHoveredDelta({ attr: key, amount: 5 })}
                    onMouseLeave={() => setHoveredDelta(null)}
                    onClick={() => stagePoints(key, 5)}
                  >
                    +5
                  </button>
                  <button
                    type="button"
                    className="char-alloc-btn secondary"
                    disabled={disabledMax}
                    aria-label={`${t(lang, "allocateMax")} ${label}`}
                    onMouseEnter={() => setHoveredDelta({ attr: key, amount: remainingUnspent })}
                    onMouseLeave={() => setHoveredDelta(null)}
                    onClick={() => stagePoints(key, remainingUnspent)}
                  >
                    {t(lang, "allocateMax")}
                  </button>
                </div>
              </div>
            );
          })}
        </div>
      </section>

      {/* ── Active Statuses Strip ── */}
      {activeStatuses.length > 0 && (
        <section className="char-section" aria-label={t(lang, "statActiveStatuses")}>
          <div className="char-section-head">
            <h3 className="char-section-title">{t(lang, "statActiveStatuses")}</h3>
          </div>
          <div className="char-statuses-strip">
            {activeStatuses.map((st) => {
              const isBuff = st.category.toLowerCase() === "buff";
              const stName = getStatusDisplayName(st, lang);
              return (
                <div
                  key={`${st.statusId}-${st.name}`}
                  className={`char-status-chip ${isBuff ? "buff" : "debuff"}`}
                  title={`${stName}${(st.dps ?? 0) > 0 ? ` · ${(st.dps ?? 0).toFixed(1)} DPS` : ""}`}
                >
                  {renderDamageIcon(st.damageType)}
                  <span className="char-status-chip-name">{stName}</span>
                  {(st.stacks ?? 0) > 1 && <span className="char-status-chip-meta">×{st.stacks}</span>}
                  <span className="char-status-chip-meta">{st.remainingSeconds.toFixed(1)}s</span>
                </div>
              );
            })}
          </div>
        </section>
      )}

      {/* ── Vitals Pool Strip ── */}
      <section className="char-section" aria-label={t(lang, "vitalsCombat")}>
        <div className="char-section-head">
          <h3 className="char-section-title">{t(lang, "vitalsCombat")}</h3>
          <div className="char-vitals-meta">
            {typeof moveSpeed === "number" && moveSpeed > 0 && (
              <span className="char-meta-pill">
                <Wind size={12} aria-hidden="true" />
                {t(lang, "vitalMoveSpeed")}: <strong>{moveSpeed.toFixed(1)} m/s</strong>
              </span>
            )}
            <button
              type="button"
              className={`char-detail-toggle ${showDetails ? "active" : ""}`}
              title={showDetails ? t(lang, "statsDetailsActive") : t(lang, "statsDetailsHoldAlt")}
              aria-pressed={detailsPinned}
              onClick={toggleDetails}
            >
              <SlidersHorizontal size={12} aria-hidden="true" />
              <span>{t(lang, "statsDetailsToggle")}</span>
              {showDetails ? <ChevronUp size={12} aria-hidden="true" /> : <ChevronDown size={12} aria-hidden="true" />}
            </button>
          </div>
        </div>

        <div className="char-vitals-strip">
          {vitals.map(({ key, label, cur, max, ratio, icon: Icon, iconClass, regenText, previewDelta, deltaKey, statusTag }) => (
            <div key={key} className="char-vital-card">
              <div className="char-vital-head">
                <span className="char-vital-label">
                  <Icon size={13} className={iconClass} aria-hidden="true" />
                  {label}
                  {statusTag && <span className="char-vital-tag">{statusTag}</span>}
                </span>
                <span className="char-vital-num-wrap">
                  <span className="char-vital-num">
                    {livePlayer ? `${cur} / ${max}` : `${max}`}
                  </span>
                  {previewDelta > 0 && <span className="char-preview-delta">+{previewDelta}</span>}
                  {renderDelta(deltaKey)}
                </span>
              </div>
              <div className="char-vital-bar-track">
                <div
                  className={`char-vital-bar-fill ${key}`}
                  style={{ transform: `scaleX(${ratio})` }}
                />
              </div>
              {regenText && (
                <div className="char-vital-foot">
                  <span>{inCombat ? t(lang, "statInCombat") : t(lang, "statOutOfCombat")}</span>
                  <span className="char-vital-regen">{regenText}</span>
                </div>
              )}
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
                <span>{t(lang, "statSkillDpsTitle")}</span>
                {sortedSkills.length > 1 ? (
                  <select
                    className="char-skill-select"
                    aria-label={t(lang, "statSkillDpsTitle")}
                    value={activeSkill?.slotIndex ?? ""}
                    onChange={(e) => setSelectedSkillSlot(Number(e.target.value))}
                  >
                    {sortedSkills.map((sk) => (
                      <option key={sk.slotIndex} value={sk.slotIndex}>
                        {getSkillSlotDisplayName(sk, lang)} ({Math.round(sk.estimatedDps)})
                      </option>
                    ))}
                  </select>
                ) : (
                  activeSkill && <span className="char-ledger-sub">{getSkillSlotDisplayName(activeSkill, lang)}</span>
                )}
                {activeSkill && (
                  <span className="char-ledger-sub">
                    {getDamageTypeLabel(activeSkill.damageType, lang)}
                    {activeSkill.cooldownSeconds > 0 ? ` · ${t(lang, "statCooldownShort")} ${activeSkill.cooldownSeconds.toFixed(1)}s` : ""}
                    {activeSkill.manaCost > 0 ? ` · ${t(lang, "statManaCostShort")} ${Math.round(activeSkill.manaCost)}` : ""}
                  </span>
                )}
              </div>
              <span className="char-ledger-value">
                {activeSkill ? Math.round(activeSkill.estimatedDps) : "-"}
              </span>
            </div>

            <div className="char-ledger-row">
              <span className="char-ledger-label">{t(lang, "statCritChance")}</span>
              <span className="char-ledger-value-wrap">
                <span className="char-ledger-value">{d.critChance.toFixed(1)}%</span>
                {preview.critDelta > 0 && <span className="char-preview-delta">+{preview.critDelta.toFixed(1)}%</span>}
                {renderDelta("critChance", "%")}
              </span>
            </div>

            <div className="char-ledger-row">
              <span className="char-ledger-label">{t(lang, "statCritMult")}</span>
              <span className="char-ledger-value-wrap">
                <span className="char-ledger-value">{(d.critMultiplier * 100).toFixed(0)}%</span>
                {renderDelta("critMultiplier", "%")}
              </span>
            </div>

            <div className="char-ledger-row" title={t(lang, "statAccuracyTooltip")}>
              <div className="char-ledger-label">
                <span>{t(lang, "statAccuracy")}</span>
                <span className="char-ledger-sub">
                  {t(lang, "statHitChanceEst")}: {estHitPct.toFixed(1)}%
                  {preview.hitPctDelta > 0 ? ` → ${preview.projectedHitPct.toFixed(1)}%` : ""}
                </span>
              </div>
              <span className="char-ledger-value-wrap">
                <span className="char-ledger-value">{d.accuracy.toFixed(0)}</span>
                {preview.accDelta > 0 && <span className="char-preview-delta">+{preview.accDelta}</span>}
                {renderDelta("accuracy")}
              </span>
            </div>

            <div className="char-ledger-row">
              <span className="char-ledger-label">{t(lang, "statAttackSpeed")} / {t(lang, "statSpellSpeed")}</span>
              <span className="char-ledger-value-wrap">
                <span className="char-ledger-value">
                  {atkSpeed.toFixed(2)}× / {spellSpeed.toFixed(2)}×
                </span>
                {renderDelta("attackSpeedMultiplier", "×")}
              </span>
            </div>
          </div>

          <div className="char-ledger-card">
            <div className="char-ledger-head">
              <Shield size={14} aria-hidden="true" />
              {t(lang, "defenseSection")}
            </div>

            <div className="char-ledger-row">
              <span className="char-ledger-label">{t(lang, "vitalEhp")}</span>
              <span className="char-ledger-value-wrap">
                <span className="char-ledger-value">{summary.effectiveHp}</span>
                {preview.ehpDelta > 0 && <span className="char-preview-delta">+{preview.ehpDelta}</span>}
                {renderDelta("effectiveHp")}
              </span>
            </div>

            <div className="char-ledger-row" title={t(lang, "statArmourTooltip")}>
              <div className="char-ledger-label">
                <span>{t(lang, "statArmour")}</span>
                <span className="char-ledger-sub">
                  {t(lang, "statPhysDrLabel")}: {summary.physicalDrPct.toFixed(1)}%
                </span>
              </div>
              <span className="char-ledger-value-wrap">
                <span className="char-ledger-value">{d.armour}</span>
                {renderDelta("armour")}
              </span>
            </div>

            <div className="char-ledger-row" title={t(lang, "statEvasionTooltip")}>
              <div className="char-ledger-label">
                <span>{t(lang, "statEvasion")}</span>
                <span className="char-ledger-sub">
                  {t(lang, "statEvadeChanceEst")}: {estEvadePct.toFixed(1)}%
                  {preview.evadePctDelta > 0 ? ` → ${preview.projectedEvadePct.toFixed(1)}%` : ""}
                </span>
              </div>
              <span className="char-ledger-value-wrap">
                <span className="char-ledger-value">{d.evasion.toFixed(0)}</span>
                {preview.evaDelta > 0 && <span className="char-preview-delta">+{preview.evaDelta}</span>}
                {renderDelta("evasion")}
              </span>
            </div>

            <div className="char-ledger-row" title={t(lang, "statBlockTooltip")}>
              <div className="char-ledger-label">
                <span>{t(lang, "statBlockChance")}</span>
                {(d.blockChance > 0 || blockEff > 0) && (
                  <span className="char-ledger-sub">
                    {t(lang, "statBlockEff")}: {blockEff.toFixed(0)}%
                  </span>
                )}
              </div>
              <span className="char-ledger-value-wrap">
                <span className="char-ledger-value">{d.blockChance.toFixed(1)}%</span>
                {renderDelta("blockChance", "%")}
              </span>
            </div>

            {showDetails && (
              <div className="char-ledger-row">
                <span className="char-ledger-label">{t(lang, "statCritAvoidance")}</span>
                <span className="char-ledger-value">{critAvoid.toFixed(1)}%</span>
              </div>
            )}
          </div>
        </div>
      </section>

      {/* ── Advanced Combat & Penetrations (Details Mode) ── */}
      {showDetails && (
        <section className="char-section" aria-label={t(lang, "statAdvancedCombat")}>
          <div className="char-section-head">
            <h3 className="char-section-title">{t(lang, "statAdvancedCombat")}</h3>
          </div>
          <div className="char-combat-grid">
            <div className="char-ledger-card">
              <div className="char-ledger-head">{t(lang, "statRegenTitle")}</div>
              <div className="char-ledger-row">
                <span className="char-ledger-label">{t(lang, "vitalHealth")} ({t(lang, "statInCombat")} / {t(lang, "statOutOfCombat")})</span>
                <span className="char-ledger-value">
                  {(d.healthRegenInCombat ?? 0).toFixed(1)} / {(d.healthRegenOutOfCombat ?? 0).toFixed(1)}/s
                </span>
              </div>
              <div className="char-ledger-row">
                <span className="char-ledger-label">{t(lang, "vitalMana")} ({t(lang, "statInCombat")} / {t(lang, "statOutOfCombat")})</span>
                <span className="char-ledger-value">
                  {(d.manaRegenInCombat ?? 0).toFixed(1)} / {(d.manaRegenOutOfCombat ?? 0).toFixed(1)}/s
                </span>
              </div>
              <div className="char-ledger-row">
                <span className="char-ledger-label">{t(lang, "statEsRechargeRate")}</span>
                <span className="char-ledger-value">{(d.energyShieldRechargePerSecond ?? 0).toFixed(1)}/s</span>
              </div>
              <div className="char-ledger-row">
                <span className="char-ledger-label">{t(lang, "statCdr")}</span>
                <span className="char-ledger-value-wrap">
                  <span className="char-ledger-value">{cdrPct.toFixed(1)}%</span>
                  {renderDelta("cooldownReductionPercent", "%")}
                </span>
              </div>
              <div className="char-ledger-row">
                <span className="char-ledger-label">{t(lang, "statResourceCost")}</span>
                <span className="char-ledger-value">{(costMult * 100).toFixed(0)}%</span>
              </div>
            </div>

            <div className="char-ledger-card">
              <div className="char-ledger-head">{t(lang, "statPenetrations")}</div>
              {CANONICAL_DAMAGE_ORDER.map((dmgType) => {
                const penVal = d.penetrations?.[dmgType] ?? 0;
                return (
                  <div key={dmgType} className="char-ledger-row">
                    <span className="char-res-name-row">
                      {renderDamageIcon(dmgType)}
                      <span>{getDamageTypeLabel(dmgType, lang)}</span>
                    </span>
                    <span className="char-ledger-value">{penVal.toFixed(1)}%</span>
                  </div>
                );
              })}
            </div>
          </div>
        </section>
      )}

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
            const tooltip = [
              `${getDamageTypeLabel(entry.key, lang)}: ${entry.value.toFixed(0)}% (${t(lang, "statRawLabel")} ${entry.rawValue.toFixed(0)}%)`,
              `${t(lang, "statDamageTakenLabel")}: ${entry.damageTakenPct.toFixed(1)}%`,
              `${t(lang, "statElementEhpLabel")}: ${entry.elementEhp}`,
              entry.key === "Physical" && summary.physicalDrPct > 0
                ? `${t(lang, "statPhysDrLabel")}: ${summary.physicalDrPct.toFixed(1)}%`
                : null,
            ]
              .filter(Boolean)
              .join("\n");

            return (
              <div key={entry.key} className={`char-res-card ${stateClass}`} title={tooltip}>
                <div className="char-res-head">
                  <span className="char-res-name-row">
                    {renderDamageIcon(entry.key)}
                    <span>{getDamageTypeLabel(entry.key, lang)}</span>
                  </span>
                  <span className="char-res-val-wrap">
                    <span className={`char-res-val ${stateClass}`}>
                      {entry.value.toFixed(0)}%
                    </span>
                    {entry.overcap > 0 && (
                      <span className="char-res-overcap">(+{entry.overcap}%)</span>
                    )}
                    {renderDelta(`res.${entry.key}`, "%")}
                  </span>
                </div>
                <div className="char-res-track">
                  <div className="char-res-tick" aria-hidden="true" />
                  <div
                    className={`char-res-fill ${entry.isNegative ? "negative" : toneClass}`}
                    style={{ transform: `scaleX(${entry.fillRatio})` }}
                  />
                </div>
                {(entry.isCapped || entry.isNegative || showDetails) && (
                  <div className="char-res-head">
                    {entry.isCapped || entry.isNegative ? (
                      <span className="char-res-tag">
                        {entry.isNegative ? t(lang, "resVulnerableTag") : t(lang, "resCappedTag")}
                      </span>
                    ) : (
                      <span className="char-res-ehp">{t(lang, "statDamageTakenLabel")} {entry.damageTakenPct.toFixed(0)}%</span>
                    )}
                    {showDetails && (
                      <span className="char-res-ehp">{t(lang, "ehpShort")} {entry.elementEhp}</span>
                    )}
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

import {
  GitBranch,
  MousePointerClick,
  Sparkles,
  Swords,
} from "lucide-react";
import { useEffect, useLayoutEffect, useRef, useState } from "react";
import type { CatalogResponse, InventoryAndBuildSnapshot, PlayerTickDto, SkillSlotDto } from "../../api/types";
import { getImageUrlForAsset, getSupportUrl } from "../../game/assetLoader";
import {
  getDamageTypeLabel,
  getResourceTypeLabel,
  getSkillDescription,
  getSkillDisplayName,
  getSkillSlotDisplayName,
  getSupportDisplayName,
} from "../../game/displayNames";
import { formatKeybindLabel, updateGameSettings, type GameSettings, type RmbSkillSlot } from "../../game/gameSettings";
import { formatTemplate, t, tServer, type UiLang } from "../../i18n/uiText";
import type { ContextMenuState } from "../ContextMenu";
import {
  CogRuneIcon,
  CrucibleFlameIcon,
  GateExitIcon,
  HeroHelmIcon,
  MarketScalesIcon,
  SatchelIcon,
  TownPortalIcon,
  WorldMapIcon,
} from "../GameIcons";

export type DrawerKind = null | "inventory" | "character" | "map" | "economy" | "settings" | "crucible";

interface Props {
  lang: UiLang;
  areaId: string;
  player: PlayerTickDto;
  build: InventoryAndBuildSnapshot;
  catalog?: CatalogResponse | null;
  settings: GameSettings;
  drawer: DrawerKind;
  inventoryOpen?: boolean;
  pendingPayoutCount: number;
  onToggleDrawer: (kind: Exclude<DrawerKind, null>, charTab?: "stats" | "passives" | "skills" | "fishbone" | "quests" | "codex") => void;
  onExit: () => void;
  onCastSkill: (slotIndex: number) => void;
  onUseFlask: (kind: "Life" | "Mana") => void;
  onTownPortal: () => void;
  onHoverSkillRange: (skillId: string | null) => void;
  onOpenContextMenu: (menu: ContextMenuState) => void;
}

const SLOT_NUMBERS: RmbSkillSlot[] = [1, 2, 3, 4, 5, 6, 7, 8];

export function HudActionBar({
  lang,
  areaId,
  player: p,
  build,
  catalog,
  settings,
  drawer,
  inventoryOpen = false,
  pendingPayoutCount,
  onToggleDrawer,
  onExit,
  onCastSkill,
  onUseFlask,
  onTownPortal,
  onHoverSkillRange,
  onOpenContextMenu,
}: Props) {
  const [hoveredSlot, setHoveredSlot] = useState<SkillSlotDto | null>(null);
  const [globeArtOk, setGlobeArtOk] = useState(true);
  const prevHpRef = useRef(p.health);
  const hitFlashSeqRef = useRef(0);
  const hitFlashTimerRef = useRef<number | null>(null);
  const [hitFlashId, setHitFlashId] = useState(0);

  const prevCdRef = useRef<Record<number, number>>({});
  const readySeqRef = useRef<Record<number, number>>({});
  const readyTimersRef = useRef<Record<number, number>>({});
  const [readyFlash, setReadyFlash] = useState<Record<number, number>>({});

  useEffect(() => {
    const prevHp = prevHpRef.current;
    prevHpRef.current = p.health;
    if (p.maxHealth > 0 && prevHp - p.health > p.maxHealth * 0.01) {
      const nextId = ++hitFlashSeqRef.current;
      setHitFlashId(nextId);
      if (hitFlashTimerRef.current !== null) window.clearTimeout(hitFlashTimerRef.current);
      hitFlashTimerRef.current = window.setTimeout(() => {
        hitFlashTimerRef.current = null;
        setHitFlashId(0);
      }, 240);
    }
  }, [p.health, p.maxHealth]);

  useEffect(() => {
    const prev = prevCdRef.current;
    const newlyReady: number[] = [];
    const nextSnapshot: Record<number, number> = {};
    for (const slotNum of SLOT_NUMBERS) {
      const curCd = p.skillCooldowns[String(slotNum)] ?? 0;
      nextSnapshot[slotNum] = curCd;
      if ((prev[slotNum] ?? 0) > 0.05 && curCd <= 0.05) {
        newlyReady.push(slotNum);
      }
    }
    prevCdRef.current = nextSnapshot;
    if (newlyReady.length === 0) return;

    setReadyFlash((cur) => {
      const updated = { ...cur };
      for (const slotNum of newlyReady) {
        const seq = (readySeqRef.current[slotNum] ?? 0) + 1;
        readySeqRef.current[slotNum] = seq;
        updated[slotNum] = seq;
      }
      return updated;
    });

    for (const slotNum of newlyReady) {
      const prevTimer = readyTimersRef.current[slotNum];
      if (prevTimer !== undefined) window.clearTimeout(prevTimer);
      readyTimersRef.current[slotNum] = window.setTimeout(() => {
        delete readyTimersRef.current[slotNum];
        setReadyFlash((cur) => {
          if (!(slotNum in cur)) return cur;
          const copy = { ...cur };
          delete copy[slotNum];
          return copy;
        });
      }, 350);
    }
  }, [p.skillCooldowns]);

  useEffect(() => {
    const readyTimers = readyTimersRef.current;
    return () => {
      if (hitFlashTimerRef.current !== null) window.clearTimeout(hitFlashTimerRef.current);
      for (const id of Object.values(readyTimers)) window.clearTimeout(id);
    };
  }, []);

  const hpRatio = p.maxHealth > 0 ? Math.max(0, Math.min(1, p.health / p.maxHealth)) : 0;
  const esRatio = p.maxEnergyShield > 0 ? Math.max(0, Math.min(1, p.energyShield / p.maxEnergyShield)) : 0;
  const esCirc = 2 * Math.PI * 41;
  const esOffset = esCirc * (1 - esRatio);
  const mpRatio = p.maxMana > 0 ? Math.max(0, Math.min(1, p.mana / p.maxMana)) : 0;

  const [hpLag, setHpLag] = useState({ value: hpRatio, draining: false });
  const [mpLag, setMpLag] = useState({ value: mpRatio, draining: false });
  const hpLagTimerRef = useRef<number | null>(null);
  const mpLagTimerRef = useRef<number | null>(null);

  useEffect(() => {
    if (hpLagTimerRef.current !== null) {
      window.clearTimeout(hpLagTimerRef.current);
      hpLagTimerRef.current = null;
    }
    if (hpRatio >= hpLag.value) {
      if (hpRatio !== hpLag.value || hpLag.draining) {
        setHpLag({ value: hpRatio, draining: false });
      }
      return;
    }
    hpLagTimerRef.current = window.setTimeout(() => {
      hpLagTimerRef.current = null;
      setHpLag({ value: hpRatio, draining: true });
    }, 140);
  }, [hpRatio, hpLag.value, hpLag.draining]);

  useEffect(() => {
    if (mpLagTimerRef.current !== null) {
      window.clearTimeout(mpLagTimerRef.current);
      mpLagTimerRef.current = null;
    }
    if (mpRatio >= mpLag.value) {
      if (mpRatio !== mpLag.value || mpLag.draining) {
        setMpLag({ value: mpRatio, draining: false });
      }
      return;
    }
    mpLagTimerRef.current = window.setTimeout(() => {
      mpLagTimerRef.current = null;
      setMpLag({ value: mpRatio, draining: true });
    }, 140);
  }, [mpRatio, mpLag.value, mpLag.draining]);

  useEffect(() => {
    return () => {
      if (hpLagTimerRef.current !== null) window.clearTimeout(hpLagTimerRef.current);
      if (mpLagTimerRef.current !== null) window.clearTimeout(mpLagTimerRef.current);
    };
  }, []);
  const xpSpan = Math.max(1, p.nextLevelXp - p.currentLevelFloorXp);
  const xpCurrent = Math.max(0, p.experienceTotal - p.currentLevelFloorXp);
  const xpRatio = Math.max(0, Math.min(1, xpCurrent / xpSpan));
  const kb = settings.keybindings;

  const getSlotKey = (num: RmbSkillSlot): string => {
    switch (num) {
      case 1: return kb.skill1;
      case 2: return kb.skill2;
      case 3: return kb.skill3;
      case 4: return kb.skill4;
      case 5: return kb.skill5;
      case 6: return kb.skill6;
      case 7: return kb.skill7;
      case 8: return kb.skill8;
    }
  };

  const lifeFlask = p.flasks?.["Life"];
  const manaFlask = p.flasks?.["Mana"];
  const lifeCd = lifeFlask?.cooldownRemainingSeconds ?? p.flaskCooldowns["Life"] ?? 0;
  const manaCd = manaFlask?.cooldownRemainingSeconds ?? p.flaskCooldowns["Mana"] ?? 0;
  const lifeCharges = lifeFlask?.currentCharges ?? (lifeCd > 0.05 ? 0 : 3);
  const lifeMaxCharges = lifeFlask?.maxCharges ?? 3;
  const manaCharges = manaFlask?.currentCharges ?? (manaCd > 0.05 ? 0 : 3);
  const manaMaxCharges = manaFlask?.maxCharges ?? 3;
  const lifeMaxCd = Math.max(0.1, lifeFlask?.maxCooldownSeconds ?? 8);
  const manaMaxCd = Math.max(0.1, manaFlask?.maxCooldownSeconds ?? 8);

  const inHub = areaId === "AR04";
  const actionBarRef = useRef<HTMLDivElement>(null);
  useLayoutEffect(() => {
    const bar = actionBarRef.current;
    const root = bar?.closest<HTMLElement>(".game-root");
    if (!bar || !root) return;
    const measure = () => {
      const barRect = bar.getBoundingClientRect();
      const clearance = Math.ceil(root.getBoundingClientRect().bottom - barRect.top + 12);
      root.style.setProperty("--hud-clearance", `${clearance}px`);
      if (barRect.width > 0) {
        root.style.setProperty("--hud-half-width", `${Math.ceil(barRect.width / 2)}px`);
      }
    };
    measure();
    const observer = new ResizeObserver(measure);
    observer.observe(bar);
    observer.observe(root);
    window.addEventListener("resize", measure);
    return () => { observer.disconnect(); window.removeEventListener("resize", measure); };
  }, [settings.hudScale]);

  const hasReturnPortal = Boolean(p.townReturnAreaId ?? build.townReturnAreaId);
  const portalLabel = inHub && hasReturnPortal ? t(lang, "returnPortal") : t(lang, "townPortal");
  const portalDisabled = inHub && !hasReturnPortal;
  const activeCast = p.activeCast;
  const activeCastRatio = activeCast
    ? Math.max(0, Math.min(1, activeCast.elapsedSeconds / Math.max(0.01, activeCast.totalSeconds)))
    : null;
  const activeCastName = activeCast
    ? (activeCast.skillNameKey
        ? tServer(lang, activeCast.skillNameKey, activeCast.skillName)
        : getSkillDisplayName(activeCast.skillId, catalog, lang, activeCast.skillName))
    : null;
  const hoveredSkillName = hoveredSlot ? getSkillSlotDisplayName(hoveredSlot, lang, catalog) : null;
  const hoveredSkillDesc = hoveredSlot ? getSkillDescription(hoveredSlot.skillId, catalog, lang) : "";

  return (
    <div
      ref={actionBarRef}
      className="hud-bottom"
      style={
        settings.hudScale !== 1
          ? { transform: `translateX(-50%) scale(${settings.hudScale})`, transformOrigin: "bottom center" }
          : undefined
      }
    >
      <div
        className={`resource-globe health-globe ${p.isEnergyShieldRecharging ? "es-recharging" : ""} ${hitFlashId > 0 ? "globe-hit-flash" : ""}`}
        title={
          p.maxEnergyShield > 0
            ? `HP ${Math.ceil(p.health)}/${Math.ceil(p.maxHealth)} | ES ${Math.ceil(p.energyShield)}/${Math.ceil(p.maxEnergyShield)}`
            : `HP ${Math.ceil(p.health)}/${Math.ceil(p.maxHealth)}`
        }
        aria-label={
          p.maxEnergyShield > 0
            ? formatTemplate(
                t(lang, "healthEsGlobeAria"),
                String(Math.ceil(p.health)),
                String(Math.ceil(p.maxHealth)),
                String(Math.ceil(p.energyShield)),
                String(Math.ceil(p.maxEnergyShield))
              )
            : formatTemplate(t(lang, "healthGlobeAria"), String(Math.ceil(p.health)), String(Math.ceil(p.maxHealth)))
        }
      >
        <span className="globe-cavity">
          <span
            className={`globe-liquid-lag${hpLag.draining ? " draining" : ""}`}
            style={{ transform: `translateY(${(1 - hpLag.value) * 100}%)` }}
            aria-hidden="true"
          />
          <span
            className="globe-liquid-mask"
            style={{ transform: `translateY(${(1 - hpRatio) * 100}%)` }}
          >
            <span
              className="globe-liquid-fill"
              style={{ transform: `translateY(${-(1 - hpRatio) * 100}%)` }}
            />
            {hpRatio > 0.01 && hpRatio < 0.99 && <span className="globe-meniscus" aria-hidden="true" />}
          </span>
          <span className="globe-cavity-shade" aria-hidden="true" />
        </span>
        <span className="globe-glass" />
        {globeArtOk && (
          <img
            className="globe-bezel-art"
            src="/assets/ui/UI_GLOBE_MASK.png"
            alt=""
            aria-hidden="true"
            decoding="async"
            onError={() => setGlobeArtOk(false)}
          />
        )}
        {hitFlashId > 0 && <span key={hitFlashId} className="globe-hit-flash-overlay" aria-hidden="true" />}
        {p.maxEnergyShield > 0 && (
          <svg className="globe-es-ring" viewBox="0 0 100 100" aria-hidden="true">
            <circle
              cx="50"
              cy="50"
              r="41"
              fill="none"
              stroke="var(--res-es)"
              strokeWidth="3"
              strokeLinecap="round"
              strokeDasharray={esCirc}
              strokeDashoffset={esOffset}
            />
          </svg>
        )}
        <strong className="globe-readout tabular">
          {Math.ceil(p.health)}
          <small>/ {Math.ceil(p.maxHealth)}</small>
          {p.maxEnergyShield > 0 && Math.ceil(p.energyShield) > 0 && (
            <span className="globe-es-readout tabular">+{Math.ceil(p.energyShield)}</span>
          )}
        </strong>
      </div>

      <div className="panel-ornate hud-center-deck">
        {activeCast && activeCastRatio !== null && activeCastName && (
          <div className="player-cast-bar" role="status" aria-live="polite">
            <span className="player-cast-fill" style={{ transform: `scaleX(${activeCastRatio})` }} />
            <span className="player-cast-label">
              {t(lang, "castingLabel")}: {activeCastName}
            </span>
          </div>
        )}
        {hoveredSlot && hoveredSkillName && (
          <div className="skill-hover-tooltip panel" role="tooltip">
            <div className="skill-hover-head">
              <strong>{hoveredSkillName}</strong>
              <span className="badge">{getDamageTypeLabel(hoveredSlot.damageType, lang)}</span>
            </div>
            {hoveredSkillDesc && <div className="skill-hover-desc">{hoveredSkillDesc}</div>}
            <div className="skill-hover-stats tabular">
              <span>{t(lang, "costLabel")}: {Math.ceil(hoveredSlot.manaCost)} {getResourceTypeLabel(hoveredSlot.resourceType ?? "Mana", lang)}</span>
              <span>{t(lang, "cooldownLabel")}: {hoveredSlot.cooldownSeconds.toFixed(1)}s</span>
              <span>DPS: {Math.round(hoveredSlot.estimatedDps)}</span>
              {hoveredSlot.rangeMeters ? <span>{t(lang, "rangeLabel")}: {hoveredSlot.rangeMeters.toFixed(1)}m</span> : null}
              {hoveredSlot.areaOfEffectMeters ? <span>{t(lang, "aoeLabel")}: {hoveredSlot.areaOfEffectMeters.toFixed(1)}m</span> : null}
            </div>
            {hoveredSlot.supportIds.length > 0 && (
              <div className="skill-hover-supports">
                {hoveredSlot.supportIds.map((supId) => {
                  const supName = getSupportDisplayName(supId, catalog, lang);
                  return (
                    <span key={supId} className="skill-hover-sup-chip">
                      <img src={getSupportUrl(supId)} alt={supName} className="support-mini-icon" />
                      {supName}
                    </span>
                  );
                })}
              </div>
            )}
          </div>
        )}

        <nav className="hud-micro-menu" aria-label={t(lang, "gameMenuAria")}>
          <div className="hud-micro-group">
            <button
              type="button"
              className={`hud-micro-btn ${inventoryOpen || drawer === "inventory" ? "active" : ""}`}
              title={`${t(lang, "bag")} (${formatKeybindLabel(kb.bag)})`}
              aria-label={t(lang, "bag")}
              onClick={() => onToggleDrawer("inventory")}
            >
              <SatchelIcon size={15} />
              <span className="hud-micro-label">{t(lang, "bag")}</span>
              <span className="hud-kbd">{formatKeybindLabel(kb.bag)}</span>
              {build.bagItems.length > 0 && <span className="hud-inline-pill tabular">{build.bagItems.length}</span>}
            </button>
            <button
              type="button"
              className={`hud-micro-btn ${drawer === "character" ? "active" : ""}`}
              title={`${t(lang, "hero")} (${formatKeybindLabel(kb.hero)})`}
              aria-label={t(lang, "hero")}
              onClick={() => onToggleDrawer("character")}
            >
              <HeroHelmIcon size={15} />
              <span className="hud-micro-label">{t(lang, "hero")}</span>
              <span className="hud-kbd">{formatKeybindLabel(kb.hero)}</span>
              {build.unspentAttributePoints + build.unspentPassivePoints > 0 && (
                <span className="hud-inline-pill gold tabular">
                  {build.unspentAttributePoints + build.unspentPassivePoints}
                </span>
              )}
            </button>
            <button
              type="button"
              className={`hud-micro-btn ${drawer === "map" ? "active" : ""}`}
              title={`${t(lang, "map")} (${formatKeybindLabel(kb.map)})`}
              aria-label={t(lang, "map")}
              onClick={() => onToggleDrawer("map")}
            >
              <WorldMapIcon size={15} />
              <span className="hud-micro-label">{t(lang, "map")}</span>
              <span className="hud-kbd">{formatKeybindLabel(kb.map)}</span>
            </button>
            <button
              type="button"
              className={`hud-micro-btn ${drawer === "economy" ? "active" : ""}`}
              title={`${t(lang, "market")} (${formatKeybindLabel(kb.market)})`}
              aria-label={t(lang, "market")}
              onClick={() => onToggleDrawer("economy")}
            >
              <MarketScalesIcon size={15} />
              <span className="hud-micro-label">{t(lang, "market")}</span>
              <span className="hud-kbd">{formatKeybindLabel(kb.market)}</span>
              {pendingPayoutCount > 0 && <span className="hud-inline-pill gold tabular">{pendingPayoutCount}</span>}
            </button>
            <button
              type="button"
              className={`hud-micro-btn ${drawer === "crucible" ? "active" : ""}`}
              title={t(lang, "crucibleTitle")}
              aria-label={t(lang, "crucibleTitle")}
              onClick={() => onToggleDrawer("crucible")}
            >
              <CrucibleFlameIcon size={15} />
              <span className="hud-micro-label">{t(lang, "crucibleTitle")}</span>
            </button>
          </div>
          <div className="hud-micro-group">
            <span className="hud-divider" />
            <button
              type="button"
              className={`hud-micro-btn icon-only ${drawer === "settings" ? "active" : ""}`}
              title={t(lang, "settings")}
              aria-label={t(lang, "settings")}
              onClick={() => onToggleDrawer("settings")}
            >
              <CogRuneIcon size={15} />
            </button>
            <button
              type="button"
              className="hud-micro-btn icon-only"
              title={t(lang, "exit")}
              aria-label={t(lang, "exit")}
              onClick={onExit}
            >
              <GateExitIcon size={15} />
            </button>
          </div>
        </nav>

        <div className="skill-bar">
          <div className="skill-slots">
            {SLOT_NUMBERS.map((slotNum) => {
              const slot = build.skillBar.find((s) => s.slotIndex === slotNum);
              const slotKey = getSlotKey(slotNum);
              const slotKeyLabel = formatKeybindLabel(slotKey);
              const isRmb = settings.rmbSkillSlot === slotNum;

              if (!slot) {
                return (
                  <button
                    key={slotNum}
                    type="button"
                    className="skill-slot skill-slot-empty"
                    title={`${t(lang, "skills")} (${slotKeyLabel})`}
                    aria-label={`${t(lang, "emptySlot")} ${slotNum}`}
                    onClick={() => onToggleDrawer("character", "skills")}
                  >
                    <span className="skill-hotkey">{slotKeyLabel}</span>
                  </button>
                );
              }

              const cd = p.skillCooldowns[String(slot.slotIndex)] ?? 0;
              const cdMax = Math.max(0.1, slot.cooldownSeconds || 1);
              const cdPct = Math.max(0, Math.min(1, cd / cdMax));
              const isManaCost = !slot.resourceType || slot.resourceType === "Mana";
              const outOfMana = isManaCost && p.mana < slot.manaCost;
              const sweepCirc = 2 * Math.PI * 18;
              const slotSkillName = getSkillSlotDisplayName(slot, lang, catalog);

              return (
                <button
                  key={slotNum}
                  type="button"
                  className={`skill-slot ${outOfMana ? "oom" : ""} ${isRmb ? "rmb-bound" : ""}`}
                  data-state={cd > 0.05 ? "cooldown" : outOfMana ? "no-resource" : "ready"}
                  style={{ "--cooldown-progress": String(cdPct) } as React.CSSProperties}
                  aria-label={slotSkillName}
                  onMouseEnter={() => {
                    setHoveredSlot(slot);
                    onHoverSkillRange(slot.skillId);
                  }}
                  onMouseLeave={() => {
                    setHoveredSlot(null);
                    onHoverSkillRange(null);
                  }}
                  onClick={() => onCastSkill(slot.slotIndex)}
                  onContextMenu={(e) => {
                    e.preventDefault();
                    onOpenContextMenu({
                      x: e.clientX,
                      y: e.clientY,
                      title: slotSkillName,
                      entries: [
                        {
                          kind: "action",
                          id: "cast",
                          label: t(lang, "ctxCastNow"),
                          icon: <Swords size={13} />,
                          shortcut: slotKeyLabel,
                          onSelect: () => onCastSkill(slot.slotIndex),
                        },
                        {
                          kind: "action",
                          id: "set-rmb",
                          label: t(lang, "setRmbSkill"),
                          icon: <MousePointerClick size={13} />,
                          onSelect: () => updateGameSettings({ rmbSkillSlot: slotNum }),
                        },
                        {
                          kind: "action",
                          id: "skills",
                          label: t(lang, "ctxConfigureSkills"),
                          icon: <Sparkles size={13} />,
                          onSelect: () => onToggleDrawer("character", "skills"),
                        },
                        {
                          kind: "action",
                          id: "fishbone",
                          label: t(lang, "ctxOpenFishbone"),
                          icon: <GitBranch size={13} />,
                          onSelect: () => onToggleDrawer("character", "fishbone"),
                        },
                      ],
                    });
                  }}
                >
                  <img src={getImageUrlForAsset("skill", slot.skillId)} alt={slotSkillName} />
                  <span className="skill-hotkey">{slotKeyLabel}</span>
                  {isRmb && <span className="skill-rmb-tag">{t(lang, "rmbShort")}</span>}
                  {outOfMana && <span className="skill-mana-tag tabular">{Math.ceil(slot.manaCost)}</span>}
                  {slot.supportIds.length > 0 && (
                    <div className="skill-support-strip">
                      {slot.supportIds.slice(0, 3).map((supId) => (
                        <img key={supId} src={getSupportUrl(supId)} alt="" className="skill-support-pip" />
                      ))}
                    </div>
                  )}
                  {readyFlash[slotNum] ? (
                    <span key={readyFlash[slotNum]} className="skill-ready-flash" aria-hidden="true" />
                  ) : null}
                  {cd > 0.05 && (
                    <span className="skill-cd-overlay tabular">
                      <svg className="skill-cd-ring" viewBox="0 0 44 44" aria-hidden="true">
                        <circle
                          cx="22"
                          cy="22"
                          r="18"
                          fill="none"
                          stroke="var(--border-gold)"
                          strokeWidth="3"
                          strokeDasharray={sweepCirc}
                          strokeDashoffset={sweepCirc * (1 - cdPct)}
                        />
                      </svg>
                      <span>{cd.toFixed(1)}</span>
                    </span>
                  )}
                </button>
              );
            })}

            <span className="slot-divider" />

            <button
              type="button"
              className={`skill-slot flask-life ${lifeCharges <= 0 ? "oom" : ""}`}
              title={`${t(lang, "lifeFlaskName")} (${formatKeybindLabel(kb.flaskLife)}) - ${lifeCharges}/${lifeMaxCharges}`}
              aria-label={`${t(lang, "lifeFlaskName")} (${lifeCharges}/${lifeMaxCharges})`}
              onClick={() => onUseFlask("Life")}
            >
              <img src={getImageUrlForAsset("uiIcon", "FLASK_LIFE")} alt={t(lang, "lifeFlaskName")} />
              <span className="skill-hotkey">{formatKeybindLabel(kb.flaskLife)}</span>
              <div className="flask-charges-row" aria-hidden="true">
                {Array.from({ length: lifeMaxCharges }).map((_, idx) => (
                  <span key={idx} className={`flask-charge-pip ${idx < lifeCharges ? "filled life" : ""}`} />
                ))}
              </div>
              {lifeCd > 0.05 && (
                <>
                  <span
                    className="flask-cd-fill"
                    style={{ transform: `scaleY(${Math.max(0, Math.min(1, lifeCd / lifeMaxCd))})` }}
                  />
                  <span className="skill-cd-overlay tabular">{lifeCd.toFixed(1)}</span>
                </>
              )}
            </button>

            <button
              type="button"
              className={`skill-slot flask-mana ${manaCharges <= 0 ? "oom" : ""}`}
              title={`${t(lang, "manaFlaskName")} (${formatKeybindLabel(kb.flaskMana)}) - ${manaCharges}/${manaMaxCharges}`}
              aria-label={`${t(lang, "manaFlaskName")} (${manaCharges}/${manaMaxCharges})`}
              onClick={() => onUseFlask("Mana")}
            >
              <img src={getImageUrlForAsset("uiIcon", "FLASK_MANA")} alt={t(lang, "manaFlaskName")} />
              <span className="skill-hotkey">{formatKeybindLabel(kb.flaskMana)}</span>
              <div className="flask-charges-row" aria-hidden="true">
                {Array.from({ length: manaMaxCharges }).map((_, idx) => (
                  <span key={idx} className={`flask-charge-pip ${idx < manaCharges ? "filled mana" : ""}`} />
                ))}
              </div>
              {manaCd > 0.05 && (
                <>
                  <span
                    className="flask-cd-fill"
                    style={{ transform: `scaleY(${Math.max(0, Math.min(1, manaCd / manaMaxCd))})` }}
                  />
                  <span className="skill-cd-overlay tabular">{manaCd.toFixed(1)}</span>
                </>
              )}
            </button>

            <button
              type="button"
              className="skill-slot town-portal-btn"
              disabled={portalDisabled}
              title={`${portalLabel} (${formatKeybindLabel(kb.townPortal)})`}
              aria-label={portalLabel}
              onClick={onTownPortal}
            >
              <TownPortalIcon size={20} />
              <span className="skill-hotkey">{formatKeybindLabel(kb.townPortal)}</span>
              <span className="portal-btn-label">{portalLabel}</span>
            </button>
          </div>

          <div
            className="xp-wrap"
            title={`XP ${xpCurrent.toLocaleString()} / ${xpSpan.toLocaleString()} (${(xpRatio * 100).toFixed(1)}%)`}
          >
            <span className="badge tabular">Lv.{p.level}</span>
            <div className="vital-track xp-track">
              <div className="vital-fill xp" style={{ transform: `scaleX(${xpRatio})` }} />
            </div>
            <span className="tabular xp-number">{Math.floor(xpRatio * 100)}%</span>
          </div>
        </div>
      </div>

      <div
        className="resource-globe mana-globe"
        title={`MP ${Math.ceil(p.mana)}/${Math.ceil(p.maxMana)}`}
        aria-label={formatTemplate(t(lang, "manaGlobeAria"), String(Math.ceil(p.mana)), String(Math.ceil(p.maxMana)))}
      >
        <span className="globe-cavity">
          <span
            className={`globe-liquid-lag${mpLag.draining ? " draining" : ""}`}
            style={{ transform: `translateY(${(1 - mpLag.value) * 100}%)` }}
            aria-hidden="true"
          />
          <span
            className="globe-liquid-mask"
            style={{ transform: `translateY(${(1 - mpRatio) * 100}%)` }}
          >
            <span
              className="globe-liquid-fill"
              style={{ transform: `translateY(${-(1 - mpRatio) * 100}%)` }}
            />
            {mpRatio > 0.01 && mpRatio < 0.99 && <span className="globe-meniscus" aria-hidden="true" />}
          </span>
          <span className="globe-cavity-shade" aria-hidden="true" />
        </span>
        <span className="globe-glass" />
        {globeArtOk && (
          <img
            className="globe-bezel-art"
            src="/assets/ui/UI_GLOBE_MASK.png"
            alt=""
            aria-hidden="true"
            decoding="async"
            onError={() => setGlobeArtOk(false)}
          />
        )}
        <strong className="globe-readout tabular">
          {Math.ceil(p.mana)}
          <small>/ {Math.ceil(p.maxMana)}</small>
        </strong>
      </div>
    </div>
  );
}

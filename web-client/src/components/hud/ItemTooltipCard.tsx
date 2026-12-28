import { Fragment, useEffect, useState } from "react";
import type { CatalogResponse, ItemNamePartsDto, TooltipLineDto } from "../../api/types";
import { getImageUrlForAsset } from "../../game/assetLoader";
import {
  formatItemDisplayName,
  getAffixScopeLabel,
  getAffixSlotLabel,
  getComponentDisplayName,
  getItemClassLabel,
  getItemFlavorText,
  getRarityLabel,
  getSlotLabel,
} from "../../game/displayNames";
import { formatStatusToast, t, tServer, type UiLang } from "../../i18n/uiText";
import { OrnateDivider } from "../GameIcons";

export interface ItemTooltipData {
  displayName: string;
  baseItemId: string;
  uniqueId?: string | null;
  rarity: string;
  slot: string;
  itemClass?: string | null;
  itemLevel: number;
  requiredLevel?: number | null;
  attachedComponentId?: string | null;
  monsterInfrequentId?: string | null;
  affixLines?: TooltipLineDto[] | null;
  compareLines?: TooltipLineDto[] | null;
  nameParts?: ItemNamePartsDto | null;
}

interface Props {
  item: ItemTooltipData;
  lang: UiLang;
  playerLevel?: number;
  catalog?: CatalogResponse | null;
  compact?: boolean;
  detailed?: boolean;
  showDetailToggle?: boolean;
  onToggleDetailed?: () => void;
}

const TOOLTIP_DETAIL_STORAGE_KEY = "ashwalker_tooltip_details";

export function readStoredTooltipDetails(): boolean {
  try {
    return typeof window !== "undefined" && window.localStorage?.getItem(TOOLTIP_DETAIL_STORAGE_KEY) === "1";
  } catch {
    return false;
  }
}

export function writeStoredTooltipDetails(enabled: boolean): void {
  try {
    if (typeof window !== "undefined") {
      window.localStorage?.setItem(TOOLTIP_DETAIL_STORAGE_KEY, enabled ? "1" : "0");
    }
  } catch {
    // ignore storage quota / private mode failures
  }
}

function resolveAffixName(lang: UiLang, rawName: string | null | undefined): string | null {
  if (!rawName) return null;
  if (rawName.startsWith("loc.")) {
    const localized = tServer(lang, rawName, "");
    return localized || null;
  }
  return rawName;
}

function formatMetaSummary(lang: UiLang, line: TooltipLineDto): string {
  const parts: string[] = [];
  if (line.affixSlot) parts.push(getAffixSlotLabel(line.affixSlot, lang));
  const name = resolveAffixName(lang, line.affixName);
  if (name) parts.push(`"${name}"`);
  if (line.scope) parts.push(getAffixScopeLabel(line.scope, lang));
  return parts.join(" · ");
}

function getTierBadgeClass(tier: number | null | undefined, affixSlot: string | null | undefined): string {
  if (typeof tier === "number") {
    if (tier <= 1) return "tier-1";
    if (tier === 2) return "tier-2";
    if (tier === 3) return "tier-3";
    if (tier === 4) return "tier-4";
    return "tier-5";
  }
  if (affixSlot === "Unique" || affixSlot === "Relic") return "tier-2";
  if (affixSlot === "Component") return "tier-3";
  return "tier-4";
}

function hasDetailMeta(line: TooltipLineDto): boolean {
  return Boolean(line.tier || line.affixName || line.scope || line.rollRange);
}

export function ItemTooltipCard({
  item,
  lang,
  playerLevel,
  catalog,
  compact = false,
  detailed = false,
  showDetailToggle = false,
  onToggleDetailed,
}: Props) {
  const [altHeld, setAltHeld] = useState(false);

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

  const iconSrc = item.uniqueId
    ? getImageUrlForAsset("unique", item.uniqueId)
    : getImageUrlForAsset("item", item.baseItemId);
  const reqLevel = item.requiredLevel ?? 1;
  const reqTooHigh = typeof playerLevel === "number" && reqLevel > playerLevel;
  const isDetailed = detailed || altHeld;

  const lines = item.affixLines ?? [];
  const hasAnyDetail = lines.some(hasDetailMeta);
  const hasRequirementLine = lines.some((l) => l.section === "Requirement");

  // Group contiguous lines by section so clean dividers separate Base / Implicit / Explicit / Component / Requirement / Flavor
  const groups: Array<{ section: string; items: TooltipLineDto[] }> = [];
  for (const line of lines) {
    const sec = line.section || "Explicit";
    const last = groups[groups.length - 1];
    if (last && last.section === sec) {
      last.items.push(line);
    } else {
      groups.push({ section: sec, items: [line] });
    }
  }

  const resolvedTitle = formatItemDisplayName(lang, item.nameParts, item.displayName);
  const resolvedBaseName = item.nameParts?.baseNameKey
    ? tServer(lang, item.nameParts.baseNameKey, "")
    : "";
  const showUniqueBaseSubtitle = Boolean(item.uniqueId && resolvedBaseName && resolvedBaseName !== resolvedTitle);

  return (
    <div className={`item-tooltip-card tooltip-viewport-clamped rarity-border-${item.rarity} ${compact ? "compact" : ""}`}>
      <div className={`tooltip-card-header rarity-bg-${item.rarity}`}>
        <img className="item-icon tooltip-card-icon" src={iconSrc} alt="" />
        <div className="tooltip-card-title-wrap">
          <div className="tooltip-title-row">
            <div className={`tooltip-card-title rarity-${item.rarity}`} title={resolvedTitle}>{resolvedTitle}</div>
            {showDetailToggle && hasAnyDetail && onToggleDetailed && (
              <button
                type="button"
                className={`tooltip-detail-toggle${isDetailed ? " active" : ""}`}
                aria-pressed={isDetailed}
                title={t(lang, "tooltipHoldAlt")}
                onClick={onToggleDetailed}
              >
                {t(lang, "tooltipDetail")}
              </button>
            )}
          </div>
          <div className="muted tabular tooltip-card-sub">
            {showUniqueBaseSubtitle ? `${resolvedBaseName} · ` : ""}
            {getRarityLabel(item.rarity, lang)} · {getSlotLabel(item.slot, lang)}
            {item.itemClass ? ` · ${getItemClassLabel(item.itemClass, lang)}` : ""} · {t(lang, "itemLevelShort")} {item.itemLevel}
          </div>
          {reqTooHigh || (!hasRequirementLine && item.requiredLevel) ? (
            <div className={`tabular tooltip-card-req ${reqTooHigh ? "too-high" : ""}`}>
              {t(lang, "reqLevel")}
              {reqLevel}
            </div>
          ) : null}
        </div>
      </div>

      <OrnateDivider className="tooltip-divider" />

      <div className="tooltip-card-body">
        {(item.attachedComponentId || item.monsterInfrequentId) && (
          <div className="tooltip-card-badges">
            {item.monsterInfrequentId && <span className="badge tooltip-badge-mi">{t(lang, "relicLabel")}</span>}
            {item.attachedComponentId && (
              <span className="badge tooltip-badge-comp">
                {getComponentDisplayName(item.attachedComponentId, catalog, lang)}
              </span>
            )}
          </div>
        )}

        {groups.length > 0 && (
          <div className="tooltip-card-lines">
            {groups.map((group, gIdx) => (
              <Fragment key={`${group.section}-${gIdx}`}>
                {gIdx > 0 && <div className="tooltip-section-sep" aria-hidden="true" />}
                {isDetailed && (group.section === "Implicit" || group.section === "MI" || group.section === "Unique") && (
                  <div className="tooltip-section-label">
                    {group.section === "MI"
                      ? t(lang, "relicLabel")
                      : getAffixSlotLabel(group.section, lang)}
                  </div>
                )}
                {group.items.map((line, idx) => {
                  const isFlavor = group.section === "Flavor";
                  const isReq = group.section === "Requirement";
                  const isBase = group.section === "Base";
                  const isComponentHeader =
                    group.section === "Component" &&
                    Boolean(item.attachedComponentId) &&
                    line.text.startsWith("Component: ");
                  const lineText = isFlavor
                    ? getItemFlavorText(item.nameParts, lang, line.text)
                    : line.messageKey
                      ? formatStatusToast(
                          lang,
                          { messageKey: line.messageKey, args: line.messageArgs ?? null },
                          line.text
                        )
                      : isComponentHeader && item.attachedComponentId
                        ? `${t(lang, "componentLabel")}: ${getComponentDisplayName(item.attachedComponentId, catalog, lang)}`
                        : line.text;
                  const showMeta = isDetailed && hasDetailMeta(line);
                  const metaSummary = showMeta ? formatMetaSummary(lang, line) : "";

                  return (
                    <div
                      key={`${gIdx}-${idx}`}
                      className={[
                        "tooltip-line-wrap",
                        isFlavor ? "is-flavor" : "",
                        isReq ? "is-req" : "",
                        isBase && line.isAugmented ? "is-augmented" : "",
                      ].filter(Boolean).join(" ")}
                    >
                      {showMeta && (
                        <div className="tooltip-detail-meta">
                          {line.tier ? (
                            <span className={`tier-badge ${getTierBadgeClass(line.tier, line.affixSlot)}`}>
                              T{line.tier}
                            </span>
                          ) : line.affixSlot ? (
                            <span className={`tier-badge ${getTierBadgeClass(null, line.affixSlot)}`}>
                              {getAffixSlotLabel(line.affixSlot, lang)}
                            </span>
                          ) : null}
                          {metaSummary && <span className="tooltip-meta-text">{metaSummary}</span>}
                        </div>
                      )}
                      <div
                        className={[
                          "tooltip-line",
                          isFlavor ? "tooltip-flavor" : "",
                          isReq ? (reqTooHigh ? "tooltip-card-req too-high" : "tooltip-card-req") : "",
                          isBase && line.isAugmented ? "tooltip-line-augmented" : "",
                        ].filter(Boolean).join(" ")}
                        style={
                          isBase && line.isAugmented
                            ? undefined
                            : isReq && reqTooHigh
                              ? undefined
                              : { color: line.colorHex || "var(--text-secondary)" }
                        }
                      >
                        <span>{lineText}</span>
                        {isDetailed && line.rollRange && (
                          <span className="tooltip-roll-range tabular"> ({line.rollRange})</span>
                        )}
                      </div>
                    </div>
                  );
                })}
              </Fragment>
            ))}
          </div>
        )}

        {item.compareLines && item.compareLines.length > 0 && (
          <>
            <OrnateDivider className="tooltip-divider" />
            <div className="tooltip-card-compare">
              {item.compareLines.map((line, i) => {
                const resolvedCompare = line.messageKey
                  ? formatStatusToast(lang, { messageKey: line.messageKey, args: line.messageArgs ?? null }, line.text)
                  : line.text;
                return (
                  <div key={`c-${i}`} className="tooltip-line compare" style={{ color: line.colorHex || "var(--text-secondary)" }}>
                    {resolvedCompare}
                  </div>
                );
              })}
            </div>
          </>
        )}

        {!showDetailToggle && hasAnyDetail && (
          <div className={`tooltip-alt-hint${isDetailed ? " active" : ""}`}>
            {t(lang, isDetailed ? "tooltipDetailActive" : "tooltipHoldAlt")}
          </div>
        )}
      </div>
    </div>
  );
}

import { useEffect, useMemo, useRef, useState } from "react";
import { LayoutGrid, List, Sparkles, Trash2, Wand2, Wrench, X } from "lucide-react";
import { api } from "../api/client";
import type { CatalogResponse, InventoryAndBuildSnapshot, ItemSummaryDto, StatusToastDto } from "../api/types";
import { getHeroPortraitUrl, getImageUrlForAsset } from "../game/assetLoader";
import {
  getCurrencyDescription,
  getCurrencyDisplayName,
  getCurrencyIconId,
  isCraftingCurrency,
} from "../game/currencyDisplay";
import {
  formatItemDisplayName,
  getArchetypeLabel,
  getComponentDescription,
  getComponentDisplayName,
  getItemClassLabel,
  getRarityLabel,
  getSlotLabel,
} from "../game/displayNames";
import { useDialogA11y } from "../hooks/useDialogA11y";
import { formatApiError, formatStatusToast, t, type UiLang } from "../i18n/uiText";
import { ContextMenu, type ContextMenuState } from "./ContextMenu";
import { ConfirmModal } from "./hud/ConfirmModal";
import {
  ItemTooltipCard,
  readStoredTooltipDetails,
  writeStoredTooltipDetails,
} from "./hud/ItemTooltipCard";

interface Props {
  instanceId: string;
  build: InventoryAndBuildSnapshot;
  catalog: CatalogResponse | null;
  dock?: "left" | "right";
  dualMode?: boolean;
  lang?: UiLang;
  onBuildUpdated: (build: InventoryAndBuildSnapshot, toast: string) => void;
  onClose: () => void;
}

const SLOTS = [
  "MainHand",
  "OffHand",
  "Helm",
  "Chest",
  "Gloves",
  "Boots",
  "Amulet",
  "RingLeft",
  "RingRight",
  "Quiver",
] as const;

const RARITY_FILTERS = ["All", "Unique", "Rare", "Magic", "Common"] as const;

type RarityFilter = (typeof RARITY_FILTERS)[number];
type SelectedKey = { id: string; equippedSlot?: string } | null;

export function matchesBagItemSearch(
  item: Pick<ItemSummaryDto, "displayName" | "nameParts" | "slot" | "itemClass">,
  searchTerm: string,
  lang: UiLang
): boolean {
  const query = searchTerm.trim().toLowerCase();
  if (!query) return true;
  const shownName = formatItemDisplayName(lang, item.nameParts, item.displayName);
  const hay = `${shownName} ${item.displayName} ${item.slot} ${getSlotLabel(item.slot, lang)} ${item.itemClass} ${getItemClassLabel(item.itemClass, lang)}`.toLowerCase();
  return hay.includes(query);
}

function itemIcon(item: ItemSummaryDto): string {
  return item.uniqueId
    ? getImageUrlForAsset("unique", item.uniqueId)
    : getImageUrlForAsset("item", item.baseItemId);
}

export function InventoryDrawer({
  instanceId,
  build,
  catalog,
  dock,
  dualMode = false,
  lang = "en",
  onBuildUpdated,
  onClose,
}: Props) {
  const [selectedKey, setSelectedKey] = useState<SelectedKey>(null);
  const [paperdollArtOk, setPaperdollArtOk] = useState(true);
  const [rarityFilter, setRarityFilter] = useState<RarityFilter>("All");
  const [slotFilter, setSlotFilter] = useState<string>("All");
  const [searchTerm, setSearchTerm] = useState("");
  const [viewMode, setViewMode] = useState<"grid" | "list">("grid");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [ctxMenu, setCtxMenu] = useState<ContextMenuState | null>(null);
  const [confirmSalvage, setConfirmSalvage] = useState<ItemSummaryDto | null>(null);
  const [showAffixDetails, setShowAffixDetails] = useState<boolean>(() => readStoredTooltipDetails());
  const toggleAffixDetails = () => {
    setShowAffixDetails((prev) => {
      const next = !prev;
      writeStoredTooltipDetails(next);
      return next;
    });
  };
  const [hoveredItem, setHoveredItem] = useState<{ item: ItemSummaryDto; x: number; y: number } | null>(null);
  const panelRef = useRef<HTMLDivElement | null>(null);
  const tooltipRef = useRef<HTMLDivElement | null>(null);

  useDialogA11y(panelRef, onClose, !confirmSalvage && !ctxMenu);

  useEffect(() => {
    return () => setHoveredItem(null);
  }, []);

  const showTooltip = (item: ItemSummaryDto, e: React.MouseEvent) => {
    setHoveredItem({ item, x: e.clientX, y: e.clientY });
  };

  const moveTooltip = (item: ItemSummaryDto, e: React.MouseEvent) => {
    setHoveredItem({ item, x: e.clientX, y: e.clientY });
  };

  const clearTooltip = () => setHoveredItem(null);

  const equippedCompareItem = useMemo<ItemSummaryDto | null>(() => {
    if (!hoveredItem) return null;
    const eq = build.equipment[hoveredItem.item.slot];
    if (!eq || eq.instanceId === hoveredItem.item.instanceId) return null;
    return eq;
  }, [build.equipment, hoveredItem]);

  const floatingTooltipStyle = useMemo<React.CSSProperties | undefined>(() => {
    if (!hoveredItem) return undefined;
    const vw = typeof window !== "undefined" ? window.innerWidth : 1280;
    const vh = typeof window !== "undefined" ? window.innerHeight : 720;
    const fallbackW = equippedCompareItem ? 596 : 292;
    const tipW = tooltipRef.current?.offsetWidth || fallbackW;
    const tipH = tooltipRef.current?.offsetHeight || 220;
    const gap = 14;
    let left = hoveredItem.x + gap;
    let top = hoveredItem.y + gap;
    if (left + tipW > vw - 10) left = Math.max(10, hoveredItem.x - tipW - gap);
    if (top + tipH > vh - 10) top = Math.max(10, vh - tipH - 10);
    return { left, top };
  }, [hoveredItem]);

  const equippedCount = useMemo(
    () => SLOTS.reduce((acc, slot) => (build.equipment[slot] ? acc + 1 : acc), 0),
    [build.equipment]
  );

  const selectedItem = useMemo<ItemSummaryDto | null>(() => {
    if (!selectedKey) return null;
    if (selectedKey.equippedSlot) {
      const eq = build.equipment[selectedKey.equippedSlot];
      if (eq && eq.instanceId === selectedKey.id) return eq;
    }
    const bagMatch = build.bagItems.find((i) => i.instanceId === selectedKey.id);
    if (bagMatch) return bagMatch;
    const overflowMatch = build.overflowItems.find((i) => i.instanceId === selectedKey.id);
    if (overflowMatch) return overflowMatch;
    for (const slot of SLOTS) {
      const eq = build.equipment[slot];
      if (eq && eq.instanceId === selectedKey.id) return eq;
    }
    return null;
  }, [build.bagItems, build.equipment, build.overflowItems, selectedKey]);

  const resolvedEquippedSlot = useMemo<string | undefined>(() => {
    if (!selectedItem) return undefined;
    if (selectedKey?.equippedSlot && build.equipment[selectedKey.equippedSlot]?.instanceId === selectedItem.instanceId) {
      return selectedKey.equippedSlot;
    }
    return SLOTS.find((slot) => build.equipment[slot]?.instanceId === selectedItem.instanceId);
  }, [build.equipment, selectedItem, selectedKey]);

  const visibleBagItems = useMemo(() => {
    return build.bagItems.filter((item) => {
      if (rarityFilter !== "All" && item.rarity !== rarityFilter) return false;
      if (slotFilter !== "All" && item.slot !== slotFilter) return false;
      return matchesBagItemSearch(item, searchTerm, lang);
    });
  }, [build.bagItems, lang, rarityFilter, slotFilter, searchTerm]);

  const matchingComponents = useMemo(() => {
    if (!catalog || !selectedItem) return [];
    return catalog.components.filter((c) => c.applicableSlots.includes(selectedItem.slot));
  }, [catalog, selectedItem]);

  async function runAction(
    fn: () => Promise<{ message: string; messageStructured?: StatusToastDto | null; build: InventoryAndBuildSnapshot }>,
    clearSelection = false
  ) {
    setBusy(true);
    setError(null);
    try {
      const res = await fn();
      onBuildUpdated(res.build, formatStatusToast(lang, res.messageStructured, res.message));
      if (clearSelection) setSelectedKey(null);
    } catch (err) {
      setError(formatApiError(lang, err, "errActionFailed"));
    } finally {
      setBusy(false);
    }
  }

  function requestSalvage(item: ItemSummaryDto) {
    if (item.rarity === "Rare" || item.rarity === "Unique") {
      setConfirmSalvage(item);
    } else {
      void runAction(() => api.salvageItem(instanceId, item.instanceId), true);
    }
  }

  function openItemContextMenu(
    e: React.MouseEvent,
    item: ItemSummaryDto,
    equippedSlot?: (typeof SLOTS)[number]
  ) {
    e.preventDefault();
    clearTooltip();
    const tooHighLevel = item.requiredLevel > build.level;
    const entries: ContextMenuState["entries"] = [
      equippedSlot
        ? {
            kind: "action",
            id: "unequip",
            label: t(lang, "unequip"),
            disabled: busy,
            onSelect: () => void runAction(() => api.unequipSlot(instanceId, equippedSlot), true),
          }
        : {
            kind: "action",
            id: "equip",
            label: t(lang, "equip"),
            disabled: busy || tooHighLevel,
            onSelect: () => void runAction(() => api.equipItem(instanceId, item.instanceId), true),
          },
      {
        kind: "action",
        id: "inspect",
        label: t(lang, "ctxInspect"),
        icon: <Sparkles size={13} />,
        onSelect: () => setSelectedKey({ id: item.instanceId, equippedSlot }),
      },
    ];
    if (!equippedSlot) {
      entries.push({
        kind: "action",
        id: "salvage",
        label: t(lang, "salvage"),
        icon: <Trash2 size={13} />,
        danger: item.rarity === "Rare" || item.rarity === "Unique",
        disabled: busy,
        onSelect: () => requestSalvage(item),
      });
    }
    const availOrbs = Object.entries(build.currencyStash).filter(([orb, c]) => isCraftingCurrency(orb) && c > 0);
    if (availOrbs.length > 0 && item.rarity !== "Unique") {
      entries.push({ kind: "separator", id: "sep-orb" });
      for (const [orb, count] of availOrbs.slice(0, 3)) {
        entries.push({
          kind: "action",
          id: `orb-${orb}`,
          label: `${t(lang, "ctxQuickCraft")}: ${getCurrencyDisplayName(orb, lang)}`,
          shortcut: `x${count}`,
          disabled: busy,
          onSelect: () => {
            setSelectedKey({ id: item.instanceId, equippedSlot });
            void runAction(() => api.craftOrb(instanceId, item.instanceId, orb), false);
          },
        });
      }
    }
    setCtxMenu({ x: e.clientX, y: e.clientY, title: formatItemDisplayName(lang, item.nameParts, item.displayName), entries });
  }

  function renderPaperdollSlot(slot: (typeof SLOTS)[number]) {
    const slotLabel = getSlotLabel(slot, lang);
    const areaClass = `paperdoll-area-${slot.toLowerCase()}`;
    const item = build.equipment[slot];
    if (!item) {
      return (
        <div
          key={slot}
          data-slot={slot}
          className={`paperdoll-slot empty ${areaClass}`}
          title={`${slotLabel} - ${t(lang, "emptySlot")}`}
        >
          <div className="min-w-0">
            <div className="muted tiny-label">{slotLabel}</div>
            <div className="small-label">{t(lang, "emptySlot")}</div>
          </div>
        </div>
      );
    }
    const isSelected = selectedKey?.id === item.instanceId;
    const itemName = formatItemDisplayName(lang, item.nameParts, item.displayName);
    return (
      <button
        key={slot}
        type="button"
        data-slot={slot}
        className={`paperdoll-slot ${areaClass} rarity-border-${item.rarity} rarity-glow-${item.rarity} ${isSelected ? "selected" : ""}`}
        title={itemName}
        aria-label={`${itemName} (${slotLabel} - ${t(lang, "itemLevelShort")} ${item.itemLevel})`}
        onMouseEnter={(e) => showTooltip(item, e)}
        onMouseMove={(e) => moveTooltip(item, e)}
        onMouseLeave={clearTooltip}
        onClick={() => setSelectedKey({ id: item.instanceId, equippedSlot: slot })}
        onContextMenu={(e) => openItemContextMenu(e, item, slot)}
        onDoubleClick={() => {
          if (!busy) void runAction(() => api.unequipSlot(instanceId, slot), true);
        }}
      >
        <img className="item-icon slot-icon-sm" src={itemIcon(item)} alt="" />
        <div className="min-w-0 flex-1">
          <div className="muted tiny-label">{slotLabel}</div>
          <div className={`rarity-${item.rarity} slot-item-name`} title={itemName}>{itemName}</div>
        </div>
      </button>
    );
  }

  function renderGridTile(item: ItemSummaryDto) {
    const isSelected = selectedKey?.id === item.instanceId;
    const tooHighLevel = item.requiredLevel > build.level;
    const itemName = formatItemDisplayName(lang, item.nameParts, item.displayName);
    return (
      <button
        key={item.instanceId}
        type="button"
        className={`satchel-tile rarity-border-${item.rarity} rarity-glow-${item.rarity} ${isSelected ? "selected" : ""}`}
        title={itemName}
        aria-label={`${itemName} (${getSlotLabel(item.slot, lang)} - ${t(lang, "itemLevelShort")} ${item.itemLevel} - ${t(lang, "reqLevel")}${item.requiredLevel})`}
        onMouseEnter={(e) => showTooltip(item, e)}
        onMouseMove={(e) => moveTooltip(item, e)}
        onMouseLeave={clearTooltip}
        onClick={() => setSelectedKey({ id: item.instanceId })}
        onContextMenu={(e) => openItemContextMenu(e, item)}
        onDoubleClick={() => {
          if (!busy && !tooHighLevel) void runAction(() => api.equipItem(instanceId, item.instanceId), true);
        }}
      >
        {tooHighLevel && <span className="satchel-tile-req tabular">!{item.requiredLevel}</span>}
        <span className="satchel-tile-ilvl tabular">{item.itemLevel}</span>
        <img className="satchel-tile-img" src={itemIcon(item)} alt="" />
        <span className={`satchel-tile-name rarity-${item.rarity}`} title={itemName}>{itemName}</span>
      </button>
    );
  }

  const reqTooHigh = selectedItem ? selectedItem.requiredLevel > build.level : false;
  const isUniqueSelected = selectedItem?.rarity === "Unique";

  return (
    <div className={`drawer-backdrop${dock ? ` dock-${dock}` : ""}`} onClick={onClose}>
      <div
        ref={panelRef}
        className={`drawer-panel inv-drawer-panel${dualMode ? " dual-pane" : ""}`}
        role="dialog"
        aria-modal="true"
        aria-label={t(lang, "bag")}
        onClick={(e) => e.stopPropagation()}
      >
        <div className="drawer-header">
          <div className="drawer-title-row">
            <h2>{t(lang, "bag")}</h2>
            <span className="badge tabular">{t(lang, "equippedGear")} {equippedCount}/10</span>
            <span className="badge tabular">{t(lang, "satchel")} {build.bagItems.length}</span>
            <button
              type="button"
              className="btn btn-sm btn-primary"
              disabled={busy || (build.bagItems.length === 0 && build.overflowItems.length === 0)}
              title={t(lang, "autoEquipHint")}
              onClick={() => void runAction(() => api.autoEquip(instanceId), true)}
            >
              <Wand2 size={13} /> {t(lang, "autoEquip")}
            </button>
          </div>
          <button type="button" className="btn btn-icon" onClick={onClose} aria-label={t(lang, "close")}>
            <X size={16} />
          </button>
        </div>

        <div className="drawer-body inv-drawer-body" onScroll={clearTooltip}>
          {error && <div className="error-banner" role="alert">{error}</div>}

          <div className="inv-orb-bar" aria-label={t(lang, "currencyOrbs")}>
            {Object.entries(build.currencyStash).map(([orb, count]) => {
              const orbLabel = getCurrencyDisplayName(orb, lang);
              const orbDesc = getCurrencyDescription(orb, lang);
              return (
                <div key={orb} className="inv-orb-cell" title={orbDesc ? `${orbLabel}: ${count} — ${orbDesc}` : `${orbLabel}: ${count}`}>
                  <div className="inline-icon-row">
                    <img className="inline-currency-icon" src={getImageUrlForAsset("currency", getCurrencyIconId(orb))} alt="" />
                    <span>{orbLabel}</span>
                  </div>
                  <strong className="tabular">{count}</strong>
                </div>
              );
            })}
          </div>

          <div className="inv-workspace">
            <div className="inv-left">
              <div className="paperdoll-grid" aria-label={t(lang, "equippedGear")}>
                {paperdollArtOk && (
                  <img
                    className="paperdoll-bg-art"
                    src="/assets/ui/UI_PAPERDOLL_BG.png"
                    alt=""
                    aria-hidden="true"
                    decoding="async"
                    onError={() => setPaperdollArtOk(false)}
                  />
                )}
                {renderPaperdollSlot("Helm")}
                {renderPaperdollSlot("Amulet")}
                {renderPaperdollSlot("Quiver")}

                {renderPaperdollSlot("MainHand")}
                <div className="paperdoll-hero-cell">
                  <img className="paperdoll-hero-img" src={getHeroPortraitUrl(build.archetype)} alt={getArchetypeLabel(build.archetype, lang)} />
                  <span className="badge tabular">Lv.{build.level}</span>
                </div>
                {renderPaperdollSlot("OffHand")}

                {renderPaperdollSlot("Gloves")}
                {renderPaperdollSlot("Chest")}
                {renderPaperdollSlot("Boots")}

                {renderPaperdollSlot("RingLeft")}
                <div className="stat-cell paperdoll-summary-cell">
                  <div className="summary-kv">
                    <span className="muted">{t(lang, "statArmour")}</span>
                    <strong className="tabular">{build.derivedStats.armour}</strong>
                  </div>
                  <div className="summary-kv">
                    <span className="muted">HP</span>
                    <strong className="tabular">{build.derivedStats.maxHealth.toFixed(0)}</strong>
                  </div>
                </div>
                {renderPaperdollSlot("RingRight")}
              </div>

              <div className="satchel-controls">
                <input
                  type="text"
                  className="input satchel-search"
                  aria-label={t(lang, "searchItems")}
                  placeholder={t(lang, "searchItems")}
                  value={searchTerm}
                  onChange={(e) => setSearchTerm(e.target.value)}
                />
                <select
                  className="input satchel-slot-select"
                  aria-label={t(lang, "allSlots")}
                  value={slotFilter}
                  onChange={(e) => setSlotFilter(e.target.value)}
                >
                  <option value="All">{t(lang, "allSlots")}</option>
                  {SLOTS.map((slot) => (
                    <option key={slot} value={slot}>{getSlotLabel(slot, lang)}</option>
                  ))}
                </select>
                <button
                  type="button"
                  className="btn btn-icon btn-sm"
                  aria-label={t(lang, "toggleSatchelView")}
                  onClick={() => setViewMode((m) => (m === "grid" ? "list" : "grid"))}
                >
                  {viewMode === "grid" ? <List size={15} /> : <LayoutGrid size={15} />}
                </button>
                <div className="filter-pills" role="group" aria-label={t(lang, "filterSatchelRarity")}>
                  {RARITY_FILTERS.map((r) => (
                    <button
                      key={r}
                      type="button"
                      className={`filter-pill ${rarityFilter === r ? "active" : ""}`}
                      onClick={() => setRarityFilter(r)}
                    >
                      {r === "All" ? t(lang, "filterAll") : getRarityLabel(r, lang)}
                    </button>
                  ))}
                </div>
              </div>

              <div className="satchel-section">
                <div className="field-label tabular no-margin">
                  {t(lang, "satchel")} ({visibleBagItems.length}/{build.bagItems.length})
                </div>

                {visibleBagItems.length === 0 ? (
                  <div className="muted empty-copy">{t(lang, "noItems")}</div>
                ) : viewMode === "grid" ? (
                  <div className="satchel-grid" onScroll={clearTooltip} onMouseLeave={clearTooltip}>
                    {visibleBagItems.map(renderGridTile)}
                  </div>
                ) : (
                  <div className="satchel-list" onScroll={clearTooltip} onMouseLeave={clearTooltip}>
                    {visibleBagItems.map((item) => {
                      const isSelected = selectedKey?.id === item.instanceId;
                      const tooHighLevel = item.requiredLevel > build.level;
                      const itemName = formatItemDisplayName(lang, item.nameParts, item.displayName);
                      return (
                        <button
                          key={item.instanceId}
                          type="button"
                          className={`item-row ${isSelected ? "selected" : ""}`}
                          title={itemName}
                          onMouseEnter={(e) => showTooltip(item, e)}
                          onMouseMove={(e) => moveTooltip(item, e)}
                          onMouseLeave={clearTooltip}
                          onClick={() => setSelectedKey({ id: item.instanceId })}
                          onContextMenu={(e) => openItemContextMenu(e, item)}
                          onDoubleClick={() => {
                            if (!busy && !tooHighLevel) void runAction(() => api.equipItem(instanceId, item.instanceId), true);
                          }}
                        >
                          <img className="item-icon" src={itemIcon(item)} alt="" />
                          <div className="min-w-0 flex-1">
                            <div className={`rarity-${item.rarity} slot-item-name`} title={itemName}>{itemName}</div>
                            <div className="muted tabular tiny-label">
                              {getSlotLabel(item.slot, lang)} - {t(lang, "itemLevelShort")} {item.itemLevel} -{" "}
                              <span className={tooHighLevel ? "req-too-high" : undefined}>
                                {t(lang, "reqLevel")}{item.requiredLevel}
                              </span>
                            </div>
                          </div>
                        </button>
                      );
                    })}
                  </div>
                )}
              </div>

              {build.overflowItems.length > 0 && (
                <div className="satchel-section">
                  <div className="field-label tabular no-margin">
                    {t(lang, "overflowTray")} ({build.overflowItems.length})
                  </div>
                  <div className="satchel-grid" onMouseLeave={clearTooltip}>
                    {build.overflowItems.map(renderGridTile)}
                  </div>
                </div>
              )}
            </div>

            <aside
              className="inv-inspector"
              aria-label={selectedItem ? formatItemDisplayName(lang, selectedItem.nameParts, selectedItem.displayName) : t(lang, "selectItemHint")}
            >
              {selectedItem ? (
                <>
                  <ItemTooltipCard
                    item={selectedItem}
                    lang={lang}
                    playerLevel={build.level}
                    catalog={catalog}
                    detailed={showAffixDetails}
                    showDetailToggle
                    onToggleDetailed={toggleAffixDetails}
                  />

                  <div className="inspector-action-row">
                    {resolvedEquippedSlot ? (
                      <button
                        type="button"
                        className="btn flex-1"
                        disabled={busy}
                        onClick={() => void runAction(() => api.unequipSlot(instanceId, resolvedEquippedSlot), true)}
                      >
                        {t(lang, "unequip")}
                      </button>
                    ) : (
                      <>
                        <button
                          type="button"
                          className="btn btn-primary flex-1"
                          disabled={busy || reqTooHigh}
                          onClick={() => void runAction(() => api.equipItem(instanceId, selectedItem.instanceId), true)}
                        >
                          {t(lang, "equip")}
                        </button>
                        <button
                          type="button"
                          className="btn btn-danger"
                          disabled={busy}
                          onClick={() => requestSalvage(selectedItem)}
                        >
                          <Trash2 size={13} />
                          {t(lang, "salvage")}
                        </button>
                      </>
                    )}
                  </div>

                  <div className="satchel-section">
                    <div className="field-label inline-icon-row no-margin">
                      <Sparkles size={13} /> {t(lang, "currencyOrbs")}
                    </div>
                    {isUniqueSelected && <div className="muted tiny-label">{t(lang, "uniqueNoCraft")}</div>}
                    <div className="inv-craft-grid">
                      {Object.entries(build.currencyStash)
                        .filter(([orb]) => isCraftingCurrency(orb))
                        .map(([orb, count]) => {
                          const orbName = getCurrencyDisplayName(orb, lang);
                          const orbDesc = getCurrencyDescription(orb, lang);
                          return (
                            <button
                              key={orb}
                              type="button"
                              className="btn btn-sm tabular craft-btn"
                              disabled={busy || count <= 0 || isUniqueSelected}
                              title={isUniqueSelected ? t(lang, "uniqueNoCraft") : orbDesc ? `${orbName} — ${orbDesc}` : orbName}
                              onClick={() => void runAction(() => api.craftOrb(instanceId, selectedItem.instanceId, orb), false)}
                            >
                              <span className="inline-icon-row min-w-0">
                                <img className="inline-currency-icon" src={getImageUrlForAsset("currency", getCurrencyIconId(orb))} alt="" />
                                <span className="ellipsis">{orbName}</span>
                              </span>
                              <span>({count})</span>
                            </button>
                          );
                        })}
                    </div>
                  </div>

                  <div className="satchel-section">
                    <div className="field-label inline-icon-row no-margin">
                      <Wrench size={13} /> {t(lang, "attachComponent")}
                    </div>
                    {matchingComponents.length === 0 ? (
                      <div className="muted small-label">{t(lang, "noComponentsForSlot")}</div>
                    ) : (
                      <div className="inv-craft-grid">
                        {matchingComponents.map((c) => {
                          const count = build.componentStash[c.id] ?? 0;
                          const compName = getComponentDisplayName(c.id, catalog, lang);
                          const compDesc = getComponentDescription(c.id, catalog, lang);
                          return (
                            <button
                              key={c.id}
                              type="button"
                              className="btn btn-sm tabular craft-btn"
                              disabled={busy || count <= 0}
                              title={compDesc ? `${compName} — ${compDesc}` : compName}
                              onClick={() =>
                                void runAction(() => api.attachComponent(instanceId, selectedItem.instanceId, c.id), false)
                              }
                            >
                              <span className="inline-icon-row min-w-0">
                                <img className="inline-currency-icon" src={getImageUrlForAsset("component", c.id)} alt="" />
                                <span className="ellipsis">{compName}</span>
                              </span>
                              <span>({count})</span>
                            </button>
                          );
                        })}
                      </div>
                    )}
                  </div>
                </>
              ) : (
                <div className="inv-empty-inspector">
                  <Sparkles size={20} color="var(--text-gold)" />
                  <div className="small-label">{t(lang, "selectItemHint")}</div>
                </div>
              )}
            </aside>
          </div>
        </div>
      </div>

      {confirmSalvage && (
        <ConfirmModal
          lang={lang}
          danger
          title={t(lang, "salvageConfirmTitle")}
          message={`${formatItemDisplayName(lang, confirmSalvage.nameParts, confirmSalvage.displayName)}: ${t(lang, "salvageConfirmMsg")}`}
          confirmLabel={t(lang, "salvage")}
          onCancel={() => setConfirmSalvage(null)}
          onConfirm={() => {
            const target = confirmSalvage;
            setConfirmSalvage(null);
            void runAction(() => api.salvageItem(instanceId, target.instanceId), true);
          }}
        />
      )}

      <ContextMenu menu={ctxMenu} onClose={() => setCtxMenu(null)} />

      {hoveredItem && !ctxMenu && !confirmSalvage && (
        <div
          ref={tooltipRef}
          className={`floating-item-tooltip${equippedCompareItem ? " with-compare" : ""}`}
          style={floatingTooltipStyle}
          role="presentation"
        >
          <div className="floating-compare-pane">
            <ItemTooltipCard
              item={hoveredItem.item}
              lang={lang}
              playerLevel={build.level}
              catalog={catalog}
              compact
              detailed={showAffixDetails}
            />
          </div>
          {equippedCompareItem && (
            <div className="floating-compare-pane">
              <span className="floating-compare-tag">{t(lang, "equippedGear")}</span>
              <ItemTooltipCard
                item={equippedCompareItem}
                lang={lang}
                playerLevel={build.level}
                catalog={catalog}
                compact
                detailed={showAffixDetails}
              />
            </div>
          )}
        </div>
      )}
    </div>
  );
}

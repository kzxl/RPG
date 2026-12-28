import { useCallback, useEffect, useRef, useState } from "react";
import { Archive, ArrowDownToLine, ArrowUpFromLine, Ban, Coins, RefreshCw, ShoppingBag, Store, Trophy, X } from "lucide-react";
import { api } from "../api/client";
import type {
  CatalogResponse,
  InventoryAndBuildSnapshot,
  ItemSummaryDto,
  LeaderboardEntryDto,
  MarketListingDto,
  PendingPayoutDto,
  StashItemDto,
  StatusToastDto,
} from "../api/types";
import { getImageUrlForAsset } from "../game/assetLoader";
import {
  CANONICAL_TRADE_CURRENCIES,
  MARKET_BURN_FEE_PERCENT,
  computeMarketBurnFee,
  formatCurrencyAsFc,
  getCurrencyBalance,
  getCurrencyDisplayName,
  getCurrencyIconId,
} from "../game/currencyDisplay";
import {
  formatItemDisplayName,
  getArchetypeLabel,
  getAreaDisplayName,
  getRarityLabel,
  getSlotLabel,
} from "../game/displayNames";
import { useDialogA11y } from "../hooks/useDialogA11y";
import { formatApiError, formatStatusToast, t, type UiLang } from "../i18n/uiText";
import { ConfirmModal } from "./hud/ConfirmModal";
import { TownTradeAndCommissionsTab } from "./TownTradeAndCommissionsTab";
import {
  ItemTooltipCard,
  readStoredTooltipDetails,
  writeStoredTooltipDetails,
  type ItemTooltipData,
} from "./hud/ItemTooltipCard";

export type EconomyTab = "leaderboard" | "stash" | "market" | "trade";

interface Props {
  instanceId: string;
  myUserId: string;
  build: InventoryAndBuildSnapshot;
  catalog?: CatalogResponse | null;
  initialTab?: EconomyTab;
  onTabChange?: (tab: EconomyTab) => void;
  dock?: "left" | "right";
  dualMode?: boolean;
  lang?: UiLang;
  onBuildUpdated: (build: InventoryAndBuildSnapshot, toast: string) => void;
  onClose: () => void;
}

type PendingConfirm =
  | { kind: "buy"; listing: MarketListingDto }
  | { kind: "cancel"; listing: MarketListingDto }
  | { kind: "withdraw"; item: StashItemDto };

const RARITIES = ["All", "Common", "Magic", "Rare", "Unique"] as const;
const SLOTS = ["All", "MainHand", "OffHand", "Helm", "Chest", "Gloves", "Boots", "Amulet", "RingLeft", "RingRight", "Quiver"] as const;

export function SocialEconomyDrawer({
  instanceId,
  myUserId,
  build,
  catalog,
  initialTab = "leaderboard",
  onTabChange,
  dock,
  dualMode = false,
  lang = "en",
  onBuildUpdated,
  onClose,
}: Props) {
  const [tab, setTab] = useState<EconomyTab>(initialTab);
  const selectTab = (next: EconomyTab) => {
    setTab(next);
    onTabChange?.(next);
  };
  const [loading, setLoading] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [confirmAction, setConfirmAction] = useState<PendingConfirm | null>(null);
  const [inspectedPreview, setInspectedPreview] = useState<ItemTooltipData | null>(null);
  const [showAffixDetails, setShowAffixDetails] = useState<boolean>(() => readStoredTooltipDetails());
  const toggleAffixDetails = () => {
    setShowAffixDetails((prev) => {
      const next = !prev;
      writeStoredTooltipDetails(next);
      return next;
    });
  };

  const [sort, setSort] = useState<"level" | "bosses" | "tier" | "spire" | "playtime">("level");
  const [leaderboard, setLeaderboard] = useState<LeaderboardEntryDto[]>([]);
  const [stash, setStash] = useState<StashItemDto[]>([]);
  const [listings, setListings] = useState<MarketListingDto[]>([]);
  const [payouts, setPayouts] = useState<PendingPayoutDto[]>([]);

  const [rarityFilter, setRarityFilter] = useState<string>("All");
  const [slotFilter, setSlotFilter] = useState<string>("All");
  const [searchTerm, setSearchTerm] = useState<string>("");
  const [debouncedSearch, setDebouncedSearch] = useState<string>("");
  const marketAbortRef = useRef<AbortController | null>(null);
  const panelRef = useRef<HTMLDivElement | null>(null);

  useEffect(() => {
    setTab(initialTab);
  }, [initialTab]);

  useDialogA11y(panelRef, onClose, !confirmAction && !dualMode);

  useEffect(() => {
    const id = window.setTimeout(() => setDebouncedSearch(searchTerm.trim()), 250);
    return () => window.clearTimeout(id);
  }, [searchTerm]);

  const [listingItem, setListingItem] = useState<ItemSummaryDto | null>(null);
  const [listingOrb, setListingOrb] = useState<string>("CUR_FLAME_CRYSTAL");
  const [listingPrice, setListingPrice] = useState<number>(1);

  const loadLeaderboard = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setLeaderboard(await api.getLeaderboard(sort, 25));
    } catch (err) {
      setError(formatApiError(lang, err, "errLoadLeaderboard"));
    } finally {
      setLoading(false);
    }
  }, [lang, sort]);

  const loadStash = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setStash(await api.listStash());
    } catch (err) {
      setError(formatApiError(lang, err, "errLoadStash"));
    } finally {
      setLoading(false);
    }
  }, [lang]);

  const loadMarket = useCallback(async () => {
    marketAbortRef.current?.abort();
    const controller = new AbortController();
    marketAbortRef.current = controller;
    setLoading(true);
    setError(null);
    try {
      const [rows, pending] = await Promise.all([
        api.browseMarket({
          rarity: rarityFilter === "All" ? undefined : rarityFilter,
          slot: slotFilter === "All" ? undefined : slotFilter,
          q: debouncedSearch || undefined,
          status: "Active",
          signal: controller.signal,
        }),
        api.listPendingPayouts(controller.signal),
      ]);
      if (controller.signal.aborted) return;
      setListings(rows);
      setPayouts(pending);
    } catch (err) {
      if (err instanceof DOMException && err.name === "AbortError") return;
      if (controller.signal.aborted) return;
      setError(formatApiError(lang, err, "errLoadMarket"));
    } finally {
      if (!controller.signal.aborted) setLoading(false);
    }
  }, [lang, rarityFilter, slotFilter, debouncedSearch]);

  useEffect(() => {
    if (tab === "leaderboard") void loadLeaderboard();
    else if (tab === "stash") void loadStash();
    else if (tab === "market") void loadMarket();
    return () => {
      if (tab === "market") marketAbortRef.current?.abort();
    };
  }, [tab, loadLeaderboard, loadStash, loadMarket]);

  function iconFor(baseItemId: string, uniqueId?: string | null): string {
    return uniqueId
      ? getImageUrlForAsset("unique", uniqueId)
      : getImageUrlForAsset("item", baseItemId);
  }

  function formatPlaytime(sec: number): string {
    const mins = Math.floor(sec / 60);
    const hrs = Math.floor(mins / 60);
    return hrs > 0 ? `${hrs}h ${mins % 60}m` : `${mins}m`;
  }

  async function runEconomyAction(
    fn: () => Promise<{ message: string; messageStructured?: StatusToastDto | null; build?: InventoryAndBuildSnapshot | null }>,
    afterRefresh: () => Promise<void>
  ) {
    setBusy(true);
    setError(null);
    try {
      const res = await fn();
      if (res.build) onBuildUpdated(res.build, formatStatusToast(lang, res.messageStructured, res.message));
      await afterRefresh();
    } catch (err) {
      setError(formatApiError(lang, err, "errActionFailed"));
    } finally {
      setBusy(false);
    }
  }

  function toTooltipData(item: StashItemDto | MarketListingDto): ItemTooltipData {
    return {
      displayName: item.displayName,
      baseItemId: item.baseItemId,
      uniqueId: item.uniqueId,
      rarity: item.rarity,
      slot: item.slot,
      itemClass: item.itemClass,
      itemLevel: item.itemLevel,
      requiredLevel: item.requiredLevel,
      attachedComponentId: item.attachedComponentId,
      monsterInfrequentId: item.monsterInfrequentId,
      affixLines: item.affixLines,
      nameParts: item.nameParts,
    };
  }

  return (
    <div className={`drawer-backdrop${dock ? ` dock-${dock}` : ""}`} onClick={onClose}>
      <div
        ref={panelRef}
        className={`drawer-panel economy-drawer-panel${dualMode ? " dual-pane" : ""}`}
        role="dialog"
        aria-modal="true"
        aria-label={t(lang, "playerMarket")}
        onClick={(e) => e.stopPropagation()}
      >
        <div className="drawer-header">
          <h2>{t(lang, "leaderboard")} / {t(lang, "sharedStash")} / {t(lang, "playerMarket")}</h2>
          <button type="button" className="btn btn-icon" onClick={onClose} aria-label={t(lang, "close")}>
            <X size={16} />
          </button>
        </div>

        <div className="drawer-body">
          <div className="drawer-tabs" role="tablist">
            <button type="button" role="tab" aria-selected={tab === "leaderboard"} className={`drawer-tab ${tab === "leaderboard" ? "active" : ""}`} onClick={() => selectTab("leaderboard")}>
              <Trophy size={14} /> {t(lang, "leaderboard")}
            </button>
            <button type="button" role="tab" aria-selected={tab === "stash"} className={`drawer-tab ${tab === "stash" ? "active" : ""}`} onClick={() => selectTab("stash")}>
              <Archive size={14} /> {t(lang, "sharedStash")}
            </button>
            <button type="button" role="tab" aria-selected={tab === "market"} className={`drawer-tab ${tab === "market" ? "active" : ""}`} onClick={() => selectTab("market")}>
              <Store size={14} /> {t(lang, "playerMarket")}
              {payouts.length > 0 && <span className="badge tabular">{payouts.length}</span>}
            </button>
            <button type="button" role="tab" aria-selected={tab === "trade"} className={`drawer-tab ${tab === "trade" ? "active" : ""}`} onClick={() => selectTab("trade")}>
              <Coins size={14} /> {t(lang, "tradeAndCommissions")}
            </button>
          </div>

          {tab === "trade" && (
            <TownTradeAndCommissionsTab
              instanceId={instanceId}
              myUserId={myUserId}
              build={build}
              catalog={catalog}
              lang={lang}
              onBuildUpdated={onBuildUpdated}
            />
          )}

          {error && (
            <div className="error-banner drawer-section-head" role="alert">
              <span>{error}</span>
              <button
                type="button"
                className="btn btn-sm"
                onClick={() => void (tab === "leaderboard" ? loadLeaderboard() : tab === "stash" ? loadStash() : loadMarket())}
              >
                {t(lang, "retry")}
              </button>
            </div>
          )}

          {inspectedPreview && (tab === "stash" || tab === "market") && (
            <div className="economy-preview-wrap">
              <ItemTooltipCard
                item={inspectedPreview}
                lang={lang}
                playerLevel={build.level}
                catalog={catalog}
                compact
                detailed={showAffixDetails}
                showDetailToggle
                onToggleDetailed={toggleAffixDetails}
              />
              <button type="button" className="btn btn-icon btn-sm" onClick={() => setInspectedPreview(null)} aria-label={t(lang, "close")}>
                <X size={13} />
              </button>
            </div>
          )}

          {tab === "leaderboard" && (
            <section className="satchel-section">
              <div className="drawer-section-head">
                <div className="filter-pills">
                  {(["level", "bosses", "tier", "spire", "playtime"] as const).map((s) => (
                    <button key={s} type="button" className={`filter-pill ${sort === s ? "active" : ""}`} onClick={() => setSort(s)}>
                      {s === "level" ? t(lang, "levelLabel") : s === "bosses" ? t(lang, "bossKills") : s === "tier" ? t(lang, "endgameTier") : s === "spire" ? t(lang, "spireSort") : t(lang, "playtime")}
                    </button>
                  ))}
                </div>
                <button type="button" className="btn btn-icon" onClick={() => void loadLeaderboard()} aria-label={t(lang, "refresh")}>
                  <RefreshCw size={14} />
                </button>
              </div>

              {loading ? (
                <div className="char-list"><div className="skeleton-row" /><div className="skeleton-row" /></div>
              ) : leaderboard.length === 0 ? (
                <div className="muted empty-copy">{t(lang, "noRankedYet")}</div>
              ) : (
                <div className="node-list tabular">
                  {leaderboard.map((row) => {
                    const rankClass = row.rank <= 3 ? `rank-${row.rank}` : "";
                    const isMe = row.characterId === build.characterId;
                    return (
                      <div key={row.characterId} className={`leaderboard-row ${isMe ? "is-me" : ""}`}>
                        <div className="inline-icon-row">
                          <span className={`rank-pill ${rankClass}`}>#{row.rank}</span>
                          <div>
                            <div className="slot-item-name">
                              {row.characterName} {isMe && <span className="badge">{t(lang, "myListing")}</span>}
                            </div>
                            <div className="muted tiny-label">
                              {getArchetypeLabel(row.archetype, lang)} - {getAreaDisplayName(row.currentAreaId, catalog, lang)} - {row.lastChannelId.toUpperCase()}
                            </div>
                          </div>
                        </div>
                        <div className="inline-icon-row small-label">
                          <span className="badge">Lv.{row.level}</span>
                          <span className="muted">{row.bossKillsCount}</span>
                          <span className="muted">T{row.highestEndgameTier}</span>
                          <span className="muted">F{row.highestSpireFloor ?? 0}</span>
                          <span className="muted">{formatPlaytime(row.playtimeSeconds)}</span>
                        </div>
                      </div>
                    );
                  })}
                </div>
              )}
            </section>
          )}

          {tab === "stash" && (
            <section className="satchel-section">
              <div className="drawer-section-head">
                <span className="field-label no-margin">{t(lang, "sharedStash")} ({stash.length})</span>
                <button type="button" className="btn btn-icon" onClick={() => void loadStash()} aria-label={t(lang, "refresh")}>
                  <RefreshCw size={14} />
                </button>
              </div>

              {loading ? (
                <div className="char-list"><div className="skeleton-row" /><div className="skeleton-row" /></div>
              ) : stash.length === 0 ? (
                <div className="muted empty-copy">{t(lang, "stashEmpty")}</div>
              ) : (
                <div className="node-list">
                  {stash.map((item) => {
                    const itemName = formatItemDisplayName(lang, item.nameParts, item.displayName);
                    return (
                      <div
                        key={item.id}
                        className="node-card clickable-card"
                        onClick={() => setInspectedPreview(toTooltipData(item))}
                      >
                        <div className="inline-icon-row min-w-0">
                          <img className="item-icon" src={iconFor(item.baseItemId, item.uniqueId)} alt="" />
                          <div className="min-w-0">
                            <div className={`rarity-${item.rarity} slot-item-name`} title={itemName}>{itemName}</div>
                            <div className="muted tabular tiny-label">
                              {getSlotLabel(item.slot, lang)} - {t(lang, "itemLevelShort")} {item.itemLevel}
                              {item.affixLines && item.affixLines.length > 0 ? ` - ${item.affixLines.length} mod` : ""}
                            </div>
                          </div>
                        </div>
                        <button
                          type="button"
                          className="btn btn-primary btn-sm"
                          disabled={busy}
                          onClick={(e) => {
                            e.stopPropagation();
                            setConfirmAction({ kind: "withdraw", item });
                          }}
                        >
                          <ArrowDownToLine size={13} /> {t(lang, "withdraw")}
                        </button>
                      </div>
                    );
                  })}
                </div>
              )}

              <div className="field-label">{t(lang, "deposit")} - {t(lang, "satchel")} ({build.bagItems.length})</div>
              {build.bagItems.length === 0 ? (
                <div className="muted small-label">{t(lang, "noItems")}</div>
              ) : (
                <div className="node-list">
                  {build.bagItems.map((item) => {
                    const itemName = formatItemDisplayName(lang, item.nameParts, item.displayName);
                    return (
                      <div key={item.instanceId} className="node-card">
                        <div className="inline-icon-row min-w-0">
                          <img className="item-icon" src={iconFor(item.baseItemId, item.uniqueId)} alt="" />
                          <div className="min-w-0">
                            <div className={`rarity-${item.rarity} slot-item-name`} title={itemName}>{itemName}</div>
                            <div className="muted tabular tiny-label">{getSlotLabel(item.slot, lang)} - {t(lang, "itemLevelShort")} {item.itemLevel}</div>
                          </div>
                        </div>
                        <button
                          type="button"
                          className="btn btn-sm"
                          disabled={busy}
                          onClick={() => void runEconomyAction(() => api.depositStash(instanceId, item.instanceId), loadStash)}
                        >
                          <ArrowUpFromLine size={13} /> {t(lang, "deposit")}
                        </button>
                      </div>
                    );
                  })}
                </div>
              )}
            </section>
          )}

          {tab === "market" && (
            <section className="satchel-section">
              {payouts.length > 0 && (
                <div className="panel-ornate payout-banner">
                  <div className="inline-icon-row">
                    <Coins size={16} color="var(--text-gold)" />
                    <span className="tabular small-label">
                      <strong>{payouts.length}</strong> {t(lang, "pendingPayoutsReady")}
                    </span>
                  </div>
                  <button
                    type="button"
                    className="btn btn-primary btn-sm"
                    disabled={busy}
                    onClick={() => void runEconomyAction(() => api.claimMarketPayouts(instanceId), loadMarket)}
                  >
                    {t(lang, "claimPayouts")}
                  </button>
                </div>
              )}

              <div className="market-filter-grid">
                <input
                  className="input"
                  aria-label={t(lang, "searchMarket")}
                  placeholder={t(lang, "searchMarket")}
                  value={searchTerm}
                  onChange={(e) => setSearchTerm(e.target.value)}
                />
                <select className="input" aria-label={t(lang, "filterByRarity")} value={rarityFilter} onChange={(e) => setRarityFilter(e.target.value)}>
                  {RARITIES.map((r) => (
                    <option key={r} value={r}>{r === "All" ? t(lang, "filterAll") : getRarityLabel(r, lang)}</option>
                  ))}
                </select>
                <select className="input" aria-label={t(lang, "filterBySlot")} value={slotFilter} onChange={(e) => setSlotFilter(e.target.value)}>
                  {SLOTS.map((s) => (
                    <option key={s} value={s}>{s === "All" ? t(lang, "allSlots") : getSlotLabel(s, lang)}</option>
                  ))}
                </select>
                <button type="button" className="btn btn-icon" onClick={() => void loadMarket()} aria-label={t(lang, "refresh")}>
                  <RefreshCw size={14} />
                </button>
              </div>

              {loading ? (
                <div className="char-list"><div className="skeleton-row" /><div className="skeleton-row" /></div>
              ) : listings.length === 0 ? (
                <div className="muted empty-copy">{t(lang, "noListings")}</div>
              ) : (
                <div className="node-list">
                  {listings.map((l) => {
                    const isMine = l.sellerUserId === myUserId;
                    const myBalance = getCurrencyBalance(build.currencyStash, l.priceOrbType);
                    const canAfford = myBalance >= l.priceAmount;
                    const currencyLabel = getCurrencyDisplayName(l.priceOrbType, lang);
                    const currencyIcon = getCurrencyIconId(l.priceOrbType);
                    const fcHint = formatCurrencyAsFc(l.priceOrbType, l.priceAmount, lang);
                    const listingName = formatItemDisplayName(lang, l.nameParts, l.displayName);
                    return (
                      <div
                        key={l.id}
                        className="node-card clickable-card"
                        onClick={() => setInspectedPreview(toTooltipData(l))}
                      >
                        <div className="inline-icon-row min-w-0">
                          <img className="item-icon" src={iconFor(l.baseItemId, l.uniqueId)} alt="" />
                          <div className="min-w-0">
                            <div className={`rarity-${l.rarity} slot-item-name`} title={listingName}>
                              {listingName} {isMine && <span className="badge">{t(lang, "myListing")}</span>}
                            </div>
                            <div className="muted tabular tiny-label">
                              {getSlotLabel(l.slot, lang)} - {t(lang, "itemLevelShort")} {l.itemLevel} - {t(lang, "sellerLabel")}: {l.sellerCharacterName}
                            </div>
                          </div>
                        </div>
                        <div className="inline-icon-row">
                          <span className="badge tabular inline-icon-row" title={fcHint || undefined}>
                            <img className="inline-currency-icon" src={getImageUrlForAsset("currency", currencyIcon)} alt="" />
                            {l.priceAmount} {currencyLabel}
                          </span>
                          {isMine ? (
                            <button
                              type="button"
                              className="btn btn-danger btn-sm"
                              disabled={busy}
                              onClick={(e) => {
                                e.stopPropagation();
                                setConfirmAction({ kind: "cancel", listing: l });
                              }}
                            >
                              <Ban size={13} /> {t(lang, "cancelListing")}
                            </button>
                          ) : (
                            <button
                              type="button"
                              className="btn btn-primary btn-sm"
                              disabled={busy || !canAfford}
                              title={!canAfford ? `${t(lang, "insufficientOrbs")} (${myBalance}/${l.priceAmount} ${currencyLabel})` : t(lang, "buy")}
                              onClick={(e) => {
                                e.stopPropagation();
                                setConfirmAction({ kind: "buy", listing: l });
                              }}
                            >
                              <ShoppingBag size={13} /> {canAfford ? t(lang, "buy") : t(lang, "insufficientOrbs")}
                            </button>
                          )}
                        </div>
                      </div>
                    );
                  })}
                </div>
              )}

              <div className="panel market-list-box">
                <div className="field-label no-margin">{t(lang, "listForSale")}</div>
                <div className="market-list-controls">
                  <select
                    className="input flex-1"
                    aria-label={t(lang, "selectSatchelItem")}
                    value={listingItem?.instanceId ?? ""}
                    onChange={(e) => setListingItem(build.bagItems.find((i) => i.instanceId === e.target.value) ?? null)}
                  >
                    <option value="">{t(lang, "selectSatchelItem")}</option>
                    {build.bagItems.map((i) => (
                      <option key={i.instanceId} value={i.instanceId}>
                        {formatItemDisplayName(lang, i.nameParts, i.displayName)} ({t(lang, "itemLevelShort")} {i.itemLevel})
                      </option>
                    ))}
                  </select>
                  <select
                    className="input market-currency-select"
                    aria-label={t(lang, "currencyLabel")}
                    value={listingOrb}
                    onChange={(e) => setListingOrb(e.target.value)}
                  >
                    {CANONICAL_TRADE_CURRENCIES.map((c) => (
                      <option key={c.canonicalId} value={c.canonicalId}>{getCurrencyDisplayName(c.canonicalId, lang)}</option>
                    ))}
                  </select>
                  <input
                    className="input tabular market-price-input"
                    aria-label={t(lang, "listingPriceAmount")}
                    type="number"
                    min={1}
                    max={9999}
                    value={listingPrice}
                    onChange={(e) => setListingPrice(Math.max(1, Number(e.target.value) || 1))}
                  />
                  <button
                    type="button"
                    className="btn btn-primary"
                    disabled={busy || !listingItem}
                    onClick={() =>
                      listingItem &&
                      void runEconomyAction(
                        async () => {
                          const r = await api.createMarketListing(instanceId, listingItem.instanceId, listingOrb, listingPrice);
                          setListingItem(null);
                          return r;
                        },
                        loadMarket
                      )
                    }
                  >
                    {t(lang, "listForSale")}
                  </button>
                </div>
                <div className="muted tabular tiny-label">
                  {t(lang, "fcEquivLabel")}: {formatCurrencyAsFc(listingOrb, listingPrice, lang)} - {MARKET_BURN_FEE_PERCENT}% {t(lang, "burnFeeLabel")} ({computeMarketBurnFee(listingPrice)} {getCurrencyDisplayName(listingOrb, lang)})
                </div>
              </div>
            </section>
          )}
        </div>
      </div>

      {confirmAction?.kind === "buy" && (
        <ConfirmModal
          lang={lang}
          title={t(lang, "confirmBuyTitle")}
          message={`${formatItemDisplayName(lang, confirmAction.listing.nameParts, confirmAction.listing.displayName)} - ${confirmAction.listing.priceAmount} ${getCurrencyDisplayName(confirmAction.listing.priceOrbType, lang)}`}
          confirmLabel={t(lang, "buy")}
          onCancel={() => setConfirmAction(null)}
          onConfirm={() => {
            const target = confirmAction.listing;
            setConfirmAction(null);
            void runEconomyAction(() => api.buyMarketListing(instanceId, target.id), loadMarket);
          }}
        />
      )}

      {confirmAction?.kind === "cancel" && (
        <ConfirmModal
          lang={lang}
          danger
          title={t(lang, "confirmCancelTitle")}
          message={`${formatItemDisplayName(lang, confirmAction.listing.nameParts, confirmAction.listing.displayName)}: ${t(lang, "confirmCancelMsg")}`}
          confirmLabel={t(lang, "cancelListing")}
          onCancel={() => setConfirmAction(null)}
          onConfirm={() => {
            const target = confirmAction.listing;
            setConfirmAction(null);
            void runEconomyAction(() => api.cancelMarketListing(instanceId, target.id), loadMarket);
          }}
        />
      )}

      {confirmAction?.kind === "withdraw" && (
        <ConfirmModal
          lang={lang}
          title={t(lang, "confirmWithdrawTitle")}
          message={`${formatItemDisplayName(lang, confirmAction.item.nameParts, confirmAction.item.displayName)}: ${t(lang, "confirmWithdrawMsg")}`}
          confirmLabel={t(lang, "withdraw")}
          onCancel={() => setConfirmAction(null)}
          onConfirm={() => {
            const target = confirmAction.item;
            setConfirmAction(null);
            void runEconomyAction(() => api.withdrawStash(instanceId, target.id), loadStash);
          }}
        />
      )}
    </div>
  );
}

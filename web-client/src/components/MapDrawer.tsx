import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { Compass, Home, Lock, RefreshCw, Shield, Skull, TowerControl, Users, X } from "lucide-react";
import { api, ApiError } from "../api/client";
import type {
  ActionWorldResponse,
  CatalogLoreEntryDto,
  CatalogResponse,
  ChannelSummaryDto,
  InventoryAndBuildSnapshot,
  PartyDto,
  SwitchChannelResponse,
} from "../api/types";
import { getImageUrlForAsset } from "../game/assetLoader";
import { getAreaDisplayName } from "../game/displayNames";
import { classifyAreaPillar } from "../game/worldPillar";
import { useDialogA11y } from "../hooks/useDialogA11y";
import { t, type UiLang } from "../i18n/uiText";
import { ContextMenu, type ContextMenuState } from "./ContextMenu";
import { WorldAtlasGraph, deriveQuestPinAreaIds, type AtlasFilter } from "./WorldAtlasGraph";

interface Props {
  instanceId: string;
  build: InventoryAndBuildSnapshot;
  catalog: CatalogResponse | null;
  onWorldUpdated: (res: ActionWorldResponse) => void;
  onClose: () => void;
  initialTab?: "atlas" | "channels" | "spire";
  currentChannelId?: string;
  onChannelSwitched?: (res: SwitchChannelResponse) => void;
  party?: PartyDto | null;
  onWarped?: () => void;
  lang?: UiLang;
}

const FILTER_OPTIONS: AtlasFilter[] = ["all", "campaign", "endgame", "bosses"];

type AtlasMapEntry = CatalogResponse["maps"][number];

export interface AreaLoreSummary {
  unlocked: number;
  total: number;
  ratio: number;
}

/** Lore completion for an area: entries whose unlock ref is the area itself or its boss. */
export function summarizeAreaLore(
  map: Pick<AtlasMapEntry, "id" | "bossId">,
  loreEntries: ReadonlyArray<Pick<CatalogLoreEntryDto, "id" | "unlockRefId">> | undefined,
  unlockedLoreIds: readonly string[] | undefined
): AreaLoreSummary {
  const unlocked = new Set(unlockedLoreIds ?? []);
  const related = (loreEntries ?? []).filter((e) => e.unlockRefId === map.id || (!!map.bossId && e.unlockRefId === map.bossId));
  const got = related.filter((e) => unlocked.has(e.id)).length;
  return { unlocked: got, total: related.length, ratio: related.length > 0 ? got / related.length : 0 };
}

const INSPECTOR_TEXT = {
  en: { intel: "Zone Intel", lore: "Lore", boss: "Boss", lootReady: "Bonus loot available", lootClaimed: "First-clear loot claimed", biome: "Biome", landmark: "Landmark", questHere: "Quest target" },
  vi: { intel: "Thông tin khu vực", lore: "Truyền thuyết", boss: "Trùm", lootReady: "Có phần thưởng thêm", lootClaimed: "Đã nhận thưởng lần đầu", biome: "Địa hình", landmark: "Địa danh", questHere: "Mục tiêu nhiệm vụ" },
} as const;

export function MapDrawer({
  instanceId,
  build,
  catalog,
  onWorldUpdated,
  onClose,
  initialTab = "atlas",
  currentChannelId,
  onChannelSwitched,
  party = null,
  onWarped,
  lang = "en",
}: Props) {
  const [tab, setTab] = useState(initialTab);
  const [channels, setChannels] = useState<ChannelSummaryDto[]>([]);
  const [tier, setTier] = useState(build.currentEndgameTier || 1);
  const [selectedAreaId, setSelectedAreaId] = useState(build.currentAreaId || "AR04");
  const [filter, setFilter] = useState<AtlasFilter>("all");
  const [searchTerm, setSearchTerm] = useState("");
  const [previewFailed, setPreviewFailed] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [ctxMenu, setCtxMenu] = useState<ContextMenuState | null>(null);
  const panelRef = useRef<HTMLDivElement | null>(null);

  useEffect(() => {
    setTab(initialTab);
  }, [initialTab]);

  useDialogA11y(panelRef, onClose, !ctxMenu);

  const loadChannels = useCallback(async () => {
    try {
      setChannels(await api.listChannels());
    } catch {
      setError("Could not load channels.");
    }
  }, []);

  useEffect(() => {
    void loadChannels();
  }, [loadChannels]);

  useEffect(() => {
    if (tab === "channels") void loadChannels();
  }, [tab, loadChannels]);

  useEffect(() => {
    setPreviewFailed(false);
  }, [selectedAreaId]);

  const maps = useMemo(() => catalog?.maps ?? [], [catalog?.maps]);
  const currentChannel = useMemo(
    () => channels.find((c) => c.id === currentChannelId) ?? channels[0] ?? null,
    [channels, currentChannelId]
  );

  const quieterChannel = useMemo(() => {
    if (!currentChannel) return null;
    if (currentChannel.loadStatus !== "Crowded" && currentChannel.loadStatus !== "Full") return null;
    const candidates = channels
      .filter((c) => c.id !== currentChannel.id && c.loadStatus !== "Full")
      .sort((a, b) => a.onlinePlayers - b.onlinePlayers);
    return candidates[0] ?? null;
  }, [channels, currentChannel]);

  const selectedMap = useMemo(
    () => maps.find((m) => m.id === selectedAreaId) ?? maps.find((m) => m.id === build.currentAreaId) ?? maps[0] ?? null,
    [maps, selectedAreaId, build.currentAreaId]
  );

  async function enterSpire(advanceNext = false) {
    setBusy(true);
    setError(null);
    try {
      const res = await api.enterSpireFloor(instanceId, advanceNext);
      onWorldUpdated(res);
      onClose();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : t(lang, "spireError"));
    } finally {
      setBusy(false);
    }
  }

  async function abandonSpire() {
    setBusy(true);
    setError(null);
    try {
      const res = await api.abandonSpire(instanceId);
      onWorldUpdated(res);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : t(lang, "spireError"));
    } finally {
      setBusy(false);
    }
  }

  async function switchChannel(id: string) {
    setBusy(true);
    setError(null);
    try {
      const res = await api.switchChannel(instanceId, id);
      onChannelSwitched?.(res);
      onClose();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : "Channel switch failed.");
    } finally {
      setBusy(false);
    }
  }

  async function travel(areaId: string) {
    setBusy(true);
    setError(null);
    try {
      const res = await api.travelWaypoint(instanceId, areaId, tier);
      onWorldUpdated(res);
      onClose();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : "Waypoint travel failed.");
    } finally {
      setBusy(false);
    }
  }

  async function newInstance(areaId: string) {
    setBusy(true);
    setError(null);
    try {
      const res = await api.openNewInstance(instanceId, areaId, tier);
      onWorldUpdated(res);
      onClose();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : "Failed to open new map instance.");
    } finally {
      setBusy(false);
    }
  }

  async function quickTownPortal() {
    setBusy(true);
    setError(null);
    try {
      const returnBack = ["AR04", "AR15", "AR16"].includes(build.currentAreaId) && Boolean(build.townReturnAreaId);
      const res = await api.townPortal(instanceId, returnBack);
      onWorldUpdated(res);
      onClose();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : "Town portal unavailable.");
    } finally {
      setBusy(false);
    }
  }

  async function warpToLeader() {
    setBusy(true);
    setError(null);
    try {
      const res = await api.warpToLeader(instanceId);
      onChannelSwitched?.(res);
      onWarped?.();
      onClose();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : "Warp to leader failed.");
    } finally {
      setBusy(false);
    }
  }

  function levelToneClass(recLevel: number): string {
    const diff = recLevel - build.level;
    if (diff <= -3) return "level-easy";
    if (diff >= 3) return "level-danger";
    return "level-match";
  }

  function kindLabel(m: CatalogResponse["maps"][number]): string {
    if (m.isHub ?? m.id === "AR04") return t(lang, "townHub");
    if (m.isPinnacle ?? (m.id === "AR12" || m.id === "AR13")) return t(lang, "pinnacle");
    return m.kind;
  }

  function filterLabel(f: AtlasFilter): string {
    switch (f) {
      case "campaign": return t(lang, "filterCampaign");
      case "endgame": return t(lang, "filterEndgame");
      case "bosses": return t(lang, "filterBosses");
      default: return t(lang, "filterAll");
    }
  }

  const hubAreaId = useMemo(() => maps.find((m) => m.isHub)?.id ?? "AR04", [maps]);
  const hubUnlocked = build.unlockedWaypointIds.includes(hubAreaId);
  const partyMembers = party?.members ?? [];
  const selectedUnlocked = selectedMap ? build.unlockedWaypointIds.includes(selectedMap.id) : false;
  const selectedIsCurrent = selectedMap ? build.currentAreaId === selectedMap.id : false;
  const selectedCleared = selectedMap ? build.clearedAreaIds.includes(selectedMap.id) : false;
  const selectedOnline = selectedMap ? currentChannel?.areaPopulation[selectedMap.id] ?? 0 : 0;
  const selectedPartyMembers = selectedMap ? partyMembers.filter((pm) => pm.areaId === selectedMap.id) : [];
  const L = INSPECTOR_TEXT[lang === "vi" ? "vi" : "en"];
  const questPinAreaIds = useMemo(() => deriveQuestPinAreaIds(build.quests), [build.quests]);
  const selectedLore = useMemo(
    () => (selectedMap ? summarizeAreaLore(selectedMap, catalog?.loreEntries, build.unlockedLoreIds) : null),
    [selectedMap, catalog?.loreEntries, build.unlockedLoreIds]
  );
  const selectedBossName = useMemo(() => {
    if (!selectedMap?.bossId) return null;
    return catalog?.monsters?.find((m) => m.id === selectedMap.bossId)?.name ?? selectedMap.bossId;
  }, [selectedMap, catalog?.monsters]);
  const selectedIsQuestTarget = selectedMap ? questPinAreaIds.includes(selectedMap.id) : false;
  const canWarpToLeaderHere = Boolean(
    selectedMap &&
      selectedMap.id !== build.currentAreaId &&
      selectedPartyMembers.some((pm) => pm.isLeader && pm.characterId !== build.characterId)
  );

  return (
    <div className="drawer-backdrop" onClick={onClose}>
      <div
        ref={panelRef}
        className="drawer-panel atlas-drawer-panel"
        role="dialog"
        aria-modal="true"
        aria-label={t(lang, "worldAtlas")}
        onClick={(e) => e.stopPropagation()}
      >
        <div className="drawer-header">
          <h2>{t(lang, "worldAtlas")}</h2>
          <button type="button" className="btn btn-icon" onClick={onClose} aria-label={t(lang, "close")}>
            <X size={16} />
          </button>
        </div>

        <div className="drawer-body">
          <div className="drawer-tabs" role="tablist">
            <button
              type="button"
              role="tab"
              aria-selected={tab === "atlas"}
              className={`drawer-tab ${tab === "atlas" ? "active" : ""}`}
              onClick={() => setTab("atlas")}
            >
              <Compass size={14} /> {t(lang, "worldAtlas")}
            </button>
            <button
              type="button"
              role="tab"
              aria-selected={tab === "channels"}
              className={`drawer-tab ${tab === "channels" ? "active" : ""}`}
              onClick={() => setTab("channels")}
            >
              <Users size={14} /> {t(lang, "channels")}
            </button>
            <button
              type="button"
              role="tab"
              aria-selected={tab === "spire"}
              className={`drawer-tab ${tab === "spire" ? "active" : ""}`}
              onClick={() => setTab("spire")}
            >
              <TowerControl size={14} /> {t(lang, "spireTab")}
            </button>
          </div>

          {error && <div className="error-banner" role="alert">{error}</div>}

          {tab === "spire" ? (
            <section className="satchel-section spire-panel">
              <div className="hero-summary-banner">
                <div>
                  <div className="hero-banner-title inline-icon-row">
                    <TowerControl size={16} />
                    {t(lang, "endlessSpire")}
                  </div>
                  <div className="muted small-label">{t(lang, "spireSubtitle")}</div>
                </div>
                <div className="hero-banner-vitals tabular">
                  <span className="badge">{t(lang, "spireHighestFloor")}: F{build.highestSpireFloor ?? 0}</span>
                </div>
              </div>

              <div className="node-card spire-info-card">
                <div className="small-label">{t(lang, "spireFreeEntry")}</div>
                <div className="muted small-label">{t(lang, "spireMilestoneRule")}</div>
                {build.activeSpireFloor && (
                  <div className="drawer-section-head">
                    <span className="badge tabular">
                      {t(lang, "spireFloor")} {build.activeSpireFloor.floorNumber} · Lv.{build.activeSpireFloor.effectiveMonsterLevel}
                    </span>
                    <span className="tiny-label muted tabular">
                      HP ×{build.activeSpireFloor.hpMultiplier.toFixed(2)} / DMG ×{build.activeSpireFloor.damageMultiplier.toFixed(2)}
                    </span>
                  </div>
                )}
              </div>

              <div className="atlas-actions">
                <button
                  type="button"
                  className="btn btn-primary"
                  disabled={busy}
                  onClick={() => void enterSpire(Boolean(build.activeSpireFloor?.isCleared))}
                >
                  <TowerControl size={14} />
                  {build.activeSpireFloor?.isCleared
                    ? t(lang, "nextFloor")
                    : build.activeSpireFloor
                      ? t(lang, "continueSpire")
                      : t(lang, "enterSpire")}
                </button>
                {build.activeSpireFloor && (
                  <button
                    type="button"
                    className="btn"
                    disabled={busy}
                    onClick={() => void abandonSpire()}
                  >
                    {t(lang, "abandonSpire")}
                  </button>
                )}
              </div>
            </section>
          ) : tab === "channels" ? (
            <>
              <button type="button" className="btn" onClick={() => void loadChannels()}>
                <RefreshCw size={14} /> {t(lang, "refresh")}
              </button>
              {channels.map((c) => {
                const isCurrent = c.id === currentChannelId;
                const ratio = Math.max(0, Math.min(1, c.onlinePlayers / Math.max(1, c.maxPlayers)));
                return (
                  <div className={`channel-card ${isCurrent ? "current" : ""}`} key={c.id}>
                    <div className="drawer-section-head">
                      <div>
                        <strong>{c.code} - {c.name}</strong>{" "}
                        {isCurrent && <span className="badge">{t(lang, "current")}</span>}
                      </div>
                      <span className={`badge tabular load-${c.loadStatus.toLowerCase()}`}>
                        {c.onlinePlayers}/{c.maxPlayers}
                      </span>
                    </div>
                    <div className="channel-load-track">
                      <div
                        className={`channel-load-fill load-${c.loadStatus.toLowerCase()}`}
                        style={{ transform: `scaleX(${ratio})` }}
                      />
                    </div>
                    <div className="muted tabular tiny-label">
                      {c.region} - {c.onlinePlayers}/{c.maxPlayers} - {c.loadStatus}
                    </div>
                    <div className="area-pop-tags">
                      {Object.entries(c.areaPopulation).map(([id, n]) => (
                        <span className="badge tabular" key={id}>{getAreaDisplayName(id, catalog)}: {n}</span>
                      ))}
                    </div>
                    <button
                      type="button"
                      className="btn btn-primary"
                      disabled={busy || isCurrent || c.loadStatus === "Full"}
                      onClick={() => void switchChannel(c.id)}
                    >
                      <Users size={14} /> {t(lang, "switchChannel")}
                    </button>
                  </div>
                );
              })}
            </>
          ) : (
            <>
              <div className="atlas-toolbar">
                <div className="filter-pills" role="group" aria-label="Filter world map">
                  {FILTER_OPTIONS.map((f) => (
                    <button
                      key={f}
                      type="button"
                      className={`filter-pill ${filter === f ? "active" : ""}`}
                      onClick={() => setFilter(f)}
                    >
                      {filterLabel(f)}
                    </button>
                  ))}
                </div>
                <div className="inline-icon-row wrap">
                  <input
                    className="input atlas-search"
                    aria-label={t(lang, "searchMaps")}
                    placeholder={t(lang, "searchMaps")}
                    value={searchTerm}
                    onChange={(e) => setSearchTerm(e.target.value)}
                  />
                  <button
                    type="button"
                    className="btn btn-sm"
                    disabled={busy || (!hubUnlocked && build.currentAreaId !== hubAreaId)}
                    onClick={() => void quickTownPortal()}
                  >
                    <Home size={13} />
                    {build.currentAreaId === hubAreaId && build.townReturnAreaId
                      ? t(lang, "returnPortal")
                      : t(lang, "returnToHub")}
                  </button>
                </div>
              </div>

              <section className="instance-list" aria-label={t(lang, "activeInstancesTitle")}>
                <h3>{t(lang, "activeInstancesTitle")}</h3>
                {(build.activeFieldInstances ?? []).map((inst) => {
                  const seconds = Math.max(0, inst.remainingTtlSeconds);
                  const ttl = `${String(Math.floor(seconds / 60)).padStart(2, "0")}:${String(seconds % 60).padStart(2, "0")}`;
                  return <div className="instance-row" key={inst.zoneId}>
                    <strong>{getAreaDisplayName(inst.areaId, catalog)}</strong>
                    <span className="muted tabular-nums">{inst.isDormant ? `${t(lang, "instanceDormant")} ${ttl}` : t(lang, "instanceActive")}</span>
                    <span className="badge">{inst.isPartyZone ? t(lang, "instanceParty") : t(lang, "solo")}</span>
                    <span className="muted tabular">{inst.occupantCount}</span>
                    <button className="btn btn-sm" disabled={busy} onClick={() => void travel(inst.areaId)}>{t(lang, "rejoinInstance")}</button>
                    <button className="btn btn-sm" disabled={busy} onClick={() => void newInstance(inst.areaId)}>{t(lang, "newInstance")}</button>
                  </div>;
                })}
              </section>

              {quieterChannel && currentChannel && (
                <div className="panel quieter-channel-bar">
                  <span className="muted tabular small-label">
                    {currentChannel.code} ({currentChannel.onlinePlayers}/{currentChannel.maxPlayers}) -&gt;{" "}
                    <strong>{quieterChannel.code}</strong> ({quieterChannel.onlinePlayers}/{quieterChannel.maxPlayers})
                  </span>
                  <button
                    type="button"
                    className="btn btn-sm btn-primary"
                    disabled={busy}
                    onClick={() => void switchChannel(quieterChannel.id)}
                  >
                    {t(lang, "switchQuieterChannel")}
                  </button>
                </div>
              )}

              <div className="atlas-layout">
                <WorldAtlasGraph
                  maps={maps}
                  selectedAreaId={selectedMap?.id ?? build.currentAreaId}
                  currentAreaId={build.currentAreaId}
                  unlockedWaypointIds={build.unlockedWaypointIds}
                  clearedAreaIds={build.clearedAreaIds}
                  playerLevel={build.level}
                  areaPopulation={currentChannel?.areaPopulation ?? {}}
                  partyMembers={partyMembers}
                  filter={filter}
                  searchTerm={searchTerm}
                  lang={lang}
                  questTargetAreaIds={questPinAreaIds}
                  onSelectArea={setSelectedAreaId}
                  onNodeContextMenu={(areaId, clientX, clientY) => {
                    setSelectedAreaId(areaId);
                    const nodeMap = maps.find((m) => m.id === areaId);
                    const unlocked = build.unlockedWaypointIds.includes(areaId);
                    setCtxMenu({
                      x: clientX,
                      y: clientY,
                      title: nodeMap ? nodeMap.name : getAreaDisplayName(areaId, catalog),
                      entries: [
                        {
                          kind: "action",
                          id: "travel",
                          label: unlocked ? t(lang, "travelShared") : t(lang, "locked"),
                          icon: unlocked ? <Compass size={13} /> : <Lock size={13} />,
                          disabled: busy || !unlocked,
                          onSelect: () => void travel(areaId),
                        },
                        {
                          kind: "action",
                          id: "private",
                          label: t(lang, "openPrivate"),
                          icon: <RefreshCw size={13} />,
                          disabled: busy || !unlocked,
                          onSelect: () => void newInstance(areaId),
                        },
                        { kind: "separator", id: "sep" },
                        {
                          kind: "action",
                          id: "hub",
                          label: t(lang, "returnToHub"),
                          icon: <Home size={13} />,
                          disabled: busy || build.currentAreaId === hubAreaId || !hubUnlocked,
                          onSelect: () => void travel(hubAreaId),
                        },
                      ],
                    });
                  }}
                />

                <aside className="atlas-inspector" aria-label={t(lang, "mapDetails")}>
                  {selectedMap ? (
                    <>
                      <div className="atlas-preview-wrap">
                        {!previewFailed && (
                          <img
                            className="atlas-preview-img"
                            src={getImageUrlForAsset("tileset", selectedMap.id)}
                            alt={selectedMap.name}
                            onError={() => setPreviewFailed(true)}
                          />
                        )}
                        <div className="atlas-preview-overlay">
                          <div className="min-w-0">
                            <div className="atlas-inspector-title">{selectedMap.name}</div>
                          </div>
                          <span className="badge">{kindLabel(selectedMap)}</span>
                        </div>
                      </div>

                      {(() => {
                        const meta = classifyAreaPillar(selectedMap.id, selectedMap.kind, selectedMap.kind === "Campaign" && ["AR04", "AR15", "AR16"].includes(selectedMap.id));
                        return (
                          <div className="crucible-req-row">
                            <span className={`badge ${meta.pillar === "WorldEconomy" ? "badge-warn" : ""}`}>
                              {meta.pillar === "WorldEconomy"
                                ? (lang === "vi" ? "Phân hệ 2: Thế giới & Kinh tế" : "Pillar 2: World Economy")
                                : (lang === "vi" ? "Phân hệ 1: Tiền tuyến" : "Pillar 1: Frontline")}
                            </span>
                            {meta.isTradeTown && (
                              <span className="badge">{lang === "vi" ? "Thành thị giao thương" : "Trade Town"}</span>
                            )}
                            {meta.supportsRenew && (
                              <span className="badge">{lang === "vi" ? "Hỗ trợ Renew" : "Renewable"}</span>
                            )}
                            {meta.hasRareGuardian && (
                              <span className="badge">{lang === "vi" ? "Boss giữ mỏ hiếm" : "Rare Vein Guardian"}</span>
                            )}
                          </div>
                        );
                      })()}

                      <div className="atlas-meta-grid tabular">
                        <div className="stat-cell">
                          <div className="label">{t(lang, "levelLabel")}</div>
                          <div className={`value ${levelToneClass(selectedMap.recommendedLevel)}`}>
                            Lv.{selectedMap.recommendedLevel}
                          </div>
                        </div>
                        <div className="stat-cell">
                          <div className="label">{t(lang, "onlineHere")}</div>
                          <div className="value">{selectedOnline}</div>
                        </div>
                        <div className="stat-cell">
                          <div className="label">Biome</div>
                          <div className="value small-label">{selectedMap.tileset}</div>
                        </div>
                        <div className="stat-cell">
                          <div className="label">Boss</div>
                          <div className="value small-label inline-icon-row">
                            {selectedMap.bossId ? (
                              selectedCleared ? (
                                <>
                                  <Shield size={13} color="var(--text-success)" />
                                  <span className="boss-cleared-copy">{t(lang, "bossCleared")}</span>
                                </>
                              ) : (
                                <>
                                  <Skull size={13} color="var(--text-danger)" />
                                  <span className="boss-active-copy">{t(lang, "bossActive")}</span>
                                </>
                              )
                            ) : (
                              <span className="muted">-</span>
                            )}
                          </div>
                        </div>
                      </div>

                      <div className="satchel-section atlas-zone-intel">
                        <div className="field-label no-margin">{L.intel}</div>
                        <div className="filter-pills">
                          {selectedIsQuestTarget && <span className="badge">{L.questHere}</span>}
                          {selectedLore && (
                            <span className="badge tabular" title={L.lore}>
                              {L.lore}: {selectedLore.unlocked}/{selectedLore.total}
                            </span>
                          )}
                          {selectedBossName && (
                            <span className={`badge inline-icon-row ${selectedCleared ? "boss-cleared-copy" : "boss-active-copy"}`}>
                              <Skull size={12} /> {L.boss}: {selectedBossName} · {selectedCleared ? L.lootClaimed : L.lootReady}
                            </span>
                          )}
                          <span className="badge">{L.biome}: {selectedMap.tileset}</span>
                          {selectedMap.layout && <span className="badge">{L.landmark}: {selectedMap.layout}</span>}
                        </div>
                        {selectedLore && selectedLore.total > 0 && (
                          <div className="channel-load-track" aria-hidden="true">
                            <div className="channel-load-fill" style={{ transform: `scaleX(${selectedLore.ratio})` }} />
                          </div>
                        )}
                      </div>

                      {selectedPartyMembers.length > 0 && (
                        <div className="satchel-section">
                          <div className="field-label no-margin">{t(lang, "partyHere")}</div>
                          <div className="filter-pills">
                            {selectedPartyMembers.map((pm) => (
                              <span key={pm.characterId} className="badge">
                                {pm.name} (Lv.{pm.level})
                              </span>
                            ))}
                          </div>
                          {canWarpToLeaderHere && (
                            <button type="button" className="btn btn-sm btn-primary" disabled={busy} onClick={() => void warpToLeader()}>
                              {t(lang, "warpToLeader")}
                            </button>
                          )}
                        </div>
                      )}

                      {(selectedMap.exits?.length ?? 0) > 0 && (
                        <div className="satchel-section">
                          <div className="field-label no-margin">{t(lang, "connections")}</div>
                          <div className="filter-pills">
                            {selectedMap.exits?.map((exitId) => (
                              <button
                                key={exitId}
                                type="button"
                                className={`filter-pill ${exitId === selectedAreaId ? "active" : ""}`}
                                onClick={() => setSelectedAreaId(exitId)}
                              >
                                {getAreaDisplayName(exitId, catalog)}
                              </button>
                            ))}
                          </div>
                        </div>
                      )}

                      {(selectedMap.kind === "EndgameMap" || build.highestTierUnlocked > 1) && (
                        <label className="drawer-section-head">
                          <span className="field-label no-margin">{t(lang, "endgameTier")}</span>
                          <select
                            className="input tier-select"
                            aria-label={t(lang, "endgameTier")}
                            value={tier}
                            onChange={(e) => setTier(Number(e.target.value))}
                          >
                            {Array.from({ length: Math.max(1, build.highestTierUnlocked) }, (_, i) => i + 1).map((n) => (
                              <option key={n} value={n}>{t(lang, "tierLabel")} {n}</option>
                            ))}
                          </select>
                        </label>
                      )}

                      <div className="atlas-actions">
                        <button
                          type="button"
                          className="btn btn-primary"
                          disabled={busy || !selectedUnlocked}
                          onClick={() => void travel(selectedMap.id)}
                        >
                          {selectedUnlocked ? <Compass size={14} /> : <Lock size={14} />}
                          {!selectedUnlocked
                            ? t(lang, "locked")
                            : selectedIsCurrent
                              ? `${t(lang, "here")} - ${t(lang, "travelShared")}`
                              : t(lang, "travelShared")}
                        </button>
                        <button
                          type="button"
                          className="btn"
                          disabled={busy || !selectedUnlocked}
                          onClick={() => void newInstance(selectedMap.id)}
                        >
                          <RefreshCw size={14} />
                          {t(lang, "openPrivate")}
                        </button>
                      </div>
                    </>
                  ) : (
                    <div className="muted">{t(lang, "noItems")}</div>
                  )}
                </aside>
              </div>
            </>
          )}
        </div>
      </div>
      <ContextMenu menu={ctxMenu} onClose={() => setCtxMenu(null)} />
    </div>
  );
}

import { useState } from "react";
import { ChevronDown, ChevronRight } from "lucide-react";
import { ImmuneShieldIcon, LockRuneIcon, PartyBannerIcon, WorldMapIcon } from "../GameIcons";
import type {
  InventoryAndBuildSnapshot,
  MapTerrainSnapshot,
  PartyDto,
  PartyInviteDto,
  SwitchChannelResponse,
  WorldTickSnapshot,
} from "../../api/types";
import { getHeroPortraitUrl } from "../../game/assetLoader";
import {
  getAreaDisplayName,
  getMapModifierDisplayName,
  getStatusDisplayName,
} from "../../game/displayNames";
import { formatKeybindLabel, type GameSettings } from "../../game/gameSettings";
import {
  formatTemplate,
  formatTrackedQuestObjective,
  formatTrackedQuestTitle,
  t,
  tServer,
  type UiLang,
} from "../../i18n/uiText";
import type { CatalogResponse } from "../../api/types";
import { PartyHud } from "../PartyHud";
import { PerfOverlay } from "./PerfOverlay";
import type { PerfSnapshot } from "../../game/perfTelemetry";

interface Props {
  instanceId: string;
  lang: UiLang;
  connected: boolean;
  terrain: MapTerrainSnapshot;
  tick: WorldTickSnapshot;
  build: InventoryAndBuildSnapshot;
  catalog?: CatalogResponse | null;
  settings: GameSettings;
  party: PartyDto | null;
  pendingInvites: PartyInviteDto[];
  pingMs: number;
  perf: PerfSnapshot;
  perfCanvasRef: React.MutableRefObject<HTMLCanvasElement | null>;
  onCyclePerfMode: () => void;
  minimapExpanded: boolean;
  minimapRef: React.MutableRefObject<HTMLCanvasElement | null>;
  onOpenChannels: () => void;
  onOpenAtlas: () => void;
  onOpenQuests: () => void;
  onToggleMinimapExpand: () => void;
  onPartyChanged: (next: PartyDto | null) => void;
  onInviteResolved: (inviteId: string) => void;
  onWarped: (res: SwitchChannelResponse) => void;
  onToast: (message: string) => void;
}

export function HudTopBar({
  instanceId,
  lang,
  connected,
  terrain,
  tick,
  build,
  catalog,
  settings,
  party,
  pendingInvites,
  pingMs,
  perf,
  perfCanvasRef,
  onCyclePerfMode,
  minimapExpanded,
  minimapRef,
  onOpenChannels,
  onOpenAtlas,
  onOpenQuests,
  onToggleMinimapExpand,
  onPartyChanged,
  onInviteResolved,
  onWarped,
  onToast,
}: Props) {
  const [questCollapsed, setQuestCollapsed] = useState(false);
  const p = tick.player;
  const baseDims =
    settings.minimapSize === "compact"
      ? { w: 140, h: 105 }
      : settings.minimapSize === "large"
        ? { w: 224, h: 168 }
        : { w: 176, h: 132 };
  const minimapDims = minimapExpanded ? { w: 300, h: 225 } : baseDims;

  const tracked = tick.trackedQuest ?? null;
  const activeStatuses = p.activeStatuses ?? [];
  const localizedAreaName = getAreaDisplayName(terrain.areaId, catalog, lang, terrain.areaNameKey, terrain.areaName);
  const localizedModifiers = (terrain.activeMapModifierKeys?.length
    ? terrain.activeMapModifierKeys.map((k, idx) => getMapModifierDisplayName(k, lang, terrain.activeMapModifiers?.[idx]))
    : (terrain.activeMapModifiers ?? []));
  const modifierCount = localizedModifiers.length;
  const trackedTitle = formatTrackedQuestTitle(tracked, lang);
  const trackedObjective = formatTrackedQuestObjective(tracked, terrain, lang);

  return (
    <>
      <div className="hud-left-stack">
        <div className="hud-top-left">
          <div className="hud-hero-header">
            <div className="hud-hero-avatar-ring">
              <img
                src={getHeroPortraitUrl(p.archetype)}
                alt={p.name}
                className="hud-hero-avatar"
              />
            </div>
            <div className="hud-hero-meta">
              <div className="hud-area-title">
                <span className="hud-area-name" title={localizedAreaName}>{localizedAreaName}</span>
                <span className="badge tabular">Lv.{terrain.effectiveMonsterLevel}</span>
              </div>
              <div className="hud-badge-strip">
                <span className="instance-scope-pill tabular-nums">{terrain.isTown || ["AR04", "AR15", "AR16"].includes(terrain.areaId) ? `${t(lang, "instanceTown")} · ${terrain.channelName}` : party && party.members.length > 1 ? t(lang, "instanceParty") : t(lang, "instanceSolo")}</span>
                {terrain.currentEndgameTier > 1 && (
                  <span className="badge tabular">{t(lang, "tierLabel")} {terrain.currentEndgameTier}</span>
                )}
                {terrain.isPrivateInstance && (
                  <span className="badge">
                    <LockRuneIcon size={10} /> {t(lang, "privateInstance")}
                  </span>
                )}
                {modifierCount > 0 && (
                  <span className="badge" title={localizedModifiers.join("\n")}>
                    {formatTemplate(t(lang, "modCountLabel"), String(modifierCount))}
                  </span>
                )}
              </div>
            </div>
          </div>

          {(p.respawnGraceRemainingSeconds ?? 0) > 0 && (
            <div className="sync-pill hud-grace-pill">
              <ImmuneShieldIcon size={12} /> {t(lang, "respawnGrace")}{" "}
              <span className="tabular">{Math.ceil(p.respawnGraceRemainingSeconds ?? 0)}s</span>
            </div>
          )}

          <div className="quest-tracker">
            <button
              type="button"
              className="quest-tracker-head"
              aria-expanded={!questCollapsed}
              onClick={() => setQuestCollapsed((v) => !v)}
            >
              {questCollapsed ? <ChevronRight size={12} /> : <ChevronDown size={12} />}
              <span>{trackedTitle}</span>
            </button>
            {!questCollapsed && (
              <button type="button" className="hud-quest-btn" onClick={onOpenQuests}>
                <p className="hud-quest">{trackedObjective}</p>
                {tracked?.turnInNpcName && (
                  <span className="muted hud-quest-turnin">
                    {tracked.turnInNpcNameKey
                      ? tServer(lang, tracked.turnInNpcNameKey, tracked.turnInNpcName)
                      : tracked.turnInNpcName}
                  </span>
                )}
              </button>
            )}
          </div>

          {activeStatuses.length > 0 && (
            <div className="status-tray" aria-label={t(lang, "activeStatuses")}>
              {activeStatuses.slice(0, 8).map((st) => {
                const isDebuff = /dot|debuff|curse|ailment/i.test(st.category);
                const stName = getStatusDisplayName(st, lang);
                return (
                  <span
                    key={st.statusId}
                    className={`status-chip ${isDebuff ? "debuff" : "buff"}`}
                    title={stName}
                  >
                    <span>{stName}</span>
                    {st.stacks && st.stacks > 1 && <strong className="tabular">x{st.stacks}</strong>}
                    <small className="tabular">{st.remainingSeconds.toFixed(0)}s</small>
                  </span>
                );
              })}
            </div>
          )}

          <button type="button" className="btn channel-pill" onClick={onOpenChannels}>
            <span className="channel-pill-label">
              <PartyBannerIcon size={13} />
              {terrain.channelId} - {terrain.channelName}
            </span>
            <span className="badge tabular">{tick.otherPlayers?.length ?? 0}</span>
          </button>
        </div>

        <PartyHud
          instanceId={instanceId}
          lang={lang}
          myCharacterId={build.characterId}
          currentAreaId={terrain.areaId}
          catalog={catalog}
          party={party}
          pendingInvites={pendingInvites}
          otherPlayers={tick.otherPlayers ?? []}
          onPartyChanged={onPartyChanged}
          onInviteResolved={onInviteResolved}
          onWarped={onWarped}
          onToast={onToast}
        />
      </div>

      <div className="hud-top-right">
        <div className="minimap-frame" style={{ opacity: settings.minimapOpacity }}>
          <span className="minimap-cardinal" aria-hidden="true">N</span>
          <canvas
            ref={minimapRef}
            className="minimap-canvas"
            width={minimapDims.w}
            height={minimapDims.h}
            style={{ width: minimapDims.w, height: minimapDims.h }}
            title={`${localizedAreaName} — ${t(lang, "map")} (${formatKeybindLabel(settings.keybindings.toggleMap)})`}
            onClick={onToggleMinimapExpand}
          />
          <button
            type="button"
            className="btn btn-icon minimap-expand-btn"
            aria-label={t(lang, "map")}
            title={`${t(lang, "map")} (${formatKeybindLabel(settings.keybindings.map)})`}
            onClick={onOpenAtlas}
          >
            <WorldMapIcon size={13} />
          </button>
        </div>
        <div className="minimap-net-strip" title={t(lang, connected ? "onlineSync" : "reconnecting")}>
          <span className={`status-dot ${connected ? "" : "offline"}`} />
          <span className="tabular">
            {connected ? (pingMs > 0 ? `${pingMs}ms` : "OK") : t(lang, "reconnecting")}
          </span>
        </div>
        <PerfOverlay mode={settings.perfOverlayMode} perf={perf} perfCanvasRef={perfCanvasRef} serverLabel={terrain.channelName || terrain.channelId || "LOCAL"} onCycleMode={onCyclePerfMode} />
      </div>
    </>
  );
}

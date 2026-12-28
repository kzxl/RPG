import { Compass, Flame, MapPin, MessageSquare } from "lucide-react";
import type { CatalogResponse, NpcDto } from "../../api/types";
import {
  getAreaDisplayName,
  getNpcDisplayName,
  getNpcFaction,
  getNpcShortName,
  getNpcTitle,
} from "../../game/displayNames";
import { t, type UiLang, type UiTextKey } from "../../i18n/uiText";

interface Props {
  areaId: string;
  isTown: boolean;
  npcs: NpcDto[];
  npcQuestMarkers?: Record<string, string>;
  catalog?: CatalogResponse | null;
  lang: UiLang;
  onSelectNpc: (npc: NpcDto) => void;
  onUseWellspring?: () => void;
  onOpenAtlas?: () => void;
}

const TOWN_SUBTITLE_KEYS: Record<string, UiTextKey> = {
  AR04: "townSubtitleAr04",
  AR15: "townSubtitleAr15",
  AR16: "townSubtitleAr16",
};

function formatQuestBadge(marker?: string): { symbol: string; tone: "ready" | "available" | "active" } | null {
  if (!marker) return null;
  const upper = marker.toUpperCase();
  if (upper.includes("TURN") || upper.includes("READY") || upper === "?") {
    return { symbol: "?", tone: "ready" };
  }
  if (upper.includes("AVAIL") || upper === "!") {
    return { symbol: "!", tone: "available" };
  }
  if (upper.includes("ACTIVE") || upper.includes("PROGRESS") || upper === "...") {
    return { symbol: "…", tone: "active" };
  }
  return null;
}

export function TownNpcBar({
  areaId,
  isTown,
  npcs,
  npcQuestMarkers,
  catalog,
  lang,
  onSelectNpc,
  onUseWellspring,
  onOpenAtlas,
}: Props) {
  if (npcs.length === 0 && !isTown) return null;

  const townTitle = getAreaDisplayName(areaId, catalog, lang);
  const subtitleKey = TOWN_SUBTITLE_KEYS[areaId.toUpperCase()];

  return (
    <aside className="panel area-npc-bar" aria-label={t(lang, "showNpcBar")}>
      {isTown && (
        <div className="town-npc-header">
          <div className="town-npc-title-group">
            <span className="town-npc-title">
              <MapPin size={12} aria-hidden="true" />
              {townTitle}
            </span>
            {subtitleKey && <span className="town-npc-subtitle">{t(lang, subtitleKey)}</span>}
          </div>
          <div className="town-service-actions">
            {onUseWellspring && (
              <button
                type="button"
                className="btn btn-sm town-service-btn"
                onClick={onUseWellspring}
                title={t(lang, "wellspringRest")}
              >
                <Flame size={12} aria-hidden="true" />
                <span>{t(lang, "wellspringShort")}</span>
              </button>
            )}
            {onOpenAtlas && (
              <button
                type="button"
                className="btn btn-sm town-service-btn"
                onClick={onOpenAtlas}
                title={t(lang, "waygateAtlas")}
              >
                <Compass size={12} aria-hidden="true" />
                <span>{t(lang, "map")}</span>
              </button>
            )}
          </div>
        </div>
      )}

      {npcs.length > 0 && (
        <div className="town-npc-list">
          {npcs.map((npc) => {
            const badge = formatQuestBadge(npcQuestMarkers?.[npc.id]);
            const fullName = getNpcDisplayName(npc, lang);
            const shortName = getNpcShortName(npc, lang);
            const npcTitle = getNpcTitle(npc, lang);
            const npcFaction = getNpcFaction(npc, lang);
            return (
              <button
                key={npc.id}
                type="button"
                className={`btn btn-sm town-npc-chip ${badge ? `has-quest-${badge.tone}` : ""}`}
                onClick={() => onSelectNpc(npc)}
                title={`${fullName} — ${npcTitle} (${npcFaction})`}
              >
                <MessageSquare size={11} aria-hidden="true" />
                <span>{shortName}</span>
                {badge && (
                  <span className={`town-quest-marker marker-${badge.tone}`} aria-hidden="true">
                    {badge.symbol}
                  </span>
                )}
              </button>
            );
          })}
        </div>
      )}
    </aside>
  );
}

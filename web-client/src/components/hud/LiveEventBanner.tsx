import { X } from "lucide-react";
import { EventSparkIcon, HeraldHornIcon } from "../GameIcons";
import type { LiveEventDto } from "../../api/types";
import { t, type UiLang } from "../../i18n/uiText";

export interface SystemAnnouncementBanner {
  title: string;
  message: string;
  sentAtUtc?: string;
}

interface Props {
  lang: UiLang;
  liveEvent: LiveEventDto | null;
  announcement: SystemAnnouncementBanner | null;
  onDismissAnnouncement: () => void;
}

export function LiveEventBanner({ lang, liveEvent, announcement, onDismissAnnouncement }: Props) {
  if (!liveEvent && !announcement) return null;

  return (
    <div className="live-banner-stack">
      {liveEvent && liveEvent.isActive && (
        <div className="live-event-pill" title={liveEvent.description}>
          <EventSparkIcon size={12} />
          <span className="live-event-name">{liveEvent.title}</span>
          {liveEvent.modifierValue > 1 && (
            <span className="badge tabular">
              {liveEvent.eventType === "BonusComponentDrop"
                ? t(lang, "drop")
                : liveEvent.eventType === "BonusXp"
                  ? t(lang, "eventBonusXp")
                  : liveEvent.eventType === "SpireSurge"
                    ? t(lang, "eventSpireSurge")
                    : liveEvent.eventType === "BossInvasion"
                      ? t(lang, "eventBossInvasion")
                      : t(lang, "eventAnnouncement")}{" "}
              x{liveEvent.modifierValue.toFixed(1)}
            </span>
          )}
        </div>
      )}
      {announcement && (
        <div className="announcement-strip" role="alert">
          <HeraldHornIcon size={13} />
          <div className="announcement-copy">
            <strong>{announcement.title}</strong>
            <span>{announcement.message}</span>
          </div>
          <button
            type="button"
            className="hud-toast-close"
            aria-label={t(lang, "close")}
            onClick={onDismissAnnouncement}
          >
            <X size={12} />
          </button>
        </div>
      )}
    </div>
  );
}

import { useState } from "react";
import { ArrowRight } from "lucide-react";
import { BannerFlagIcon, DeathSkullIcon, SpireTowerIcon } from "../GameIcons";
import { api } from "../../api/client";
import type { ActionWorldResponse, SpireFloorDto } from "../../api/types";
import { formatApiError, t, type UiLang } from "../../i18n/uiText";

interface Props {
  instanceId: string;
  lang: UiLang;
  floor: SpireFloorDto | null | undefined;
  aliveMonsters: number;
  onWorldUpdated: (res: ActionWorldResponse) => void;
  onToast: (message: string, tone?: "info" | "success" | "warn" | "payout" | "error") => void;
}

export function SpireBanner({
  instanceId,
  lang,
  floor,
  aliveMonsters,
  onWorldUpdated,
  onToast,
}: Props) {
  const [busy, setBusy] = useState(false);

  if (!floor) return null;

  async function nextFloor() {
    setBusy(true);
    try {
      const res = await api.enterSpireFloor(instanceId, true);
      onWorldUpdated(res);
    } catch (err) {
      onToast(formatApiError(lang, err, "spireError"), "error");
    } finally {
      setBusy(false);
    }
  }

  async function abandon() {
    setBusy(true);
    try {
      const res = await api.abandonSpire(instanceId);
      onWorldUpdated(res);
    } catch (err) {
      onToast(formatApiError(lang, err, "spireError"), "error");
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="spire-banner panel-ornate" role="region" aria-label={t(lang, "endlessSpire")}>
      <div className="spire-banner-info">
        <span className="spire-banner-title inline-icon-row">
          <SpireTowerIcon size={15} />
          <strong className="tabular">{t(lang, "spireFloor")} {floor.floorNumber}</strong>
        </span>
        <span className="badge tabular">Lv.{floor.effectiveMonsterLevel}</span>
        <span className="badge tabular">HP ×{floor.hpMultiplier.toFixed(2)}</span>
        <span className="badge tabular">DMG ×{floor.damageMultiplier.toFixed(2)}</span>
        {floor.isBossMilestone && (
          <span className="badge spire-milestone-badge inline-icon-row">
            <DeathSkullIcon size={12} /> {t(lang, "milestoneBoss")}
          </span>
        )}
        <span className="tiny-label muted tabular">
          {floor.isCleared ? t(lang, "floorCleared") : `${aliveMonsters} ${t(lang, "remainingLabel")}`}
        </span>
      </div>
      <div className="spire-banner-actions">
        {floor.isCleared && (
          <button type="button" className="btn btn-primary btn-sm" disabled={busy} onClick={() => void nextFloor()}>
            <ArrowRight size={13} /> {t(lang, "nextFloor")}
          </button>
        )}
        <button type="button" className="btn btn-sm" disabled={busy} onClick={() => void abandon()}>
          <BannerFlagIcon size={13} /> {t(lang, "abandonSpire")}
        </button>
      </div>
    </div>
  );
}

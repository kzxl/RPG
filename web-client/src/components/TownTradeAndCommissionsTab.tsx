import { useCallback, useEffect, useState } from "react";
import { Coins, PackageCheck, RefreshCw, ScrollText, Store } from "lucide-react";
import { api } from "../api/client";
import type { CatalogResponse, CommissionOrderDto, InventoryAndBuildSnapshot, StatusToastDto, TownTradeBoardDto } from "../api/types";
import { getAreaDisplayName, getMaterialDisplayName } from "../game/displayNames";
import { classifyAreaPillar } from "../game/worldPillar";
import { formatApiError, formatStatusToast, formatTemplate, t, type UiLang } from "../i18n/uiText";

interface Props {
  instanceId: string;
  myUserId: string;
  build: InventoryAndBuildSnapshot;
  catalog?: CatalogResponse | null;
  lang: UiLang;
  onBuildUpdated: (build: InventoryAndBuildSnapshot, toast: string) => void;
}

const TRADEABLE_MATERIALS = [
  "MAT_ASH_ORE",
  "MAT_EMBER_HERB",
  "MAT_FROST_CRYSTAL",
  "MAT_ASH_INGOT",
  "MAT_FROST_VIAL",
  "MAT_RARE_HEARTSTONE",
  "ELX_IRONSKIN",
  "ELX_EMBER_FURY",
  "ELX_WARD_BREAKER",
  "ELX_HUNTER_DRAUGHT",
  "CAT_AFFINITY_SEAL",
  "MAT_VOIDESSENCE",
] as const;

const TOWNS = ["AR04", "AR15", "AR16"] as const;

export function TownTradeAndCommissionsTab({ instanceId, myUserId, build, catalog, lang, onBuildUpdated }: Props) {
  const pillarMeta = classifyAreaPillar(build.currentAreaId);
  const defaultTown = TOWNS.includes(build.currentAreaId as (typeof TOWNS)[number])
    ? build.currentAreaId
    : TOWNS.includes((build.lastTownAreaId ?? "") as (typeof TOWNS)[number])
      ? (build.lastTownAreaId as string)
      : "AR04";

  const [selectedTown, setSelectedTown] = useState<string>(defaultTown);
  const [board, setBoard] = useState<TownTradeBoardDto | null>(null);
  const [commissions, setCommissions] = useState<CommissionOrderDto[]>([]);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [postMat, setPostMat] = useState<string>("MAT_ASH_ORE");
  const [postQty, setPostQty] = useState<number>(5);
  const [postDust, setPostDust] = useState<number>(100);

  const loadData = useCallback(async () => {
    setError(null);
    try {
      const [b, c] = await Promise.all([
        api.getTownTradeBoard(selectedTown),
        api.listCommissions(selectedTown, "Open"),
      ]);
      setBoard(b);
      setCommissions(c);
    } catch (err) {
      setError(formatApiError(lang, err, "errLoadTradeBoard"));
    }
  }, [lang, selectedTown]);

  useEffect(() => {
    void loadData();
  }, [loadData]);

  async function runAction(fn: () => Promise<{ message: string; messageStructured?: StatusToastDto | null; build?: InventoryAndBuildSnapshot | null }>) {
    setBusy(true);
    setError(null);
    try {
      const res = await fn();
      if (res.build) onBuildUpdated(res.build, formatStatusToast(lang, res.messageStructured, res.message));
      await loadData();
    } catch (err) {
      setError(formatApiError(lang, err, "errActionFailed"));
    } finally {
      setBusy(false);
    }
  }

  const stash = build.componentStash ?? {};
  const inSelectedTown = pillarMeta.isTradeTown && build.currentAreaId.toUpperCase() === selectedTown.toUpperCase();
  const selectedTownName = getAreaDisplayName(selectedTown, catalog, lang);

  return (
    <section className="satchel-section">
      <div className="drawer-section-head">
        <div className="filter-pills">
          {TOWNS.map((tw) => (
            <button
              key={tw}
              type="button"
              className={`filter-pill ${selectedTown === tw ? "active" : ""}`}
              onClick={() => setSelectedTown(tw)}
            >
              <Store size={12} /> {getAreaDisplayName(tw, catalog, lang)}
            </button>
          ))}
        </div>
        <button type="button" className="btn btn-icon" onClick={() => void loadData()} aria-label={t(lang, "refresh")}>
          <RefreshCw size={14} />
        </button>
      </div>

      {error && <div className="error-banner" role="alert">{error}</div>}

      <div className="panel market-list-box">
        <div className="drawer-section-head">
          <div className="slot-item-name inline-icon-row">
            <Coins size={14} />
            {t(lang, "townTradeTitle")} ({selectedTownName})
          </div>
          <span className="tiny-label muted tabular">
            {inSelectedTown
              ? t(lang, "inTownReady")
              : formatTemplate(t(lang, "travelToTownToTrade"), selectedTownName)}
          </span>
        </div>

        <div className="node-list tabular">
          {(board?.quotes ?? []).map((q) => {
            const owned = stash[q.materialId] ?? 0;
            const matName = getMaterialDisplayName(q.materialId, lang);
            return (
              <div key={q.materialId} className="leaderboard-row">
                <div>
                  <div className="slot-item-name">
                    {matName === q.materialId ? q.displayName : matName}{" "}
                    <span className={`badge ${q.tag === "HighDemand" ? "badge-warn" : ""}`}>
                      {q.tag === "Surplus"
                        ? t(lang, "surplusTag")
                        : q.tag === "HighDemand"
                          ? t(lang, "highDemandTag")
                          : t(lang, "standardTag")}
                    </span>
                  </div>
                  <div className="tiny-label muted">
                    {t(lang, "haveLabel")}: {owned} · {t(lang, "buy")}: {q.buyPriceDust} · {t(lang, "sellOne").split(" ")[0]}: {q.sellPriceDust} {t(lang, "dustLabel")}
                  </div>
                </div>
                <div className="inline-icon-row">
                  <button
                    type="button"
                    className="btn btn-sm"
                    disabled={busy || !inSelectedTown}
                    onClick={() => void runAction(() => api.executeTownTrade(instanceId, selectedTown, q.materialId, 1, true))}
                  >
                    {t(lang, "buyOne")}
                  </button>
                  <button
                    type="button"
                    className="btn btn-sm btn-primary"
                    disabled={busy || !inSelectedTown || owned < 1}
                    onClick={() => void runAction(() => api.executeTownTrade(instanceId, selectedTown, q.materialId, 1, false))}
                  >
                    {t(lang, "sellOne")}
                  </button>
                </div>
              </div>
            );
          })}
        </div>
      </div>

      <div className="panel market-list-box">
        <div className="drawer-section-head">
          <div className="slot-item-name inline-icon-row">
            <ScrollText size={14} />
            {t(lang, "commissionBoardTitle")}
          </div>
          <button
            type="button"
            className="btn btn-sm"
            disabled={busy}
            onClick={() => void runAction(() => api.claimCommissionDeliveries(instanceId))}
          >
            <PackageCheck size={13} /> {t(lang, "claimDeliveries")}
          </button>
        </div>

        <div className="crucible-req-row">
          <select className="input" value={postMat} onChange={(e) => setPostMat(e.target.value)} aria-label={t(lang, "materialLabel")}>
            {TRADEABLE_MATERIALS.map((m) => (
              <option key={m} value={m}>{getMaterialDisplayName(m, lang)}</option>
            ))}
          </select>
          <input className="input" type="number" min={1} max={500} value={postQty} onChange={(e) => setPostQty(Math.max(1, Number(e.target.value) || 1))} aria-label={t(lang, "quantityLabel")} />
          <input className="input" type="number" min={10} max={100000} value={postDust} onChange={(e) => setPostDust(Math.max(10, Number(e.target.value) || 10))} aria-label={t(lang, "rewardDustLabel")} />
          <button
            type="button"
            className="btn btn-primary btn-sm"
            disabled={busy}
            onClick={() => void runAction(() => api.postCommission(instanceId, selectedTown, postMat, postQty, postDust))}
          >
            {t(lang, "postOrder")}
          </button>
        </div>

        <div className="node-list tabular">
          {commissions.length === 0 ? (
            <div className="muted empty-copy">
              {t(lang, "noOpenCommissions")}
            </div>
          ) : (
            commissions.map((c) => {
              const isMine = c.posterUserId === myUserId;
              const owned = stash[c.materialId] ?? 0;
              const orderMatName = getMaterialDisplayName(c.materialId, lang);
              return (
                <div key={c.id} className="leaderboard-row">
                  <div>
                    <div className="slot-item-name">
                      {c.quantity}x {orderMatName === c.materialId ? c.materialDisplayName : orderMatName} · {c.escrowDustAmount} {t(lang, "dustLabel")}
                    </div>
                    <div className="tiny-label muted">
                      {c.posterCharacterName} · {getAreaDisplayName(c.townAreaId, catalog, lang)} · {t(lang, "haveLabel")}: {owned}
                    </div>
                  </div>
                  <div className="inline-icon-row">
                    {isMine ? (
                      <button
                        type="button"
                        className="btn btn-sm"
                        disabled={busy}
                        onClick={() => void runAction(() => api.cancelCommission(instanceId, c.id))}
                      >
                        {t(lang, "cancel")}
                      </button>
                    ) : (
                      <button
                        type="button"
                        className="btn btn-sm btn-primary"
                        disabled={busy || owned < c.quantity}
                        onClick={() => void runAction(() => api.fulfillCommission(instanceId, c.id))}
                      >
                        {t(lang, "fulfillOrder")}
                      </button>
                    )}
                  </div>
                </div>
              );
            })
          )}
        </div>
      </div>
    </section>
  );
}

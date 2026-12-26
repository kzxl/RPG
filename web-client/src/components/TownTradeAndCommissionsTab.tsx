import { useCallback, useEffect, useState } from "react";
import { Coins, PackageCheck, RefreshCw, ScrollText, Store } from "lucide-react";
import { api, ApiError } from "../api/client";
import type { CommissionOrderDto, InventoryAndBuildSnapshot, TownTradeBoardDto } from "../api/types";
import { classifyAreaPillar } from "../game/worldPillar";
import type { UiLang } from "../i18n/uiText";

interface Props {
  instanceId: string;
  myUserId: string;
  build: InventoryAndBuildSnapshot;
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

export function TownTradeAndCommissionsTab({ instanceId, myUserId, build, lang, onBuildUpdated }: Props) {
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
      setError(err instanceof ApiError ? err.message : "Failed to load town trade board.");
    }
  }, [selectedTown]);

  useEffect(() => {
    void loadData();
  }, [loadData]);

  async function runAction(fn: () => Promise<{ message: string; build?: InventoryAndBuildSnapshot | null }>) {
    setBusy(true);
    setError(null);
    try {
      const res = await fn();
      if (res.build) onBuildUpdated(res.build, res.message);
      await loadData();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : "Action failed.");
    } finally {
      setBusy(false);
    }
  }

  const stash = build.componentStash ?? {};
  const inSelectedTown = pillarMeta.isTradeTown && build.currentAreaId.toUpperCase() === selectedTown.toUpperCase();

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
              <Store size={12} /> {tw}
            </button>
          ))}
        </div>
        <button type="button" className="btn btn-icon" onClick={() => void loadData()} aria-label="Refresh">
          <RefreshCw size={14} />
        </button>
      </div>

      {error && <div className="error-banner" role="alert">{error}</div>}

      <div className="node-card">
        <div className="drawer-section-head">
          <div className="slot-item-name inline-icon-row">
            <Coins size={14} />
            {lang === "vi" ? `Giao thương Thành thị (${selectedTown})` : `Town Trade (${selectedTown})`}
          </div>
          <span className="tiny-label muted tabular">
            {inSelectedTown
              ? (lang === "vi" ? "Đang có mặt tại thành" : "In town — ready to trade")
              : (lang === "vi" ? `Cần tới ${selectedTown} để mua/bán` : `Travel to ${selectedTown} to trade`)}
          </span>
        </div>

        <div className="node-list tabular">
          {(board?.quotes ?? []).map((q) => {
            const owned = stash[q.materialId] ?? 0;
            return (
              <div key={q.materialId} className="leaderboard-row">
                <div>
                  <div className="slot-item-name">
                    {q.displayName}{" "}
                    <span className={`badge ${q.tag === "HighDemand" ? "badge-warn" : ""}`}>
                      {q.tag === "Surplus"
                        ? (lang === "vi" ? "Dư thừa" : "Surplus")
                        : q.tag === "HighDemand"
                          ? (lang === "vi" ? "Cầu cao" : "High Demand")
                          : (lang === "vi" ? "Chuẩn" : "Standard")}
                    </span>
                  </div>
                  <div className="tiny-label muted">
                    {lang === "vi" ? "Đang giữ" : "Owned"}: {owned} · {lang === "vi" ? "Mua" : "Buy"}: {q.buyPriceDust} · {lang === "vi" ? "Bán" : "Sell"}: {q.sellPriceDust} Dust
                  </div>
                </div>
                <div className="inline-icon-row">
                  <button
                    type="button"
                    className="btn btn-sm"
                    disabled={busy || !inSelectedTown}
                    onClick={() => void runAction(() => api.executeTownTrade(instanceId, selectedTown, q.materialId, 1, true))}
                  >
                    {lang === "vi" ? "Mua 1" : "Buy 1"}
                  </button>
                  <button
                    type="button"
                    className="btn btn-sm btn-primary"
                    disabled={busy || !inSelectedTown || owned < 1}
                    onClick={() => void runAction(() => api.executeTownTrade(instanceId, selectedTown, q.materialId, 1, false))}
                  >
                    {lang === "vi" ? "Bán 1" : "Sell 1"}
                  </button>
                </div>
              </div>
            );
          })}
        </div>
      </div>

      <div className="node-card">
        <div className="drawer-section-head">
          <div className="slot-item-name inline-icon-row">
            <ScrollText size={14} />
            {lang === "vi" ? "Bảng Ủy Thác (Ký quỹ Escrow)" : "Commission Board (Escrow)"}
          </div>
          <button
            type="button"
            className="btn btn-sm"
            disabled={busy}
            onClick={() => void runAction(() => api.claimCommissionDeliveries(instanceId))}
          >
            <PackageCheck size={13} /> {lang === "vi" ? "Nhận hàng" : "Claim Deliveries"}
          </button>
        </div>

        <div className="crucible-req-row">
          <select className="input" value={postMat} onChange={(e) => setPostMat(e.target.value)} aria-label="Material">
            {TRADEABLE_MATERIALS.map((m) => (
              <option key={m} value={m}>{m}</option>
            ))}
          </select>
          <input className="input" type="number" min={1} max={500} value={postQty} onChange={(e) => setPostQty(Math.max(1, Number(e.target.value) || 1))} aria-label="Quantity" />
          <input className="input" type="number" min={10} max={100000} value={postDust} onChange={(e) => setPostDust(Math.max(10, Number(e.target.value) || 10))} aria-label="Reward Dust" />
          <button
            type="button"
            className="btn btn-primary btn-sm"
            disabled={busy}
            onClick={() => void runAction(() => api.postCommission(instanceId, selectedTown, postMat, postQty, postDust))}
          >
            {lang === "vi" ? "Đăng đơn" : "Post Order"}
          </button>
        </div>

        <div className="node-list tabular">
          {commissions.length === 0 ? (
            <div className="muted empty-copy">
              {lang === "vi" ? "Chưa có đơn ủy thác mở ở thành này." : "No open commissions in this town."}
            </div>
          ) : (
            commissions.map((c) => {
              const isMine = c.posterUserId === myUserId;
              const owned = stash[c.materialId] ?? 0;
              return (
                <div key={c.id} className="leaderboard-row">
                  <div>
                    <div className="slot-item-name">
                      {c.quantity}x {c.materialDisplayName} · {c.escrowDustAmount} Dust
                    </div>
                    <div className="tiny-label muted">
                      {c.posterCharacterName} · {c.townAreaId} · {lang === "vi" ? "Đang giữ" : "Have"}: {owned}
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
                        {lang === "vi" ? "Hủy" : "Cancel"}
                      </button>
                    ) : (
                      <button
                        type="button"
                        className="btn btn-sm btn-primary"
                        disabled={busy || owned < c.quantity}
                        onClick={() => void runAction(() => api.fulfillCommission(instanceId, c.id))}
                      >
                        {lang === "vi" ? "Giao hàng" : "Fulfill"}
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

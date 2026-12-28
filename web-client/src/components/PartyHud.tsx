import { useEffect, useState } from "react";
import { ChevronDown, ChevronRight, Crown, LogOut, Navigation, Skull, UserMinus, UserPlus } from "lucide-react";
import { api } from "../api/client";
import type { CatalogResponse, OtherPlayerDto, PartyDto, PartyInviteDto, SwitchChannelResponse } from "../api/types";
import { getAreaDisplayName } from "../game/displayNames";
import { formatApiError, t, type UiLang } from "../i18n/uiText";
import { ContextMenu, type ContextMenuState } from "./ContextMenu";

interface Props {
  instanceId: string;
  myCharacterId: string;
  currentAreaId: string;
  catalog?: CatalogResponse | null;
  party: PartyDto | null;
  pendingInvites: PartyInviteDto[];
  otherPlayers: OtherPlayerDto[];
  lang?: UiLang;
  onPartyChanged: (party: PartyDto | null) => void;
  onInviteResolved?: (inviteId: string) => void;
  onWarped: (res: SwitchChannelResponse) => void;
  onToast: (message: string) => void;
}

const ARCHETYPE_SHORT: Record<string, Record<UiLang, string>> = {
  ASHWALKER_MALE: { en: "Ashwalker", vi: "Tro Hành" },
  ASHWALKER_FEMALE: { en: "Ashwalker", vi: "Tro Hành" },
  ASHWALKER: { en: "Ashwalker", vi: "Tro Hành" },
  ARCANIST: { en: "Arcanist", vi: "Pháp Sư" },
  VANGUARD: { en: "Vanguard", vi: "Tiên Phong" },
  ASSASSIN: { en: "Assassin", vi: "Sát Thủ" },
};

export function PartyHud({
  instanceId,
  myCharacterId,
  currentAreaId,
  catalog,
  party,
  pendingInvites,
  otherPlayers,
  lang = "en",
  onPartyChanged,
  onInviteResolved,
  onWarped,
  onToast,
}: Props) {
  const [busy, setBusy] = useState(false);
  const [collapsed, setCollapsed] = useState(false);
  const [ctxMenu, setCtxMenu] = useState<ContextMenuState | null>(null);
  const [nowMs, setNowMs] = useState(() => Date.now());
  const leader = party?.leaderCharacterId === myCharacterId;

  useEffect(() => {
    if (pendingInvites.length === 0) return;
    const id = window.setInterval(() => setNowMs(Date.now()), 1000);
    return () => window.clearInterval(id);
  }, [pendingInvites.length]);

  async function act<T>(fn: () => Promise<T>, done: (value: T) => void) {
    setBusy(true);
    try {
      done(await fn());
    } catch (error) {
      onToast(formatApiError(lang, error, "errPartyActionFailed"));
    } finally {
      setBusy(false);
    }
  }

  const friendlyArchetype = (arch: string) => ARCHETYPE_SHORT[arch.toUpperCase()]?.[lang] ?? arch;
  const nearby = otherPlayers.filter(
    (p) => p.characterId !== myCharacterId && !party?.members.some((m) => m.characterId === p.characterId)
  );

  return (
    <aside className="panel party-hud">
      <header className="party-header">
        <button type="button" className="party-toggle" aria-expanded={!collapsed} onClick={() => setCollapsed((v) => !v)}>
          {collapsed ? <ChevronRight size={14} /> : <ChevronDown size={14} />}
          {party ? `${t(lang, "party")} ${party.members.length}/4` : t(lang, "solo")}
          {pendingInvites.length > 0 && <span className="hud-badge-gold badge tabular">{pendingInvites.length}</span>}
        </button>
        <div>
          {!party ? (
            <button
              type="button"
              className="btn btn-sm"
              disabled={busy}
              onClick={() => void act(() => api.createParty(instanceId), (p) => { onPartyChanged(p); onToast(t(lang, "partyCreated")); })}
            >
              {t(lang, "createParty")}
            </button>
          ) : (
            <button
              type="button"
              className="btn btn-sm"
              disabled={busy}
              onClick={() => void act(() => api.leaveParty(instanceId), (r) => { onPartyChanged(r.party); onToast(t(lang, "leftParty")); })}
            >
              {t(lang, "leave")}
            </button>
          )}
        </div>
      </header>

      {!collapsed && (party !== null || nearby.length > 0) && (
        <div className="party-body">
          {party?.members.map((m) => {
            const hpRatio = m.maxHealth > 0 ? Math.max(0, Math.min(1, m.health / m.maxHealth)) : 0;
            return (
              <div
                key={m.characterId}
                className={`party-member-row ${m.isAlive ? "" : "member-dead"}`}
                onContextMenu={(e) => {
                  e.preventDefault();
                  const entries: ContextMenuState["entries"] = [];
                  if (!leader && m.isLeader && m.areaId !== currentAreaId) {
                    entries.push({
                      kind: "action",
                      id: "warp",
                      label: t(lang, "warpToLeader"),
                      icon: <Navigation size={13} />,
                      disabled: busy,
                      onSelect: () => void act(() => api.warpToLeader(instanceId), (res) => { onWarped(res); onToast(t(lang, "warpedToLeader")); }),
                    });
                  }
                  if (leader && !m.isLeader) {
                    entries.push({
                      kind: "action",
                      id: "kick",
                      label: t(lang, "kick"),
                      icon: <UserMinus size={13} />,
                      danger: true,
                      disabled: busy,
                      onSelect: () => void act(() => api.kickPartyMember(instanceId, m.characterId), onPartyChanged),
                    });
                  }
                  if (entries.length > 0) entries.push({ kind: "separator", id: "sep" });
                  entries.push({
                    kind: "action",
                    id: "leave",
                    label: t(lang, "leave"),
                    icon: <LogOut size={13} />,
                    danger: true,
                    disabled: busy,
                    onSelect: () => void act(() => api.leaveParty(instanceId), (r) => { onPartyChanged(r.party); onToast(t(lang, "leftParty")); }),
                  });
                  setCtxMenu({ x: e.clientX, y: e.clientY, title: `${m.name} (Lv.${m.level})`, entries });
                }}
              >
                <div className="party-member-top">
                  <strong className="party-member-name">{m.name}</strong>
                  {m.isLeader && <Crown size={13} color="var(--text-gold)" aria-label={t(lang, "leaderBadge")} />}
                  {!m.isAlive && (
                    <span className="badge party-dead-badge">
                      <Skull size={10} /> {t(lang, "dead")}
                    </span>
                  )}
                  <span className="muted tabular">Lv {m.level}</span>
                  <span className="muted">{friendlyArchetype(m.archetype)}</span>
                  {leader && !m.isLeader && (
                    <button
                      type="button"
                      className="btn btn-sm"
                      disabled={busy}
                      onClick={() => void act(() => api.kickPartyMember(instanceId, m.characterId), onPartyChanged)}
                    >
                      {t(lang, "kick")}
                    </button>
                  )}
                </div>
                <div className="party-member-top">
                  <span className="badge" title={getAreaDisplayName(m.areaId, catalog, lang)}>
                    {getAreaDisplayName(m.areaId, catalog, lang)}
                  </span>
                  <span className="tabular">{Math.round(m.health)}/{Math.round(m.maxHealth)}</span>
                  <div className="party-hp-track">
                    <div className="party-hp-fill" style={{ transform: `scaleX(${hpRatio})` }} />
                  </div>
                </div>
              </div>
            );
          })}

          {party && !leader && party.members.find((m) => m.isLeader)?.areaId !== currentAreaId && (
            <button
              type="button"
              className="btn btn-sm"
              disabled={busy}
              onClick={() => void act(() => api.warpToLeader(instanceId), (res) => { onWarped(res); onToast(t(lang, "warpedToLeader")); })}
            >
              {t(lang, "warp")}
            </button>
          )}

          {nearby.length > 0 && (
            <div className="party-nearby">
              <strong>{t(lang, "nearby")}</strong>
              {nearby.map((p) => (
                <div
                  className="party-nearby-row"
                  key={p.characterId}
                  onContextMenu={(e) => {
                    e.preventDefault();
                    setCtxMenu({
                      x: e.clientX,
                      y: e.clientY,
                      title: `${p.name} (Lv.${p.level})`,
                      entries: [
                        {
                          kind: "action",
                          id: "invite",
                          label: t(lang, "invite"),
                          icon: <UserPlus size={13} />,
                          disabled: busy,
                          onSelect: () => void act(() => api.inviteParty(instanceId, p.characterId), () => onToast(`${t(lang, "inviteSent")} ${p.name}.`)),
                        },
                      ],
                    });
                  }}
                >
                  <span>
                    {p.name} <span className="muted tabular">Lv {p.level}</span>
                  </span>
                  <button
                    type="button"
                    className="btn btn-sm"
                    disabled={busy}
                    onClick={() => void act(() => api.inviteParty(instanceId, p.characterId), () => onToast(`${t(lang, "inviteSent")} ${p.name}.`))}
                  >
                    {t(lang, "invite")}
                  </button>
                </div>
              ))}
            </div>
          )}
        </div>
      )}

      {pendingInvites.map((i) => {
        const expMs = i.expiresAtUtc ? new Date(i.expiresAtUtc).getTime() : 0;
        const remainSec = expMs > 0 ? Math.max(0, Math.ceil((expMs - nowMs) / 1000)) : null;
        return (
          <div key={i.inviteId} className="party-invite-card">
            <div className="party-member-top">
              <strong>{i.fromName} {t(lang, "invitedYou")}</strong>
              {remainSec !== null && <span className="badge tabular">{remainSec}s</span>}
            </div>
            <div className="party-member-top">
              <button
                type="button"
                className="btn btn-sm btn-primary"
                disabled={busy}
                onClick={() =>
                  void act(
                    () => api.respondPartyInvite(instanceId, i.inviteId, true),
                    (r) => {
                      onInviteResolved?.(i.inviteId);
                      if ("members" in r) onPartyChanged(r);
                      onToast(t(lang, "inviteAccepted"));
                    }
                  )
                }
              >
                {t(lang, "accept")}
              </button>
              <button
                type="button"
                className="btn btn-sm"
                disabled={busy}
                onClick={() =>
                  void act(
                    () => api.respondPartyInvite(instanceId, i.inviteId, false),
                    () => {
                      onInviteResolved?.(i.inviteId);
                      onToast(t(lang, "inviteDeclined"));
                    }
                  )
                }
              >
                {t(lang, "decline")}
              </button>
            </div>
          </div>
        );
      })}

      <ContextMenu menu={ctxMenu} onClose={() => setCtxMenu(null)} />
    </aside>
  );
}

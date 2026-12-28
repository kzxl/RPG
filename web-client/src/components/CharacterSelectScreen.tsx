import { useCallback, useEffect, useMemo, useState, type FormEvent } from "react";
import { Globe, LogOut, Play, Plus, RefreshCw, Shield, Trash2 } from "lucide-react";
import { api } from "../api/client";
import type { CatalogResponse, ChannelSummaryDto, CharacterSummaryDto, EnterWorldResponse, UserProfileDto } from "../api/types";
import { getHeroPortraitUrl } from "../game/assetLoader";
import { getArchetypeLabel, getAreaDisplayName } from "../game/displayNames";
import { formatApiError, setSavedLang, t, type UiLang } from "../i18n/uiText";
import { CrestIcon, OrnateDivider } from "./GameIcons";
import { ConfirmModal } from "./hud/ConfirmModal";
import { LoadingScreen } from "./LoadingScreen";

interface Props {
  user: UserProfileDto;
  lang: UiLang;
  catalog: CatalogResponse | null;
  onLangChange: (lang: UiLang) => void;
  onEnterWorld: (session: EnterWorldResponse, isFirstGameLogin: boolean) => void;
  onOpenAdmin?: () => void;
  onLogout: () => void;
}

const APPEARANCES = ["ASHWALKER_MALE", "ASHWALKER_FEMALE", "VANGUARD", "ASSASSIN", "ARCANIST"] as const;

export function CharacterSelectScreen({
  user,
  lang,
  catalog,
  onLangChange,
  onEnterWorld,
  onOpenAdmin,
  onLogout,
}: Props) {
  const [characters, setCharacters] = useState<CharacterSummaryDto[]>([]);
  const [channels, setChannels] = useState<ChannelSummaryDto[]>([]);
  const [selectedChannelId, setSelectedChannelId] = useState("");
  const [selectedCharId, setSelectedCharId] = useState<string | null>(null);
  const [createMode, setCreateMode] = useState(false);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [busyId, setBusyId] = useState<string | null>(null);
  const [entering, setEntering] = useState(false);

  const [name, setName] = useState("");
  const [archetype, setArchetype] = useState<string>("ASHWALKER_MALE");
  const [sandbox, setSandbox] = useState(false);
  const [creating, setCreating] = useState(false);
  const [createError, setCreateError] = useState<string | null>(null);
  const [pendingDelete, setPendingDelete] = useState<CharacterSummaryDto | null>(null);

  const embers = useMemo(
    () =>
      Array.from({ length: 16 }, (_, i) => ({
        left: `${(i * 37 + 9) % 100}%`,
        delay: `${-((i * 1.7) % 10)}s`,
        duration: `${9 + ((i * 3) % 6)}s`,
        size: `${2 + (i % 3)}px`,
      })),
    []
  );

  const loadCharacters = useCallback(async (preferCharId?: string) => {
    setLoading(true);
    setError(null);
    try {
      const [list, realms] = await Promise.all([api.listCharacters(), api.listChannels()]);
      setCharacters(list);
      setChannels(realms);
      setSelectedChannelId((current) =>
        current && realms.some((c) => c.id === current && c.loadStatus !== "Full")
          ? current
          : realms.find((c) => c.loadStatus !== "Full")?.id ?? ""
      );
      setSelectedCharId((current) => {
        if (preferCharId && list.some((c) => c.id === preferCharId)) return preferCharId;
        if (current && list.some((c) => c.id === current)) return current;
        return list[0]?.id ?? null;
      });
      if (list.length === 0) {
        setCreateMode(true);
      }
    } catch (err) {
      setError(formatApiError(lang, err, "errLoadCharacters"));
    } finally {
      setLoading(false);
    }
  }, [lang]);

  useEffect(() => {
    void loadCharacters();
  }, [loadCharacters]);

  async function handleCreate(e: FormEvent) {
    e.preventDefault();
    setCreateError(null);
    setCreating(true);
    try {
      const created = await api.createCharacter(name.trim(), archetype, sandbox);
      setName("");
      setCreateMode(false);
      await loadCharacters(created?.id);
    } catch (err) {
      setCreateError(formatApiError(lang, err, "errCreateCharacter"));
    } finally {
      setCreating(false);
    }
  }

  async function handlePlay(charId: string) {
    setBusyId(charId);
    setEntering(true);
    setError(null);
    try {
      const isFirstGameLogin = !characters.some(
        (c) => c.playtimeSeconds > 0 || c.level > 1 || c.currentAreaId !== "AR01"
      );
      const entered = await api.enterWorld(charId, selectedChannelId || undefined);
      onEnterWorld(entered, isFirstGameLogin);
    } catch (err) {
      setEntering(false);
      setError(formatApiError(lang, err, "errEnterWorld"));
    } finally {
      setBusyId(null);
    }
  }

  async function confirmDelete(char: CharacterSummaryDto) {
    setPendingDelete(null);
    setBusyId(char.id);
    setError(null);
    try {
      await api.deleteCharacter(char.id);
      await loadCharacters();
    } catch (err) {
      setError(formatApiError(lang, err, "errDeleteCharacter"));
    } finally {
      setBusyId(null);
    }
  }

  const pickLang = (next: UiLang) => {
    setSavedLang(next);
    onLangChange(next);
  };

  const selectedChar = characters.find((c) => c.id === selectedCharId) ?? characters[0] ?? null;
  const showForge = !loading && (createMode || characters.length === 0);

  return (
    <div className="roster-stage">
      <img
        className="stage-bg-art"
        src="/assets/ui/UI_WORLD_ATLAS_MAP.png"
        alt=""
        aria-hidden="true"
        decoding="async"
      />
      <div className="stage-vignette" aria-hidden="true" />
      <div className="roster-stage-spotlight" aria-hidden="true" />
      <div className="stage-embers" aria-hidden="true">
        {embers.map((e, i) => (
          <span
            key={i}
            style={{
              left: e.left,
              animationDelay: e.delay,
              animationDuration: e.duration,
              width: e.size,
              height: e.size,
            }}
          />
        ))}
      </div>

      {/* Slim Forged Top Bar */}
      <header className="roster-topbar">
        <div className="roster-topbar-brand">
          <CrestIcon size={24} className="roster-topbar-crest" />
          <div>
            <h1 className="roster-topbar-title">{t(lang, "characterRoster")}</h1>
            <div className="roster-topbar-user">
              {t(lang, "signedInAs")} {user.username}
            </div>
          </div>
        </div>
        <div className="roster-topbar-actions">
          <div className="filter-pills" aria-label={t(lang, "language")}>
            <Globe size={13} color="var(--text-muted)" />
            <button
              type="button"
              className={`filter-pill ${lang === "en" ? "active" : ""}`}
              onClick={() => pickLang("en")}
            >
              EN
            </button>
            <button
              type="button"
              className={`filter-pill ${lang === "vi" ? "active" : ""}`}
              onClick={() => pickLang("vi")}
            >
              VI
            </button>
          </div>
          {onOpenAdmin && user.role === "Admin" && (
            <button type="button" className="btn btn-sm" onClick={onOpenAdmin}>
              <Shield size={14} /> {t(lang, "adminOps")}
            </button>
          )}
          <button type="button" className="btn btn-sm" onClick={() => void loadCharacters()}>
            <RefreshCw size={14} /> {t(lang, "refresh")}
          </button>
          <button type="button" className="btn btn-sm" onClick={onLogout}>
            <LogOut size={14} /> {t(lang, "signOut")}
          </button>
        </div>
      </header>

      {/* Compact Horizontal Realm Strip */}
      <nav className="realm-strip" aria-label={t(lang, "realmChannels")}>
        <span className="realm-strip-label">{t(lang, "realmChannels")}</span>
        <div className="realm-strip-list">
          {channels.map((channel) => {
            const loadClass = `load-${channel.loadStatus.toLowerCase()}`;
            return (
              <button
                type="button"
                key={channel.id}
                disabled={channel.loadStatus === "Full"}
                aria-pressed={selectedChannelId === channel.id}
                className={`realm-pill ${selectedChannelId === channel.id ? "active" : ""}`}
                onClick={() => setSelectedChannelId(channel.id)}
              >
                <span className={`realm-dot ${loadClass}`} aria-hidden="true" />
                <strong className="realm-pill-code">{channel.code}</strong>
                <span className="realm-pill-name">{channel.name}</span>
                <span className="realm-pill-pop tabular">
                  {channel.onlinePlayers}/{channel.maxPlayers}
                </span>
              </button>
            );
          })}
        </div>
      </nav>

      {/* 2-Pane Hero Stage */}
      <main className="roster-stage-grid">
        {/* Left/Center Pedestal Stage */}
        <section className="hero-pedestal-stage">
          {loading ? (
            <div className="pedestal-wrap" aria-hidden="true">
              <div className="pedestal-ring" />
              <div className="pedestal-base" />
            </div>
          ) : showForge ? (
            <>
              <div className="pedestal-wrap compact">
                <div className="pedestal-ring" aria-hidden="true" />
                <div className="pedestal-base" aria-hidden="true" />
                <img
                  className="pedestal-portrait forge"
                  src={getHeroPortraitUrl(archetype)}
                  alt={getArchetypeLabel(archetype, lang)}
                  decoding="async"
                />
              </div>

              <form className="panel-ornate hero-forge-form" onSubmit={handleCreate}>
                <h2 className="hero-forge-title">{t(lang, "createCharacter")}</h2>
                <OrnateDivider />

                <div>
                  <label className="field-label" htmlFor="char-name">{t(lang, "characterName")}</label>
                  <input
                    id="char-name"
                    className="input"
                    type="text"
                    value={name}
                    onChange={(e) => setName(e.target.value)}
                    minLength={2}
                    maxLength={24}
                    required
                    placeholder={t(lang, "charNamePlaceholder")}
                  />
                </div>

                <div>
                  <span className="field-label">{t(lang, "appearanceLabel")}</span>
                  <div className="forge-medallions" role="group" aria-label={t(lang, "appearanceLabel")}>
                    {APPEARANCES.map((id) => (
                      <button
                        key={id}
                        type="button"
                        aria-pressed={archetype === id}
                        className={`forge-medallion ${archetype === id ? "active" : ""}`}
                        onClick={() => setArchetype(id)}
                      >
                        <img
                          className="forge-medallion-img"
                          src={getHeroPortraitUrl(id)}
                          alt={getArchetypeLabel(id, lang)}
                          decoding="async"
                        />
                        <span className="forge-medallion-label">{getArchetypeLabel(id, lang)}</span>
                      </button>
                    ))}
                  </div>
                  <div className="muted tiny-label forge-hint">{t(lang, "appearanceHint")}</div>
                </div>

                <label className="inline-icon-row checkbox-row">
                  <input type="checkbox" checked={sandbox} onChange={(e) => setSandbox(e.target.checked)} />
                  <span>{t(lang, "sandboxStart")}</span>
                </label>

                {createError && <div className="error-banner" role="alert">{createError}</div>}

                <div className="forge-form-actions">
                  {characters.length > 0 && (
                    <button
                      type="button"
                      className="btn"
                      onClick={() => {
                        setCreateMode(false);
                        setCreateError(null);
                      }}
                    >
                      {t(lang, "cancel")}
                    </button>
                  )}
                  <button className="btn btn-primary forge-submit-btn" type="submit" disabled={creating}>
                    <Plus size={15} /> {t(lang, "createCharacter")}
                  </button>
                </div>
              </form>
            </>
          ) : selectedChar ? (
            <>
              <div className="pedestal-wrap">
                <div className="pedestal-ring" aria-hidden="true" />
                <div className="pedestal-base" aria-hidden="true" />
                <img
                  className="pedestal-portrait"
                  src={getHeroPortraitUrl(selectedChar.archetype)}
                  alt={getArchetypeLabel(selectedChar.archetype, lang)}
                  decoding="async"
                />
              </div>

              <div className="hero-stage-info">
                <h2 className="hero-stage-name">{selectedChar.name}</h2>
                <OrnateDivider className="hero-stage-divider" />
                <div className="hero-stage-meta tabular">
                  Lv.{selectedChar.level} {getArchetypeLabel(selectedChar.archetype, lang)} ·{" "}
                  {getAreaDisplayName(selectedChar.currentAreaId, catalog, lang)}
                </div>

                <div className="hero-stage-actions">
                  <button
                    type="button"
                    className="btn btn-primary hero-play-btn"
                    disabled={busyId === selectedChar.id}
                    onClick={() => void handlePlay(selectedChar.id)}
                  >
                    <Play size={16} />
                    {busyId === selectedChar.id ? t(lang, "entering") : t(lang, "play")}
                  </button>
                  <button
                    type="button"
                    className="btn btn-danger btn-sm"
                    disabled={busyId === selectedChar.id}
                    aria-label={`${t(lang, "deleteCharTitle")} ${selectedChar.name}`}
                    onClick={() => setPendingDelete(selectedChar)}
                  >
                    <Trash2 size={13} /> {t(lang, "deleteCharTitle")}
                  </button>
                </div>
              </div>
            </>
          ) : null}
        </section>

        {/* Right Hero Roster Rail */}
        <aside className="panel roster-rail">
          <div className="roster-rail-head">
            <h2 className="roster-rail-title">{t(lang, "yourCharacters")}</h2>
            {!loading && characters.length > 0 && (
              <span className="badge tabular">{characters.length}</span>
            )}
          </div>

          {error && (
            <div className="error-banner drawer-section-head" role="alert">
              <span>{error}</span>
              <button type="button" className="btn btn-sm" onClick={() => void loadCharacters()}>
                {t(lang, "retry")}
              </button>
            </div>
          )}

          <div className="roster-rail-list">
            {loading ? (
              <>
                <div className="skeleton-row" />
                <div className="skeleton-row" />
                <div className="skeleton-row" />
              </>
            ) : characters.length === 0 ? (
              <div className="roster-stage-empty">{t(lang, "noCharactersYet")}</div>
            ) : (
              characters.map((c) => {
                const isActive = !showForge && selectedChar?.id === c.id;
                return (
                  <div
                    key={c.id}
                    className={`roster-char-card ${isActive ? "active" : ""}`}
                    onDoubleClick={() => void handlePlay(c.id)}
                  >
                    <button
                      type="button"
                      className="roster-char-select"
                      aria-pressed={isActive}
                      onClick={() => {
                        setSelectedCharId(c.id);
                        setCreateMode(false);
                        setCreateError(null);
                      }}
                    >
                      <span className="roster-char-emblem">
                        <img
                          className="roster-char-avatar"
                          src={getHeroPortraitUrl(c.archetype)}
                          alt={getArchetypeLabel(c.archetype, lang)}
                          decoding="async"
                        />
                      </span>
                      <div className="roster-char-info">
                        <div className="roster-char-name">{c.name}</div>
                        <div className="roster-char-meta tabular">
                          Lv.{c.level} {getArchetypeLabel(c.archetype, lang)} · {getAreaDisplayName(c.currentAreaId, catalog, lang)}
                        </div>
                      </div>
                    </button>
                    <button
                      type="button"
                      className="btn btn-sm btn-icon"
                      disabled={busyId === c.id}
                      aria-label={`${t(lang, "play")} ${c.name}`}
                      onClick={() => void handlePlay(c.id)}
                    >
                      <Play size={12} />
                    </button>
                  </div>
                );
              })
            )}
          </div>

          <div className="roster-rail-footer">
            <button
              type="button"
              className="btn btn-primary roster-create-cta"
              onClick={() => {
                setCreateMode(true);
                setCreateError(null);
              }}
            >
              <Plus size={15} /> {t(lang, "createCharacter")}
            </button>
          </div>
        </aside>
      </main>

      {pendingDelete && (
        <ConfirmModal
          lang={lang}
          danger
          title={t(lang, "deleteCharTitle")}
          message={`${t(lang, "deleteCharMsg")} ${pendingDelete.name}?`}
          confirmLabel={t(lang, "deleteCharTitle")}
          onCancel={() => setPendingDelete(null)}
          onConfirm={() => void confirmDelete(pendingDelete)}
        />
      )}

      {entering && (
        <LoadingScreen
          overlay
          lang={lang}
          progress={0}
          label={t(lang, "loadingConnecting")}
          stageHint={selectedChar ? getAreaDisplayName(selectedChar.currentAreaId, catalog, lang) : undefined}
        />
      )}
    </div>
  );
}

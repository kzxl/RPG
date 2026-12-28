import { lazy, Suspense, useEffect, useState } from "react";
import { api, clearTokens, getAccessToken, setAuthExpiredHandler } from "./api/client";
import type { CatalogResponse, EnterWorldResponse, UserProfileDto } from "./api/types";
import { AuthScreen } from "./components/AuthScreen";
import { CharacterSelectScreen } from "./components/CharacterSelectScreen";
import { GameView } from "./components/GameView";
import { enterMenuAudio } from "./game/gameAudio";
import { bindAudioUnlock, playSfx } from "./game/soundEngine";
import { LoadingScreen } from "./components/LoadingScreen";
import { getSavedLang, hydrateServerLocale, subscribeServerLocale, t, type UiLang } from "./i18n/uiText";

const AdminConsoleScreen = lazy(() => import("./components/AdminConsoleScreen"));

export function App() {
  const [booting, setBooting] = useState(true);
  const [user, setUser] = useState<UserProfileDto | null>(null);
  const [catalog, setCatalog] = useState<CatalogResponse | null>(null);
  const [activeSession, setActiveSession] = useState<EnterWorldResponse | null>(null);
  const [isFirstGameLogin, setIsFirstGameLogin] = useState(false);
  const [showAdmin, setShowAdmin] = useState(() => window.location.pathname === "/admin");
  const [lang, setLang] = useState<UiLang>(() => getSavedLang());
  const [, setLocaleRevision] = useState(0);
  const [authNotice, setAuthNotice] = useState<string | null>(null);

  useEffect(() => subscribeServerLocale(() => setLocaleRevision((v) => v + 1)), []);

  useEffect(() => {
    let cancelled = false;
    void api
      .getLocale(lang)
      .then((res) => {
        if (!cancelled && res?.entries) hydrateServerLocale(lang, res.entries);
      })
      .catch(() => {});
    return () => {
      cancelled = true;
    };
  }, [lang]);

  useEffect(() => {
    setAuthExpiredHandler(() => {
      clearTokens();
      setActiveSession(null);
      setIsFirstGameLogin(false);
      setShowAdmin(false);
      setUser(null);
      setAuthNotice(t(lang, "sessionExpired"));
    });
    return () => setAuthExpiredHandler(null);
  }, [lang]);

  useEffect(() => {
    bindAudioUnlock();
    const onClick = (e: MouseEvent) => {
      const btn = (e.target as HTMLElement | null)?.closest?.("button");
      if (btn && !btn.disabled) playSfx("UI_CLICK");
    };
    document.addEventListener("click", onClick, true);
    return () => document.removeEventListener("click", onClick, true);
  }, []);

  useEffect(() => {
    if (!activeSession) enterMenuAudio();
  }, [activeSession]);

  useEffect(() => {
    let cancelled = false;
    async function boot() {
      void api
        .getLocale(getSavedLang())
        .then((res) => res?.entries && hydrateServerLocale(getSavedLang(), res.entries))
        .catch(() => {});
      try {
        const cat = await api.getCatalog();
        if (!cancelled) setCatalog(cat);
      } catch {
        // catalog optional until API reachable
      }

      if (getAccessToken()) {
        try {
          const profile = await api.me();
          if (!cancelled) setUser(profile);
        } catch {
          clearTokens();
        }
      }
      if (!cancelled) setBooting(false);
    }
    void boot();
    return () => {
      cancelled = true;
    };
  }, []);

  if (booting) {
    return <LoadingScreen lang={lang} progress={null} label={t(lang, "loadingBoot")} />;
  }

  if (!user) {
    return (
      <AuthScreen
        lang={lang}
        onLangChange={setLang}
        notice={authNotice}
        onAuthenticated={async (profile) => {
          setAuthNotice(null);
          setUser(profile);
          if (!catalog) {
            try {
              setCatalog(await api.getCatalog());
            } catch {
              // ignore
            }
          }
        }}
      />
    );
  }

  if (showAdmin) {
    if (user.role !== "Admin") {
      return (
        <div className="screen-center">
          <div className="panel-ornate auth-card">
            <div className="error-banner" role="alert">{t(lang, "adminDenied")}</div>
            <button
              type="button"
              className="btn btn-primary"
              onClick={() => {
                setShowAdmin(false);
                if (window.location.pathname === "/admin") {
                  window.history.replaceState(null, "", "/");
                }
              }}
            >
              {t(lang, "returnToRoster")}
            </button>
          </div>
        </div>
      );
    }
    return (
      <Suspense
        fallback={
          <div className="screen-center">
            <div className="muted">Loading Admin Console...</div>
          </div>
        }
      >
        <AdminConsoleScreen
          user={user}
          onBack={() => {
            setShowAdmin(false);
            if (window.location.pathname === "/admin") {
              window.history.replaceState(null, "", "/");
            }
          }}
        />
      </Suspense>
    );
  }

  if (activeSession) {
    return (
      <GameView
        initialSession={activeSession}
        userId={user.id}
        catalog={catalog}
        isFirstGameLogin={isFirstGameLogin}
        onExitToRoster={() => {
          setActiveSession(null);
          setIsFirstGameLogin(false);
        }}
      />
    );
  }

  return (
    <CharacterSelectScreen
      user={user}
      lang={lang}
      catalog={catalog}
      onLangChange={setLang}
      onEnterWorld={(session, firstLogin) => {
        setIsFirstGameLogin(firstLogin);
        setActiveSession(session);
      }}
      onOpenAdmin={() => {
        setShowAdmin(true);
        if (window.location.pathname !== "/admin") {
          window.history.replaceState(null, "", "/admin");
        }
      }}
      onLogout={async () => {
        await api.logout();
        setUser(null);
        setIsFirstGameLogin(false);
        setShowAdmin(false);
      }}
    />
  );
}

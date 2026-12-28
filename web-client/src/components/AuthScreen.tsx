import { useMemo, useState, type FormEvent } from "react";
import { Globe, LogIn, UserPlus } from "lucide-react";
import { api, setTokens } from "../api/client";
import type { UserProfileDto } from "../api/types";
import { formatApiError, setSavedLang, t, type UiLang } from "../i18n/uiText";
import { CrestIcon, OrnateDivider } from "./GameIcons";

interface Props {
  lang: UiLang;
  onLangChange: (lang: UiLang) => void;
  notice?: string | null;
  onAuthenticated: (user: UserProfileDto) => void;
}

export function AuthScreen({ lang, onLangChange, notice, onAuthenticated }: Props) {
  const [mode, setMode] = useState<"login" | "register">("login");
  const [username, setUsername] = useState("");
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [touched, setTouched] = useState<Record<string, boolean>>({});
  const usernameInvalid = username.trim().length < 3 || username.trim().length > 24;
  const passwordInvalid = password.length < (mode === "register" ? 8 : 1);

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

  async function handleSubmit(e: FormEvent) {
    e.preventDefault();
    setError(null);
    setBusy(true);
    try {
      const res =
        mode === "login"
          ? await api.login(username.trim(), password)
          : await api.register(username.trim(), email.trim(), password);
      setTokens(res.accessToken, res.refreshToken);
      onAuthenticated(res.user);
    } catch (err) {
      setError(formatApiError(lang, err, "errUnableToReachServer"));
    } finally {
      setBusy(false);
    }
  }

  const pickLang = (next: UiLang) => {
    setSavedLang(next);
    onLangChange(next);
  };

  return (
    <div className="auth-stage">
      <img
        className="stage-bg-art"
        src="/assets/ui/UI_WORLD_ATLAS_MAP.png"
        alt=""
        aria-hidden="true"
        decoding="async"
      />
      <div className="stage-vignette" aria-hidden="true" />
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

      <div className="auth-lang-corner">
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
      </div>

      <div className="auth-center">
        <header className="auth-crest-block">
          <CrestIcon size={44} className="auth-crest-icon" />
          <h1 className="auth-display-title">{t(lang, "appTitle")}</h1>
          <OrnateDivider className="auth-crest-divider" />
          <div className="auth-subtitle">{t(lang, "appSubtitle")}</div>
        </header>

        <form className="panel-ornate auth-card" onSubmit={handleSubmit}>
          {notice && <div className="error-banner" role="alert">{notice}</div>}

          <div className="tab-row" role="tablist">
            <button
              type="button"
              role="tab"
              aria-selected={mode === "login"}
              className={`tab-btn ${mode === "login" ? "active" : ""}`}
              onClick={() => {
                setMode("login");
                setError(null);
              }}
            >
              {t(lang, "signIn")}
            </button>
            <button
              type="button"
              role="tab"
              aria-selected={mode === "register"}
              className={`tab-btn ${mode === "register" ? "active" : ""}`}
              onClick={() => {
                setMode("register");
                setError(null);
              }}
            >
              {t(lang, "register")}
            </button>
          </div>

          <div>
            <label className="field-label" htmlFor="auth-user">
              {mode === "login" ? t(lang, "usernameOrEmail") : t(lang, "usernameRule")}
            </label>
            <input
              id="auth-user"
              className="input"
              type="text"
              value={username}
              onChange={(e) => setUsername(e.target.value)}
              onBlur={() => setTouched((v) => ({ ...v, username: true }))}
              required
              autoComplete="username"
            />
            {(touched.username || error) && usernameInvalid && <div className="field-hint danger-text" role="status">{t(lang, "authUsernameHint")}</div>}
          </div>

          {mode === "register" && (
            <div>
              <label className="field-label" htmlFor="auth-email">{t(lang, "emailAddress")}</label>
              <input
                id="auth-email"
                className="input"
                type="email"
                value={email}
                onChange={(e) => setEmail(e.target.value)}
                required
                autoComplete="email"
              />
            </div>
          )}

          <div>
            <label className="field-label" htmlFor="auth-pass">
              {t(lang, "password")} {mode === "register" ? t(lang, "minChars") : ""}
            </label>
            <input
              id="auth-pass"
              className="input"
              type="password"
              value={password}
              onChange={(e) => setPassword(e.target.value)}
              onBlur={() => setTouched((v) => ({ ...v, password: true }))}
              required
              minLength={mode === "register" ? 8 : 1}
              autoComplete={mode === "login" ? "current-password" : "new-password"}
            />
            {(touched.password || error) && passwordInvalid && <div className="field-hint danger-text" role="status">{t(lang, "authPasswordHint")}</div>}
          </div>

          {error && <div className="error-banner" role="alert">{error}</div>}

          <button className="btn btn-primary auth-submit-btn" type="submit" disabled={busy}>
            {mode === "login" ? <LogIn size={16} /> : <UserPlus size={16} />}
            {busy ? t(lang, "authenticating") : mode === "login" ? t(lang, "enterRealm") : t(lang, "createAccount")}
          </button>
        </form>
      </div>
    </div>
  );
}

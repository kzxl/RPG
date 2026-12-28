import { memo, useEffect, useMemo, useRef, useState } from "react";
import { getSavedLang, subscribeServerLocale, t, tServer, type UiLang } from "../i18n/uiText";

interface Props {
  /** 0..1, or null for an indeterminate bar. */
  progress: number | null;
  label: string;
  lang?: UiLang;
  /** When true the screen fades out; `onHidden` fires after the fade. */
  done?: boolean;
  onHidden?: () => void;
  overlay?: boolean;
  error?: string | null;
  onRetry?: () => void;
  onCancel?: () => void;
  stageHint?: string;
}

const KEY_ART = ["/assets/ui/UI_WORLD_ATLAS_MAP.webp", "/assets/ui/UI_WORLD_ATLAS_MAP.png"];
const TIP_SECONDS = 7;
const FADE_MS = 450;

const FALLBACK_TIPS = {
  en: [
    "Ash remembers every fire. So do the dead who walk in it.",
    "Rare drops ring out when they land. Listen for them.",
    "Waypoints let you return to any shrine you have lit.",
  ],
  vi: [
    "Tro tàn nhớ mọi ngọn lửa. Những kẻ chết bước trong tro cũng vậy.",
    "Vật phẩm hiếm vang lên khi chạm đất. Hãy lắng nghe.",
    "Điểm dịch chuyển cho phép quay lại mọi đền thờ bạn đã thắp.",
  ],
};

function loreTips(lang: UiLang): string[] {
  const tips: string[] = [];
  for (let i = 1; i <= 40; i++) {
    const key = `loc.lore.lre${String(i).padStart(3, "0")}.body`;
    const text = tServer(lang, key, "");
    if (text) tips.push(text);
  }
  return tips.length > 0 ? tips : FALLBACK_TIPS[lang];
}

export const LoadingScreen = memo(function LoadingScreen({
  progress,
  label,
  lang,
  done = false,
  onHidden,
  overlay = false,
  error = null,
  onRetry,
  onCancel,
  stageHint,
}: Props) {
  const activeLang = lang ?? getSavedLang();
  const [tips, setTips] = useState(() => loreTips(activeLang));
  const [tipIdx, setTipIdx] = useState(() => Math.floor(Math.random() * 1000));
  const [artIdx, setArtIdx] = useState(0);
  const [artLoaded, setArtLoaded] = useState(false);

  useEffect(() => {
    setTips(loreTips(activeLang));
    return subscribeServerLocale(() => setTips(loreTips(activeLang)));
  }, [activeLang]);

  useEffect(() => {
    const id = window.setInterval(() => setTipIdx((i) => i + 1), TIP_SECONDS * 1000);
    return () => window.clearInterval(id);
  }, []);

  const onHiddenRef = useRef(onHidden);
  onHiddenRef.current = onHidden;
  useEffect(() => {
    if (!done) return;
    const id = window.setTimeout(() => onHiddenRef.current?.(), FADE_MS);
    return () => window.clearTimeout(id);
  }, [done]);

  const embers = useMemo(
    () =>
      Array.from({ length: 14 }, (_, i) => ({
        left: `${(i * 41 + 7) % 100}%`,
        delay: `${-((i * 1.9) % 8)}s`,
        duration: `${8 + ((i * 3) % 5)}s`,
        size: `${2 + (i % 2)}px`,
      })),
    []
  );

  const ratio = progress === null ? null : Math.min(1, Math.max(0, progress));
  const pct = ratio === null ? null : Math.round(ratio * 100);
  const tip = tips[tipIdx % tips.length];

  return (
    <div
      className={`loading-screen ${overlay ? "overlay" : ""} ${done ? "is-done" : ""}`}
      role="status"
      aria-live="polite"
      aria-busy={!done && !error}
    >
      {artIdx < KEY_ART.length && (
        <img
          className={`loading-art ${artLoaded ? "is-loaded" : ""}`}
          src={KEY_ART[artIdx]}
          alt=""
          decoding="async"
          onLoad={() => setArtLoaded(true)}
          onError={() => setArtIdx((i) => i + 1)}
        />
      )}
      <div className="loading-vignette" />
      <div className="loading-embers" aria-hidden>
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
      <div className="loading-content">
        <div className="loading-inner">
          <h1 className="loading-title">Ashwalker Online</h1>
          <div className="loading-bar">
            <div
              className={`loading-bar-fill ${ratio === null ? "indeterminate" : ""}`}
              style={ratio === null ? undefined : { transform: `scaleX(${ratio})` }}
            />
          </div>
          {stageHint && <div className="loading-stage-hint">{stageHint}</div>}
          {error && (
            <div className="error-banner loading-error-banner" role="alert">
              <span>{error}</span>
              <div className="inline-icon-row">
                {onRetry && <button type="button" className="btn btn-sm" onClick={onRetry}>{t(activeLang, "retry")}</button>}
                {onCancel && <button type="button" className="btn btn-sm" onClick={onCancel}>{t(activeLang, "cancel")}</button>}
              </div>
            </div>
          )}
          <div className="loading-label">
            <span>{label}</span>
            {pct !== null && <span className="tabular">{pct}%</span>}
          </div>
          {tip && (
            <p key={tipIdx % tips.length} className="loading-tip">
              {tip}
            </p>
          )}
        </div>
      </div>
    </div>
  );
});

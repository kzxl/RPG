import { useCallback, useEffect, useRef, useState } from "react";
import { SkipForward } from "lucide-react";
import { setMusicOverride } from "../game/gameAudio";
import { playSfx } from "../game/soundEngine";
import type { CutsceneShot } from "../game/story/prologue";
import { useTypewriter } from "../hooks/useTypewriter";
import { t, type UiLang } from "../i18n/uiText";

interface Props {
  shots: CutsceneShot[];
  lang: UiLang;
  /** Shown as a title card after the last shot. */
  title?: string;
  subtitle?: string;
  onDone: () => void;
}

const HOLD_AFTER_TEXT_MS = 2600;
const TITLE_MS = 3200;
const FADE_MS = 700;

export function StoryCutscene({ shots, lang, title, subtitle, onDone }: Props) {
  const [idx, setIdx] = useState(0);
  const [phase, setPhase] = useState<"shots" | "title" | "out">("shots");
  const shot = shots[Math.min(idx, shots.length - 1)];
  const { visible, done, complete } = useTypewriter(shot.text[lang], 38);
  const onDoneRef = useRef(onDone);
  onDoneRef.current = onDone;

  useEffect(() => {
    setMusicOverride("boss_intro");
    return () => setMusicOverride(null);
  }, []);

  const finish = useCallback(() => setPhase("out"), []);

  const next = useCallback(() => {
    if (phase !== "shots") return;
    if (!done) {
      complete();
      return;
    }
    playSfx("UI_PAGE");
    if (idx + 1 < shots.length) setIdx(idx + 1);
    else setPhase(title ? "title" : "out");
  }, [phase, done, complete, idx, shots.length, title]);

  useEffect(() => {
    if (phase !== "shots" || !done) return;
    const id = window.setTimeout(next, HOLD_AFTER_TEXT_MS);
    return () => window.clearTimeout(id);
  }, [phase, done, next]);

  useEffect(() => {
    if (phase === "title") {
      playSfx("SFX_BOSS_PHASE");
      const id = window.setTimeout(() => setPhase("out"), TITLE_MS);
      return () => window.clearTimeout(id);
    }
    if (phase === "out") {
      const id = window.setTimeout(() => onDoneRef.current(), FADE_MS);
      return () => window.clearTimeout(id);
    }
  }, [phase]);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      e.stopPropagation();
      if (e.key === "Escape") finish();
      else if (e.key === " " || e.key === "Enter") next();
    };
    window.addEventListener("keydown", onKey, true);
    return () => window.removeEventListener("keydown", onKey, true);
  }, [finish, next]);

  return (
    <div className={`cutscene ${phase === "out" ? "is-out" : ""}`} onClick={next} role="dialog" aria-modal="true">
      {shots.map((s, i) => (
        <div
          key={i}
          className={`cutscene-shot ${i === idx && phase === "shots" ? "is-active" : ""}`}
          style={
            {
              backgroundImage: `url(${s.image})`,
              "--from-origin": `${s.from.x}% ${s.from.y}%`,
              "--to-origin": `${s.to.x}% ${s.to.y}%`,
              "--from-scale": s.from.scale,
              "--to-scale": s.to.scale,
            } as React.CSSProperties
          }
        >
          {s.tint && <div className="cutscene-tint" style={{ background: s.tint }} />}
        </div>
      ))}
      <div className="cutscene-vignette" />
      <div className="cutscene-letterbox top" />
      <div className="cutscene-letterbox bottom" />

      {phase === "shots" && (
        <p className="cutscene-text" aria-live="polite">
          {visible}
          {!done && <span className="cutscene-caret" />}
        </p>
      )}

      {phase !== "shots" && title && (
        <div className="cutscene-title">
          <h1>{title}</h1>
          {subtitle && <p>{subtitle}</p>}
        </div>
      )}

      <div className="cutscene-progress" aria-hidden>
        {shots.map((_, i) => (
          <span key={i} className={i <= idx ? "on" : ""} />
        ))}
      </div>
      <button
        type="button"
        className="btn btn-sm cutscene-skip"
        onClick={(e) => {
          e.stopPropagation();
          finish();
        }}
      >
        {t(lang, "skipCutscene")} <SkipForward size={14} aria-hidden="true" />
      </button>
    </div>
  );
}

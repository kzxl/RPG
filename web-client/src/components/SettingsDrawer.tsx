import { useEffect, useRef, useState } from "react";
import { Camera, Gamepad2, Globe, Monitor, Play, RotateCcw, Sliders, Volume2, VolumeX, X } from "lucide-react";
import {
  applyQualityPreset,
  CAMERA_ZOOM_MIN,
  CAMERA_ZOOM_MAX,
  formatKeybindLabel,
  getGameSettings,
  resetGameSettings,
  updateGameSettings,
  type AutoPickupFilter,
  type CameraSmoothing,
  type DamageNumbersMode,
  type DprScale,
  type FpsCap,
  type GameKeybindings,
  type GameSettings,
  type HealthBarsMode,
  type HudScale,
  type LootFilterMode,
  type MinimapSize,
  type PerfOverlayMode,
  type QualityPreset,
  type RendererBackend,
  type RmbSkillSlot,
  type SkillRangeRingMode,
  type VfxLevel,
} from "../game/gameSettings";
import { getSoundSettings, playSfx, setAmbienceVolume, setMusicVolume, setSoundMuted, setSoundVolume } from "../game/soundEngine";
import { useDialogA11y } from "../hooks/useDialogA11y";
import { formatTemplate, setSavedLang, t, type UiLang, type UiTextKey } from "../i18n/uiText";
import { ConfirmModal } from "./hud/ConfirmModal";

type SettingsTab = "graphics" | "camera" | "interface" | "controls" | "audio";

interface Props {
  lang: UiLang;
  onLangChange: (lang: UiLang) => void;
  onClose: () => void;
}

const KEYBIND_ROWS: Array<{ key: keyof GameKeybindings; labelKey: UiTextKey; suffix?: string }> = [
  { key: "skill1", labelKey: "keySkill", suffix: "1" },
  { key: "skill2", labelKey: "keySkill", suffix: "2" },
  { key: "skill3", labelKey: "keySkill", suffix: "3" },
  { key: "skill4", labelKey: "keySkill", suffix: "4" },
  { key: "skill5", labelKey: "keySkill", suffix: "5" },
  { key: "skill6", labelKey: "keySkill", suffix: "6" },
  { key: "skill7", labelKey: "keySkill", suffix: "7" },
  { key: "skill8", labelKey: "keySkill", suffix: "8" },
  { key: "flaskLife", labelKey: "keyLifeFlask" },
  { key: "flaskMana", labelKey: "keyManaFlask" },
  { key: "townPortal", labelKey: "keyTownPortal" },
  { key: "quickLoot", labelKey: "keyQuickLoot" },
  { key: "forceMove", labelKey: "keyForceMove" },
  { key: "toggleMap", labelKey: "keyToggleMinimap" },
  { key: "bag", labelKey: "keyBag" },
  { key: "hero", labelKey: "keyHero" },
  { key: "passives", labelKey: "keyPassives" },
  { key: "skills", labelKey: "keySkills" },
  { key: "quests", labelKey: "keyQuests" },
  { key: "map", labelKey: "keyAtlas" },
  { key: "market", labelKey: "keyMarket" },
];

export function SettingsDrawer({ lang, onLangChange, onClose }: Props) {
  const [tab, setTab] = useState<SettingsTab>("graphics");
  const [settings, setSettings] = useState<GameSettings>(() => getGameSettings());
  const [volume, setVolume] = useState(() => getSoundSettings().volume);
  const [muted, setMuted] = useState(() => getSoundSettings().muted);
  const [music, setMusic] = useState(() => getSoundSettings().music);
  const [ambience, setAmbience] = useState(() => getSoundSettings().ambience);
  const [listeningKey, setListeningKey] = useState<keyof GameKeybindings | null>(null);
  const [bindNotice, setBindNotice] = useState<string | null>(null);
  const [confirmReset, setConfirmReset] = useState(false);
  const panelRef = useRef<HTMLDivElement | null>(null);

  useDialogA11y(panelRef, onClose, !listeningKey && !confirmReset);

  const percent = Math.round(volume * 100);

  useEffect(() => {
    if (!listeningKey) return;
    const onKey = (e: KeyboardEvent) => {
      e.preventDefault();
      e.stopPropagation();
      const raw = e.key === " " ? " " : e.key.toLowerCase();
      if (raw === "escape") {
        setListeningKey(null);
        setBindNotice(null);
        return;
      }
      const conflict = (Object.entries(settings.keybindings) as Array<[keyof GameKeybindings, string]>)
        .find(([k, v]) => k !== listeningKey && v === raw);
      if (conflict) {
        setBindNotice(`${formatKeybindLabel(raw)} -> ${conflict[0]}`);
        setListeningKey(null);
        return;
      }
      setBindNotice(null);
      setSettings(updateGameSettings({ keybindings: { ...settings.keybindings, [listeningKey]: raw } }));
      setListeningKey(null);
    };
    window.addEventListener("keydown", onKey, true);
    return () => window.removeEventListener("keydown", onKey, true);
  }, [listeningKey, settings.keybindings]);

  function patch(next: Partial<GameSettings>) {
    setSettings(updateGameSettings(next));
  }

  function handleVolumeChange(value: number) {
    const next = Math.min(1, Math.max(0, value / 100));
    setVolume(next);
    setSoundVolume(next);
  }

  function handleMuteChange(next: boolean) {
    setMuted(next);
    setSoundMuted(next);
  }

  function handleLangChange(next: UiLang) {
    setSavedLang(next);
    onLangChange(next);
  }

  function doReset() {
    setConfirmReset(false);
    setBindNotice(null);
    setListeningKey(null);
    setSettings(resetGameSettings());
  }

  const presetLabel = (p: QualityPreset) =>
    p === "low" ? t(lang, "optLow") : p === "medium" ? t(lang, "optMedium") : t(lang, "optHigh");

  return (
    <div className="drawer-backdrop" onClick={onClose}>
      <div
        ref={panelRef}
        className="drawer-panel settings-drawer-panel"
        role="dialog"
        aria-modal="true"
        aria-label={t(lang, "settings")}
        onClick={(e) => e.stopPropagation()}
      >
        <div className="drawer-header">
          <h2>{t(lang, "settings")}</h2>
          <div className="inline-icon-row">
            <button type="button" className="btn btn-sm" onClick={() => setConfirmReset(true)}>
              <RotateCcw size={13} /> {t(lang, "resetDefaults")}
            </button>
            <button type="button" className="btn btn-icon" onClick={onClose} aria-label={t(lang, "close")}>
              <X size={16} />
            </button>
          </div>
        </div>

        <div className="drawer-body settings-body">
          <div className="drawer-tabs" role="tablist" aria-label={t(lang, "settings")}>
            <button type="button" role="tab" aria-selected={tab === "graphics"} className={`drawer-tab ${tab === "graphics" ? "active" : ""}`} onClick={() => setTab("graphics")}>
              <Monitor size={13} /> {t(lang, "graphics")}
            </button>
            <button type="button" role="tab" aria-selected={tab === "camera"} className={`drawer-tab ${tab === "camera" ? "active" : ""}`} onClick={() => setTab("camera")}>
              <Camera size={13} /> {t(lang, "camera")}
            </button>
            <button type="button" role="tab" aria-selected={tab === "interface"} className={`drawer-tab ${tab === "interface" ? "active" : ""}`} onClick={() => setTab("interface")}>
              <Sliders size={13} /> {t(lang, "interfaceTab")}
            </button>
            <button type="button" role="tab" aria-selected={tab === "controls"} className={`drawer-tab ${tab === "controls" ? "active" : ""}`} onClick={() => setTab("controls")}>
              <Gamepad2 size={13} /> {t(lang, "controls")}
            </button>
            <button type="button" role="tab" aria-selected={tab === "audio"} className={`drawer-tab ${tab === "audio" ? "active" : ""}`} onClick={() => setTab("audio")}>
              <Volume2 size={13} /> {t(lang, "audio")}
            </button>
          </div>

          {tab === "graphics" && (
            <div className="settings-card">
              <div className="settings-row">
                <span className="field-label no-margin">{t(lang, "qualityPreset")}</span>
                <div className="filter-pills">
                  {(["low", "medium", "high"] as QualityPreset[]).map((preset) => (
                    <button
                      key={preset}
                      type="button"
                      className={`filter-pill ${settings.qualityPreset === preset ? "active" : ""}`}
                      onClick={() => setSettings(applyQualityPreset(preset))}
                    >
                      {presetLabel(preset)}
                    </button>
                  ))}
                </div>
              </div>
              <div className="settings-grid">
                <label className="settings-card settings-cell">
                  <span className="muted tiny-label">{t(lang, "rendererBackend")}</span>
                  <select className="input" aria-label={t(lang, "rendererBackend")} value={settings.rendererBackend} onChange={(e) => patch({ rendererBackend: e.target.value as RendererBackend })}>
                    <option value="auto">{t(lang, "optRendererAuto")}</option>
                    <option value="webgl">{t(lang, "optRendererWebgl")}</option>
                    <option value="canvas2d">{t(lang, "optRendererCanvas2d")}</option>
                  </select>
                </label>
                <label className="settings-card settings-cell">
                  <span className="muted tiny-label">{t(lang, "resolutionScale")}</span>
                  <select className="input" aria-label={t(lang, "resolutionScale")} value={settings.dprScale} onChange={(e) => patch({ dprScale: e.target.value as DprScale })}>
                    <option value="0.75">0.75x</option>
                    <option value="1.0">1.0x</option>
                    <option value="auto">{t(lang, "optAuto")}</option>
                  </select>
                </label>
                <label className="settings-card settings-cell">
                  <span className="muted tiny-label">{t(lang, "fpsCap")}</span>
                  <select className="input" aria-label={t(lang, "fpsCap")} value={String(settings.fpsCap)} onChange={(e) => patch({ fpsCap: Number(e.target.value) as FpsCap })}>
                    <option value="30">30 FPS</option>
                    <option value="60">60 FPS</option>
                    <option value="90">90 FPS</option>
                    <option value="120">120 FPS</option>
                    <option value="144">144 FPS</option>
                    <option value="165">165 FPS</option>
                    <option value="240">240 FPS</option>
                    <option value="0">{t(lang, "optUncapped")}</option>
                  </select>
                </label>
                <label className="settings-card settings-cell">
                  <span className="muted tiny-label">{t(lang, "vfxDensity")}</span>
                  <select className="input" aria-label={t(lang, "vfxDensity")} value={settings.vfxLevel} onChange={(e) => patch({ vfxLevel: e.target.value as VfxLevel })}>
                    <option value="low">{t(lang, "optLow")}</option>
                    <option value="medium">{t(lang, "optMedium")}</option>
                    <option value="high">{t(lang, "optHigh")}</option>
                  </select>
                </label>
                <label className="settings-card settings-cell">
                  <span className="muted tiny-label">{t(lang, "damageNumbers")}</span>
                  <select className="input" aria-label={t(lang, "damageNumbers")} value={settings.damageNumbers} onChange={(e) => patch({ damageNumbers: e.target.value as DamageNumbersMode })}>
                    <option value="all">{t(lang, "optAll")}</option>
                    <option value="crits">{t(lang, "optCrits")}</option>
                    <option value="off">{t(lang, "optOff")}</option>
                  </select>
                </label>
              </div>
              <label className="settings-row checkbox-row">
                <span>{t(lang, "showShadows")}</span>
                <input type="checkbox" checked={settings.showShadows} onChange={(e) => patch({ showShadows: e.target.checked })} className="accent-check" />
              </label>
              <div className="settings-row">
                <span className="field-label no-margin">{t(lang, "perfOverlayMode")}</span>
                <div className="filter-pills">
                  {(["off", "compact", "graph"] as PerfOverlayMode[]).map((mode) => (
                    <button key={mode} type="button" className={`filter-pill ${settings.perfOverlayMode === mode ? "active" : ""}`} onClick={() => patch({ perfOverlayMode: mode })}>
                      {mode === "off" ? t(lang, "optOff") : mode === "compact" ? t(lang, "optPerfCompact") : t(lang, "optPerfGraph")}
                    </button>
                  ))}
                </div>
              </div>
            </div>
          )}

          {tab === "camera" && (
            <div className="settings-card">
              <div className="settings-row">
                <span className="muted small-label">{t(lang, "cameraHeight")}</span>
                <span className="tabular settings-val">{settings.cameraZoom.toFixed(2)}x</span>
              </div>
              <input type="range" min={CAMERA_ZOOM_MIN} max={CAMERA_ZOOM_MAX} step={0.05} value={settings.cameraZoom} aria-label={t(lang, "cameraHeight")} onChange={(e) => patch({ cameraZoom: Number(e.target.value) })} className="settings-range" />
              <label className="settings-row checkbox-row">
                <span>{t(lang, "lockZoom")}</span>
                <input type="checkbox" checked={settings.lockCameraZoom} onChange={(e) => patch({ lockCameraZoom: e.target.checked })} className="accent-check" />
              </label>
              <div className="settings-row">
                <span className="muted small-label">{t(lang, "isoPitch")}</span>
                <span className="tabular settings-val">{settings.isoPitch.toFixed(2)}</span>
              </div>
              <input type="range" min={0.45} max={0.62} step={0.01} value={settings.isoPitch} aria-label={t(lang, "isoPitch")} onChange={(e) => patch({ isoPitch: Number(e.target.value) })} className="settings-range" />
              <div className="settings-row">
                <span className="muted small-label">{t(lang, "lookAhead")}</span>
                <span className="tabular settings-val">{Math.round(settings.cursorLookAhead * 100)}%</span>
              </div>
              <input type="range" min={0} max={0.25} step={0.01} value={settings.cursorLookAhead} aria-label={t(lang, "lookAhead")} onChange={(e) => patch({ cursorLookAhead: Number(e.target.value) })} className="settings-range" />
              <div className="settings-row">
                <span className="muted small-label">{t(lang, "screenShake")}</span>
                <span className="tabular settings-val">{Math.round(settings.screenShake * 100)}%</span>
              </div>
              <input type="range" min={0} max={1} step={0.1} value={settings.screenShake} aria-label={t(lang, "screenShake")} onChange={(e) => patch({ screenShake: Number(e.target.value) })} className="settings-range" />
              <label className="settings-row small-label">
                <span className="muted">{t(lang, "cameraSmoothing")}</span>
                <select className="input settings-select-sm" aria-label={t(lang, "cameraSmoothing")} value={settings.cameraSmoothing} onChange={(e) => patch({ cameraSmoothing: e.target.value as CameraSmoothing })}>
                  <option value="instant">{t(lang, "optInstant")}</option>
                  <option value="balanced">{t(lang, "optBalanced")}</option>
                  <option value="cinematic">{t(lang, "optCinematic")}</option>
                </select>
              </label>
            </div>
          )}

          {tab === "interface" && (
            <div className="settings-card">
              <div className="settings-grid">
                <label className="settings-card settings-cell">
                  <span className="muted tiny-label">{t(lang, "hudScale")}</span>
                  <select className="input" aria-label={t(lang, "hudScale")} value={String(settings.hudScale)} onChange={(e) => patch({ hudScale: Number(e.target.value) as HudScale })}>
                    <option value="0.85">85%</option>
                    <option value="1">100%</option>
                    <option value="1.15">115%</option>
                  </select>
                </label>
                <label className="settings-card settings-cell">
                  <span className="muted tiny-label">{t(lang, "lootFilter")}</span>
                  <select className="input" aria-label={t(lang, "lootFilter")} value={settings.lootFilter} onChange={(e) => patch({ lootFilter: e.target.value as LootFilterMode })}>
                    <option value="starter">{t(lang, "optStarter")}</option>
                    <option value="standard">{t(lang, "optStandard")}</option>
                    <option value="strict">{t(lang, "optStrict")}</option>
                    <option value="unique">{t(lang, "optUniqueOnly")}</option>
                  </select>
                </label>
                <label className="settings-card settings-cell">
                  <span className="muted tiny-label">{t(lang, "healthBars")}</span>
                  <select className="input" aria-label={t(lang, "healthBars")} value={settings.healthBars} onChange={(e) => patch({ healthBars: e.target.value as HealthBarsMode })}>
                    <option value="always">{t(lang, "optAlways")}</option>
                    <option value="damaged">{t(lang, "optDamaged")}</option>
                    <option value="boss">{t(lang, "optBossOnly")}</option>
                  </select>
                </label>
                <label className="settings-card settings-cell">
                  <span className="muted tiny-label">{t(lang, "minimapSize")}</span>
                  <select className="input" aria-label={t(lang, "minimapSize")} value={settings.minimapSize} onChange={(e) => patch({ minimapSize: e.target.value as MinimapSize })}>
                    <option value="compact">{t(lang, "optCompact")}</option>
                    <option value="medium">{t(lang, "optMedium")}</option>
                    <option value="large">{t(lang, "optLarge")}</option>
                  </select>
                </label>
              </div>
              <div className="settings-row">
                <span className="muted small-label">{t(lang, "minimapOpacity")}</span>
                <span className="tabular settings-val">{Math.round(settings.minimapOpacity * 100)}%</span>
              </div>
              <input type="range" min={0.4} max={1} step={0.05} value={settings.minimapOpacity} aria-label={t(lang, "minimapOpacity")} onChange={(e) => patch({ minimapOpacity: Number(e.target.value) })} className="settings-range" />
              <div className="settings-row">
                <span className="inline-icon-row small-label">
                  <Globe size={14} /> {t(lang, "language")}
                </span>
                <div className="filter-pills">
                  <button type="button" className={`filter-pill ${lang === "en" ? "active" : ""}`} onClick={() => handleLangChange("en")}>EN</button>
                  <button type="button" className={`filter-pill ${lang === "vi" ? "active" : ""}`} onClick={() => handleLangChange("vi")}>VI</button>
                </div>
              </div>
            </div>
          )}

          {tab === "controls" && (
            <div className="settings-card">
              <label className="settings-row checkbox-row">
                <span>{t(lang, "holdLmbMove")}</span>
                <input type="checkbox" checked={settings.holdLmbMove} onChange={(e) => patch({ holdLmbMove: e.target.checked })} className="accent-check" />
              </label>
              <div className="settings-grid">
                <label className="settings-card settings-cell">
                  <span className="muted tiny-label">{t(lang, "skillRangeRing")}</span>
                  <select className="input" aria-label={t(lang, "skillRangeRing")} value={settings.showSkillRangeRing} onChange={(e) => patch({ showSkillRangeRing: e.target.value as SkillRangeRingMode })}>
                    <option value="hover">{t(lang, "optHover")}</option>
                    <option value="always">{t(lang, "optAlways")}</option>
                    <option value="off">{t(lang, "optOff")}</option>
                  </select>
                </label>
                <label className="settings-card settings-cell">
                  <span className="muted tiny-label">{t(lang, "autoPickup")}</span>
                  <select className="input" aria-label={t(lang, "autoPickup")} value={settings.autoPickupFilter} onChange={(e) => patch({ autoPickupFilter: e.target.value as AutoPickupFilter })}>
                    <option value="off">{t(lang, "optOff")}</option>
                    <option value="currency">{t(lang, "optCurrencyPickup")}</option>
                    <option value="rare">{t(lang, "optRarePickup")}</option>
                    <option value="all">{t(lang, "optAll")}</option>
                  </select>
                </label>
                <label className="settings-card settings-cell">
                  <span className="muted tiny-label">{t(lang, "rmbSkill")}</span>
                  <select className="input" aria-label={t(lang, "rmbSkill")} value={String(settings.rmbSkillSlot)} onChange={(e) => patch({ rmbSkillSlot: Number(e.target.value) as RmbSkillSlot })}>
                    {[1, 2, 3, 4, 5, 6, 7, 8].map((slotNum) => (
                      <option key={slotNum} value={String(slotNum)}>{formatTemplate(t(lang, "skillSlotLabel"), String(slotNum))}</option>
                    ))}
                  </select>
                </label>
              </div>
              <div className="field-label no-margin">{t(lang, "keybindings")}</div>
              {bindNotice && <div className="error-banner" role="alert">{bindNotice}</div>}
              <div className="settings-grid">
                {KEYBIND_ROWS.map((row) => {
                  const isListening = listeningKey === row.key;
                  const label = row.suffix ? `${t(lang, row.labelKey)} ${row.suffix}` : t(lang, row.labelKey);
                  return (
                    <div key={row.key} className="settings-row keybind-row">
                      <span className="tiny-label">{label}</span>
                      <button
                        type="button"
                        className={`keybind-btn ${isListening ? "listening" : ""}`}
                        aria-label={formatTemplate(t(lang, "bindKeyAria"), label)}
                        onClick={() => {
                          setBindNotice(null);
                          setListeningKey(isListening ? null : row.key);
                        }}
                      >
                        {isListening ? t(lang, "pressKeyHint") : formatKeybindLabel(settings.keybindings[row.key])}
                      </button>
                    </div>
                  );
                })}
              </div>
            </div>
          )}

          {tab === "audio" && (
            <div className="settings-card">
              <div className="settings-row">
                <span className="inline-icon-row small-label">
                  {muted ? <VolumeX size={14} /> : <Volume2 size={14} />}
                  <strong>{t(lang, "soundVolume")}</strong>
                </span>
                <span className="tabular settings-val">{percent}%</span>
              </div>
              <input type="range" min={0} max={100} step={1} value={percent} disabled={muted} aria-label={t(lang, "soundVolume")} onChange={(e) => handleVolumeChange(Number(e.target.value))} className="settings-range" />
              {([
                ["musicVolume", music, (v: number) => { setMusic(v); setMusicVolume(v); }],
                ["ambienceVolume", ambience, (v: number) => { setAmbience(v); setAmbienceVolume(v); }],
              ] as const).map(([labelKey, value, onChange]) => (
                <div key={labelKey}>
                  <div className="settings-row">
                    <strong className="small-label">{t(lang, labelKey)}</strong>
                    <span className="tabular settings-val">{Math.round(value * 100)}%</span>
                  </div>
                  <input type="range" min={0} max={100} step={1} value={Math.round(value * 100)} disabled={muted} aria-label={t(lang, labelKey)} onChange={(e) => onChange(Number(e.target.value) / 100)} className="settings-range" />
                </div>
              ))}
              <div className="settings-row">
                <label className="inline-icon-row checkbox-row">
                  <input type="checkbox" checked={muted} onChange={(e) => handleMuteChange(e.target.checked)} className="accent-check" />
                  <span>{t(lang, "muteSfx")}</span>
                </label>
                <button type="button" className="btn btn-sm" onClick={() => playSfx("SFX_LEVEL_UP")}>
                  <Play size={13} /> {t(lang, "testSound")}
                </button>
              </div>
            </div>
          )}
        </div>
      </div>

      {confirmReset && (
        <ConfirmModal
          lang={lang}
          danger
          title={t(lang, "resetConfirmTitle")}
          message={t(lang, "resetConfirmMsg")}
          confirmLabel={t(lang, "resetDefaults")}
          onCancel={() => setConfirmReset(false)}
          onConfirm={doReset}
        />
      )}
    </div>
  );
}

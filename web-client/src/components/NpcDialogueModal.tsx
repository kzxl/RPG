import { useEffect, useRef, useState } from "react";
import { ArrowRight, CheckCircle2, Circle, Clock, Flame, MessageSquare, Sparkles, X } from "lucide-react";
import { api } from "../api/client";
import type { InventoryAndBuildSnapshot, NpcDto, StatusToastDto } from "../api/types";
import { getImageUrlForAsset } from "../game/assetLoader";
import { getCurrencyDisplayName } from "../game/currencyDisplay";
import {
  getNpcDisplayName,
  getNpcFaction,
  getNpcLineText,
  getNpcTitle,
  getQuestStatusLabel,
  getScreenLabel,
} from "../game/displayNames";
import { playSfx } from "../game/soundEngine";
import { useDialogA11y } from "../hooks/useDialogA11y";
import { useTypewriter } from "../hooks/useTypewriter";
import { formatApiError, formatStatusToast, getSavedLang, t, tServer, type UiLang } from "../i18n/uiText";
import { OrnateDivider } from "./GameIcons";

interface Props {
  npc: NpcDto;
  instanceId?: string;
  build?: InventoryAndBuildSnapshot;
  lang?: UiLang;
  onBuildUpdated?: (build: InventoryAndBuildSnapshot, toast: string) => void;
  onClose: () => void;
  onQuickAction?: (screen: string) => void;
  onWellspringRest?: () => void;
}

const WELLSPRING_STEWARD_IDS = new Set(["NPC_ODVAR", "NPC_ORIN", "NPC_SOREN"]);

export function NpcDialogueModal({
  npc,
  instanceId,
  build,
  lang,
  onBuildUpdated,
  onClose,
  onQuickAction,
  onWellspringRest,
}: Props) {
  const activeLang = lang ?? getSavedLang();
  const [lineIndex, setLineIndex] = useState(0);
  const [lines, setLines] = useState(() => npc.lines.filter((l) => !l.unlockCondition));
  const [busy, setBusy] = useState(false);
  const [questError, setQuestError] = useState<string | null>(null);
  const [imgHidden, setImgHidden] = useState(false);
  const dialogRef = useRef<HTMLDivElement | null>(null);
  const current = lines[lineIndex] ?? lines[0];
  const hasNext = lines.length > 1;
  const npcDisplayName = getNpcDisplayName(npc, activeLang);
  const npcDisplayTitle = getNpcTitle(npc, activeLang);
  const npcDisplayFaction = getNpcFaction(npc, activeLang);
  const currentLineText = current ? getNpcLineText(npc.id, current, activeLang) : "";
  const typed = useTypewriter(currentLineText, 55);
  const nextLine = () => {
    playSfx("UI_PAGE");
    setLineIndex((i) => (i + 1) % lines.length);
  };

  useDialogA11y(dialogRef, onClose);

  useEffect(() => {
    setLineIndex(0);
    setImgHidden(false);
    setLines(npc.lines.filter((l) => !l.unlockCondition));
    if (!instanceId) return;
    let cancelled = false;
    void api
      .talkToNpc(instanceId, npc.id)
      .then((res) => {
        if (cancelled) return;
        if (Array.isArray(res.lines)) setLines(res.lines);
        if (res.build && onBuildUpdated) {
          onBuildUpdated(res.build, formatStatusToast(activeLang, res.messageStructured, res.message));
        }
      })
      .catch(() => {});
    return () => {
      cancelled = true;
    };
    // Trigger once per opened NPC dialogue
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [instanceId, npc.id]);

  const npcQuests = (build?.quests ?? []).filter(
    (q) =>
      (q.status === "Available" && q.giverNpcId === npc.id) ||
      ((q.status === "Active" || q.status === "InProgress") && (q.giverNpcId === npc.id || q.turnInNpcId === npc.id)) ||
      (q.status === "ReadyToTurnIn" && q.turnInNpcId === npc.id)
  );

  async function runQuest(
    fn: () => Promise<{ message: string; messageStructured?: StatusToastDto | null; build: InventoryAndBuildSnapshot }>
  ) {
    setBusy(true);
    setQuestError(null);
    try {
      const res = await fn();
      onBuildUpdated?.(res.build, formatStatusToast(activeLang, res.messageStructured, res.message));
    } catch (err) {
      setQuestError(formatApiError(activeLang, err, "errQuestActionFailed"));
    } finally {
      setBusy(false);
    }
  }

  const portraitSrc = npc.spriteId.startsWith("PROP_")
    ? getImageUrlForAsset("prop", npc.spriteId)
    : getImageUrlForAsset("npc", npc.spriteId);

  return (
    <div className="modal-backdrop npc-dialogue-backdrop" onClick={onClose}>
      <div
        ref={dialogRef}
        className="panel-ornate modal-card npc-modal-card"
        onClick={(e) => e.stopPropagation()}
        role="dialog"
        aria-modal="true"
        aria-label={npcDisplayName}
      >
        <div className="npc-plate-layout">
          <div className="npc-portrait-frame" aria-hidden={imgHidden ? "true" : undefined}>
            {!imgHidden ? (
              <img
                src={portraitSrc}
                onError={() => setImgHidden(true)}
                alt={npcDisplayName}
                className="npc-modal-portrait"
              />
            ) : (
              <span className="npc-portrait-fallback" aria-hidden="true">
                {npcDisplayName.trim().charAt(0).toUpperCase()}
              </span>
            )}
          </div>

          <div className="npc-plate-main">
            <div className="drawer-section-head npc-plate-header">
              <div className="min-w-0">
                <h2 className="npc-modal-title">{npcDisplayName}</h2>
                <div className="npc-modal-subtitle">
                  {npcDisplayTitle} · {npcDisplayFaction}
                </div>
              </div>
              <button type="button" className="btn btn-icon" onClick={onClose} aria-label={t(activeLang, "close")}>
                <X size={16} />
              </button>
            </div>

            <OrnateDivider />

            {current ? (
              <div
                className={`npc-dialogue-box ${typed.done ? "" : "is-typing"}`}
                onClick={() => (typed.done ? hasNext && nextLine() : typed.complete())}
              >
                <div className="muted tabular tiny-label inline-icon-row">
                  <MessageSquare size={11} />
                  <span>{lineIndex + 1}/{lines.length}</span>
                </div>
                <p className="npc-dialogue-text">
                  {typed.visible}
                  {!typed.done && <span className="cutscene-caret" />}
                </p>
              </div>
            ) : (
              <div className="muted small-label">{t(activeLang, "noDialogue")}</div>
            )}

            {questError && <div className="error-banner" role="alert">{questError}</div>}

            {npcQuests.length > 0 && instanceId && (
              <div className="node-list">
                {npcQuests.map((q) => {
                  const isReady = q.status === "ReadyToTurnIn";
                  const isActive = q.status === "Active" || q.status === "InProgress";
                  const questTitle = q.titleKey ? tServer(activeLang, q.titleKey, q.title) : q.title;
                  const questSummary = q.summaryKey ? tServer(activeLang, q.summaryKey, q.summary) : q.summary;
                  return (
                    <div key={q.id} className="npc-quest-row">
                      <div className="min-w-0 flex-1 npc-quest-body">
                        <div className="npc-quest-title">
                          {isReady ? <CheckCircle2 size={12} /> : isActive ? <Clock size={12} /> : <Sparkles size={12} />}
                          <span>{questTitle}</span>
                        </div>
                        {questSummary && !isActive && (
                          <p className="npc-quest-summary tiny-label muted">{questSummary}</p>
                        )}
                        {q.objectives && q.objectives.length > 0 && (isActive || isReady) && (
                          <ul className="npc-quest-objectives">
                            {q.objectives.map((obj) => (
                              <li key={obj.id} className={`npc-quest-obj ${obj.completed ? "is-done" : ""}`}>
                                {obj.completed ? (
                                  <CheckCircle2 size={11} aria-hidden="true" />
                                ) : (
                                  <Circle size={11} aria-hidden="true" />
                                )}
                                <span className="npc-quest-obj-label">
                                  {obj.descriptionKey ? tServer(activeLang, obj.descriptionKey, obj.description) : obj.description}
                                </span>
                                <span className="tabular muted">
                                  {obj.currentCount}/{obj.requiredCount}
                                </span>
                              </li>
                            ))}
                          </ul>
                        )}
                        <div className="muted tabular tiny-label">
                          {getQuestStatusLabel(q.status, activeLang)} - +{q.rewardXp} XP
                          {q.rewardFlameDust > 0 ? ` - ${q.rewardFlameDust} ${getCurrencyDisplayName("CUR_FLAME_DUST", activeLang)}` : ""}
                        </div>
                      </div>
                      {isReady ? (
                        <button
                          type="button"
                          className="btn btn-primary btn-sm"
                          disabled={busy}
                          onClick={() => void runQuest(() => api.turnInQuest(instanceId, q.id, npc.id))}
                        >
                          {t(activeLang, "completeQuest")}
                        </button>
                      ) : isActive ? (
                        <span className="badge">{t(activeLang, "inProgress")}</span>
                      ) : (
                        <button
                          type="button"
                          className="btn btn-primary btn-sm"
                          disabled={busy}
                          onClick={() => void runQuest(() => api.acceptQuest(instanceId, q.id))}
                        >
                          {t(activeLang, "accept")}
                        </button>
                      )}
                    </div>
                  );
                })}
              </div>
            )}

            <div className="drawer-section-head npc-plate-footer">
              {hasNext ? (
                <button type="button" className="btn btn-sm" onClick={nextLine}>
                  {t(activeLang, "nextLine")}
                </button>
              ) : (
                <span />
              )}
              <div className="inline-icon-row">
                {onWellspringRest && WELLSPRING_STEWARD_IDS.has(npc.id) && (
                  <button
                    type="button"
                    className="btn btn-sm"
                    onClick={() => {
                      onWellspringRest();
                      onClose();
                    }}
                  >
                    <Flame size={13} aria-hidden="true" />
                    {t(activeLang, "wellspringRest")}
                  </button>
                )}
                {npc.quickActionScreen && onQuickAction && (
                  <button
                    type="button"
                    className="btn btn-primary btn-sm"
                    onClick={() => {
                      onQuickAction(npc.quickActionScreen!);
                      onClose();
                    }}
                  >
                    {t(activeLang, "openScreen")} {getScreenLabel(npc.quickActionScreen, activeLang)}
                    <ArrowRight size={14} />
                  </button>
                )}
                <button type="button" className="btn btn-sm" onClick={onClose}>
                  {t(activeLang, "close")}
                </button>
              </div>
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}

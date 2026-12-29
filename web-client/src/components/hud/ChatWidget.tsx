import { useEffect, useRef, useState } from "react";
import { ChatScrollIcon, SendArrowIcon } from "../GameIcons";
import type { ChannelChatMessageDto } from "../../api/types";
import { formatApiError, t, type UiLang } from "../../i18n/uiText";

export type ChatScope = "Channel" | "Area" | "Party";

interface Props {
  lang: UiLang;
  areaId: string;
  hasParty: boolean;
  messages: ChannelChatMessageDto[];
  open: boolean;
  unreadCount: number;
  onToggle: () => void;
  onClose: () => void;
  onSend: (message: string, scope: ChatScope) => Promise<void>;
  onToast: (message: string, tone?: "info" | "warn" | "error") => void;
}

export function ChatWidget({
  lang,
  areaId,
  hasParty,
  messages,
  open,
  unreadCount,
  onToggle,
  onClose,
  onSend,
  onToast,
}: Props) {
  const [scope, setScope] = useState<ChatScope>("Channel");
  const [text, setText] = useState("");
  const [sending, setSending] = useState(false);
  const inputRef = useRef<HTMLInputElement | null>(null);
  const listRef = useRef<HTMLDivElement | null>(null);

  useEffect(() => {
    if (!open) return;
    inputRef.current?.focus();
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.isComposing || e.keyCode === 229) return;
      if (e.key === "Escape") onClose();
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [open, onClose]);

  const filtered = messages.filter((m) => {
    if (scope === "Channel") return m.scope === "Channel";
    if (scope === "Area") return m.scope === "Area" && m.areaId === areaId;
    return m.scope === "Party";
  });

  useEffect(() => {
    if (!open || !listRef.current) return;
    listRef.current.scrollTop = listRef.current.scrollHeight;
  }, [open, filtered.length]);

  return (
    <section className="chat-widget">
      <button type="button" className="btn btn-sm chat-toggle-btn" onClick={onToggle}>
        <ChatScrollIcon size={14} /> {open ? t(lang, "hideChat") : t(lang, "chat")}
        {!open && unreadCount > 0 && <span className="chat-unread-badge tabular">{unreadCount}</span>}
      </button>
      {open && (
        <div className="panel chat-panel">
          <div className="drawer-tabs">
            <button
              type="button"
              className={`btn btn-sm ${scope === "Channel" ? "btn-primary" : ""}`}
              onClick={() => setScope("Channel")}
            >
              {t(lang, "channel")}
            </button>
            <button
              type="button"
              className={`btn btn-sm ${scope === "Area" ? "btn-primary" : ""}`}
              onClick={() => setScope("Area")}
            >
              {t(lang, "area")}
            </button>
            <button
              type="button"
              className={`btn btn-sm ${scope === "Party" ? "btn-primary" : ""}`}
              disabled={!hasParty}
              title={!hasParty ? t(lang, "solo") : t(lang, "party")}
              onClick={() => setScope("Party")}
            >
              {t(lang, "party")}
            </button>
          </div>
          <div className="chat-messages" ref={listRef}>
            {filtered.length === 0 ? (
              <p className="muted chat-empty">{t(lang, "noMessagesYet")}</p>
            ) : (
              filtered.map((m) => {
                const scopeShort =
                  m.scope === "Area"
                    ? t(lang, "chatScopeAreaShort")
                    : m.scope === "Party"
                      ? t(lang, "chatScopePartyShort")
                      : t(lang, "chatScopeChannelShort");
                return (
                <p className="chat-message" key={m.id}>
                  <span className={`chat-scope-tag scope-${m.scope.toLowerCase()}`}>{scopeShort}</span>{" "}
                  <strong>{m.senderName}</strong>{" "}
                  <time className="tabular">
                    {new Date(m.sentAtUtc).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" })}
                  </time>
                  : {m.message}
                </p>
                );
              })
            )}
          </div>
          <form
            className="chat-compose"
            onSubmit={async (e) => {
              e.preventDefault();
              const msg = text.trim();
              if (!msg || sending) return;
              if (scope === "Party" && !hasParty) return;
              setSending(true);
              try {
                await onSend(msg, scope);
                setText("");
              } catch (err) {
                onToast(formatApiError(lang, err, "errChatFailed"), "warn");
              } finally {
                setSending(false);
              }
            }}
          >
            <input
              ref={inputRef}
              className="input"
              value={text}
              onChange={(e) => setText(e.target.value)}
              aria-label={t(lang, "chat")}
              onKeyDown={(e) => {
                if (e.nativeEvent.isComposing || e.keyCode === 229) return;
                if (e.key === "Escape") {
                  onClose();
                  return;
                }
                e.stopPropagation();
              }}
            />
            <button className="btn btn-primary" type="submit" disabled={sending} aria-label={t(lang, "send")}>
              <SendArrowIcon size={14} />
            </button>
          </form>
        </div>
      )}
    </section>
  );
}

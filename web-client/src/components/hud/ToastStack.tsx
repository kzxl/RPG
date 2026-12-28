import { X } from "lucide-react";
import type { StatusToastDto } from "../../api/types";
import { formatStatusToast, t, type UiLang } from "../../i18n/uiText";

export type ToastTone = "info" | "success" | "warn" | "payout" | "error";

export interface ToastItem {
  id: number;
  message: string;
  structured?: StatusToastDto | null;
  tone: ToastTone;
}

interface Props {
  toasts: ToastItem[];
  lang?: UiLang;
  onDismiss: (id: number) => void;
}

export function ToastStack({ toasts, lang = "en", onDismiss }: Props) {
  if (toasts.length === 0) return null;

  const priority: Record<ToastTone, number> = { error: 5, payout: 4, warn: 3, success: 2, info: 1 };
  const visibleToasts = [...toasts].sort((a, b) => priority[b.tone] - priority[a.tone] || b.id - a.id).slice(0, 3);

  return (
    <div className="toast-stack" role="status" aria-live="polite">
      {visibleToasts.map((item) => (
        <div key={item.id} className={`hud-toast-item tone-${item.tone}`}>
          <span className="hud-toast-text">
            {formatStatusToast(lang, item.structured, item.message)}
          </span>
          <button
            type="button"
            className="hud-toast-close"
            aria-label={t(lang, "dismissNotification")}
            onClick={() => onDismiss(item.id)}
          >
            <X size={12} />
          </button>
        </div>
      ))}
    </div>
  );
}

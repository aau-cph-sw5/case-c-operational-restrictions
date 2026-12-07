import type { Notification } from "./NotificationCard";

interface NotificationDetailsProps {
  notification: Notification;
  onClose: () => void;
  onSign?: (notification: Notification) => void;
}

export function NotificationDetails({
  notification,
  onClose,
  onSign,
}: NotificationDetailsProps) {
  return (
    <div
      role="dialog"
      aria-modal="true"
      aria-labelledby="notification-details-title"
      className="fixed inset-0 z-[1000] flex items-center justify-center bg-slate-950/60 p-4"
      onClick={onClose}
    >
      <section
        className="relative max-h-[85dvh] w-full max-w-[520px] overflow-y-auto rounded-2xl bg-white p-6 text-foreground"
        onClick={(event) => event.stopPropagation()}
      >
        <button
          type="button"
          onClick={onClose}
          aria-label="Luk besked"
          title="Luk besked"
          className="absolute right-3 top-3 z-10 flex size-10 cursor-pointer items-center justify-center rounded-full border border-[#CCCCCC] bg-[#EEEEEE] text-[28px] font-bold text-[#111111]"
        >
          ×
        </button>

        <p className="text-xs font-semibold text-[#64748B]">
          {notification.category}
        </p>

        <h2
          id="notification-details-title"
          className="mb-5 mt-5 break-words pr-11 text-2xl font-bold leading-snug text-[#172033]"
        >
          {notification.title}
        </h2>

        <p className="my-2.5 leading-relaxed break-words">
          {notification.message.replace(/\s*\.\.\.$/, ".")}
        </p>

        <p className="my-2.5 leading-relaxed">
          <strong>Tidspunkt:</strong> {notification.time}
        </p>

        <p className="my-2.5 leading-relaxed">
          <strong>Status:</strong> {notification.status}
        </p>

        {notification.required && (
          <p className="my-2.5 leading-relaxed">
            Der kræves en handling på denne notifikation.
          </p>
        )}

        {notification.required &&
          notification.operationalRestrictionId &&
          onSign && (
            <button
              type="button"
              onClick={() => onSign(notification)}
              className="mt-2.5 cursor-pointer rounded-full bg-[#2563EB] px-3.5 py-2 text-[15px] font-semibold text-white"
            >
              {notification.action ?? "Underskriv nu"}
            </button>
          )}
      </section>
    </div>
  );
}

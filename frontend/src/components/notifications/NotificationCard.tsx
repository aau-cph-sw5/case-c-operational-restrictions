import { cn } from "@/lib/utils";
import { NotificationStatus } from "../NotificationStatus";

export interface Notification {
  id: string;
  operationalRestrictionId: string | null;
  category: string;
  title: string;
  message: string;
  time: string;
  status: "pending" | "sent" | "failed";
  unread: boolean;
  required: boolean;
  action?: string;
}

interface NotificationCardProps {
  notification: Notification;
  onOpen: (notification: Notification) => void;
}

export function NotificationCard({
  notification,
  onOpen,
}: NotificationCardProps) {
  const isSystemInfo = notification.category.toLowerCase().includes("system");

  const iconType = notification.required
    ? "required"
    : isSystemInfo
      ? "system"
      : "info";

  return (
    <article
      className={cn(
        "rounded-xl border bg-white p-3 text-foreground",
        notification.unread
          ? "border-[#93C5FD] bg-[#EFF6FF]"
          : "border-border/60",
      )}
    >
      <div className="grid grid-cols-[28px_minmax(0,1fr)_auto_10px] items-center gap-1.5">
        <span
          className={cn(
            "flex size-[27px] shrink-0 items-center justify-center rounded-full border text-[17px] font-bold",
            iconType === "required" &&
              "border-[#F59E0B] bg-[#FEF3C7] text-[#B45309]",
            iconType === "system" &&
              "border-[#22C55E] bg-[#DCFCE7] text-[#15803D]",
            iconType === "info" &&
              "border-[#9CA3AF] bg-[#E5E7EB] text-[#6B7280]",
          )}
          aria-label={
            notification.required
              ? "Kræver underskrift"
              : isSystemInfo
                ? "Systeminformation"
                : "Information"
          }
          role="img"
        >
          !
        </span>

        <span
          className={cn(
            "min-w-0 truncate text-xs font-semibold",
            notification.required ? "text-[#B45309]" : "text-[#64748B]",
          )}
        >
          {notification.category}
        </span>

        <time className="whitespace-nowrap text-xs text-[#2563EB]">
          {notification.time}
        </time>

        {notification.unread && (
          <span
            className="size-2.5 shrink-0 rounded-full bg-[#2563EB]"
            aria-label="Ulæst"
            title="Ulæst"
          />
        )}
      </div>

      <h2 className="mb-1.5 mt-2.5 break-words text-lg font-bold leading-snug">
        {notification.title}
      </h2>

      <p className="break-words text-[15px] leading-relaxed text-[#374151]">
        {notification.message}
      </p>

      <button
        type="button"
        className={cn(
          "mt-2.5 inline-block cursor-pointer bg-transparent px-0 py-1.5 text-left text-[15px] font-semibold text-[#2563EB]",
          notification.action === "Underskriv nu" &&
            "rounded-full bg-[#2563EB] px-3.5 py-2 text-white",
        )}
        onClick={() => onOpen(notification)}
      >
        {notification.action ?? "Se besked"}
      </button>

      <div hidden>
        <NotificationStatus status={notification.status} />
      </div>
    </article>
  );
}

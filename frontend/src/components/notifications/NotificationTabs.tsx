import { cn } from "@/lib/utils";

export type NotificationTab = "all" | "unread" | "required";

interface NotificationTabsProps {
  activeTab: NotificationTab;
  counts: {
    all: number;
    unread: number;
    required: number;
  };
  onTabChange: (tab: NotificationTab) => void;
}

const tabs: { id: NotificationTab; label: string }[] = [
  { id: "all", label: "Alle" },
  { id: "unread", label: "Ulæste" },
  { id: "required", label: "Påkrævet" },
];

export function NotificationTabs({
  activeTab,
  counts,
  onTabChange,
}: NotificationTabsProps) {
  return (
    <nav className="flex flex-wrap gap-2" aria-label="Filtrer notifikationer">
      {tabs.map((tab) => {
        const isActive = activeTab === tab.id;

        return (
          <button
            key={tab.id}
            type="button"
            aria-pressed={isActive}
            onClick={() => onTabChange(tab.id)}
            className={cn(
              "cursor-pointer rounded-full border px-3 py-2 text-base transition-colors focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[#93C5FD]",
              isActive
                ? "border-[#2563EB] bg-[#2563EB] text-white"
                : "border-[#D1D5DB] bg-white text-[#374151] hover:bg-black/5",
            )}
          >
            {tab.label} ({counts[tab.id]})
          </button>
        );
      })}
    </nav>
  );
}

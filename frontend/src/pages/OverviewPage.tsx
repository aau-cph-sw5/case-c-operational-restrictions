import { useMemo, useState } from "react";
import { useNavigate } from "react-router-dom";
import { Search } from "lucide-react";
import { Input } from "@/components/ui/input";
import { cn } from "@/lib/utils";
import { ORNotificationCard } from "@/components/OverviewNotificationCard";
import { isRestrictionApiError } from "@/types/restrictionApiError";
import { AppHeader } from "../components/AppHeader";
import { useRegister } from "../context/RegisterProvider";

export function OverviewPage() {
  const navigate = useNavigate();
  const register = useRegister();

  const restrictions = register.data?.restrictions ?? [];
  const signatureStatuses = register.data?.signatureStatuses ?? {};

  const loading = register.loading && !register.data;

  const loadError = register.error
    ? isRestrictionApiError(register.error) && register.error.status === 401
      ? "Du er ikke logget ind."
      : "Driftsrestriktionerne kunne ikke hentes."
    : null;

  const [activeTab, setActiveTab] = useState<
    "kladde" | "alle" | "aktiv" | "arkiv"
  >("alle");
  const [searchQuery, setSearchQuery] = useState("");

  const kladdeCount = restrictions.filter(
    (item) => item.category === "kladde",
  ).length;

  const aktivCount = restrictions.filter(
    (item) => item.category === "aktiv",
  ).length;

  const arkivCount = restrictions.filter(
    (item) => item.category === "arkiv",
  ).length;

  const alleCount = restrictions.length - kladdeCount;

  const filteredItems = useMemo(() => {
    return restrictions.filter((item) => {
      const matchesTab =
        (activeTab === "alle" && item.category !== "kladde") ||
        item.category === activeTab;

      const matchesSearch =
        item.title.toLowerCase().includes(searchQuery.toLowerCase()) ||
        item.referenceId.toLowerCase().includes(searchQuery.toLowerCase());

      return matchesTab && matchesSearch;
    });
  }, [restrictions, activeTab, searchQuery]);

  const sortedItems = useMemo(() => {
    return [...filteredItems].sort((a, b) => {
      if (a.category === "arkiv" && b.category !== "arkiv") return 1;
      if (b.category === "arkiv" && a.category !== "arkiv") return -1;

      return new Date(b.date).getTime() - new Date(a.date).getTime();
    });
  }, [filteredItems]);

  return (
    <div className="flex h-full w-full justify-center bg-[#F8FAFC] antialiased text-foreground overscroll-none">
      <div className="flex h-full w-full max-w-md flex-col overflow-hidden border-x border-border/40 bg-white shadow-xl">
        {/* Filters */}
        <section className="flex shrink-0 flex-col gap-2.5 border-b border-border/60 px-4 py-3">
          {/* Subheader Filter Tabs*/}
          <div className="grid grid-cols-4 gap-1 p-1 bg-white/60 backdrop-blur-sm rounded-full border border-border/40">
            <button
              onClick={() => setActiveTab("kladde")}
              className={cn(
                "cursor-pointer truncate rounded-full px-1 py-2 text-center text-xs font-semibold transition-all md:text-sm",
                activeTab === "kladde"
                  ? "bg-[#2563EB] text-white shadow-sm"
                  : "text-foreground hover:bg-black/5",
              )}
            >
              Kladde ({kladdeCount})
            </button>

            <button
              onClick={() => setActiveTab("alle")}
              className={cn(
                "cursor-pointer truncate rounded-full px-1 py-2 text-center text-xs font-semibold transition-all md:text-sm",
                activeTab === "alle"
                  ? "bg-[#2563EB] text-white shadow-sm"
                  : "text-foreground hover:bg-black/5",
              )}
            >
              Alle ({alleCount})
            </button>

            <button
              onClick={() => setActiveTab("aktiv")}
              className={cn(
                "cursor-pointer truncate rounded-full px-1 py-2 text-center text-xs font-semibold transition-all md:text-sm",
                activeTab === "aktiv"
                  ? "bg-[#2563EB] text-white shadow-sm"
                  : "text-foreground hover:bg-black/5",
              )}
            >
              Aktiv ({aktivCount})
            </button>

            <button
              onClick={() => setActiveTab("arkiv")}
              className={cn(
                "cursor-pointer truncate rounded-full px-1 py-2 text-center text-xs font-semibold transition-all md:text-sm",
                activeTab === "arkiv"
                  ? "bg-[#2563EB] text-white shadow-sm"
                  : "text-foreground hover:bg-black/5",
              )}
            >
              Arkiv ({arkivCount})
            </button>
          </div>

          <div className="relative w-full">
            <Search className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-muted-foreground" />
            <Input
              type="text"
              value={searchQuery}
              onChange={(e) => setSearchQuery(e.target.value)}
              placeholder="Tryk her for at søge"
              className="h-11 rounded-full border-border/80 bg-white pl-9 text-base shadow-xs focus-visible:ring-2 focus-visible:ring-primary"
            />
          </div>

          <div className="text-left text-xs text-muted-foreground">
            Sidst synkroniseret:{" "}
            {register.lastSyncedAt
              ? new Date(register.lastSyncedAt).toLocaleString("da-DK")
              : "Ikke synkroniseret endnu"}
          </div>
        </section>

        <main className="min-h-0 flex-1 space-y-3 overflow-y-auto bg-white p-3.5 pb-6">
          {register.source === "cache" && (
            <div
              role="status"
              className="rounded-lg border border-amber-300 bg-amber-50 p-3 text-sm text-amber-900"
            >
              Du er offline. Viser gemte data fra sidste synkronisering. Data
              kan være forældede.
            </div>
          )}

          {loading ? (
            <p
              role="status"
              className="py-16 text-center text-muted-foreground"
            >
              Henter driftsrestriktioner...
            </p>
          ) : loadError && !register.data ? (
            <p role="alert" className="py-16 text-center text-destructive">
              {loadError}
            </p>
          ) : sortedItems.length > 0 ? (
            sortedItems.map((item) => (
              <ORNotificationCard
                key={item.id}
                statusKey={item.statusKey}
                title={item.title}
                date={item.date}
                signatureStatuses={signatureStatuses[item.id]}
                onSeMere={() => navigate(`/restrictions/${item.id}`)}
              />
            ))
          ) : (
            <div className="py-16 text-center text-muted-foreground">
              <p className="text-base font-medium">
                Ingen driftsrestriktioner fundet
              </p>
              <p className="mt-1 text-sm">Prøv at søge efter noget andet.</p>
            </div>
          )}
        </main>
      </div>
    </div>
  );
}

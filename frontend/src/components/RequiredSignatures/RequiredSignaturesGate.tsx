import { useCallback, useEffect, useRef, useState } from "react";
import { ChevronRight } from "lucide-react";
import { BackButton } from "@/components/common/BackButton";
import { ErrorAlert } from "@/components/common/ErrorAlert";
import { RestrictionDetails } from "@/components/RestrictionDetail/RestrictionDetails";
import { Button } from "@/components/ui/button";
import { Textarea } from "@/components/ui/textarea";
import {
  getMyPendingRequiredSignatures,
  openRequiredRestriction,
  overrideRequiredSignatures,
  signRequiredSignature,
} from "@/services/requiredSignatureApi";
import { subscribeToRestrictionEvents } from "@/services/restrictionEventsApi";
import type { RestrictionDto } from "@/types/restrictionDto";
import type { RequiredSignatureDto } from "@/types/requiredSignature";

export function RequiredSignaturesGate({
  children,
}: {
  children: React.ReactNode;
}) {
  const [requiredSignatures, setRequiredSignatures] = useState<
    RequiredSignatureDto[]
  >([]);
  const [selected, setSelected] = useState<RequiredSignatureDto | null>(null);
  const [restriction, setRestriction] = useState<RestrictionDto | null>(null);
  const [loading, setLoading] = useState(true);
  const [opening, setOpening] = useState(false);
  const [signing, setSigning] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [overrideMode, setOverrideMode] = useState(false);
  const [overrideReason, setOverrideReason] = useState("");
  const [overrideSubmitting, setOverrideSubmitting] = useState(false);
  const [overrideError, setOverrideError] = useState<string | null>(null);
  const [bypassedRestrictionIds, setBypassedRestrictionIds] = useState<
    Set<string>
  >(() => new Set());
  const fetchControllerRef = useRef<AbortController | null>(null);
  const requestIdRef = useRef(0);

  const reload = useCallback(async (options?: { background?: boolean }) => {
    const background = options?.background ?? false;
    fetchControllerRef.current?.abort();
    const controller = new AbortController();
    fetchControllerRef.current = controller;
    const requestId = ++requestIdRef.current;

    if (!background) {
      setLoading(true);
      setError(null);
    }

    try {
      const pending = await getMyPendingRequiredSignatures(controller.signal);
      if (controller.signal.aborted || requestId !== requestIdRef.current) {
        return;
      }
      setRequiredSignatures(pending);
      setError(null);
    } catch {
      if (controller.signal.aborted || requestId !== requestIdRef.current) {
        return;
      }
      if (!background) {
        setError("Dine påkrævede underskrifter kunne ikke hentes. Prøv igen.");
      }
    } finally {
      if (
        !controller.signal.aborted &&
        requestId === requestIdRef.current &&
        !background
      ) {
        setLoading(false);
      }
    }
  }, []);

  useEffect(() => {
    void reload({ background: false });

    const unsubscribe = subscribeToRestrictionEvents(
      (event) => {
        if (event.eventType === "updated") {
          void reload({ background: true });
        }
      },
      {
        onReconnect: () => {
          void reload({ background: true });
        },
      },
    );

    return () => {
      unsubscribe();
      fetchControllerRef.current?.abort();
    };
  }, [reload]);

  const visibleRequiredSignatures = requiredSignatures.filter(
    (item) => !bypassedRestrictionIds.has(item.restrictionId),
  );

  const blocked =
    loading || error !== null || visibleRequiredSignatures.length > 0;

  async function handleOpen(item: RequiredSignatureDto) {
    setSelected(item);
    setRestriction(null);
    setError(null);
    setOpening(true);
    try {
      setRestriction(await openRequiredRestriction(item.requiresSignatureId));
    } catch {
      setError("Restriktionen kunne ikke åbnes. Prøv igen.");
    } finally {
      setOpening(false);
    }
  }

  async function handleSign() {
    if (!selected || !restriction) return;
    setSigning(true);
    setError(null);
    try {
      await signRequiredSignature(selected.requiresSignatureId);
      setSelected(null);
      setRestriction(null);
      await reload();
    } catch {
      setError("Underskrivningen mislykkedes. Prøv igen.");
    } finally {
      setSigning(false);
    }
  }

  async function handleOverride() {
    const reason = overrideReason.trim();
    if (!reason) return;

    setOverrideSubmitting(true);
    setOverrideError(null);
    try {
      await overrideRequiredSignatures(reason);
      setBypassedRestrictionIds((prev) => {
        const next = new Set(prev);
        for (const item of requiredSignatures) {
          next.add(item.restrictionId);
        }
        return next;
      });
      setOverrideMode(false);
      setOverrideReason("");
    } catch {
      setOverrideError("Nødforløbet kunne ikke registreres. Prøv igen.");
    } finally {
      setOverrideSubmitting(false);
    }
  }

  function closeRestriction() {
    setSelected(null);
    setRestriction(null);
    setError(null);
  }

  return (
    <>
      <div
        aria-hidden={blocked}
        inert={blocked}
        className="flex min-h-0 flex-1 flex-col"
      >
        {children}
      </div>

      {blocked && (
        <div
          className="fixed inset-0 z-[100] flex items-center justify-center bg-slate-950/70 p-3"
          onKeyDown={(event) => {
            if (event.key === "Escape") event.preventDefault();
          }}
        >
          <section
            role="dialog"
            aria-modal="true"
            aria-labelledby="shift-gate-title"
            aria-describedby="shift-gate-description"
            className="flex max-h-[95svh] w-full max-w-xl flex-col overflow-hidden rounded-xl bg-white shadow-2xl"
          >
            {selected ? (
              <>
                <header className="space-y-2 border-b p-4">
                  <BackButton
                    label="Tilbage til listen"
                    onClick={closeRestriction}
                    disabled={opening || signing}
                    className="px-0"
                  />
                  <h1 id="shift-gate-title" className="text-xl font-bold">
                    {selected.title}
                  </h1>
                  <p
                    id="shift-gate-description"
                    className="text-sm text-muted-foreground"
                  >
                    Læs hele restriktionen, før du underskriver.
                  </p>
                </header>
                <div className="min-h-0 flex-1 overflow-y-auto p-4">
                  {opening && <p role="status">Åbner restriktion...</p>}
                  {error && <ErrorAlert>{error}</ErrorAlert>}
                  {restriction && (
                    <RestrictionDetails restriction={restriction} />
                  )}
                </div>
                <footer className="border-t p-4">
                  <Button
                    className="h-12 w-full"
                    onClick={handleSign}
                    disabled={!restriction || opening || signing}
                  >
                    {signing
                      ? "Underskriver..."
                      : "Jeg har læst restriktionen – underskriv"}
                  </Button>
                </footer>
              </>
            ) : overrideMode ? (
              <>
                <header className="space-y-2 border-b p-4">
                  <h1 id="shift-gate-title" className="text-xl font-bold">
                    Nødadgang til kontrolrummet
                  </h1>
                  <p id="shift-gate-description">
                    Brug kun nødadgang, hvis du straks skal overtage bordet.
                    Årsagen og de resterende restriktioner bliver registreret.
                  </p>
                </header>
                <div className="space-y-3 overflow-y-auto p-4">
                  <label htmlFor="override-reason" className="font-semibold">
                    Årsag til nødadgang
                  </label>
                  <Textarea
                    id="override-reason"
                    value={overrideReason}
                    onChange={(event) => setOverrideReason(event.target.value)}
                    disabled={overrideSubmitting}
                    required
                  />
                  {overrideError && <ErrorAlert>{overrideError}</ErrorAlert>}
                </div>
                <footer className="flex gap-2 border-t p-4">
                  <Button
                    variant="outline"
                    onClick={() => setOverrideMode(false)}
                    disabled={overrideSubmitting}
                  >
                    Annuller
                  </Button>
                  <Button
                    className="flex-1"
                    onClick={handleOverride}
                    disabled={!overrideReason.trim() || overrideSubmitting}
                  >
                    {overrideSubmitting
                      ? "Registrerer..."
                      : "Registrer og fortsæt"}
                  </Button>
                </footer>
              </>
            ) : (
              <>
                <header className="space-y-2 border-b p-4">
                  <h1 id="shift-gate-title" className="text-xl font-bold">
                    Læs og underskriv restriktioner
                  </h1>
                  <p id="shift-gate-description">
                    Alle restriktioner i kraft skal læses og underskrives, før
                    du kan fortsætte til arbejdsfladen.
                  </p>
                  {!loading && !error && (
                    <p className="font-bold text-orange-700">
                      {visibleRequiredSignatures.length} tilbage
                    </p>
                  )}
                </header>
                <div className="min-h-0 flex-1 space-y-3 overflow-y-auto p-4">
                  {loading && <p role="status">Henter restriktioner...</p>}
                  {error && <ErrorAlert>{error}</ErrorAlert>}
                  {!loading && !error && (
                    <ul
                      aria-label="Restriktioner, der kræver underskrift"
                      className="space-y-2"
                    >
                      {visibleRequiredSignatures.map((item) => (
                        <li key={item.requiresSignatureId}>
                          <button
                            type="button"
                            onClick={() => void handleOpen(item)}
                            className="flex min-h-12 w-full items-center gap-3 rounded-lg border border-blue-600 bg-blue-50 p-4 text-left"
                          >
                            <span className="min-w-0 flex-1">
                              <span className="block font-bold">
                                {item.title}
                              </span>
                              {item.reference && (
                                <span className="block text-sm text-muted-foreground">
                                  {item.reference}
                                </span>
                              )}
                              <span className="block pt-1 text-sm font-semibold text-blue-700">
                                Åbn for at læse og underskrive
                              </span>
                            </span>
                            <ChevronRight aria-hidden />
                          </button>
                        </li>
                      ))}
                    </ul>
                  )}
                </div>
                <footer className="space-y-2 border-t p-4">
                  {error && (
                    <Button
                      variant="outline"
                      onClick={() => void reload()}
                      disabled={loading}
                      className="w-full"
                    >
                      Prøv igen
                    </Button>
                  )}
                  {!loading && (
                    <Button
                      variant="outline"
                      onClick={() => setOverrideMode(true)}
                      className="w-full"
                    >
                      Nødadgang – fortsæt uden underskrift
                    </Button>
                  )}
                </footer>
              </>
            )}
          </section>
        </div>
      )}
    </>
  );
}

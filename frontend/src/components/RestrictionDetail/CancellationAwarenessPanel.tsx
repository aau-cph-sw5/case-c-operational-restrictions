import { RestrictionActionButton } from "@/components/RestrictionActionButton.tsx";
import { restrictionTexts as t } from "@/lib/restrictionTexts.ts";
import { formatUtc } from "@/lib/dateFormat.ts";
import type { CancellationAwarenessStatusDto } from "@/types/restrictionDto.ts";
import type { UserDto } from "@/types/userDto.ts";
import { useState, type FormEvent } from "react";

type AwarenessAction = "confirm" | "override" | null;

interface CancellationAwarenessPanelProps {
  statuses: CancellationAwarenessStatusDto[];
  currentUser: UserDto | null;
  cancellationInProgress: boolean;
  loading: boolean;
  action: AwarenessAction;
  error: string | null;
  success: string | null;
  onConfirm: () => void;
  onOverride: (signerId: string, reason: string) => void;
}

function statusLabel(status: CancellationAwarenessStatusDto["status"]): string {
  switch (status) {
    case "Confirmed":
      return t.cancellationAwarenessConfirmed;
    case "Unobtainable":
      return t.cancellationAwarenessUnobtainable;
    case "NotTracked":
      return t.cancellationAwarenessNotTracked;
    default:
      return t.cancellationAwarenessPending;
  }
}

export function CancellationAwarenessPanel({
  statuses,
  currentUser,
  cancellationInProgress,
  loading,
  action,
  error,
  success,
  onConfirm,
  onOverride,
}: CancellationAwarenessPanelProps) {
  const [reason, setReason] = useState("");
  const [reasonError, setReasonError] = useState<string | null>(null);
  const isDutyOperationsManager =
    currentUser?.roles?.includes("DutyOperationsManager") ?? false;

  function submitOverride(event: FormEvent<HTMLFormElement>, signerId: string) {
    event.preventDefault();
    const trimmedReason = reason.trim();
    if (!trimmedReason) {
      setReasonError(t.cancellationAwarenessReasonRequired);
      return;
    }

    setReasonError(null);
    onOverride(signerId, trimmedReason);
  }

  return (
    <section
      aria-labelledby="cancellation-awareness-heading"
      className="space-y-3 rounded-lg border border-[#2563EB] bg-white p-4"
      data-testid="cancellation-awareness-panel"
    >
      <h2
        id="cancellation-awareness-heading"
        className="font-['Instrument_Sans',sans-serif] text-base font-bold text-[#6B6B6B]"
      >
        {t.cancellationAwarenessHeading}
      </h2>

      {loading ? (
        <p role="status">{t.cancellationAwarenessLoading}</p>
      ) : statuses.length === 0 ? (
        <p role="alert">{t.cancellationAwarenessLoadFailed}</p>
      ) : (
        <ul className="space-y-3">
          {statuses.map((status) => {
            const isPending = status.status === "Pending";
            const canConfirm =
              cancellationInProgress &&
              isPending &&
              currentUser?.id === status.signerId;
            const canOverride =
              cancellationInProgress && isPending && isDutyOperationsManager;

            return (
              <li
                key={status.signerId}
                className="space-y-2 rounded-md border border-[#D1D5DB] p-3"
                data-testid="cancellation-awareness-status"
              >
                <p className="font-semibold">
                  {t.cancellationAwarenessSigner}: {status.signerName}
                </p>
                <p>
                  {statusLabel(status.status)}
                  {status.recordedByName
                    ? ` — ${t.cancellationAwarenessRecordedBy}: ${status.recordedByName}`
                    : ""}
                </p>
                {status.reason && (
                  <p>
                    {t.cancellationAwarenessReason}: {status.reason}
                  </p>
                )}
                {status.recordedAt && (
                  <p>
                    {t.cancellationAwarenessRecordedAt}:{" "}
                    {formatUtc(status.recordedAt)}
                  </p>
                )}

                {/* MET-C-020: cancellation reminder schedule. */}
                {currentUser?.roles?.includes("ControlroomSupervisor") &&
                  status.reminderIntervalMinutes != null && (
                    <div
                      className="space-y-1 rounded-md bg-gray-50 p-3 text-sm"
                      data-testid="cancellation-reminder-schedule"
                    >
                      <p className="font-semibold">Påmindelsesplan</p>

                      <p>
                        Påmindelsesinterval: {status.reminderIntervalMinutes}{" "}
                        minutter
                      </p>

                      <p>
                        Seneste påmindelse:{" "}
                        {status.lastReminderAt
                          ? formatUtc(status.lastReminderAt)
                          : "Ingen påmindelse endnu"}
                      </p>

                      <p>
                        Næste påmindelse:{" "}
                        {status.nextReminderAt
                          ? formatUtc(status.nextReminderAt)
                          : "Ingen planlagt påmindelse"}
                      </p>
                    </div>
                  )}

                {canConfirm && (
                  <RestrictionActionButton
                    loading={action === "confirm"}
                    disabled={action !== null}
                    loadingLabel={t.cancellationAwarenessConfirming}
                    onClick={onConfirm}
                  >
                    {t.cancellationAwarenessConfirm}
                  </RestrictionActionButton>
                )}
                {canOverride && (
                  <form
                    className="space-y-2"
                    noValidate
                    onSubmit={(event) => submitOverride(event, status.signerId)}
                  >
                    <label className="block space-y-1">
                      <span>{t.cancellationAwarenessOverrideReason}</span>
                      <textarea
                        className="min-h-24 w-full rounded-md border border-[#6B6B6B] p-2"
                        value={reason}
                        onChange={(event) => {
                          setReason(event.target.value);
                          if (event.target.value.trim()) setReasonError(null);
                        }}
                        required
                        disabled={action !== null}
                        aria-invalid={Boolean(reasonError)}
                      />
                    </label>
                    {reasonError && <p role="alert">{reasonError}</p>}
                    <RestrictionActionButton
                      type="submit"
                      loading={action === "override"}
                      disabled={action !== null}
                      loadingLabel={t.cancellationAwarenessOverriding}
                    >
                      {t.cancellationAwarenessOverride}
                    </RestrictionActionButton>
                  </form>
                )}
              </li>
            );
          })}
        </ul>
      )}

      {error && <p role="alert">{error}</p>}
      {success && <p role="status">{success}</p>}
    </section>
  );
}

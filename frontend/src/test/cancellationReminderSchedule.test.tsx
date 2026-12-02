import { render, screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { CancellationAwarenessPanel } from "@/components/RestrictionDetail/CancellationAwarenessPanel";
import { formatUtc } from "@/lib/dateFormat";
import type { UserDto } from "@/types/userDto";
import type { CancellationAwarenessStatusDto } from "@/types/restrictionDto";

const status: CancellationAwarenessStatusDto = {
  signerId: "signer-1",
  signerName: "Test Signer",
  status: "Pending",
  reason: null,
  recordedByUserId: null,
  recordedByName: null,
  recordedAt: null,
  lastReminderAt: "2026-12-02T10:00:00Z",
  nextReminderAt: "2026-12-02T11:00:00Z",
  reminderIntervalMinutes: 60,
};

function renderPanel(
  roles: UserDto["roles"],
  awarenessStatus = status,
) {
  render(
    <CancellationAwarenessPanel
      statuses={[awarenessStatus]}
      currentUser={{
        id: "test-user",
        roles,
      } as UserDto}
      cancellationInProgress={true}
      loading={false}
      action={null}
      error={null}
      success={null}
      onConfirm={vi.fn()}
      onOverride={vi.fn()}
    />,
  );
}

describe("MET-C-020 cancellation reminder schedule", () => {
  it("shows the reminder schedule to the supervisor", () => {
    renderPanel(["ControlroomSupervisor"]);

    expect(
      screen.getByTestId("cancellation-reminder-schedule"),
    ).toBeInTheDocument();

    expect(
      screen.getByText("Påmindelsesinterval: 60 minutter"),
    ).toBeInTheDocument();

    expect(
      screen.getByText(
        `Seneste påmindelse: ${formatUtc(status.lastReminderAt!)}`,
      ),
    ).toBeInTheDocument();

    expect(
      screen.getByText(
        `Næste påmindelse: ${formatUtc(status.nextReminderAt!)}`,
      ),
    ).toBeInTheDocument();
  });

  it("does not show the schedule to a non-supervisor", () => {
    renderPanel([]);

    expect(
      screen.queryByTestId("cancellation-reminder-schedule"),
    ).not.toBeInTheDocument();
  });

  it("shows when no further reminder is scheduled", () => {
    renderPanel(["ControlroomSupervisor"], {
      ...status,
      status: "Confirmed",
      nextReminderAt: null,
    });

    expect(
      screen.getByText(
        "Næste påmindelse: Ingen planlagt påmindelse",
      ),
    ).toBeInTheDocument();
  });

  it("handles a signer who has not received a reminder yet", () => {
    renderPanel(["ControlroomSupervisor"], {
      ...status,
      lastReminderAt: null,
    });

    expect(
      screen.getByText(
        "Seneste påmindelse: Ingen påmindelse endnu",
      ),
    ).toBeInTheDocument();
  });
});

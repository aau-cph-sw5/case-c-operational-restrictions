import { fireEvent, render, screen } from "@testing-library/react";
import type { ComponentProps } from "react";
import { describe, expect, it, vi } from "vitest";
import { CancellationAwarenessPanel } from "../components/RestrictionDetail/CancellationAwarenessPanel";
import type { CancellationAwarenessStatusDto } from "../types/restrictionDto";

const pending: CancellationAwarenessStatusDto = {
  signerId: "supervisor-1",
  signerName: "Rita Supervisor",
  status: "Pending",
  reason: null,
  recordedByUserId: null,
  recordedByName: null,
  recordedAt: null,
};

function renderPanel(
  overrides: Partial<ComponentProps<typeof CancellationAwarenessPanel>> = {},
) {
  const onConfirm = vi.fn();
  const onOverride = vi.fn();
  const props: ComponentProps<typeof CancellationAwarenessPanel> = {
    statuses: [pending],
    currentUser: {
      id: "supervisor-1",
      name: "Rita Supervisor",
      email: "rita@example.test",
      roles: ["ControlroomSupervisor"],
    },
    cancellationInProgress: true,
    loading: false,
    action: null,
    error: null,
    success: null,
    onConfirm,
    onOverride,
    ...overrides,
  };

  render(<CancellationAwarenessPanel {...props} />);
  return { onConfirm, onOverride };
}

describe("CancellationAwarenessPanel", () => {
  it("lets the implementation signer confirm while cancellation is in progress", () => {
    const { onConfirm } = renderPanel();

    expect(screen.getByText("Afventer bekræftelse")).toBeInTheDocument();
    fireEvent.click(
      screen.getByRole("button", {
        name: "Bekræft kendskab til annulleringen",
      }),
    );

    expect(onConfirm).toHaveBeenCalledOnce();
  });

  it("requires a non-blank reason before a manager can submit an override", () => {
    const { onOverride } = renderPanel({
      currentUser: {
        id: "manager-1",
        name: "Dina Manager",
        email: "dina@example.test",
        roles: ["DutyOperationsManager"],
      },
    });

    fireEvent.click(
      screen.getByRole("button", {
        name: "Markér bekræftelse som uopnåelig",
      }),
    );

    expect(screen.getByRole("alert")).toHaveTextContent(
      "Skriv en begrundelse.",
    );
    expect(onOverride).not.toHaveBeenCalled();

    fireEvent.change(
      screen.getByLabelText(
        "Begrundelse for, at bekræftelsen ikke kan indhentes",
      ),
      { target: { value: "  Supervisor is unreachable.  " } },
    );
    fireEvent.click(
      screen.getByRole("button", {
        name: "Markér bekræftelse som uopnåelig",
      }),
    );

    expect(onOverride).toHaveBeenCalledWith(
      "supervisor-1",
      "Supervisor is unreachable.",
    );
  });

  it("shows persisted unobtainable status, reason and acting manager", () => {
    renderPanel({
      statuses: [
        {
          ...pending,
          status: "Unobtainable",
          reason: "Supervisor is unreachable.",
          recordedByUserId: "manager-1",
          recordedByName: "Dina Manager",
          recordedAt: "2026-11-29T14:00:00Z",
        },
      ],
      currentUser: {
        id: "manager-1",
        name: "Dina Manager",
        email: "dina@example.test",
        roles: ["DutyOperationsManager"],
      },
    });

    expect(
      screen.getByText(/Bekræftelse kan ikke indhentes/),
    ).toBeInTheDocument();
    expect(screen.getByText(/Supervisor is unreachable\./)).toBeInTheDocument();
    expect(screen.getByText(/Dina Manager/)).toBeInTheDocument();
    expect(
      screen.queryByRole("button", {
        name: "Markér bekræftelse som uopnåelig",
      }),
    ).not.toBeInTheDocument();
  });
});

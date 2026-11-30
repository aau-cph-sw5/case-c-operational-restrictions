import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { RequiredSignaturesGate } from "../components/RequiredSignatures/RequiredSignaturesGate";

const mocks = vi.hoisted(() => ({
  getMyPendingRequiredSignatures: vi.fn(),
  openRequiredRestriction: vi.fn(),
  signRequiredSignature: vi.fn(),
  overrideRequiredSignatures: vi.fn(),
}));

vi.mock("@/services/requiredSignatureApi", () => ({
  getMyPendingRequiredSignatures: mocks.getMyPendingRequiredSignatures,
  openRequiredRestriction: mocks.openRequiredRestriction,
  signRequiredSignature: mocks.signRequiredSignature,
  overrideRequiredSignatures: mocks.overrideRequiredSignatures,
}));

const required = {
  requiresSignatureId: "required-1",
  restrictionId: "restriction-1",
  restrictionVersion: 4,
  title: "Worksite restriction",
  reference: "REF-4",
  startDate: "2026-11-01T08:00:00Z",
  endDate: null,
};

const restriction = {
  id: "restriction-1",
  title: "Worksite restriction",
  originatorUserId: "originator-1",
  status: "Active" as const,
  startDate: "2026-11-01T08:00:00Z",
  endDate: null,
  restrictionDescription: "Do not enter the worksite.",
  signatures: [],
};

describe("RequiredSignaturesGate", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    mocks.getMyPendingRequiredSignatures.mockResolvedValue([required]);
    mocks.openRequiredRestriction.mockResolvedValue(restriction);
    mocks.signRequiredSignature.mockResolvedValue(undefined);
    mocks.overrideRequiredSignatures.mockResolvedValue({});
  });

  it("blocks the workstation and requires opening before signing", async () => {
    mocks.getMyPendingRequiredSignatures
      .mockResolvedValueOnce([required])
      .mockResolvedValueOnce([]);

    render(
      <RequiredSignaturesGate>
        <p>Workstation</p>
      </RequiredSignaturesGate>,
    );

    const workstation = await screen.findByText("Workstation");
    expect(workstation.closest("[inert]")).toBeInTheDocument();
    expect(await screen.findByText("1 tilbage")).toBeInTheDocument();
    expect(
      screen.queryByRole("button", {
        name: "Jeg har læst restriktionen – underskriv",
      }),
    ).not.toBeInTheDocument();

    fireEvent.click(
      screen.getByRole("button", { name: /åbn for at læse og underskrive/i }),
    );
    expect(
      await screen.findByText("Do not enter the worksite."),
    ).toBeInTheDocument();
    expect(mocks.openRequiredRestriction).toHaveBeenCalledWith("required-1");

    fireEvent.click(
      screen.getByRole("button", {
        name: "Jeg har læst restriktionen – underskriv",
      }),
    );
    await waitFor(() =>
      expect(mocks.signRequiredSignature).toHaveBeenCalledWith("required-1"),
    );
    await waitFor(() =>
      expect(screen.getByText("Workstation").closest("[inert]")).toBeNull(),
    );
  });

  it("records an emergency reason before allowing workstation access", async () => {
    render(
      <RequiredSignaturesGate>
        <p>Workstation</p>
      </RequiredSignaturesGate>,
    );

    fireEvent.click(
      await screen.findByRole("button", {
        name: "Nødadgang – fortsæt uden underskrift",
      }),
    );
    fireEvent.change(screen.getByLabelText("Årsag til nødadgang"), {
      target: { value: "Akut overtagelse af bordet" },
    });
    fireEvent.click(
      screen.getByRole("button", { name: "Registrer og fortsæt" }),
    );

    await waitFor(() =>
      expect(mocks.overrideRequiredSignatures).toHaveBeenCalledWith(
        "Akut overtagelse af bordet",
      ),
    );
    await waitFor(() =>
      expect(screen.getByText("Workstation").closest("[inert]")).toBeNull(),
    );
  });
});

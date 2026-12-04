import { render, screen, waitFor, fireEvent } from "@testing-library/react";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { normalizeStatus } from "../lib/restrictionStatus";
import { RestrictionDetailPage } from "../pages/RestrictionDetailPage";
import { RegisterProvider } from "../context/RegisterProvider";
import type { RestrictionApiError } from "../types/restrictionApiError";
import type { RestrictionDto } from "../types/restrictionDto";
import { NetworkError } from "../services/apiFetch";

const mocks = vi.hoisted(() => ({
  getRestrictionById: vi.fn(),
  getCancellationAwareness: vi.fn(),
  confirmCancellationAwareness: vi.fn(),
  markCancellationAwarenessUnobtainable: vi.fn(),
  signCancellation: vi.fn(),
  getSignatureStatuses: vi.fn(),
  signRestriction: vi.fn(),
  signForImplementation: vi.fn(),
  requestChanges: vi.fn(),
  approveRestriction: vi.fn(),
  getCurrentUser: vi.fn(),
}));

vi.mock("../services/restrictionApi", () => ({
  getRestrictionById: mocks.getRestrictionById,
  getCancellationAwareness: mocks.getCancellationAwareness,
  confirmCancellationAwareness: mocks.confirmCancellationAwareness,
  markCancellationAwarenessUnobtainable:
    mocks.markCancellationAwarenessUnobtainable,
  getSignatureStatuses: mocks.getSignatureStatuses,
  signRestriction: mocks.signRestriction,
  signForImplementation: mocks.signForImplementation,
  requestChanges: mocks.requestChanges,
  approveRestriction: mocks.approveRestriction,
  startCancellation: vi.fn(),
  approveCancellation: vi.fn(),
  signCancellation: mocks.signCancellation,
}));

vi.mock("../services/authService", () => ({
  authService: { getCurrentUser: mocks.getCurrentUser },
}));

const originator = {
  id: "user-1",
  name: "Olivia Originator",
  email: "originator@example.test",
};

const draft: RestrictionDto = {
  id: "restriction-1",
  originatorUserId: "user-1",
  status: "Draft",
  startDate: "2026-11-01T08:00:00Z",
  endDate: "2026-11-02T18:30:00Z",
  restrictionDescription:
    "Speed limit 40 km/h between Vestamager and Lindevang",
  signatures: [],
};

const signed: RestrictionDto = {
  ...draft,
  status: "PendingApproval",
  signatures: [
    {
      signeeId: "user-1",
      signeeRole: "Originator",
      signedAt: "2026-10-22T09:05:07Z",
    },
  ],
};

function apiError(status: number): RestrictionApiError {
  return Object.assign(new Error(`HTTP ${status}`), { status });
}

function renderPage(
  initialEntry:
    | string
    | { pathname: string; state?: unknown } = "/restrictions/restriction-1",
) {
  return render(
    <RegisterProvider userId="user-1">
      <MemoryRouter initialEntries={[initialEntry]}>
        <Routes>
          <Route path="/restrictions/:id" element={<RestrictionDetailPage />} />
        </Routes>
      </MemoryRouter>
    </RegisterProvider>,
    <MemoryRouter initialEntries={[initialEntry]}>
      <Routes>
        <Route path="/restrictions/:id" element={<RestrictionDetailPage />} />
        <Route
          path="/restrictions/:id/edit"
          element={<div>Rediger kladde side</div>}
        />
        <Route path="/restrictions" element={<div>DR Liste</div>} />
      </Routes>
    </MemoryRouter>,
  );
}

const signButton = () =>
  screen.queryByRole("button", { name: /^underskriv$/i });

describe("RestrictionDetailPage", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    mocks.getCurrentUser.mockResolvedValue(originator);
    mocks.getRestrictionById.mockResolvedValue(draft);
    mocks.getCancellationAwareness.mockResolvedValue([]);
    mocks.getSignatureStatuses.mockResolvedValue([]);
  });

  it("explains why a stale version cannot be signed", async () => {
    mocks.signRestriction.mockRejectedValue(
      Object.assign(new Error("Restriction version is outdated."), {
        status: 409,
        code: "STALE_VERSION",
        latestVersionId: "restriction-2",
      }),
    );

    renderPage();

    await waitFor(() => {
      expect(signButton()).toBeInTheDocument();
    });

    fireEvent.click(signButton()!);

    expect(
      await screen.findByText(/Driftsrestriktionen er blevet ændret/i),
    ).toBeInTheDocument();

    expect(mocks.signRestriction).toHaveBeenCalledTimes(1);

    expect(mocks.signRestriction).toHaveBeenCalledWith("restriction-1");
  });

  it("does not report success when signing is unconfirmed", async () => {
    mocks.signRestriction.mockRejectedValue(new NetworkError());

    renderPage();

    await waitFor(() => {
      expect(signButton()).toBeInTheDocument();
    });

    fireEvent.click(signButton()!);

    expect(
      await screen.findByText(/Signeringen kunne ikke bekræftes/i),
    ).toBeInTheDocument();

    expect(mocks.signRestriction).toHaveBeenCalledTimes(1);

    expect(mocks.getRestrictionById).toHaveBeenCalledTimes(1);
  });

  it("reports an unconfirmed outcome after a server error", async () => {
    mocks.signRestriction.mockRejectedValue(apiError(500));

    renderPage();

    await waitFor(() => {
      expect(signButton()).toBeInTheDocument();
    });

    fireEvent.click(signButton()!);

    expect(
      await screen.findByText(/Signeringen kunne ikke bekræftes/i),
    ).toBeInTheDocument();

    expect(mocks.signRestriction).toHaveBeenCalledTimes(1);
  });

  it("fetches only the requested restriction by id", async () => {
    renderPage();
    await screen.findByTestId("restriction-id");

    expect(mocks.getRestrictionById).toHaveBeenCalledTimes(1);
    expect(mocks.getRestrictionById).toHaveBeenCalledWith("restriction-1");
  });

  it("shows the title as the big heading and the id as small text under Ref", async () => {
    mocks.getRestrictionById.mockResolvedValue({
      ...draft,
      title: "Sporarbejde ved Nørreport",
      reference: "REF-2026-001",
    });
    renderPage();

    const heading = await screen.findByRole("heading", { level: 1 });
    expect(heading).toHaveTextContent("Sporarbejde ved Nørreport");
    expect(screen.getByTestId("restriction-header-title")).toBe(heading);
    // break-words wraps at spaces; break-all would split words mid-string.
    expect(heading.className).toContain("break-words");
    expect(heading.className).not.toContain("break-all");

    expect(screen.getByText(/Ref:/)).toHaveTextContent("REF-2026-001");
    const idLine = screen.getByTestId("restriction-id");
    expect(idLine).toHaveTextContent("restriction-1");
    expect(idLine.className).toContain("text-xs");
  });

  it("falls back to the id as heading when the restriction has no title", async () => {
    renderPage();

    const heading = await screen.findByRole("heading", { level: 1 });
    expect(heading).toHaveTextContent("restriction-1");
  });

  it("navigates to the restrictions list when clicking Tilbage", async () => {
    renderPage();
    await screen.findByTestId("restriction-id");

    fireEvent.click(screen.getByRole("button", { name: /^tilbage$/i }));

    expect(await screen.findByText("DR Liste")).toBeInTheDocument();
  });

  it("keeps final cancellation blocked until awareness status is refreshed", async () => {
    const supervisor = {
      id: "supervisor-1",
      name: "Rita Supervisor",
      email: "rita@example.test",
      roles: ["ControlroomSupervisor"],
    };
    const cancellationApproved: RestrictionDto = {
      ...draft,
      status: "CancellationApproved",
    };
    const pending = [
      {
        signerId: "supervisor-1",
        signerName: "Rita Supervisor",
        status: "Pending" as const,
        reason: null,
        recordedByUserId: null,
        recordedByName: null,
        recordedAt: null,
      },
    ];
    const confirmed = [
      {
        ...pending[0],
        status: "Confirmed" as const,
        recordedByUserId: "supervisor-1",
        recordedByName: "Rita Supervisor",
        recordedAt: "2026-11-29T14:00:00Z",
      },
    ];

    mocks.getCurrentUser.mockResolvedValue(supervisor);
    mocks.getRestrictionById.mockResolvedValue(cancellationApproved);
    mocks.getCancellationAwareness
      .mockResolvedValueOnce(pending)
      .mockResolvedValue(confirmed);
    mocks.confirmCancellationAwareness.mockResolvedValue(confirmed);

    renderPage();

    expect(await screen.findByText("Afventer bekræftelse")).toBeInTheDocument();
    expect(
      screen.queryByRole("button", { name: /tag ud af kraft/i }),
    ).not.toBeInTheDocument();

    fireEvent.click(
      screen.getByRole("button", {
        name: "Bekræft kendskab til annulleringen",
      }),
    );

    expect(
      await screen.findByRole("button", { name: /tag ud af kraft/i }),
    ).toBeInTheDocument();
    expect(mocks.getCancellationAwareness).toHaveBeenCalledTimes(2);
  });

  it("renders id, state badge, dates in local and UTC, and description", async () => {
    renderPage();

    expect(await screen.findByTestId("restriction-id")).toBeInTheDocument();
    expect(screen.getByTestId("status-badge")).toHaveTextContent("Kladde");
    // Local line is timezone-dependent, so only the DD-MM-YYYY HH:mm:ss GMT±h
    // shape is asserted; the UTC line is exact.
    expect(screen.getByTestId("start-local").textContent).toMatch(
      /^\d{2}-\d{2}-\d{4} \d{2}:\d{2}:\d{2} GMT[+-]\d/,
    );
    expect(screen.getByTestId("start-utc")).toHaveTextContent(
      "01-11-2026 08:00:00 UTC",
    );
    expect(screen.getByTestId("end-local").textContent).toMatch(
      /^\d{2}-\d{2}-\d{4} \d{2}:\d{2}:\d{2} GMT[+-]\d/,
    );
    expect(screen.getByTestId("end-utc")).toHaveTextContent(
      "02-11-2026 18:30:00 UTC",
    );
    expect(screen.getByText(/speed limit 40 km\/h/i)).toBeInTheDocument();
  });

  it("shows the actor name in the history when the API provides it", async () => {
    mocks.getRestrictionById.mockResolvedValue({
      ...draft,
      history: [
        {
          action: "CreateDraft",
          fromState: null,
          toState: "Draft",
          actorId: "user-1",
          actorName: "Olivia Originator",
          occurredAt: "2026-10-22T09:05:07Z",
        },
      ],
    });
    renderPage();

    const entry = await screen.findByTestId("restriction-history-entry");
    expect(entry).toHaveTextContent("Aktør: Olivia Originator");
    expect(entry).not.toHaveTextContent("user-1");
  });

  it("falls back to the actor id in the history when no name is known", async () => {
    mocks.getRestrictionById.mockResolvedValue({
      ...draft,
      history: [
        {
          action: "CreateDraft",
          fromState: null,
          toState: "Draft",
          actorId: "user-99",
          occurredAt: "2026-10-22T09:05:07Z",
        },
      ],
    });
    renderPage();

    const entry = await screen.findByTestId("restriction-history-entry");
    expect(entry).toHaveTextContent("Aktør: user-99");
  });

  it("labels a ResubmitForApproval history entry in Danish", async () => {
    mocks.getRestrictionById.mockResolvedValue({
      ...draft,
      history: [
        {
          action: "ResubmitForApproval",
          fromState: "ReturnedForChanges",
          toState: "PendingDutyOperationsManagerApproval",
          actorId: "user-1",
          actorName: "Olivia Originator",
          occurredAt: "2026-10-22T09:05:07Z",
        },
      ],
    });
    renderPage();

    const entry = await screen.findByTestId("restriction-history-entry");
    expect(entry).toHaveTextContent("Genindsendt til godkendelse");
    expect(entry).not.toHaveTextContent("ResubmitForApproval");
  });

  it("shows the saved requested-changes comment to the originator after loading", async () => {
    mocks.getRestrictionById.mockResolvedValue({
      ...draft,
      status: "ReturnedForChanges",
      reviewDescription: "Please add the affected track section.",
    });
    renderPage();

    const notice = await screen.findByTestId("requested-changes-notice");
    expect(notice).toHaveTextContent("Please add the affected track section.");
  });

  it("does not show a requested-changes notice for a draft", async () => {
    renderPage();
    await screen.findByTestId("restriction-id");

    expect(
      screen.queryByTestId("requested-changes-notice"),
    ).not.toBeInTheDocument();
  });

  it("does not show the requested-changes notice to a non-originator", async () => {
    mocks.getCurrentUser.mockResolvedValue({
      ...originator,
      id: "someone-else",
    });
    mocks.getRestrictionById.mockResolvedValue({
      ...draft,
      status: "ReturnedForChanges",
      reviewDescription: "Please add the affected track section.",
    });
    renderPage();
    await screen.findByTestId("restriction-id");

    expect(
      screen.queryByTestId("requested-changes-notice"),
    ).not.toBeInTheDocument();
  });

  it("shows the review comment as a detail card to non-originators", async () => {
    mocks.getCurrentUser.mockResolvedValue({
      ...originator,
      id: "someone-else",
    });
    mocks.getRestrictionById.mockResolvedValue({
      ...draft,
      status: "ReturnedForChanges",
      reviewDescription: "Please add the affected track section.",
    });
    renderPage();

    expect(await screen.findByTestId("review-comment")).toHaveTextContent(
      "Please add the affected track section.",
    );
  });

  it("does not duplicate the review comment card for the originator", async () => {
    mocks.getRestrictionById.mockResolvedValue({
      ...draft,
      status: "ReturnedForChanges",
      reviewDescription: "Please add the affected track section.",
    });
    renderPage();
    await screen.findByTestId("requested-changes-notice");

    expect(screen.queryByTestId("review-comment")).not.toBeInTheDocument();
  });

  it("does not show an old review comment once the restriction is no longer returned", async () => {
    mocks.getCurrentUser.mockResolvedValue({
      ...originator,
      id: "someone-else",
    });
    mocks.getRestrictionById.mockResolvedValue({
      ...signed,
      status: "PendingDOMApproval",
      reviewDescription: "Old comment",
    });
    renderPage();
    await screen.findByTestId("restriction-id");

    expect(screen.queryByTestId("review-comment")).not.toBeInTheDocument();
  });

  it("normalizes backend ReturnedForChanges enum values", () => {
    expect(normalizeStatus(2)).toBe("ReturnedForChanges");
    expect(normalizeStatus("ReturnedForChanges")).toBe("ReturnedForChanges");
    expect(normalizeStatus(3)).toBe("Cancelled");
    expect(normalizeStatus(4)).toBe("Approved");
  });

  it("shows the Unsigned Draft badge when there are no signatures", async () => {
    renderPage();

    expect(
      await screen.findByText("Ikke underskrevet kladde"),
    ).toBeInTheDocument();
    expect(screen.queryByTestId("signature-block")).not.toBeInTheDocument();
  });

  it("shows signer, role and local GMT timestamp for an existing signature", async () => {
    mocks.getRestrictionById.mockResolvedValue(signed);
    renderPage();

    const block = await screen.findByTestId("signature-block");
    expect(block).toHaveTextContent("Olivia Originator");
    expect(block).toHaveTextContent("Originator");
    // Local GMT line, timezone-dependent: only the DD-MM-YYYY HH:mm:ss GMT±h
    // shape is asserted.
    expect(block.textContent).toMatch(
      /\d{2}-\d{2}-\d{4} \d{2}:\d{2}:\d{2} GMT[+-]\d/,
    );
    expect(block.textContent).not.toContain("UTC");
    expect(
      screen.queryByText("Ikke underskrevet kladde"),
    ).not.toBeInTheDocument();
    expect(screen.getByTestId("status-badge")).toHaveTextContent(
      "Afventer godkendelse",
    );
  });

  it("shows the sign button for the originator of a draft", async () => {
    renderPage();
    await screen.findByTestId("restriction-id");

    expect(signButton()).toBeInTheDocument();
  });

  it("shows an enabled edit button next to sign for the originator that navigates to the edit page", async () => {
    renderPage();
    await screen.findByTestId("restriction-id");

    const editButton = screen.getByRole("button", { name: /rediger/i });
    expect(editButton).toBeEnabled();

    fireEvent.click(editButton);

    expect(await screen.findByText("Rediger kladde side")).toBeInTheDocument();
  });

  it("shows both sign and edit buttons to the originator of a returned-for-changes restriction", async () => {
    mocks.getRestrictionById.mockResolvedValue({
      ...draft,
      status: "ReturnedForChanges",
      reviewDescription: "Please add the affected track section.",
    });
    renderPage();
    await screen.findByTestId("restriction-id");

    expect(signButton()).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /rediger/i })).toBeEnabled();
  });

  it("signs a returned-for-changes restriction back into the approval queue", async () => {
    mocks.getRestrictionById.mockResolvedValue({
      ...draft,
      status: "ReturnedForChanges",
      reviewDescription: "Please add the affected track section.",
    });
    mocks.signRestriction.mockResolvedValue(signed);
    renderPage();
    await screen.findByTestId("restriction-id");

    fireEvent.click(signButton()!);

    expect(mocks.signRestriction).toHaveBeenCalledWith("restriction-1");
    await waitFor(() =>
      expect(screen.getByTestId("status-badge")).toHaveTextContent(
        "Afventer godkendelse",
      ),
    );
    expect(signButton()).not.toBeInTheDocument();
  });

  it("hides the sign button for a non-originator viewing a returned-for-changes restriction", async () => {
    mocks.getCurrentUser.mockResolvedValue({
      ...originator,
      id: "someone-else",
    });
    mocks.getRestrictionById.mockResolvedValue({
      ...draft,
      status: "ReturnedForChanges",
      reviewDescription: "Please add the affected track section.",
    });
    renderPage();
    await screen.findByTestId("restriction-id");

    expect(signButton()).not.toBeInTheDocument();
    expect(
      screen.queryByRole("button", { name: /rediger/i }),
    ).not.toBeInTheDocument();
  });

  it("hides the sign button for a user who is not the originator", async () => {
    mocks.getCurrentUser.mockResolvedValue({
      ...originator,
      id: "someone-else",
    });
    renderPage();
    await screen.findByTestId("restriction-id");

    expect(signButton()).not.toBeInTheDocument();
  });

  it("hides the sign button when the restriction is already submitted", async () => {
    mocks.getRestrictionById.mockResolvedValue(signed);
    renderPage();
    await screen.findByTestId("signature-block");

    expect(signButton()).not.toBeInTheDocument();
  });

  it("signs, shows a spinner while pending, then updates state and signature", async () => {
    let resolveSign: (value: RestrictionDto) => void = () => {};
    mocks.signRestriction.mockReturnValue(
      new Promise<RestrictionDto>((resolve) => {
        resolveSign = resolve;
      }),
    );
    renderPage();
    await screen.findByTestId("restriction-id");

    fireEvent.click(signButton()!);

    const pending = await screen.findByRole("button", {
      name: /underskriver/i,
    });
    expect(pending).toBeDisabled();
    expect(mocks.signRestriction).toHaveBeenCalledWith("restriction-1");

    resolveSign(signed);

    await waitFor(() =>
      expect(screen.getByTestId("status-badge")).toHaveTextContent(
        "Afventer godkendelse",
      ),
    );
    const block = screen.getByTestId("signature-block");
    expect(block).toHaveTextContent("Olivia Originator");
    expect(block.textContent).toMatch(
      /\d{2}-\d{2}-\d{4} \d{2}:\d{2}:\d{2} GMT[+-]\d/,
    );
    expect(signButton()).not.toBeInTheDocument();
  });

  it("re-fetches the restriction when the sign response has no body", async () => {
    mocks.signRestriction.mockResolvedValue(null);
    mocks.getRestrictionById
      .mockResolvedValueOnce(draft)
      .mockResolvedValueOnce(signed);
    renderPage();
    await screen.findByTestId("restriction-id");

    fireEvent.click(signButton()!);

    await waitFor(() =>
      expect(screen.getByTestId("status-badge")).toHaveTextContent(
        "Afventer godkendelse",
      ),
    );
    expect(screen.getByTestId("signature-block")).toBeInTheDocument();
  });

  describe("Duty Operations Manager approval", () => {
    const manager = {
      id: "manager-1",
      name: "Dina Manager",
      email: "manager@example.test",
      roles: ["DutyOperationsManager"],
    };
    const pendingApproval: RestrictionDto = {
      ...signed,
      title: "Track maintenance",
      reference: "REF-2026-025",
      situationDescription: "Maintenance work near the station.",
      cancellationDescription: "Remove the restriction when work is complete.",
      status: "PendingDOMApproval",
      history: [
        {
          action: "PendingDutyOperationsManagerApproval",
          fromState: "Draft",
          toState: "PendingDutyOperationsManagerApproval",
          actorId: "user-1",
          occurredAt: "2026-11-18T09:00:00Z",
        },
      ],
    };
    const pendingImplementation: RestrictionDto = {
      ...pendingApproval,
      status: "PendingControlRoomSupervisorApproval",
      signatures: [
        ...pendingApproval.signatures,
        {
          signeeId: "manager-1",
          signeeRole: "DutyOperationsManager",
          signedAt: "2026-11-18T10:00:00Z",
        },
      ],
      history: [
        ...(pendingApproval.history ?? []),
        {
          action: "Approved",
          fromState: "PendingDutyOperationsManagerApproval",
          toState: "Approved",
          actorId: "manager-1",
          occurredAt: "2026-11-18T10:00:00Z",
        },
        {
          action: "PendingControlRoomSupervisorApproval",
          fromState: "Approved",
          toState: "PendingControlRoomSupervisorApproval",
          actorId: "manager-1",
          occurredAt: "2026-11-18T10:00:01Z",
        },
      ],
    };
    const approveButton = () =>
      screen.queryByRole("button", {
        name: /godkend og send til implementering/i,
      });

    beforeEach(() => {
      mocks.getCurrentUser.mockResolvedValue(manager);
      mocks.getRestrictionById.mockResolvedValue(pendingApproval);
    });

    it("presents the full restriction, originator signature and history", async () => {
      renderPage();

      expect(await screen.findByTestId("restriction-title")).toHaveTextContent(
        "Track maintenance",
      );
      expect(
        screen.getByText("Maintenance work near the station."),
      ).toBeInTheDocument();
      expect(
        screen.getByText("Remove the restriction when work is complete."),
      ).toBeInTheDocument();
      expect(screen.getByTestId("signature-block")).toHaveTextContent(
        "Originator",
      );
      expect(screen.getByTestId("restriction-history-entry")).toHaveTextContent(
        "Indsendt til godkendelse",
      );
    });

    it("shows approval only to a non-originator duty operations manager", async () => {
      const { unmount } = renderPage();
      await screen.findByTestId("restriction-id");

      expect(approveButton()).toBeInTheDocument();
      unmount();

      mocks.getCurrentUser.mockResolvedValue({
        ...manager,
        id: "operator-1",
        roles: ["Operator"],
      });
      mocks.getRestrictionById.mockResolvedValue(pendingApproval);
      renderPage();
      await screen.findByTestId("restriction-id");

      expect(approveButton()).not.toBeInTheDocument();
    });

    it("signs approval and moves the restriction to implementation approval", async () => {
      mocks.approveRestriction.mockResolvedValue(pendingImplementation);
      renderPage();
      await screen.findByTestId("restriction-id");

      fireEvent.click(approveButton()!);

      expect(await screen.findByTestId("approve-success")).toHaveTextContent(
        /afventer implementering/i,
      );
      expect(mocks.approveRestriction).toHaveBeenCalledWith("restriction-1");
      expect(screen.getByTestId("status-badge")).toHaveTextContent(
        "Afventer kontrolrumsgodkendelse",
      );
      expect(screen.getAllByTestId("signature-block")).toHaveLength(2);
      expect(approveButton()).not.toBeInTheDocument();
      expect(screen.getAllByTestId("restriction-history-entry")).toHaveLength(
        3,
      );
    });

    it("shows server authorization failures without changing pending state", async () => {
      mocks.approveRestriction.mockRejectedValue(apiError(403));
      renderPage();
      await screen.findByTestId("restriction-id");

      fireEvent.click(approveButton()!);

      expect(await screen.findByRole("alert")).toHaveTextContent(
        /kun en duty operations manager/i,
      );
      expect(screen.getByTestId("status-badge")).toHaveTextContent(
        "Afventer DOM-godkendelse",
      );
      expect(approveButton()).toBeEnabled();
    });
  });

  it.each([
    [400, /ikke komplet/i],
    [403, /kun restriktionens originator/i],
    [409, /ikke længere en kladde/i],
  ])(
    "shows an alert and stays Draft when signing returns %i",
    async (status, message) => {
      mocks.signRestriction.mockRejectedValue(apiError(status));
      renderPage();
      await screen.findByTestId("restriction-id");

      fireEvent.click(signButton()!);

      expect(await screen.findByRole("alert")).toHaveTextContent(message);
      expect(screen.getByTestId("status-badge")).toHaveTextContent("Kladde");
      expect(screen.getByText("Ikke underskrevet kladde")).toBeInTheDocument();
      expect(signButton()).toBeEnabled();
    },
  );

  it("shows a not found message on 404", async () => {
    mocks.getRestrictionById.mockRejectedValue(apiError(404));
    renderPage();

    expect(await screen.findByRole("alert")).toHaveTextContent(/ikke fundet/i);
  });
  it("shows a permission message on 403", async () => {
    mocks.getRestrictionById.mockRejectedValue(apiError(403));
    renderPage();

    expect(await screen.findByRole("alert")).toHaveTextContent(/ikke adgang/i);
  });

  it("handles nullable end date without showing Invalid date", async () => {
    mocks.getRestrictionById.mockResolvedValue({
      ...draft,
      endDate: null,
    });
    renderPage();
    await screen.findByTestId("restriction-id");

    expect(screen.getByTestId("end-local")).toHaveTextContent("–");
    expect(screen.queryByTestId("end-utc")).not.toBeInTheDocument();
  });

  it("displays a navigation notification when redirected with state", async () => {
    renderPage({
      pathname: "/restrictions/restriction-1",
      state: { notification: "Driftsrestriktion oprettet som kladde." },
    });
    await screen.findByTestId("restriction-id");

    expect(screen.getByTestId("navigation-notification")).toHaveTextContent(
      "Driftsrestriktion oprettet som kladde.",
    );
  });

  describe("Control room supervisor sign for implementation", () => {
    const supervisor = {
      id: "supervisor-1",
      name: "Sara Supervisor",
      email: "supervisor@example.test",
      roles: ["ControlroomSupervisor"],
    };
    const awaitingSupervisor: RestrictionDto = {
      ...signed,
      status: "PendingControlRoomSupervisorApproval",
    };
    const supervisorSignature = {
      signeeId: "supervisor-1",
      signeeRole: "ControlroomSupervisor",
      signedAt: "2026-11-16T10:00:00Z",
    };
    const signForImplementationButton = () =>
      screen.queryByRole("button", { name: /underskriv for implementering/i });

    beforeEach(() => {
      mocks.getCurrentUser.mockResolvedValue(supervisor);
      mocks.getRestrictionById.mockResolvedValue(awaitingSupervisor);
    });

    it("shows the sign-for-implementation button to a control room supervisor", async () => {
      renderPage();
      await screen.findByTestId("restriction-id");

      expect(signForImplementationButton()).toBeEnabled();
      expect(screen.getByTestId("status-badge")).toHaveTextContent(
        "Afventer kontrolrumsgodkendelse",
      );
    });

    it("hides the button for a user without the ControlroomSupervisor role", async () => {
      mocks.getCurrentUser.mockResolvedValue({
        ...supervisor,
        roles: ["Operator"],
      });
      renderPage();
      await screen.findByTestId("restriction-id");

      expect(signForImplementationButton()).not.toBeInTheDocument();
    });

    it("hides the button when the restriction is not awaiting supervisor approval", async () => {
      mocks.getRestrictionById.mockResolvedValue(signed);
      renderPage();
      await screen.findByTestId("signature-block");

      expect(signForImplementationButton()).not.toBeInTheDocument();
    });

    it("signs, then shows the server-confirmed Active state, signature and success alert", async () => {
      const activeRestriction: RestrictionDto = {
        ...awaitingSupervisor,
        id: "restriction-2",
        status: "Active",
        signatures: [...awaitingSupervisor.signatures, supervisorSignature],
      };

      mocks.getRestrictionById
        .mockResolvedValueOnce(awaitingSupervisor)
        .mockResolvedValueOnce(activeRestriction);

      let resolveSign: (value: unknown) => void = () => {};

      mocks.signForImplementation.mockReturnValue(
        new Promise((resolve) => {
          resolveSign = resolve;
        }),
      );

      renderPage();
      await screen.findByTestId("restriction-id");

      fireEvent.click(signForImplementationButton()!);

      const pending = await screen.findByRole("button", {
        name: /underskriver/i,
      });

      expect(pending).toBeDisabled();

      expect(mocks.signForImplementation).toHaveBeenCalledWith("restriction-1");

      resolveSign(supervisorSignature);

      await waitFor(() =>
        expect(screen.getByTestId("status-badge")).toHaveTextContent("Aktiv"),
      );

      expect(mocks.getRestrictionById).toHaveBeenCalledTimes(2);

      expect(
        screen.getByTestId("sign-for-implementation-success"),
      ).toHaveTextContent(/nu aktiv/i);

      const blocks = screen.getAllByTestId("signature-block");

      expect(
        blocks.some((block) =>
          block.textContent?.includes("ControlroomSupervisor"),
        ),
      ).toBe(true);

      expect(
        blocks.some((block) => block.textContent?.includes("Sara Supervisor")),
      ).toBe(true);

      expect(signForImplementationButton()).not.toBeInTheDocument();
    });

    it.each([
      [403, /kun en kontrolrumschef/i],
      [409, /afventer ikke længere kontrolrumsgodkendelse/i],
    ])(
      "shows an alert and stays pending when signing for implementation returns %i",
      async (status, message) => {
        mocks.signForImplementation.mockRejectedValue(apiError(status));
        renderPage();
        await screen.findByTestId("restriction-id");

        fireEvent.click(signForImplementationButton()!);

        expect(await screen.findByRole("alert")).toHaveTextContent(message);
        expect(screen.getByTestId("status-badge")).toHaveTextContent(
          "Afventer kontrolrumsgodkendelse",
        );
        expect(signForImplementationButton()).toBeEnabled();
      },
    );
  });

  describe("DOM request changes", () => {
    const dom = {
      id: "dom-1",
      name: "Dan Dom",
      email: "dom@example.test",
      roles: ["DutyOperationsManager"],
    };
    const pending: RestrictionDto = { ...signed, status: "PendingDOMApproval" };
    const returned: RestrictionDto = {
      ...pending,
      id: "restriction-2",
      status: "ReturnedForChanges",
      reviewDescription: "Add the affected track section.",
    };
    const requestButton = () =>
      screen.queryByRole("button", { name: /anmod om ændringer/i });
    const commentField = () =>
      screen.getByLabelText(/kommentar til originator/i);

    beforeEach(() => {
      mocks.getCurrentUser.mockResolvedValue(dom);
      mocks.getRestrictionById.mockResolvedValue(pending);
    });

    it("shows the request-changes form to a DOM for a pending restriction", async () => {
      renderPage();
      await screen.findByTestId("restriction-id");

      expect(commentField()).toBeInTheDocument();
      expect(requestButton()).toBeEnabled();
    });

    it("hides the form from the originator", async () => {
      mocks.getCurrentUser.mockResolvedValue(originator);
      renderPage();
      await screen.findByTestId("restriction-id");

      expect(requestButton()).not.toBeInTheDocument();
    });

    it("hides the form from a user whose role is not DOM", async () => {
      mocks.getCurrentUser.mockResolvedValue({ ...dom, roles: ["Operator"] });
      renderPage();
      await screen.findByTestId("restriction-id");

      expect(requestButton()).not.toBeInTheDocument();
    });

    it("hides the form when the restriction is not awaiting DOM approval", async () => {
      mocks.getRestrictionById.mockResolvedValue({
        ...pending,
        status: "Approved",
      });
      renderPage();
      await screen.findByTestId("restriction-id");

      expect(requestButton()).not.toBeInTheDocument();
    });

    it("requires a comment before sending", async () => {
      renderPage();
      await screen.findByTestId("restriction-id");

      fireEvent.change(commentField(), { target: { value: "   " } });
      fireEvent.click(requestButton()!);

      expect(
        await screen.findByText("Skriv en kommentar til originator."),
      ).toBeInTheDocument();
      expect(commentField()).toHaveAttribute("aria-invalid", "true");
      expect(mocks.requestChanges).not.toHaveBeenCalled();
    });

    it("sends the comment, shows success and the returned status", async () => {
      mocks.requestChanges.mockResolvedValue(returned);
      renderPage();
      await screen.findByTestId("restriction-id");

      fireEvent.change(commentField(), {
        target: { value: "Add the affected track section." },
      });
      fireEvent.click(requestButton()!);

      expect(
        await screen.findByTestId("request-changes-success"),
      ).toHaveTextContent(/returneret til originator/i);
      expect(mocks.requestChanges).toHaveBeenCalledWith(
        "restriction-1",
        "Add the affected track section.",
      );
      expect(screen.getByTestId("status-badge")).toHaveTextContent(
        "Returneret for ændringer",
      );
      expect(requestButton()).not.toBeInTheDocument();
    });

    it.each([
      [400, /kommentar er påkrævet/i],
      [403, /kun en duty operations manager/i],
      [409, /afventer ikke længere godkendelse/i],
    ])(
      "shows an error and keeps the restriction pending when the request returns %i",
      async (status, message) => {
        mocks.requestChanges.mockRejectedValue(apiError(status));
        renderPage();
        await screen.findByTestId("restriction-id");

        fireEvent.change(commentField(), { target: { value: "Fix it" } });
        fireEvent.click(requestButton()!);

        expect(await screen.findByRole("alert")).toHaveTextContent(message);
        expect(screen.getByTestId("status-badge")).toHaveTextContent(
          "Afventer DOM-godkendelse",
        );
        expect(commentField()).toHaveValue("Fix it");
        expect(requestButton()).toBeEnabled();
      },
    );
  });
});

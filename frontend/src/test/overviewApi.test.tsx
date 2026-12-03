import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { ORNotificationCard } from "../components/OverviewNotificationCard";
import { getOverviewRestrictions } from "../services/overviewApi";
import * as tokenStorage from "../services/tokenStorage";

vi.mock("../services/authApi", async (importOriginal) => {
  const actual = await importOriginal<typeof import("../services/authApi")>();
  return {
    ...actual,
    getCurrentUserId: vi.fn().mockResolvedValue("user-1"),
  };
});

function stubRestrictionsResponse(body: unknown[]) {
  vi.stubGlobal(
    "fetch",
    vi
      .fn()
      .mockResolvedValue(new Response(JSON.stringify(body), { status: 200 })),
  );
}

const baseRestriction = {
  reference: "REF-2026-001",
  endDate: null,
  originatorSignature: null,
  signatures: [],
};

describe("overviewApi status mapping", () => {
  afterEach(() => {
    vi.restoreAllMocks();
    vi.unstubAllGlobals();
  });

  it("maps ReturnedForChanges to the aendringer_paakraevet badge but keeps it in the kladde tab", async () => {
    vi.spyOn(tokenStorage, "getStoredToken").mockReturnValue("test-token");
    stubRestrictionsResponse([
      { ...baseRestriction, id: "r-draft", title: "Draft", state: 0 },
      { ...baseRestriction, id: "r-returned", title: "Returned", state: 2 },
      {
        ...baseRestriction,
        id: "r-returned-str",
        title: "Returned string state",
        state: "ReturnedForChanges",
      },
      { ...baseRestriction, id: "r-active", title: "Active", state: 6 },
    ]);

    const items = await getOverviewRestrictions();
    const byId = Object.fromEntries(items.map((item) => [item.id, item]));

    expect(byId["r-draft"]).toMatchObject({
      statusKey: "kladde",
      category: "kladde",
    });
    expect(byId["r-returned"]).toMatchObject({
      statusKey: "aendringer_paakraevet",
      category: "kladde",
    });
    expect(byId["r-returned-str"]).toMatchObject({
      statusKey: "aendringer_paakraevet",
      category: "kladde",
    });
    expect(byId["r-active"]).toMatchObject({
      statusKey: "aktiv",
      category: "aktiv",
    });
  });
});

describe("ORNotificationCard", () => {
  afterEach(() => {
    cleanup();
  });

  it("shows the Ændringer Påkrævet label and a Rediger button for returned-for-changes cards", () => {
    render(
      <ORNotificationCard
        statusKey="aendringer_paakraevet"
        title="Test restriktion"
        date="2026-11-01T00:00:00Z"
        onSeMere={() => {}}
      />,
    );

    expect(screen.getByText("Ændringer Påkrævet")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Rediger" })).toBeInTheDocument();
  });

  it("still shows the Kladde label for draft cards", () => {
    render(
      <ORNotificationCard
        statusKey="kladde"
        title="Test kladde"
        date="2026-11-01T00:00:00Z"
        onSeMere={() => {}}
      />,
    );

    expect(screen.getByText("Kladde")).toBeInTheDocument();
  });

  it("keeps the status label anchored right even for long labels", () => {
    render(
      <ORNotificationCard
        statusKey="aendringer_paakraevet"
        title="Test restriktion"
        date="2026-11-01T00:00:00Z"
        onSeMere={() => {}}
      />,
    );

    // The status span must not shrink or wrap; otherwise the flex row
    // overflows and justify-between packs the label away from the right edge.
    const label = screen.getByText("Ændringer Påkrævet");
    expect(label.className).toContain("shrink-0");
    expect(label.className).toContain("whitespace-nowrap");

    // The middle signature badge is the one allowed to truncate.
    const badge = screen.getByText("Underskriftsstatus ukendt");
    expect(badge.className).toContain("truncate");
  });

  it("shows no signature badge when the restriction has no required signatures", () => {
    render(
      <ORNotificationCard
        statusKey="kladde"
        title="Test kladde"
        date="2026-11-01T00:00:00Z"
        signatureStatuses={[]}
        onSeMere={() => {}}
      />,
    );

    expect(
      screen.queryByText("Underskriftsstatus ukendt"),
    ).not.toBeInTheDocument();
    expect(screen.queryByText(/underskrifter/i)).not.toBeInTheDocument();
  });

  it("shows the signature badge when required signature statuses exist", () => {
    render(
      <ORNotificationCard
        statusKey="aktiv"
        title="Test aktiv"
        date="2026-11-01T00:00:00Z"
        signatureStatuses={[
          {
            requiresSignatureId: "rs-1",
            signeeId: "user-2",
            signeeName: "Oscar Operator",
            signeeRole: "Operator",
            status: "PendingSignature",
          },
        ]}
        onSeMere={() => {}}
      />,
    );

    expect(screen.getByText("Mangler underskrifter")).toBeInTheDocument();
    expect(
      screen.queryByText("Underskriftsstatus ukendt"),
    ).not.toBeInTheDocument();
  });
});

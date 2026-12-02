import {
  describe,
  expect,
  it,
} from "vitest";

import {
  signErrorMessage,
  signForImplementationErrorMessage,
  approveErrorMessage,
  cancellationErrorMessage,
} from "../lib/utils/signErrorMessages";

import {
  NetworkError,
} from "../services/apiFetch";

import {
  restrictionTexts as t,
} from "../lib/restrictionTexts";

function staleVersionError() {
  return Object.assign(
    new Error("Restriction version is outdated."),
    {
      status: 409,
      code: "STALE_VERSION",
      latestVersionId: "version-2",
    },
  );
}

describe("MET-C-026 signing error messages", () => {
  it("explains why an outdated version cannot be signed", () => {
    expect(
      signErrorMessage(staleVersionError()),
    ).toBe(
      "Driftsrestriktionen er blevet ændret. " +
      "Læs den nyeste version, før du underskriver.",
    );
  });

  it("explains stale implementation signing", () => {
    expect(
      signForImplementationErrorMessage(
        staleVersionError(),
      ),
    ).toContain(
      "Læs den nyeste version",
    );
  });

  it("explains stale approval", () => {
    expect(
      approveErrorMessage(staleVersionError()),
    ).toContain(
      "Læs den nyeste version",
    );
  });

  it("explains stale cancellation", () => {
    expect(
      cancellationErrorMessage(
        staleVersionError(),
        "approve",
      ),
    ).toContain(
      "Læs den nyeste version",
    );
  });

  it("does not claim that a lost response means failure", () => {
    expect(
      signErrorMessage(new NetworkError()),
    ).toContain(
      "Signeringen kunne ikke bekræftes",
    );
  });

  it("treats a server error as an unconfirmed outcome", () => {
    const error = Object.assign(
      new Error("Server error"),
      { status: 500 },
    );

    expect(
      signErrorMessage(error),
    ).toContain(
      "Signeringen kunne ikke bekræftes",
    );
  });

  it("preserves ordinary conflict messages", () => {
    const error = Object.assign(
      new Error("Conflict"),
      { status: 409 },
    );

    expect(
      signErrorMessage(error),
    ).toBe(t.signConflict);
  });

  it("preserves authorization error messages", () => {
    const error = Object.assign(
      new Error("Forbidden"),
      { status: 403 },
    );

    expect(
      signErrorMessage(error),
    ).toBe(t.signForbidden);
  });
});


import {
  afterEach,
  describe,
  expect,
  it,
  vi,
} from "vitest";

import {
  apiFetch,
  NetworkError,
  readApiError,
} from "../services/apiFetch";

import {
  isStaleVersionError,
} from "../types/restrictionApiError";

describe("MET-C-026 API error handling", () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("preserves the stale version error", async () => {
    const response = new Response(
      JSON.stringify({
        error: "Restriction version is outdated.",
        code: "STALE_VERSION",
        latestVersionId: "version-2",
      }),
      { status: 409 },
    );

    const error = await readApiError(response);

    expect(error.status).toBe(409);
    expect(error.code).toBe("STALE_VERSION");
    expect(error.latestVersionId).toBe("version-2");

    expect(error.message).toBe(
      "Restriction version is outdated.",
    );

    expect(isStaleVersionError(error)).toBe(true);
  });

  it("does not classify every 409 as stale", async () => {
    const response = new Response(
      JSON.stringify({
        error: "Restriction cannot be signed.",
      }),
      { status: 409 },
    );

    const error = await readApiError(response);

    expect(isStaleVersionError(error)).toBe(false);
  });

  it("preserves status when no JSON is returned", async () => {
    const response = new Response(
      "Server error",
      { status: 500 },
    );

    const error = await readApiError(response);

    expect(error.status).toBe(500);
    expect(error.message).toBe("HTTP 500");
  });

  it("classifies a failed fetch as NetworkError", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn().mockRejectedValue(
        new TypeError("Failed to fetch"),
      ),
    );

    await expect(
      apiFetch("/api/restrictions"),
    ).rejects.toBeInstanceOf(NetworkError);
  });

  it("does not classify an aborted request as offline", async () => {
    const controller = new AbortController();

    controller.abort();

    const abortError = new DOMException(
      "Aborted",
      "AbortError",
    );

    vi.stubGlobal(
      "fetch",
      vi.fn().mockRejectedValue(abortError),
    );

    await expect(
      apiFetch("/api/restrictions", {
        signal: controller.signal,
      }),
    ).rejects.toBe(abortError);
  });

  it("requests fresh server data", async () => {
    const fetchMock = vi.fn().mockResolvedValue(
      new Response("[]", { status: 200 }),
    );

    vi.stubGlobal("fetch", fetchMock);

    await apiFetch("/api/restrictions");

    expect(fetchMock).toHaveBeenCalledWith(
      "/api/restrictions",
      expect.objectContaining({
        cache: "no-store",
      }),
    );
  });
});
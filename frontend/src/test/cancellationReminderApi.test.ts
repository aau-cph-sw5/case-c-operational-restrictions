import { afterEach, describe, expect, it, vi } from "vitest";
import { getCancellationAwareness } from "../services/restrictionApi";

const status = {
  signerId: "signer-1",
  signerName: "Test Signer",
  status: "Pending",
  reason: null,
  recordedByUserId: null,
  recordedByName: null,
  recordedAt: null,
};

describe("MET-C-020 cancellation reminder API", () => {
  afterEach(() => {
    vi.unstubAllGlobals();
    localStorage.clear();
  });

  it("maps the reminder schedule from the backend", async () => {
    localStorage.setItem("accessToken", "test-token");

    const fetchMock = vi.fn().mockResolvedValue({
      ok: true,
      json: async () => [
        {
          ...status,
          lastReminderAt: "2026-12-02T10:00:00Z",
          nextReminderAt: "2026-12-02T11:00:00Z",
          reminderIntervalMinutes: 60,
        },
      ],
    } as Response);

    vi.stubGlobal("fetch", fetchMock);

    const result = await getCancellationAwareness("restriction-1");

    expect(fetchMock.mock.calls[0][0]).toBe(
      "/api/restrictions/restriction-1/cancellation-awareness",
    );

    expect(result[0]).toMatchObject({
      signerId: "signer-1",
      status: "Pending",
      lastReminderAt: "2026-12-02T10:00:00Z",
      nextReminderAt: "2026-12-02T11:00:00Z",
      reminderIntervalMinutes: 60,
    });
  });

  it("remains compatible with records without a reminder schedule", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn().mockResolvedValue({
        ok: true,
        json: async () => [status],
      } as Response),
    );

    const result = await getCancellationAwareness("restriction-1");

    expect(result[0]).toMatchObject({
      lastReminderAt: null,
      nextReminderAt: null,
      reminderIntervalMinutes: null,
    });
  });

  it("preserves a completed confirmation without a next reminder", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn().mockResolvedValue({
        ok: true,
        json: async () => [
          {
            ...status,
            status: "Confirmed",
            lastReminderAt: "2026-12-02T10:00:00Z",
            nextReminderAt: null,
            reminderIntervalMinutes: 60,
          },
        ],
      } as Response),
    );

    const result = await getCancellationAwareness("restriction-1");

    expect(result[0]).toMatchObject({
      status: "Confirmed",
      lastReminderAt: "2026-12-02T10:00:00Z",
      nextReminderAt: null,
      reminderIntervalMinutes: 60,
    });
  });
});

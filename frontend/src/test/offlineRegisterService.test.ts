import {
  afterEach,
  beforeEach,
  describe,
  expect,
  it,
  vi,
} from "vitest";
import {
  loadOfflineRegister,
} from "../services/offlineRegisterService";
import {
  NetworkError,
} from "../services/apiFetch";
import {
  clearRegisterCache,
  readRegisterCache,
} from "../lib/restrictionCache";
import type {
  RestrictionDto,
} from "../types/restrictionDto";

const mocks = vi.hoisted(() => ({
  getOverviewRestrictions: vi.fn(),
  getRestrictionById: vi.fn(),
  getSignatureStatuses: vi.fn(),
}));

vi.mock("../services/overviewApi", () => ({
  getOverviewRestrictions:
    mocks.getOverviewRestrictions,
}));

vi.mock("../services/restrictionApi", () => ({
  getRestrictionById:
    mocks.getRestrictionById,
  getSignatureStatuses:
    mocks.getSignatureStatuses,
}));

const overviewItem = {
  id: "version-1",
  referenceId: "REF-1",
  title: "Speed restriction",
  date: "2026-11-29 10:00:00",
  signed: false,
  statusKey: "aktiv",
  category: "aktiv",
};

const detail: RestrictionDto = {
  id: "version-1",
  originatorUserId: "user-1",
  status: "Active",
  startDate: "2026-11-29 08:00:00",
  endDate: "2026-12-01 18:00:00",
  restrictionDescription: "Speed limit 40 km/h",
  signatures: [],
};

function setOnline(online: boolean) {
  vi.spyOn(
    window.navigator,
    "onLine",
    "get",
  ).mockReturnValue(online);
}

describe("MET-C-026 offline register service", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    clearRegisterCache();

    setOnline(true);

    mocks.getOverviewRestrictions
      .mockResolvedValue([overviewItem]);

    mocks.getRestrictionById
      .mockResolvedValue(detail);

    mocks.getSignatureStatuses
      .mockResolvedValue([]);
  });

  afterEach(() => {
    clearRegisterCache();
    vi.restoreAllMocks();
  });

  it("loads fresh data from the server", async () => {
    const result =
      await loadOfflineRegister("user-1");

    expect(result.source).toBe("server");
    expect(result.isReadOnly).toBe(false);
    expect(result.lastSyncedAt).not.toBeNull();

    expect(result.data?.restrictions)
      .toHaveLength(1);

    expect(
      readRegisterCache("user-1"),
    ).not.toBeNull();
  });

  it("returns the local copy when offline", async () => {
    await loadOfflineRegister("user-1");

    setOnline(false);

    mocks.getOverviewRestrictions.mockClear();

    const result =
      await loadOfflineRegister("user-1");

    expect(result.source).toBe("cache");
    expect(result.isReadOnly).toBe(true);

    expect(result.data?.restrictions[0].id)
      .toBe("version-1");

    expect(
      mocks.getOverviewRestrictions,
    ).not.toHaveBeenCalled();
  });

  it("keeps restriction details available offline", async () => {
    await loadOfflineRegister("user-1");

    setOnline(false);

    const result =
      await loadOfflineRegister("user-1");

    expect(
      result.data?.details["version-1"]
        .restrictionDescription,
    ).toBe("Speed limit 40 km/h");
  });

  it("preserves the synchronization timestamp offline", async () => {
    const onlineResult =
      await loadOfflineRegister("user-1");

    setOnline(false);

    const offlineResult =
      await loadOfflineRegister("user-1");

    expect(offlineResult.lastSyncedAt)
      .toBe(onlineResult.lastSyncedAt);
  });

  it("returns no data when offline without a cache", async () => {
    setOnline(false);

    const result =
      await loadOfflineRegister("user-1");

    expect(result.source).toBe("none");
    expect(result.data).toBeNull();
    expect(result.lastSyncedAt).toBeNull();
    expect(result.isReadOnly).toBe(true);
  });

  it("uses the cache when the server is unreachable", async () => {
    await loadOfflineRegister("user-1");

    mocks.getOverviewRestrictions
      .mockRejectedValue(new NetworkError());

    const result =
      await loadOfflineRegister("user-1");

    expect(result.source).toBe("cache");
    expect(result.isReadOnly).toBe(true);
  });

  it("does not bypass authorization errors", async () => {
    await loadOfflineRegister("user-1");

    mocks.getOverviewRestrictions
      .mockRejectedValue(
        Object.assign(
          new Error("Forbidden"),
          { status: 403 },
        ),
      );

    await expect(
      loadOfflineRegister("user-1"),
    ).rejects.toThrow("Forbidden");

    expect(
      readRegisterCache("user-1"),
    ).toBeNull();
  });

  it("rejects mixed restriction versions", async () => {
    mocks.getRestrictionById.mockResolvedValue({
      ...detail,
      id: "version-2",
    });

    await expect(
      loadOfflineRegister("user-1"),
    ).rejects.toThrow(
      "Restriction changed during synchronization.",
    );

    expect(
      readRegisterCache("user-1"),
    ).toBeNull();
  });

  it("refreshes the local copy after reconnect", async () => {
    await loadOfflineRegister("user-1");

    setOnline(false);

    const offlineResult =
      await loadOfflineRegister("user-1");

    expect(
      offlineResult.data?.restrictions[0].id,
    ).toBe("version-1");

    setOnline(true);

    mocks.getOverviewRestrictions
      .mockResolvedValue([
        {
          ...overviewItem,
          id: "version-2",
        },
      ]);

    mocks.getRestrictionById
      .mockResolvedValue({
        ...detail,
        id: "version-2",
      });

    const onlineResult =
      await loadOfflineRegister("user-1");

    expect(onlineResult.source).toBe("server");
    expect(onlineResult.isReadOnly).toBe(false);

    expect(
      onlineResult.data?.restrictions[0].id,
    ).toBe("version-2");
  });

  it("preserves the previous cache if synchronization fails", async () => {
    await loadOfflineRegister("user-1");

    const previousCache =
      readRegisterCache("user-1");

    mocks.getRestrictionById
      .mockRejectedValue(new NetworkError());

    const result =
      await loadOfflineRegister("user-1");

    expect(result.source).toBe("cache");

    expect(
      readRegisterCache("user-1"),
    ).toEqual(previousCache);
  });
});
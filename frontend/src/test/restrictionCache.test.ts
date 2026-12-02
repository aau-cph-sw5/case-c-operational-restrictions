import {
  afterEach,
  beforeEach,
  describe,
  expect,
  it,
  vi,
} from "vitest";

import {
  saveRegisterCache,
  readRegisterCache,
  clearRegisterCache,
} from "../lib/restrictionCache";

import type {
  RegisterSnapshot,
} from "../types/offlineRegister";

const snapshot: RegisterSnapshot = {
  restrictions: [
    {
      id: "active-1",
      referenceId: "REF-1",
      title: "Active restriction",
      date: "2026-11-29 10:00:00",
      signed: false,
      statusKey: "aktiv",
      category: "aktiv",
    },
    {
      id: "draft-1",
      referenceId: "",
      title: "Draft restriction",
      date: "2026-11-29 10:00:00",
      signed: false,
      statusKey: "kladde",
      category: "kladde",
    },
  ],
  details: {},
  signatureStatuses: {},
};

describe("MET-C-026 restriction cache", () => {
  beforeEach(() => {
    clearRegisterCache();
    vi.useFakeTimers();

    vi.setSystemTime(
      new Date("2026-11-29T10:00:00.000Z"),
    );
  });

  afterEach(() => {
    clearRegisterCache();
    vi.useRealTimers();
  });

  it("returns null when no cache exists", () => {
    expect(
      readRegisterCache("user-1"),
    ).toBeNull();
  });

  it("stores active restrictions and drafts", () => {
    saveRegisterCache("user-1", snapshot);

    const cached = readRegisterCache("user-1");

    expect(cached?.data.restrictions).toHaveLength(2);

    expect(
      cached?.data.restrictions.map((restriction) => restriction.id),
    ).toEqual(["active-1", "draft-1"]);
  });

  it("stores the last synchronization time", () => {
    saveRegisterCache("user-1", snapshot);

    expect(
      readRegisterCache("user-1")?.lastSyncedAt,
    ).toBe("2026-11-29T10:00:00.000Z");
  });

  it("does not update the timestamp when reading", () => {
    saveRegisterCache("user-1", snapshot);

    vi.setSystemTime(
      new Date("2026-11-29T11:00:00.000Z"),
    );

    expect(
      readRegisterCache("user-1")?.lastSyncedAt,
    ).toBe("2026-11-29T10:00:00.000Z");
  });

  it("updates the timestamp after a new sync", () => {
    saveRegisterCache("user-1", snapshot);

    vi.setSystemTime(
      new Date("2026-11-29T11:00:00.000Z"),
    );

    saveRegisterCache("user-1", snapshot);

    expect(
      readRegisterCache("user-1")?.lastSyncedAt,
    ).toBe("2026-11-29T11:00:00.000Z");
  });

  it("does not expose another user's cache", () => {
    saveRegisterCache("user-1", snapshot);

    expect(
      readRegisterCache("user-2"),
    ).toBeNull();
  });

  it("clears the cache", () => {
    saveRegisterCache("user-1", snapshot);

    clearRegisterCache();

    expect(
      readRegisterCache("user-1"),
    ).toBeNull();
  });

  it("protects cached data against external mutation", () => {
    saveRegisterCache("user-1", snapshot);

    const cached = readRegisterCache("user-1");

    cached!.data.restrictions.length = 0;

    expect(
      readRegisterCache("user-1")?.data.restrictions,
    ).toHaveLength(2);
  });
});
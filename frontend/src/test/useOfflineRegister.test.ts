import {
  act,
  renderHook,
  waitFor,
} from "@testing-library/react";
import {
  beforeEach,
  describe,
  expect,
  it,
  vi,
} from "vitest";
import {
  useOfflineRegister,
} from "../hooks/useOfflineRegister";
import type {
  OfflineRegisterState,
} from "../types/offlineRegister";




const mocks = vi.hoisted(() => ({
  getCachedRegister: vi.fn(),
  loadOfflineRegister: vi.fn(),
}));

vi.mock("../services/offlineRegisterService", () => ({
  getCachedRegister: mocks.getCachedRegister,
  loadOfflineRegister: mocks.loadOfflineRegister,
}));

const serverState: OfflineRegisterState = {
  data: {
    restrictions: [],
    details: {},
    signatureStatuses: {},
  },
  source: "server",
  lastSyncedAt: "2026-11-29 10:00:00",
  isReadOnly: false,
};

const cacheState: OfflineRegisterState = {
  ...serverState,
  source: "cache",
  isReadOnly: true,
};

describe("MET-C-026 useOfflineRegister", () => {
  beforeEach(() => {
    vi.resetAllMocks();

    mocks.getCachedRegister
      .mockReturnValue(cacheState);

    mocks.loadOfflineRegister
      .mockResolvedValue(serverState);
  });

  it("loads server data on mount", async () => {
    const { result } = renderHook(() =>
      useOfflineRegister("user-1"),
    );

    await waitFor(() => {
      expect(result.current.loading).toBe(false);
    });

    expect(result.current.source).toBe("server");
    expect(result.current.isReadOnly).toBe(false);
  });

  it("switches to read-only cache on disconnect", async () => {
    const { result } = renderHook(() =>
      useOfflineRegister("user-1"),
    );

    await waitFor(() => {
      expect(result.current.source).toBe("server");
    });

    act(() => {
      window.dispatchEvent(new Event("offline"));
    });

    expect(result.current.source).toBe("cache");
    expect(result.current.isReadOnly).toBe(true);

    expect(result.current.lastSyncedAt)
      .toBe(serverState.lastSyncedAt);
  });

  it("synchronizes again when reconnecting", async () => {
    const { result } = renderHook(() =>
      useOfflineRegister("user-1"),
    );

    await waitFor(() => {
      expect(result.current.source).toBe("server");
    });

    act(() => {
      window.dispatchEvent(new Event("offline"));
    });

    mocks.loadOfflineRegister.mockResolvedValue({
      ...serverState,
      lastSyncedAt: "2026-11-29 11:00:00",
    });

    act(() => {
      window.dispatchEvent(new Event("online"));
    });

    await waitFor(() => {
      expect(result.current.lastSyncedAt)
        .toBe("2026-11-29 11:00:00");
    });

    expect(result.current.source).toBe("server");
    expect(result.current.isReadOnly).toBe(false);
  });

  it("does not load a register without a user", async () => {
    const { result } = renderHook(() =>
      useOfflineRegister(undefined),
    );

    await waitFor(() => {
      expect(result.current.loading).toBe(false);
    });

    expect(result.current.data).toBeNull();
    expect(result.current.isReadOnly).toBe(true);

    expect(
      mocks.loadOfflineRegister,
    ).not.toHaveBeenCalled();
  });

  it("removes event listeners on unmount", async () => {
    const { result, unmount } = renderHook(() =>
      useOfflineRegister("user-1"),
    );

    await waitFor(() => {
      expect(result.current.loading).toBe(false);
    });

    unmount();

    mocks.loadOfflineRegister.mockClear();

    window.dispatchEvent(new Event("online"));

    expect(
      mocks.loadOfflineRegister,
    ).not.toHaveBeenCalled();
  });
});
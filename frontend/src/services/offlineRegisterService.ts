
import { getOverviewRestrictions } from "./overviewApi";
import {
  getRestrictionById,
  getSignatureStatuses,
} from "./restrictionApi";
import { NetworkError } from "./apiFetch";
import {
  saveRegisterCache,
  readRegisterCache,
  clearRegisterCache,
} from "../lib/restrictionCache";
import { isRestrictionApiError } from "../types/restrictionApiError";
import type {
  OfflineRegisterState,
  RegisterSnapshot,
} from "../types/offlineRegister";

export function getCachedRegister(
  userId: string,
): OfflineRegisterState {
  const cached = readRegisterCache(userId);

  if (!cached) {
    return {
      data: null,
      source: "none",
      lastSyncedAt: null,
      isReadOnly: true,
    };
  }

  return {
    data: cached.data,
    source: "cache",
    lastSyncedAt: cached.lastSyncedAt,
    isReadOnly: true,
  };
}

async function fetchRegisterSnapshot(
  signal?: AbortSignal,
): Promise<RegisterSnapshot> {
  const restrictions = await getOverviewRestrictions(signal);

  // Cache details for active restrictions and drafts.
  const offlineReadableRestrictions = restrictions.filter(
    (restriction) =>
      restriction.category === "aktiv" ||
      restriction.category === "kladde",
  );

  const entries = await Promise.all(
    offlineReadableRestrictions.map(async (restriction) => {
      const detail = await getRestrictionById(
        restriction.id,
        signal,
      );

      if (detail.id !== restriction.id) {
        throw new Error(
          "Restriction changed during synchronization.",
        );
      }

      const statuses = await getSignatureStatuses(
        detail.id,
        signal,
      );

      return {
        id: detail.id,
        detail,
        statuses,
      };
    }),
  );

  return {
    // Keep every restriction in the overview.
    restrictions,

    details: Object.fromEntries(
      entries.map((entry) => [
        entry.id,
        entry.detail,
      ]),
    ),

    signatureStatuses: Object.fromEntries(
      entries.map((entry) => [
        entry.id,
        entry.statuses,
      ]),
    ),
  };
}

export async function loadOfflineRegister(
  userId: string,
  signal?: AbortSignal,
): Promise<OfflineRegisterState> {
  signal?.throwIfAborted();

  if (!navigator.onLine) {
    return getCachedRegister(userId);
  }

  try {
    const data = await fetchRegisterSnapshot(signal);

    signal?.throwIfAborted();

    const cached = saveRegisterCache(userId, data);

    return {
      data,
      source: "server",
      lastSyncedAt: cached.lastSyncedAt,
      isReadOnly: false,
    };
  } catch (error) {
    signal?.throwIfAborted();

    if (isRestrictionApiError(error)) {
      if (
        error.status === 401 ||
        error.status === 403
      ) {
        clearRegisterCache();
      }

      throw error;
    }

    if (error instanceof NetworkError) {
      return getCachedRegister(userId);
    }

    throw error;
  }
}

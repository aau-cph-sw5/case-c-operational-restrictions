
import type {
  CachedRegister,
  RegisterSnapshot,
} from "../types/offlineRegister";

let cachedRegister: CachedRegister | null = null;

export function saveRegisterCache(
  userId: string,
  data: RegisterSnapshot,
): CachedRegister {
  // Keep all restrictions in the offline overview.
  const restrictions = data.restrictions;

  // Keep details and signature statuses for restrictions
  // that are available for offline reading.
  const ids = new Set(
    restrictions
      .filter(
        (restriction) =>
          restriction.category === "aktiv" ||
          restriction.category === "kladde",
      )
      .map((restriction) => restriction.id),
  );

  const details = Object.fromEntries(
    Object.entries(data.details).filter(
      ([id]) => ids.has(id),
    ),
  );

  const signatureStatuses = Object.fromEntries(
    Object.entries(data.signatureStatuses).filter(
      ([id]) => ids.has(id),
    ),
  );

  const entry: CachedRegister = {
    userId,
    lastSyncedAt: new Date().toISOString(),
    data: {
      restrictions,
      details,
      signatureStatuses,
    },
  };

  cachedRegister = structuredClone(entry);

  return structuredClone(entry);
}

export function readRegisterCache(
  userId: string,
): CachedRegister | null {
  if (
    !cachedRegister ||
    cachedRegister.userId !== userId
  ) {
    return null;
  }

  return structuredClone(cachedRegister);
}

export function clearRegisterCache(): void {
  cachedRegister = null;
}

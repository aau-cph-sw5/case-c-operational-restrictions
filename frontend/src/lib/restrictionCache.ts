import type {
  CachedRegister,
  RegisterSnapshot,
} from "../types/offlineRegister";

let cachedRegister: CachedRegister | null = null;

export function saveRegisterCache(
  userId: string,
  data: RegisterSnapshot,
): CachedRegister {
  // Only restrictions in the active category
  // are available for offline reading.
  const restrictions = data.restrictions.filter(
    (restriction) =>
      restriction.category === "aktiv",
  );

  const ids = new Set(
    restrictions.map((restriction) => restriction.id),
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
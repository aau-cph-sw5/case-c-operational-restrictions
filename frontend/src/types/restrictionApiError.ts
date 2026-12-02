export interface RestrictionApiError extends Error {
  status: number;
  code?: string;
  latestVersionId?: string;
}

export function isRestrictionApiError(
  error: unknown,
): error is RestrictionApiError {
  return (
    error instanceof Error &&
    "status" in error &&
    typeof error.status === "number"
  );
}

export function isStaleVersionError(
  error: unknown,
): error is RestrictionApiError {
  return (
    isRestrictionApiError(error) &&
    error.status === 409 &&
    error.code === "STALE_VERSION"
  );
}

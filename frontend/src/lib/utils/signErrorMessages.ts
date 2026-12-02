import type {
  CancellationStep,
} from "@/hooks/useRestrictionPermissions.ts";
import {
  restrictionTexts as t,
} from "@/lib/restrictionTexts.ts";
import {
  isRestrictionApiError,
  isStaleVersionError,
} from "@/types/restrictionApiError.ts";
import {
  NetworkError,
} from "@/services/apiFetch.ts";



// MET-C-026: explain why an outdated restriction version cannot be signed.
const staleVersionMessage =
  "Driftsrestriktionen er blevet ændret. " +
  "Læs den nyeste version, før du underskriver.";

// MET-C-026: a lost response does not prove that the server rejected the signature.
const unconfirmedSigningMessage =
  "Signeringen kunne ikke bekræftes. " +
  "Resultatet skal kontrolleres, når " +
  "forbindelsen er gendannet.";

function degradedSigningErrorMessage(
  error: unknown,
): string | undefined {
  if (isStaleVersionError(error)) {
    return staleVersionMessage;
  }

  if (
    error instanceof NetworkError ||
    (isRestrictionApiError(error) &&
      error.status >= 500)
  ) {
    return unconfirmedSigningMessage;
  }

  return undefined;
}

export function signErrorMessage(
  error: unknown,
): string {
  const degradedMessage =
    degradedSigningErrorMessage(error);

  if (degradedMessage) {
    return degradedMessage;
  }

  if (isRestrictionApiError(error)) {
    switch (error.status) {
      case 400:
        return t.signBadRequest;
      case 403:
        return t.signForbidden;
      case 404:
        return t.notFound;
      case 409:
        return t.signConflict;
      case 401:
        return t.sessionExpired;
    }
  }

  return t.signFailed;
}

// Same status mapping as signErrorMessage,
// but for the control room supervisor's sign-for-implementation endpoint.
export function signForImplementationErrorMessage(
  error: unknown,
): string {
  const degradedMessage =
    degradedSigningErrorMessage(error);

  if (degradedMessage) {
    return degradedMessage;
  }

  if (isRestrictionApiError(error)) {
    switch (error.status) {
      case 403:
        return t.signForImplementationForbidden;
      case 404:
        return t.notFound;
      case 409:
        return t.signForImplementationConflict;
      case 401:
        return t.sessionExpired;
    }
  }

  return t.signFailed;
}

export function approveErrorMessage(
  error: unknown,
): string {
  const degradedMessage =
    degradedSigningErrorMessage(error);

  if (degradedMessage) {
    return degradedMessage;
  }

  if (isRestrictionApiError(error)) {
    switch (error.status) {
      case 401:
        return t.sessionExpired;
      case 403:
        return t.approveForbidden;
      case 404:
        return t.notFound;
      case 409:
        return t.approveConflict;
    }
  }

  return t.approveFailed;
}

const cancellationErrorTexts: Record<
  CancellationStep,
  { forbidden: string; conflict: string }
> = {
  start: {
    forbidden: t.startCancellationForbidden,
    conflict: t.startCancellationConflict,
  },
  approve: {
    forbidden: t.approveCancellationForbidden,
    conflict: t.approveCancellationConflict,
  },
  takeOutOfForce: {
    forbidden: t.takeOutOfForceForbidden,
    conflict: t.takeOutOfForceConflict,
  },
};

export function cancellationErrorMessage(
  error: unknown,
  step: CancellationStep,
): string {
  const degradedMessage =
    degradedSigningErrorMessage(error);

  if (degradedMessage) {
    return degradedMessage;
  }

  if (isRestrictionApiError(error)) {
    switch (error.status) {
      case 401:
        return t.sessionExpired;
      case 403:
        return cancellationErrorTexts[step].forbidden;
      case 404:
        return t.notFound;
      case 409:
        return cancellationErrorTexts[step].conflict;
    }
  }

  return t.cancellationFailed;
}

export function cancellationAwarenessErrorMessage(
  error: unknown,
): string {
  if (isRestrictionApiError(error)) {
    switch (error.status) {
      case 400:
        return t.cancellationAwarenessReasonRequired;
      case 401:
      case 403:
        return t.cancellationAwarenessForbidden;
      case 404:
      case 409:
        return t.cancellationAwarenessConflict;
    }
  }

  return t.cancellationAwarenessFailed;
}
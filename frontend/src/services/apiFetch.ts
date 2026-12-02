import type {
  RestrictionApiError,
} from "../types/restrictionApiError";

// MET-C-026: a request failed because the server could not be reached.
export class NetworkError extends Error {
  constructor(
    message = "Could not connect to the server.",
  ) {
    super(message);
    this.name = "NetworkError";
  }
}

// Fetch fresh server data and distinguish connection failures from HTTP errors.

export async function apiFetch(
  input: RequestInfo | URL,
  init?: RequestInit,
): Promise<Response> {
  try {
    return await fetch(input, {
      ...init,
      cache: "no-store",
    });
  } catch (error) {
    if (
      error instanceof Error &&
      error.name === "AbortError"
    ) {
      throw error;
    }

    if (error instanceof TypeError) {
      throw new NetworkError();
    }

    throw error;
  }
}


// Preserve error details returned by the backend.
export async function readApiError(
  response: Response,
): Promise<RestrictionApiError> {
  let body: Record<string, unknown> = {};

  try {
    const parsed: unknown = await response.json();

    if (
      typeof parsed === "object" &&
      parsed !== null
    ) {
      body = parsed as Record<string, unknown>;
    }
  } catch {
    
  }

  const message =
    typeof body.error === "string"
      ? body.error
      : typeof body.detail === "string"
        ? body.detail
        : typeof body.message === "string"
          ? body.message
          : typeof body.title === "string"
            ? body.title
            : `HTTP ${response.status}`;

  const error: RestrictionApiError =
    Object.assign(new Error(message), {
      status: response.status,
    });

  if (typeof body.code === "string") {
    error.code = body.code;
  }

  if (typeof body.latestVersionId === "string") {
    error.latestVersionId = body.latestVersionId;
  }

  return error;
}
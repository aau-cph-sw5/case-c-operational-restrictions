// API:
// Raw HTTP calls to the .NET backend's restriction endpoints.
// Attaches the stored JWT and turns non-2xx responses into errors that carry
// the HTTP status, so the UI can show a message per status code.
import { normalizeStatus } from "../lib/restrictionStatus";
import type {
  CreateRestrictionRequest,
  RestrictionDto as CreatedRestrictionDto,
} from "../types/restriction";
import type { RestrictionApiError } from "../types/restrictionApiError";
import type {
  DeviceClass,
  RestrictionDto,
  SignatureDto,
  SigningAttemptStatusDto,
} from "../types/restrictionDto";
import { getAuthHeaders, getSigningHeaders } from "./authApi";
  RestrictionDto,
  CancellationAwarenessStatusDto,
  SignatureDto,
  SignatureStatusDto,
} from "../types/restrictionDto";
import { getStoredToken } from "./tokenStorage";

// 400 Bad Request so the UI can show every server message.
export class RestrictionValidationError extends Error {
  messages: string[];

  constructor(messages: string[]) {
    super(messages.join(" "));
    this.name = "RestrictionValidationError";
    this.messages = messages;
  }
}

// Reads ASP.NET ProblemDetails.
async function readValidationMessages(response: Response): Promise<string[]> {
  try {
    const body = await response.json();
    if (body?.errors && typeof body === "object") {
      const messages = Object.values(body.errors).flat() as string[];
      if (messages.length > 0) return messages;
    }
    if (typeof body?.detail === "string") return [body.detail];
    if (typeof body?.title === "string") return [body.title];
  } catch {
    // body was not JSON, fall through
  }
  return ["The server rejected the restriction as invalid."];
}

function createApiError(status: number, message: string): RestrictionApiError {
  return Object.assign(new Error(message), { status });
}

const deviceClasses: readonly string[] = [
  "Phone",
  "Tablet",
  "Desktop",
  "Unknown",
];

// Backend enum order for UserRole (Originator, Dom, Operator).
const numericRoles = ["Originator", "Dom", "Operator"];

function toSignature(raw: Record<string, unknown>): SignatureDto {
  const role = raw.signeeRole;
  return {
    signeeId: String(raw.signeeId ?? ""),
    signeeName: typeof raw.signeeName === "string" ? raw.signeeName : undefined,
    restrictionVersion:
      typeof raw.restrictionVersion === "number"
        ? raw.restrictionVersion
        : undefined,
    signeeRole:
      typeof role === "number"
        ? (numericRoles[role] ?? "Unknown")
        : String(role ?? "Unknown"),
    signedAt: String(raw.signedAt ?? ""),
    deviceClass:
      typeof raw.deviceClass === "string" &&
      deviceClasses.includes(raw.deviceClass)
        ? (raw.deviceClass as DeviceClass)
        : undefined,
  };
}

function toHistoryEntry(raw: Record<string, unknown>) {
  return {
    action: String(raw.action ?? ""),
    fromState: typeof raw.fromState === "string" ? raw.fromState : null,
    toState: String(raw.toState ?? ""),
    actorId: String(raw.actorId ?? ""),
    actorName: typeof raw.actorName === "string" ? raw.actorName : null,
    occurredAt: String(raw.occurredAt ?? ""),
  };
}

function toRestriction(raw: Record<string, unknown>): RestrictionDto {
  const signatures = Array.isArray(raw.signatures)
    ? raw.signatures
    : raw.originatorSignature
      ? [raw.originatorSignature]
      : [];

  return {
    id: String(raw.id ?? ""),
    title: typeof raw.title === "string" ? raw.title : undefined,
    originatorUserId: String(raw.originatorUserId ?? ""),
    status: normalizeStatus(raw.status ?? raw.state),
    reviewDescription:
      typeof raw.reviewDescription === "string" ? raw.reviewDescription : null,
    startDate: String(raw.startDate ?? ""),
    endDate: raw.endDate ? String(raw.endDate) : null,
    restrictionDescription: String(
      raw.restrictionDescription ?? raw.description ?? "",
    ),
    reference: raw.reference ? String(raw.reference) : null,
    situationDescription: raw.situationDescription
      ? String(raw.situationDescription)
      : undefined,
    cancellationDescription: raw.cancellationDescription
      ? String(raw.cancellationDescription)
      : undefined,
    signatures: signatures.map((s) =>
      toSignature(s as Record<string, unknown>),
    ),
    history: Array.isArray(raw.history)
      ? raw.history.map((entry) =>
          toHistoryEntry(entry as Record<string, unknown>),
        )
      : [],
  };
}

export async function createRestriction(
  request: CreateRestrictionRequest,
  token?: string,
): Promise<CreatedRestrictionDto> {
  const authToken = token ?? getStoredToken();
  const response = await fetch("/api/restrictions", {
    method: "POST",
    headers: {
      "Content-Type": "application/json",
      ...(authToken ? { Authorization: `Bearer ${authToken}` } : {}),
    },
    body: JSON.stringify(request),
  });

  if (response.status === 400) {
    throw new RestrictionValidationError(
      await readValidationMessages(response),
    );
  }

  if (!response.ok) {
    throw new Error(`Could not create restriction (HTTP ${response.status}).`);
  }

  return response.json();
}

// PUT /api/restrictions/{id}
// Updates a draft restriction in place of creating a new one. The backend
// stores the edit as a new version row and returns it.
export async function updateRestriction(
  id: string,
  request: CreateRestrictionRequest,
  token?: string,
): Promise<RestrictionDto> {
  const authToken = token ?? getStoredToken();
  const response = await fetch(`/api/restrictions/${encodeURIComponent(id)}`, {
    method: "PUT",
    headers: {
      "Content-Type": "application/json",
      ...(authToken ? { Authorization: `Bearer ${authToken}` } : {}),
    },
    body: JSON.stringify(request),
  });

  if (response.status === 400) {
    throw new RestrictionValidationError(
      await readValidationMessages(response),
    );
  }

  if (!response.ok) {
    throw createApiError(
      response.status,
      `Could not update restriction (HTTP ${response.status}).`,
    );
  }

  return toRestriction(await response.json());
}

// GET /api/restrictions/{id}
export async function getRestrictionById(id: string): Promise<RestrictionDto> {
  const response = await fetch(`/api/restrictions/${encodeURIComponent(id)}`, {
    headers: getAuthHeaders(),
  });

  if (!response.ok) {
    throw createApiError(response.status, `HTTP ${response.status}`);
  }

  return toRestriction(await response.json());
}

export async function getRestrictions(): Promise<RestrictionDto[]> {
  const response = await fetch("/api/restrictions", {
    headers: getAuthHeaders(),
  });

  if (!response.ok) {
    throw createApiError(response.status, `HTTP ${response.status}`);
  }

  const rawRestrictions: unknown = await response.json();
  if (!Array.isArray(rawRestrictions)) {
    throw new Error("The server returned an invalid restrictions list.");
  }

  return rawRestrictions.map((restriction) => {
    if (restriction === null || typeof restriction !== "object") {
      throw new Error("The server returned an invalid restriction.");
    }

    return toRestriction(restriction as Record<string, unknown>);
  });
}

// POST /api/restrictions/{id}/request-changes
// DOM returns a pending restriction to its originator with a mandatory comment.
// Resolves with the new ReturnedForChanges version.
export async function requestChanges(
  id: string,
  comment: string,
): Promise<RestrictionDto> {
  const response = await fetch(
    `/api/restrictions/${encodeURIComponent(id)}/request-changes`,
    {
      method: "POST",
      headers: { ...getAuthHeaders(), "Content-Type": "application/json" },
      body: JSON.stringify({ comment: comment.trim() }),
    },
  );

  if (!response.ok) {
    throw createApiError(response.status, `HTTP ${response.status}`);
  }

  return toRestriction(await response.json());
}

// POST /api/restrictions/{id}/approve
// Returns the signed restriction after it advances to implementation approval.
export async function approveRestriction(id: string): Promise<RestrictionDto> {
  const response = await fetch(
    `/api/restrictions/${encodeURIComponent(id)}/approve`,
    { method: "POST", headers: getAuthHeaders() },
  );

  if (!response.ok) {
    throw createApiError(response.status, `HTTP ${response.status}`);
  }

  return toRestriction(await response.json());
}

// POST /api/restrictions/{id}/sign
// Resolves with the updated restriction when the response body contains one,
// otherwise null (the caller then re-fetches the restriction).
export async function signRestriction(
  id: string,
  attemptKey?: string,
): Promise<RestrictionDto | null> {
  const response = await fetch(
    `/api/restrictions/${encodeURIComponent(id)}/sign`,
    { method: "POST", headers: getSigningHeaders(attemptKey) },
  );

  if (!response.ok) {
    throw createApiError(response.status, `HTTP ${response.status}`);
  }

  try {
    const body: unknown = await response.json();
    if (body && typeof body === "object" && "id" in body && "status" in body) {
      return toRestriction(body as Record<string, unknown>);
    }
  } catch {
    // Empty or non-JSON body: fall through.
  }

  return null;
}

// POST /api/restrictions/{id}/sign-for-implementation
export async function signForImplementation(
  id: string,
  attemptKey?: string,
): Promise<SignatureDto> {
  const response = await fetch(
    `/api/restrictions/${encodeURIComponent(id)}/sign-for-implementation`,
    { method: "POST", headers: getSigningHeaders(attemptKey) },
  );

  if (!response.ok) {
    throw createApiError(response.status, `HTTP ${response.status}`);
  }

  return toSignature((await response.json()) as Record<string, unknown>);
}

// GET /api/signature/attempts/{attemptKey}
// Used after a signing request got no usable answer: the server says whether
// that attempt left a signature. A signature either exists or it does not.
export async function getSigningAttemptStatus(
  attemptKey: string,
): Promise<SigningAttemptStatusDto> {
  const response = await fetch(
    `/api/signature/attempts/${encodeURIComponent(attemptKey)}`,
    { headers: getAuthHeaders() },
  );

  if (!response.ok) {
    throw createApiError(response.status, `HTTP ${response.status}`);
  }

  const body = (await response.json()) as Record<string, unknown>;
  const signed = body.status === "Signed";

  return {
    status: signed ? "Signed" : "NotSigned",
    signature:
      signed && body.signature
        ? toSignature(body.signature as Record<string, unknown>)
        : undefined,
  };
}
  return (await response.json()) as SignatureStatusDto[];
}

// POST to a cancellation step endpoint. Resolves with the updated
// restriction; the backend state machine refuses out-of-sequence steps with 409.
async function postRestrictionAction(
  id: string,
  action: string,
): Promise<RestrictionDto> {
  const response = await fetch(
    `/api/restrictions/${encodeURIComponent(id)}/${action}`,
    { method: "POST", headers: getAuthHeaders() },
  );

  if (!response.ok) {
    throw createApiError(response.status, `HTTP ${response.status}`);
  }

  return toRestriction(await response.json());
}

// POST /api/restrictions/{id}/cancel
// The originator signs to move an Active restriction to PendingCancellation.
export async function startCancellation(id: string): Promise<RestrictionDto> {
  return postRestrictionAction(id, "cancel");
}

// POST /api/restrictions/{id}/cancel/approve
// The Duty Operations Manager confirms the cause is resolved and signs.
export async function approveCancellation(id: string): Promise<RestrictionDto> {
  return postRestrictionAction(id, "cancel/approve");
}

// POST /api/restrictions/{id}/cancel/sign
// The Control Room Supervisor signs to take the restriction out of force.
export async function signCancellation(id: string): Promise<RestrictionDto> {
  return postRestrictionAction(id, "cancel/sign");
}

function toCancellationAwarenessStatus(
  raw: Record<string, unknown>,
): CancellationAwarenessStatusDto {
  const status = String(raw.status ?? "Pending");
  if (
    status !== "Pending" &&
    status !== "Confirmed" &&
    status !== "Unobtainable" &&
    status !== "NotTracked"
  ) {
    throw new Error(
      "The server returned an invalid cancellation awareness status.",
    );
  }

  return {
    signerId: String(raw.signerId ?? ""),
    signerName: String(raw.signerName ?? ""),
    status,
    reason: typeof raw.reason === "string" ? raw.reason : null,
    recordedByUserId:
      typeof raw.recordedByUserId === "string" ? raw.recordedByUserId : null,
    recordedByName:
      typeof raw.recordedByName === "string" ? raw.recordedByName : null,
    recordedAt: typeof raw.recordedAt === "string" ? raw.recordedAt : null,
  };
}

async function readCancellationAwarenessResponse(
  response: Response,
): Promise<CancellationAwarenessStatusDto[]> {
  const body: unknown = await response.json();
  if (!Array.isArray(body)) {
    throw new Error("The server returned invalid cancellation awareness data.");
  }

  return body.map((entry) => {
    if (entry === null || typeof entry !== "object") {
      throw new Error(
        "The server returned an invalid cancellation awareness record.",
      );
    }

    return toCancellationAwarenessStatus(entry as Record<string, unknown>);
  });
}

export async function getCancellationAwareness(
  id: string,
): Promise<CancellationAwarenessStatusDto[]> {
  const response = await fetch(
    `/api/restrictions/${encodeURIComponent(id)}/cancellation-awareness`,
    { headers: getAuthHeaders() },
  );

  if (!response.ok) {
    throw createApiError(response.status, `HTTP ${response.status}`);
  }

  return readCancellationAwarenessResponse(response);
}

export async function confirmCancellationAwareness(
  id: string,
): Promise<CancellationAwarenessStatusDto[]> {
  const response = await fetch(
    `/api/restrictions/${encodeURIComponent(id)}/cancellation-awareness/confirm`,
    { method: "POST", headers: getAuthHeaders() },
  );

  if (!response.ok) {
    throw createApiError(response.status, `HTTP ${response.status}`);
  }

  return readCancellationAwarenessResponse(response);
}

export async function markCancellationAwarenessUnobtainable(
  id: string,
  signerId: string,
  reason: string,
): Promise<CancellationAwarenessStatusDto[]> {
  const response = await fetch(
    `/api/restrictions/${encodeURIComponent(id)}/cancellation-awareness/unobtainable`,
    {
      method: "POST",
      headers: { ...getAuthHeaders(), "Content-Type": "application/json" },
      body: JSON.stringify({ signerId, reason }),
    },
  );

  if (!response.ok) {
    throw createApiError(response.status, `HTTP ${response.status}`);
  }

  return readCancellationAwarenessResponse(response);
}

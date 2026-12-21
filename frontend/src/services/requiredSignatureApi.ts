import { getAuthHeaders } from "./authApi";
import { normalizeStatus } from "../lib/restrictionStatus";
import type {
  RequiredSignatureDto,
  RequiredSignatureOverrideEventDto,
} from "../types/requiredSignature";
import type { RestrictionDto, SignatureDto } from "../types/restrictionDto";
import type { RestrictionApiError } from "../types/restrictionApiError";

function createApiError(status: number): RestrictionApiError {
  return Object.assign(new Error(`HTTP ${status}`), { status });
}

function toRestrictionDto(value: unknown): RestrictionDto {
  if (typeof value !== "object" || value === null || Array.isArray(value)) {
    throw new Error("The restriction response was invalid.");
  }
  const raw = value as Record<string, unknown>;
  const signatures = Array.isArray(raw.signatures)
    ? raw.signatures.filter(
        (signature): signature is Record<string, unknown> =>
          typeof signature === "object" &&
          signature !== null &&
          !Array.isArray(signature),
      )
    : [];
  const history = Array.isArray(raw.history)
    ? raw.history.filter(
        (event): event is Record<string, unknown> =>
          typeof event === "object" && event !== null && !Array.isArray(event),
      )
    : [];

  return {
    id: String(raw.id ?? ""),
    title: typeof raw.title === "string" ? raw.title : undefined,
    originatorUserId: String(raw.originatorUserId ?? ""),
    status: normalizeStatus(raw.status ?? raw.state),
    reviewDescription:
      typeof raw.reviewDescription === "string" ? raw.reviewDescription : null,
    startDate: String(raw.startDate ?? ""),
    endDate: typeof raw.endDate === "string" ? raw.endDate : null,
    restrictionDescription: String(raw.restrictionDescription ?? ""),
    reference: typeof raw.reference === "string" ? raw.reference : null,
    situationDescription:
      typeof raw.situationDescription === "string"
        ? raw.situationDescription
        : undefined,
    cancellationDescription:
      typeof raw.cancellationDescription === "string"
        ? raw.cancellationDescription
        : undefined,
    signatures: signatures.map((signature) => ({
      signeeId: String(signature.signeeId ?? ""),
      signeeName:
        typeof signature.signeeName === "string"
          ? signature.signeeName
          : undefined,
      restrictionVersion:
        typeof signature.restrictionVersion === "number"
          ? signature.restrictionVersion
          : undefined,
      signeeRole: String(signature.signeeRole ?? ""),
      signedAt: String(signature.signedAt ?? ""),
    })),
    history: history.map((event) => ({
      action: String(event.action ?? ""),
      fromState: typeof event.fromState === "string" ? event.fromState : null,
      toState: String(event.toState ?? ""),
      actorId: String(event.actorId ?? ""),
      occurredAt: String(event.occurredAt ?? ""),
    })),
  };
}

async function ensureSuccess(response: Response): Promise<void> {
  if (!response.ok) throw createApiError(response.status);
}

export async function getMyPendingRequiredSignatures(
  signal?: AbortSignal,
): Promise<RequiredSignatureDto[]> {
  const response = await fetch("/api/signature/required/me", {
    headers: getAuthHeaders(),
    cache: "no-store",
    signal,
  });
  await ensureSuccess(response);
  return response.json();
}

export async function openRequiredRestriction(
  requiresSignatureId: string,
): Promise<RestrictionDto> {
  const response = await fetch(
    `/api/signature/required/${encodeURIComponent(requiresSignatureId)}/open`,
    { method: "POST", headers: getAuthHeaders() },
  );
  await ensureSuccess(response);
  return toRestrictionDto(await response.json());
}

export async function signRequiredSignature(
  requiresSignatureId: string,
): Promise<SignatureDto> {
  const response = await fetch(
    `/api/signature/required/sign/${encodeURIComponent(requiresSignatureId)}`,
    { method: "POST", headers: getAuthHeaders() },
  );
  await ensureSuccess(response);
  return response.json();
}

export async function overrideRequiredSignatures(
  reason: string,
): Promise<RequiredSignatureOverrideEventDto> {
  const response = await fetch("/api/signature/required/override", {
    method: "POST",
    headers: {
      ...getAuthHeaders(),
      "Content-Type": "application/json",
    },
    body: JSON.stringify({ reason }),
  });
  await ensureSuccess(response);
  return response.json();
}

export async function getRequiredSignatureOverrides(): Promise<
  RequiredSignatureOverrideEventDto[]
> {
  const response = await fetch("/api/signature/required/overrides", {
    headers: getAuthHeaders(),
  });
  await ensureSuccess(response);
  return response.json();
}

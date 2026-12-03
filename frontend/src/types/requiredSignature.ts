export interface RequiredSignatureDto {
  requiresSignatureId: string;
  restrictionId: string;
  restrictionVersion: number;
  title: string;
  reference: string | null;
  startDate: string;
  endDate: string | null;
}

export interface RequiredSignatureOverrideEventDto {
  id: string;
  actorId: string;
  actorRole: string;
  occurredAt: string;
  reason: string;
  pendingCount: number;
  pendingRestrictionIds: string[];
}

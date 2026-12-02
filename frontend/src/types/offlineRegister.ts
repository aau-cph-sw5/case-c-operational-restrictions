import type {
  DrItem,
} from "./overviewRestriction";
import type {
  RestrictionDto,
  SignatureStatusDto,
} from "./restrictionDto";


export type RegisterDataSource =
  | "server"
  | "cache"
  | "none";

export interface RegisterSnapshot {
  restrictions: DrItem[];
  details: Record<string, RestrictionDto>;
  signatureStatuses: Record<
    string,
    SignatureStatusDto[]
  >;
}

export interface CachedRegister {
  userId: string;
  data: RegisterSnapshot;
  lastSyncedAt: string;
}

export interface OfflineRegisterState {
  data: RegisterSnapshot | null;
  source: RegisterDataSource;
  lastSyncedAt: string | null;
  isReadOnly: boolean;
}

export interface OfflineRegisterResult
  extends OfflineRegisterState {
  loading: boolean;
  error: unknown;
}
import type {
  SignatureDto,
} from "./restrictionDto";

export interface SigningStatusDto {
  requestedVersionId: string;
  isLatestVersion: boolean;
  latestVersionId: string;
  latestVersion: number;
  state: number | string;
  mySignatures: SignatureDto[];
}


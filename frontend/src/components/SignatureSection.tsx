// COMPONENT:
// Reusable UI building blocks (e.g. Buttons, Cards)
import { formatLocalDash } from "../lib/dateFormat";
import { restrictionTexts as t } from "../lib/restrictionTexts";
import type { SignatureDto, SignatureStatusDto } from "../types/restrictionDto";
import { RestrictionInfoCard } from "./RestrictionInfoCard";
import { Badge } from "./ui/badge";
import { CheckCircle2, CircleX } from "lucide-react";

// Device class is evidence about how the signature was made; Unknown is not shown.
function deviceLabel(deviceClass: SignatureDto["deviceClass"]): string | null {
  switch (deviceClass) {
    case "Phone":
      return t.deviceClassPhone;
    case "Tablet":
      return t.deviceClassTablet;
    case "Desktop":
      return t.deviceClassDesktop;
    default:
      return null;
  }
}

interface SignatureSectionProps {
  signatures: SignatureDto[];
  // undefined = the status could not be fetched ("ukendt"); an empty array =
  // no required signatures apply to this restriction, so nothing is shown.
  signatureStatuses?: SignatureStatusDto[];
  isDraft: boolean;
  // Used as a display-name fallback when the signature only carries an id.
  knownUsers?: Record<string, string>;
}

export function SignatureSection({
  signatures,
  signatureStatuses,
  knownUsers = {},
  isDraft,
}: SignatureSectionProps) {
  return (
    <section aria-labelledby="signatures-heading" className="space-y-2">
      <div className="flex flex-wrap items-center gap-2">
        <h2
          id="signatures-heading"
          className="font-['Instrument_Sans',sans-serif] text-base font-bold text-[#6B6B6B]"
        >
          {t.signaturesHeading}
        </h2>
        {signatures.length === 0 && (
          <Badge
            variant="outline"
            className="h-auto border-[#EF7D00] bg-[#FEF3C7] px-3 py-0.5 font-['Inter_Variable','Inter',sans-serif] text-base text-[#EF7D00]"
          >
            {isDraft ? t.unsignedDraft : t.notSignedYet}
          </Badge>
        )}
      </div>

      {signatures.length > 0 && (
        <ul className="space-y-2">
          {signatures.map((signature) => (
            <li
              key={`${signature.signeeId}-${signature.signedAt}`}
              data-testid="signature-block"
            >
              <RestrictionInfoCard label={t.signedBy}>
                <p>
                  {signature.signeeName ??
                    knownUsers[signature.signeeId] ??
                    signature.signeeId}
                </p>
                <p className="mt-1 text-[20px] font-normal text-[#6B6B6B]">
                  {t.role}:{" "}
                  <span className="text-black">{signature.signeeRole}</span>
                </p>
                <p className="text-[20px] font-normal text-[#6B6B6B]">
                  {t.signedAt}:{" "}
                  <span className="text-black">
                    {formatLocalDash(signature.signedAt)}
                  </span>
                </p>
                {deviceLabel(signature.deviceClass) && (
                  <p
                    data-testid="signature-device"
                    className="text-[20px] font-normal text-[#6B6B6B]"
                  >
                    {t.signedFromDevice}:{" "}
                    <span className="text-black">
                      {deviceLabel(signature.deviceClass)}
                    </span>
                  </p>
                )}
              </RestrictionInfoCard>
            </li>
          ))}
        </ul>
      )}
      {signatureStatuses === undefined ? (
        <p className="mt-4 text-sm text-[#6B6B6B]">Underskriftsstatus ukendt</p>
      ) : signatureStatuses.length > 0 ? (
        <div className="mt-4 space-y-2 font-['Instrument_Sans',sans-serif]">
          <h3 className="text-base font-bold text-[#2563EB]">
            Påkrævede underskrifter
          </h3>

          {signatureStatuses.map((signature) => {
            const isSigned = signature.status === "CompletedSignature";

            return (
              <div
                key={signature.requiresSignatureId}
                className="flex items-center gap-3 rounded-lg border p-3"
              >
                {isSigned ? (
                  <CheckCircle2 className="size-5 text-green-600" />
                ) : (
                  <CircleX className="size-5 text-red-600" />
                )}

                <div className="flex-1">
                  <p className="font-semibold">{signature.signeeName}</p>
                  <p className="text-sm text-[#6B6B6B]">
                    {signature.signeeRole}
                  </p>
                </div>

                <Badge
                  variant="outline"
                  className={
                    isSigned
                      ? "border-green-600 text-green-700"
                      : "border-red-600 text-red-700"
                  }
                >
                  {isSigned ? "Underskrevet" : "Mangler"}
                </Badge>
              </div>
            );
          })}
        </div>
      ) : null}
    </section>
  );
}

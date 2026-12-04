import { RestrictionStatusBadge } from "@/components/RestrictionStatusBadge.tsx";
import { restrictionTexts as t } from "@/lib/restrictionTexts.ts";
import type { RestrictionDto } from "@/types/restrictionDto.ts";

export function RestrictionHeader({
  restriction,
}: {
  restriction: RestrictionDto;
}) {
  return (
    <header className="space-y-1">
      <p className="font-['Instrument_Sans',sans-serif] text-base font-bold text-[#2563EB]">
        {t.screenLabel}
      </p>
      <h1
        data-testid="restriction-header-title"
        className="font-['Instrument_Sans',sans-serif] text-2xl font-bold break-words text-black"
      >
        {restriction.title ?? restriction.id}
      </h1>
      <p className="font-['Instrument_Sans',sans-serif] text-base text-[#6B6B6B]">
        Ref: {restriction.reference ?? "—"}
      </p>
      <p
        data-testid="restriction-id"
        className="font-['Instrument_Sans',sans-serif] text-xs break-all text-[#6B6B6B]"
      >
        {t.idLabel}: {restriction.id}
      </p>
      <div className="pt-1">
        <RestrictionStatusBadge status={restriction.status} />
      </div>
    </header>
  );
}

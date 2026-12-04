// Date helpers for the restriction views.
// The backend serialises DateTime without a "Z" when Kind is Unspecified, so
// values without a timezone designator are treated as UTC, not local time.
const HAS_TIMEZONE = /(Z|[+-]\d{2}:?\d{2})$/i;

export function parseApiDate(value: string): Date {
  return new Date(HAS_TIMEZONE.test(value) ? value : `${value}Z`);
}

const pad = (n: number) => String(n).padStart(2, "0");

// YYYY-MM-DD HH:mm:ss UTC
export function formatUtc(value?: string | null): string {
  if (!value || value === "null") return "–";
  const date = parseApiDate(value);
  if (Number.isNaN(date.getTime())) return "Invalid date";

  return (
    `${date.getUTCFullYear()}-${pad(date.getUTCMonth() + 1)}-${pad(date.getUTCDate())} ` +
    `${pad(date.getUTCHours())}:${pad(date.getUTCMinutes())}:${pad(date.getUTCSeconds())} UTC`
  );
}

// "GMT+1" style offset of the browser timezone at the given instant, e.g.
// "GMT+1" (winter) / "GMT+2" (summer) for Europe/Copenhagen, "GMT+0" for UTC.
function gmtOffsetLabel(date: Date): string {
  const offsetMinutes = -date.getTimezoneOffset();
  const sign = offsetMinutes >= 0 ? "+" : "-";
  const abs = Math.abs(offsetMinutes);
  const hours = Math.floor(abs / 60);
  const minutes = abs % 60;
  return `GMT${sign}${hours}${minutes ? `:${pad(minutes)}` : ""}`;
}

// DD-MM-YYYY HH:mm:ss with browser-local time and GMT offset,
// e.g. "01-11-2026 09:00:00 GMT+1"
export function formatLocalDash(value?: string | null): string {
  if (!value || value === "null") return "–";
  const date = parseApiDate(value);
  if (Number.isNaN(date.getTime())) return "Invalid date";

  return (
    `${pad(date.getDate())}-${pad(date.getMonth() + 1)}-${date.getFullYear()} ` +
    `${pad(date.getHours())}:${pad(date.getMinutes())}:${pad(date.getSeconds())} ` +
    gmtOffsetLabel(date)
  );
}

// DD-MM-YYYY HH:mm:ss UTC, e.g. "22-10-2026 09:05:07 UTC". The backend stores
// dates as UTC, so the UTC day is the day that was entered.
export function formatDateTimeDash(value?: string | null): string {
  if (!value || value === "null") return "–";
  const date = parseApiDate(value);
  if (Number.isNaN(date.getTime())) return "Invalid date";

  return (
    `${pad(date.getUTCDate())}-${pad(date.getUTCMonth() + 1)}-${date.getUTCFullYear()} ` +
    `${pad(date.getUTCHours())}:${pad(date.getUTCMinutes())}:${pad(date.getUTCSeconds())} UTC`
  );
}

// DD/MM/YYYY in browser-local time, e.g. "22/10/2026"
export function formatDayMonthYear(value?: string | null): string {
  if (!value || value === "null") return "–";
  const date = parseApiDate(value);
  if (Number.isNaN(date.getTime())) return "Invalid date";

  return `${pad(date.getDate())}/${pad(date.getMonth() + 1)}/${date.getFullYear()}`;
}

// Browser-local time, e.g. "2026-10-22 14:30:00 GMT+2"
export function formatLocal(value?: string | null): string {
  if (!value || value === "null") return "–";
  const date = parseApiDate(value);
  if (Number.isNaN(date.getTime())) return "Invalid date";

  const time = new Intl.DateTimeFormat(undefined, {
    hour: "2-digit",
    minute: "2-digit",
    second: "2-digit",
    hour12: false,
    timeZoneName: "short",
  }).format(date);

  return (
    `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())} ` +
    time
  );
}

// HH:MM in local time
export function clockTimeNow() {
  const now = new Date();
  return `${pad(now.getHours())}:${pad(now.getMinutes())}`;
}

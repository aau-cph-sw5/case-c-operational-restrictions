import { describe, expect, it } from "vitest";
import {
  formatDateTimeDash,
  formatLocal,
  formatLocalDash,
  formatUtc,
  parseApiDate,
} from "../lib/dateFormat";

describe("dateFormat", () => {
  it("formats a UTC timestamp as YYYY-MM-DD HH:mm:ss UTC", () => {
    expect(formatUtc("2026-10-22T09:05:07Z")).toBe("2026-10-22 09:05:07 UTC");
  });

  it("treats timestamps without a timezone designator as UTC", () => {
    expect(parseApiDate("2026-10-22T09:05:07").toISOString()).toBe(
      "2026-10-22T09:05:07.000Z",
    );
    expect(formatUtc("2026-10-22T09:05:07.123456")).toBe(
      "2026-10-22 09:05:07 UTC",
    );
  });

  it("converts offsets to UTC", () => {
    expect(formatUtc("2026-10-22T11:05:07+02:00")).toBe(
      "2026-10-22 09:05:07 UTC",
    );
  });

  it("returns dash for null or undefined or empty dates", () => {
    expect(formatUtc(null)).toBe("–");
    expect(formatUtc(undefined)).toBe("–");
    expect(formatUtc("")).toBe("–");
    expect(formatLocal(null)).toBe("–");
    expect(formatLocal(undefined)).toBe("–");
    expect(formatDateTimeDash(null)).toBe("–");
    expect(formatDateTimeDash(undefined)).toBe("–");
    expect(formatLocalDash(null)).toBe("–");
    expect(formatLocalDash(undefined)).toBe("–");
  });

  it("formats a UTC timestamp as DD-MM-YYYY HH:mm:ss UTC", () => {
    expect(formatDateTimeDash("2026-11-01T08:00:00Z")).toBe(
      "01-11-2026 08:00:00 UTC",
    );
    expect(formatDateTimeDash("2026-10-22T23:30:05Z")).toBe(
      "22-10-2026 23:30:05 UTC",
    );
    // No timezone designator is treated as UTC, so the day does not shift.
    expect(formatDateTimeDash("2026-10-22T23:30:00")).toBe(
      "22-10-2026 23:30:00 UTC",
    );
  });

  it("formats local time as DD-MM-YYYY HH:mm:ss with a timezone name", () => {
    // The local date/time depends on the machine timezone, so build the
    // expectation from the same Date getters the formatter uses.
    const value = "2026-11-01T08:00:00Z";
    const date = parseApiDate(value);
    const pad = (n: number) => String(n).padStart(2, "0");
    const expectedPrefix = `${pad(date.getDate())}-${pad(
      date.getMonth() + 1,
    )}-${date.getFullYear()} ${pad(date.getHours())}:${pad(
      date.getMinutes(),
    )}:${pad(date.getSeconds())} `;

    const result = formatLocalDash(value);
    expect(result.startsWith(expectedPrefix)).toBe(true);
    // The GMT offset label is appended after the time.
    expect(result.slice(expectedPrefix.length)).toMatch(
      /^GMT[+-]\d+(:\d{2})?$/,
    );
  });
});

# ADR 0010. Automatically archive completed cancellations and retain them for five years, then destroy them

**Status.** Accepted
**Date.** 2026-12-02
**Deciders.** Case C backend team
**Related backlog items.** MET-C-023 (source story C8.1), depends on MET-C-015 and MET-C-021

## Context

MET-C-023 requires that a restriction whose cancellation is complete moves to
the archive without manual action, remains retrievable in full for five years,
and that what happens after five years is specified rather than left to
accumulate. The issue leaves one question open: after five years the record may
be destroyed or retained longer — an obligation to keep for five years and a
prohibition on keeping longer are different requirements, and Metro has not
answered. The audit trail (MET-C-021) is append-only, so any destruction path
must be a deliberate, documented exception rather than a side effect.

## Decision

> When the cancellation chain completes (the Control Room Supervisor's final
> signature takes the restriction out of force), the backend immediately moves
> the restriction to the `Archived` state in the same request, stamps
> `ArchivedAt` and `RetentionUntil = ArchivedAt + 5 years`, and records the
> archiving as a transition event in the append-only audit trail with the
> completing actor as the triggering event. A daily background worker
> (`RetentionWorker`) archives any completed cancellation the request path
> missed and hard-deletes every archived restriction chain whose
> `RetentionUntil` has passed — all versions, signatures, files, transition
> events, cancellation awareness records and notifications.

## Consequences

What becomes easier.

- Manual archiving disappears; the Safety Officer never has to remember to archive.
- The archive is a first-class query (`GET /api/restrictions/archived`) and every archived restriction stays fully retrievable by id, with history, for the whole retention period.
- Retention ends in destruction, so nothing accumulates past the obligation; the append-only audit trail is preserved intact until the record itself expires.

What becomes harder.

- The purge bypasses the append-only `SaveChanges` guard by issuing direct `DELETE` statements; that escape hatch exists only in `RetentionProcessor.PurgeChainAsync` and is documented here as the specified end of retention.
- If Metro later rules that records must be kept longer than five years, the purge worker must be disabled and `RetentionUntil` reinterpreted — the five-year destruction is the expensive-to-reverse commitment.

## Alternatives considered

**Retain indefinitely after five years.** Rejected: it leaves the open question answered with "keep forever", data accumulates without bound, and it contradicts the case's retention-obligation framing.

**Anonymize instead of destroy after five years.** Rejected for now: it keeps an audit shell but adds a pseudonymization pipeline the source story never asks for; destruction is simpler and matches "eventually destroyed" in the source context. Can be revisited when Metro answers the open question.

**Archive only via the background worker, not in the request path.** Rejected as the primary mechanism: a sweep-based archive can lag arbitrarily, so a completed cancellation would sit unarchived until the next tick. The worker remains as a safety net.

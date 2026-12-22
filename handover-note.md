# Handover note. Driftsrestriktioner (Operational Restrictions)

**Written by:** Group 4
**Date:** 2026-12-22
**For:** The 2027 cohort

Read this first, then the architecture decision records in `docs/adr/`, then the
tests, then the code.

---

## What is this product
This product is a system made to replace the current paper-based Operational Restriction (OR) system that Metro Service uses. It is a Progressive Web Application (PWA) that runs through a website, that can also be installed as a desktop/mobile application.
The PWA can be used to create and sign ORs. It is supposed to be used by different types of employees at Metro Service, with the different types of employees defined by a role. A user can login to the system, and each user has a role assigned: Originator, Duty Operations Manager (DOM), Control Room Supervisor (CRS), Operator and Betriebsleiter. The signatures required by each role during the creation and cancellation of ORs, can be found in the state diagram at `diagrams/MET-C-001.mmd`. Use the `Mermaid Preview` extension to see the diagram preview in VS Code.

This product is not finished! Features are missing and there are bugs. Read on.

## What works
| Item | What it does | Notes |
|---|---|---|
| MET-C-001 | The OR lifecycle is documented as an explicit state model in `diagrams/MET-C-001.mmd`. All states and transitions are defined and match the intended workflow. | Use the Mermaid Preview extension in VS Code to view it. |
| MET-C-002 | State machine with guarded transitions is implemented in `Backend/Lifecycle/RestrictionLifecycle.cs` and `RestrictionLifecycleService.cs`. Every transition declares its From state, To state, and guard conditions. Guards in `RestrictionGuard.cs` validate prerequisites before a transition is allowed. | The single entry point `TransitionAsync` in `OperationalRestrictionService` enforces that only the latest version can transition, preventing history forks. |
| MET-C-003 | Signature primitive records signee identity, role, timestamp (server UTC), and restriction version binding. Signatures are immutable (init-only properties). | See `docs/signature-scheme-limitations.md` for a full honesty table of what the signature does and does not prove. It is a simple electronic signature, not advanced/qualified. |
| MET-C-004 | Originators can create a new OR with all required fields (title, reference, situation description, restriction description, cancellation description, start/end dates) via both backend API (`RestrictionsController`) and frontend (`CreateRestrictionPage`). Drafts are private to their originator. | Backend endpoints in `RestrictionsController.cs`, frontend in `frontend/src/pages/CreateRestrictionPage.tsx`. |
| MET-C-006 | The originator can sign their own restriction, moving it from Draft to PendingDOMApproval. Also supports re-signing a ReturnedForChanges restriction straight back into the approval queue. | `SignOriginatorAndAdvanceToPendingApprovalAsync` in `OperationalRestrictionService.cs`. |
| MET-C-007 | DOM can return a restriction for changes with a written reason, and the originator is shown the requested-changes notice and can edit and resubmit. | `ReturnForChangesAsync` and `RequestedChangesNotice.tsx`. |
| MET-C-008 | DOM can review and sign approval, moving the restriction from PendingDOMApproval to Approved then to PendingControlRoomSupervisorApproval. Self-approval (originator approving their own restriction) is blocked. | `ApproveRestrictionAsync` in `OperationalRestrictionService.cs`. |
| MET-C-009 | CRS signs for implementation, moving the restriction to Active. At this moment the set of operators required to sign is determined (all at-work and off-work users) and recorded. | `SignControlRoomSupervisorApprovalAsync`. The operator set is fixed at activation time — see "Still blocked on Metro Service" for the open question this raises. |
| MET-C-011 | Operators are presented with a blocking gate (`RequiredSignaturesGate`) showing every active restriction they have not yet signed. Each must be opened before signing; no bulk sign-all. Live SSE updates refresh the gate without manual reload. An emergency override path exists with mandatory reason and audit logging. | Implemented in `frontend/src/components/RequiredSignatures/RequiredSignaturesGate.tsx`. |
| MET-C-013 | Signature completeness view shows who has signed and who has not, with timestamps displayed per operator. | `SignatureOverviewPage.tsx` and `SignatureCompletenessService.cs`. |
| MET-C-014 | Cancellation chain: originator starts cancellation, DOM approves, CRS takes the restriction out of force. Three linear signatures, each only valid from its declared From state. | See "What does not work" below — the operator sign-out step is in the wrong position in the sequence. |
| MET-C-015 | Implementation signers (operators who signed the original restriction) must confirm awareness of a cancellation. DOM can mark awareness as "unobtainable" with a reason. Tracked in `CancellationAwarenessRepository`. | `CancellationAwarenessPanel.tsx` in the frontend. See the sequence bug in "What does not work" below. |
| MET-C-016 | Register of restrictions in force: the overview page lists all active restrictions, refreshes on updates, and shows status badges. Out-of-force restrictions no longer appear. | `OverviewPage.tsx` and `GetActiveRestrictionsAsync`. |
| MET-C-017 | Signature completeness indicators are shown on each restriction, identifying missing signatures by role and person. | `SignatureCompletenessController.cs` and related DTOs. |
| MET-C-018 | Notification channel: in-app notifications are delivered and stored. Delivery guarantees are implemented via `NotificationDeliveryProcessor` and `NotificationDeliveryWorker`. | See ADR `0010-notification-channel.md`. |
| MET-C-019 | Notifications are connected to the audit trail: every state transition notifies the role the next step waits on, inside the same database transaction. Notifications are recorded as audit events (MET-C-021). | `NotificationService.NotifyRestrictionTransitionAsync`. |
| MET-C-020 | Cancellation confirmation notifications and reminders are sent to relevant roles when a cancellation is initiated or pending. | Implemented in `NotificationService.cs`. |
| MET-C-021 | Versioned audit trail: every restriction edit and state transition inserts a new version row instead of updating in place. Full history with actor names, timestamps, and from/to states is visible on the restriction detail page. | `RestrictionTransitionEventRepository` and the History section in `RestrictionDetailPage.tsx`. |
| MET-C-022 | Role-based access control: five roles (Originator, DOM, CRS, Operator, Betriebsleiter) with database-driven permissions. Endpoints are protected via `RequiresPermissionAttribute`. | `Backend/Authorization/` and ADR `0011-database-driven-roles-and-permissions.md`. |
| MET-C-023 | Automatic archiving and five-year retention fields exist on the restriction model (`ArchivedAt`, `RetentionUntil`). | The retention fields are in the DAL model; the automatic archiving worker was started (commit `7fb5432`) but not fully verified end-to-end. |
| MET-C-026 | Degraded behaviour: offline register caching and signing error handling for remote workers. The PWA caches the register locally. | Partially implemented — see "What was cut". |
| MET-C-037 | Mobile-first UI design: all screens designed for mobile viewport, notification layout and concrete interface design completed. | Design docs in `docs/design-decisions-report/` and `images/met-C-037-ab-*/`. |
| MET-C-041 | UML class diagram documenting the domain model (User, OperationalRestriction, Signature, etc.) in `diagrams/MET-C-041.mmd`. | |
| PWA / JWT auth | The app is a Progressive Web App with install support. Authentication uses JWT (14-day token lifetime). User invitation and set-password flows work end-to-end via email. | `frontend/src/hooks/usePwaInstall.ts`, `Backend/Services/Auth/JwtService.cs`, `InvitationsController.cs`. |
| Deployment | CI/CD pipelines via GitHub Actions deploy to dev/staging/main environments. Docker Compose with Traefik reverse proxy. | See ADR `0006` and `0007-Automate-server-bootstrapping`. |

## What does not work
| Item | What is wrong | How bad |
|---|---|---|
| MET-C-014 / MET-C-015 cancellation sequence | **The cancellation sequence is wrong.** The required order is: Originator signs for cancellation → DOM approves → CRS implements (takes OR out of force) → All Operators who originally read it sign out. The current implementation is: Originator signs for cancellation → All Operators sign out → DOM approves → CRS implements. In `OperationalRestrictionService.ControlRoomCancellationAfterAwarenessAsync`, the cancellation-awareness check (operator sign-out) is enforced as a prerequisite *before* the CRS can cancel, placing operator sign-out before DOM approval and CRS implementation. The state diagram in `diagrams/MET-C-001.mmd` shows the correct order (OutOfForce → AwaitingOperatorSignOut → Archived), but the code does not follow it. | **Critical.** This is the single most important bug to fix. It means operators are asked to sign out a restriction that has not yet been approved for cancellation, violating the workflow Metro Service requires. |
| MET-C-003 signature integrity | Signatures have no cryptographic hash, no hash chain, and no tamper evidence. Immutability is enforced only at the C# type level, not at the database level. The signed content is linked by ID only — no hash of what was displayed to the signer. | High for production use. See `docs/signature-scheme-limitations.md` for the full table. Acceptable for a student prototype, not for real safety documents. |
| MET-C-003 / ADR-0008 signing presence | Signing does not require re-authentication. A JWT issued up to 14 days ago can be used to sign. There is no proof the signer was present at the keyboard. | Medium. Documented in ADR `0009-no-re-authentication-for-signing.md` as a deliberate trade-off, but it is a known gap. |
| MET-C-009 operator set at activation | When a restriction becomes Active, the set of operators required to sign is fixed as all at-work and off-work users at that moment. Metro Service was never asked whether operators who join a later shift should also sign. | Medium. The assumption is in `SignControlRoomSupervisorApprovalAsync` (`GetAtWorkAndOffWorkUserIds`). See "Still blocked on Metro Service". |
| MET-C-010 remote signing | Remote signing from phone/tablet/remote desktop is only partially addressed. The PWA works on mobile browsers, but device-class recording on signatures, mid-signature connection-drop behaviour, and secure server-side version validation are not fully implemented. | Medium. |
| MET-C-023 archiving | The five-year retention fields exist in the data model, but the automatic archiving worker has not been verified end-to-end. No test proves a restriction is archived after its retention period. | Medium. |
| MET-C-026 degraded/offline | Offline register caching is partially implemented but not robust. If the connection drops mid-signature, behaviour is not fully specified or tested. | Low-Medium. |
| Guard placeholders | Several guards in `RestrictionGuard.cs` (`ControlRoomSupervisorSignatureIsFound`, `OperatorsAreAssigned`, all three cancellation signature guards) return `true` unconditionally with TODO comments. They look like they check something but do not. | Medium. The state machine's From-state checks are the real enforcement; the guards are decorative for these transitions. Do not trust them. |
| `sign-random` endpoint | `POST api/signature/sign-random` has no `[Authorize]` attribute and signs as the required signee without any logged-in user. It is marked temporary. | Must be removed or protected before real use. Documented in `docs/signature-scheme-limitations.md`. |

## What was cut, and why
| Item | Reason |
|---|---|
| MET-C-010 remote signing device-class recording and mid-signature drop handling | Blocked — Metro Service never answered how connection drops mid-signature should behave. Partially implemented as PWA offline caching. |
| MET-C-012 (operator sign-out during shift change specifics) | Ran out of sprints — the operator read-and-sign gate (MET-C-011) consumed most of sprint 5, leaving little time for shift-handover edge cases. |
| MET-C-024 through MET-C-028 | Not prioritized — lower-priority PBIs that did not fit into the six sprints. |
| Betriebsleiter override for departed operators | Documented in the state diagram note but not implemented as a distinct UI flow. The DOM "unobtainable" path in MET-C-015 partially covers it. |
| Email-based notification delivery (SMTP) | Notification infrastructure supports SMTP (`SmtpEmailService`) but it is not configured with real credentials. In-app notifications are the working channel. |

## Still blocked on Metro Service
| Item | The question | What we assumed | Where the assumption is |
|---|---|---|---|
| Operator set at activation (MET-C-009) | When a restriction comes into force, is the set of operators required to sign fixed at that moment, or does it include operators who join a later shift? | We assumed the set is fixed at activation time — all users with WorkingStatus AtWork or OffWork at that moment. | `SignControlRoomSupervisorApprovalAsync` in `Backend/Services/OperationalRestrictionService.cs` via `GetAtWorkAndOffWorkUserIds()`. |
| Signature legal standard (MET-C-003) | Which regulation governs signed operational restrictions, and does it require an advanced/qualified electronic signature? | We assumed a simple electronic signature (click-to-sign with JWT) is sufficient for a student prototype. | `docs/signature-scheme-limitations.md`, ADR `0009-no-re-authentication-for-signing.md`. |
| Notification channel (MET-C-018) | Should notifications go via email, SMS, push, or in-app only? | We assumed in-app notifications are sufficient; email delivery infrastructure exists but is not configured. | ADR `0010-notification-channel.md`, `NotificationService.cs`. |
| Betriebsleiter role scope | What exactly can the Betriebsleiter override? | We assumed they can overrule a departed operator's signature requirement during cancellation sign-out (per the note in `diagrams/MET-C-001.mmd`). Not fully implemented. | Note in `diagrams/MET-C-001.mmd` at AwaitingOperatorSignOut state. |
| Reference numbering scheme | Metro Service's two lines number restrictions differently (YYMMDD-NNNN vs DD-MM-YYYY-NNNN). Which scheme should the system use? | We implemented a free-text Reference field and did not enforce either format. | `Reference` field on `OperationalRestriction` DAL model; no validation. |

## Where the bodies are buried
- **`RestrictionGuard.cs` placeholder guards**: `ControlRoomSupervisorSignatureIsFound`, `OperatorsAreAssigned`, `OriginatorCancellationSignatureIsFound`, `DutyOperationsManagerCancellationSignatureIsFound`, and `ControlRoomCancellationSignatureIsFound` all `return true` with TODO comments. They look like enforcement but are not. The real enforcement is the From-state check in `RestrictionLifecycle.Transitions`. Signatures are not verified at transition time.
- **`ControlRoomCancellationAfterAwarenessAsync`** in `OperationalRestrictionService.cs`: this is where the cancellation sequence bug lives. The operator awareness check is a hard gate before CRS cancellation, but per the state diagram it should be a post-cancellation step. Fixing this requires reworking both the backend gate and the state machine transitions, not just moving a line.
- **Versioning in `CreateNextVersion`**: every transition creates a new row with copied signatures and files. This works but means the database grows fast — one row per signature per transition. There is no cleanup or compaction. Fine for a prototype, a problem at scale.
- **`sign-random` endpoint**: still present in `SignatureController.cs` without `[Authorize]`. It works by accident (no auth check) and must not survive to production.
- **JWT 14-day lifetime**: `JwtOptions.LifetimeDays = 14`. A token issued two weeks ago can sign. This "works" for usability but is a security gap documented in ADR-0008.
- **In-memory fallback in SignatureService**: if the database repository is not configured, some paths silently fall back. Check `OperationalRestrictionService` constructor — several dependencies are optional (`?`) and the code degrades silently rather than failing loudly.
- **SSE event broadcasting**: `RestrictionEventBroadcaster` uses Server-Sent Events to push live updates. It works, but reconnection behaviour after a dropped connection has not been tested rigorously.

## The three things we would do first

If we had more sprints, these are the three things we would prioritise doing next.

1. **Fix the cancellation sequence** (MET-C-014/MET-C-015): reorder the flow so that Originator signs for cancellation → DOM approves → CRS takes the OR out of force → operators sign out. This is the most critical correctness bug; Metro Service's workflow depends on this order.
2. **Run usability testing with Metro Service employees** (cross-cutting, touches MET-C-011, MET-C-016, MET-C-037): Metro Service employees have tested very few features, and none in practice. Prioritise getting feedback by having real operators use the PWA on their actual devices.
3. **Replace placeholder guards with real signature checks** (MET-C-002/MET-C-003): the guards in `RestrictionGuard.cs` that return `true` unconditionally should actually verify signature presence by role and type.

## Things we got wrong
- **Making the operator awareness gate a prerequisite for CRS cancellation** instead of a post-cancellation step: this is the root of the sequence bug. We modelled the state diagram correctly but implemented the gate in the wrong place. We should have written an end-to-end test that walks the full cancellation chain in the correct order before writing any individual step.
- **Leaving guard placeholders as `return true`**: we told ourselves we would come back and fill them in, and we did not. A guard that always passes is worse than no guard, because it creates false confidence. Next time, throw `NotImplementedException` instead.
- **Not asking Metro Service about the operator set question early enough** (MET-C-009): we discovered in sprint 6 that we had assumed the operator set is fixed at activation, and the question was flagged as blocking on the GitHub issue but never resolved. Asking in sprint 1 would have saved rework.
- **14-day JWT lifetime**: we set it for developer convenience during local testing and never revisited it. It should be hours, not days, especially for signing actions (see ADR-0008).
import { ErrorAlert } from "@/components/common/ErrorAlert.tsx";
import { ErrorPage } from "@/components/common/ErrorPage.tsx";
import { SuccessAlert } from "@/components/common/SuccessAlert.tsx";
import { BackButton } from "@/components/common/BackButton.tsx";
import { RequestedChangesNotice } from "@/components/RestrictionDetail/RequestedChangesNotice.tsx";
import { CancellationAwarenessPanel } from "@/components/RestrictionDetail/CancellationAwarenessPanel.tsx";
import { RestrictionActions } from "@/components/RestrictionDetail/RestrictionActions.tsx";
import { SigningOutcomeNotice } from "@/components/RestrictionDetail/SigningOutcomeNotice.tsx";
import { RestrictionDetails } from "@/components/RestrictionDetail/RestrictionDetails.tsx";
import { RestrictionHeader } from "@/components/RestrictionDetail/RestrictionHeader.tsx";
import { ReviewCommentCard } from "@/components/RestrictionDetail/ReviewCommentCard.tsx";
import { pageClasses } from "@/lib/pageLayout.ts";
import { loadErrorMessage } from "@/lib/utils/loadErrorMessage.ts";
import { requestChangesErrorMessage } from "@/lib/utils/requestChangesErrorMessage.ts";
import {
  approveErrorMessage,
  cancellationErrorMessage,
  cancellationAwarenessErrorMessage,
  signErrorMessage,
  signForImplementationErrorMessage,
} from "@/lib/utils/signErrorMessages.ts";
import { LoaderCircle } from "lucide-react";
import { useEffect, useState } from "react";
import { useLocation, useNavigate, useParams } from "react-router-dom";
import { SignatureSection } from "../components/SignatureSection";
import {
  type CancellationStep,
  useRestrictionPermissions,
} from "../hooks/useRestrictionPermissions";
import { useCurrentUser } from "../hooks/useCurrentUser";
import { useSigningAttempt } from "../hooks/useSigningAttempt";
import { useRestriction } from "../hooks/useRestriction";
import type {
  CancellationAwarenessStatusDto,
  SignatureStatusDto,
} from "../types/restrictionDto";
import { restrictionTexts as t } from "../lib/restrictionTexts";
import type { RestrictionDto, SignatureDto } from "../types/restrictionDto";
import {
  getRestrictionById,
  getCancellationAwareness,
  getSignatureStatuses,
  approveCancellation,
  approveRestriction,
  requestChanges,
  signCancellation,
  signForImplementation,
  signRestriction,
  startCancellation,
  confirmCancellationAwareness,
  markCancellationAwarenessUnobtainable,
} from "../services/restrictionApi";

const cancellationSteps: Record<
  CancellationStep,
  { request: (id: string) => Promise<RestrictionDto>; successText: string }
> = {
  start: {
    request: startCancellation,
    successText: t.startCancellationSuccess,
  },
  approve: {
    request: approveCancellation,
    successText: t.approveCancellationSuccess,
  },
  takeOutOfForce: {
    request: signCancellation,
    successText: t.outOfForceSuccess,
  },
};

export function RestrictionDetailPage() {
  const { id } = useParams<{ id: string }>();

  const location = useLocation();
  const navigate = useNavigate();
  const [signatureStatuses, setSignatureStatuses] = useState<
    SignatureStatusDto[]
  >([]);
  const [signatureStatusesError, setSignatureStatusesError] = useState(false);
  const [cancellationAwareness, setCancellationAwareness] = useState<
    CancellationAwarenessStatusDto[]
  >([]);
  const [cancellationAwarenessLoading, setCancellationAwarenessLoading] =
    useState(true);
  const [cancellationAwarenessAction, setCancellationAwarenessAction] =
    useState<"confirm" | "override" | null>(null);
  const [cancellationAwarenessError, setCancellationAwarenessError] = useState<
    string | null
  >(null);
  const [cancellationAwarenessSuccess, setCancellationAwarenessSuccess] =
    useState<string | null>(null);

  async function refreshCancellationAwareness(restrictionId: string) {
    const statuses = await getCancellationAwareness(restrictionId);
    setCancellationAwareness(statuses);
  }

  useEffect(() => {
    if (!id) {
      setCancellationAwareness([]);
      setCancellationAwarenessLoading(false);
      return;
    }

    let cancelled = false;
    setCancellationAwareness([]);
    setCancellationAwarenessLoading(true);
    setCancellationAwarenessAction(null);
    setCancellationAwarenessError(null);
    setCancellationAwarenessSuccess(null);
    getCancellationAwareness(id)
      .then((statuses) => {
        if (!cancelled) setCancellationAwareness(statuses);
      })
      .catch((error: unknown) => {
        console.error("Failed to load cancellation awareness:", error);
        if (!cancelled) {
          setCancellationAwareness([]);
          setCancellationAwarenessError(
            cancellationAwarenessErrorMessage(error),
          );
        }
      })
      .finally(() => {
        if (!cancelled) setCancellationAwarenessLoading(false);
      });

    return () => {
      cancelled = true;
    };
  }, [id]);

  useEffect(() => {
    if (!id) {
      setSignatureStatuses([]);
      setSignatureStatusesError(false);
      return;
    }

    let cancelled = false;

    getSignatureStatuses(id)
      .then((statuses) => {
        if (!cancelled) {
          setSignatureStatuses(statuses);
          setSignatureStatusesError(false);
        }
      })
      .catch((error) => {
        console.error("Failed to load signature statuses:", error);
        if (!cancelled) {
          setSignatureStatuses([]);
          setSignatureStatusesError(true);
        }
      });

    return () => {
      cancelled = true;
    };
  }, [id]);
  const [signing, setSigning] = useState(false);
  const [signError, setSignError] = useState<string | null>(null);
  const [signingForImplementation, setSigningForImplementation] =
    useState(false);
  const [signForImplementationError, setSignForImplementationError] = useState<
    string | null
  >(null);
  const [signForImplementationSuccess, setSignForImplementationSuccess] =
    useState(false);
  const [requestingChanges, setRequestingChanges] = useState(false);
  const [requestChangesError, setRequestChangesError] = useState<string | null>(
    null,
  );
  const [requestChangesSuccess, setRequestChangesSuccess] = useState(false);
  const [approving, setApproving] = useState(false);
  const [approveError, setApproveError] = useState<string | null>(null);
  const [approveSuccess, setApproveSuccess] = useState(false);
  const [cancelling, setCancelling] = useState(false);
  const [cancellationError, setCancellationError] = useState<string | null>(
    null,
  );
  const [cancellationSuccess, setCancellationSuccess] = useState<string | null>(
    null,
  );

  const {
    user: currentUser,
    loading: userLoading,
    error: userError,
  } = useCurrentUser();
  const {
    restriction,
    loading: restrictionLoading,
    error: restrictionError,
    setRestriction,
  } = useRestriction(id);

  const loading = restrictionLoading || userLoading;
  const loadError = !id
    ? t.notFound
    : restrictionError
      ? loadErrorMessage(restrictionError)
      : userError
        ? loadErrorMessage(userError)
        : null;

  const navNotification =
    (
      location.state as {
        notification?: string;
        successMessage?: string;
      } | null
    )?.notification ??
    (
      location.state as {
        notification?: string;
        successMessage?: string;
      } | null
    )?.successMessage;

  // Both signing actions run through useSigningAttempt: the UI only shows a
  // signature once the server has confirmed it, and a dropped connection is
  // resolved by asking the server what happened to the attempt.
  const signAttempt = useSigningAttempt<RestrictionDto | null>({
    send: (attemptKey) => signRestriction(restriction?.id ?? "", attemptKey),
    onSigned: async (result) => {
      // The response may or may not carry the updated restriction; if not,
      // re-fetch this one restriction so the signature block is shown.
      if (!restriction) return;
      setRestriction(result ?? (await getRestrictionById(restriction.id)));
    },
    errorMessage: signErrorMessage,
  });

  const signForImplementationAttempt = useSigningAttempt<SignatureDto>({
    send: (attemptKey) =>
      signForImplementation(restriction?.id ?? "", attemptKey),
    onSigned: async (signature) => {
      if (!restriction) return;
      if (signature) {
        setRestriction({
          ...restriction,
          status: "Active",
          signatures: [...restriction.signatures, signature],
        });
      } else {
        setRestriction(await getRestrictionById(restriction.id));
      }
      setSignForImplementationSuccess(true);
    },
    errorMessage: signForImplementationErrorMessage,
  });

  async function handleSign() {
    if (!restriction) return;
    await signAttempt.start();
  }

  async function handleSignForImplementation() {
    if (!restriction) return;
    setSignForImplementationSuccess(false);
    await signForImplementationAttempt.start();
  }

  async function handleApprove() {
    if (!restriction) return;

    setApproving(true);
    setApproveError(null);
    setApproveSuccess(false);

    try {
      setRestriction(await approveRestriction(restriction.id));
      setApproveSuccess(true);
    } catch (error) {
      setApproveError(approveErrorMessage(error));
    } finally {
      setApproving(false);
    }
  }

  async function handleCancellationStep() {
    if (!restriction || !cancellationStep) return;

    const step = cancellationStep;
    setCancelling(true);
    setCancellationError(null);
    setCancellationSuccess(null);

    try {
      setRestriction(await cancellationSteps[step].request(restriction.id));
      setCancellationSuccess(cancellationSteps[step].successText);
    } catch (error) {
      // The state machine refused the step; the restriction is untouched.
      setCancellationError(cancellationErrorMessage(error, step));
    } finally {
      setCancelling(false);
    }
  }

  async function handleConfirmCancellationAwareness() {
    if (!restriction) return;

    setCancellationAwarenessAction("confirm");
    setCancellationAwarenessError(null);
    setCancellationAwarenessSuccess(null);

    try {
      const statuses = await confirmCancellationAwareness(restriction.id);
      setCancellationAwareness(statuses);
      setCancellationAwarenessSuccess(t.cancellationAwarenessConfirmSuccess);
      try {
        await refreshCancellationAwareness(restriction.id);
      } catch (error) {
        setCancellationAwarenessError(cancellationAwarenessErrorMessage(error));
      }
    } catch (error) {
      setCancellationAwarenessError(cancellationAwarenessErrorMessage(error));
    } finally {
      setCancellationAwarenessAction(null);
    }
  }

  async function handleMarkCancellationAwarenessUnobtainable(
    signerId: string,
    reason: string,
  ) {
    if (!restriction) return;

    setCancellationAwarenessAction("override");
    setCancellationAwarenessError(null);
    setCancellationAwarenessSuccess(null);

    try {
      const statuses = await markCancellationAwarenessUnobtainable(
        restriction.id,
        signerId,
        reason,
      );
      setCancellationAwareness(statuses);
      setCancellationAwarenessSuccess(t.cancellationAwarenessOverrideSuccess);
      try {
        await refreshCancellationAwareness(restriction.id);
      } catch (error) {
        setCancellationAwarenessError(cancellationAwarenessErrorMessage(error));
      }
    } catch (error) {
      setCancellationAwarenessError(cancellationAwarenessErrorMessage(error));
    } finally {
      setCancellationAwarenessAction(null);
    }
  }

  async function handleRequestChanges(comment: string): Promise<boolean> {
    if (!restriction) return false;

    setRequestingChanges(true);
    setRequestChangesError(null);
    setRequestChangesSuccess(false);

    try {
      setRestriction(await requestChanges(restriction.id, comment));
      setRequestChangesSuccess(true);
      return true;
    } catch (error) {
      setRequestChangesError(requestChangesErrorMessage(error));
      return false;
    } finally {
      setRequestingChanges(false);
    }
  }

  const {
    canSign,
    canApprove,
    canRequestChanges,
    canSignForImplementation,
    cancellationStep,
    reviewComment,
    hasRequestedChanges,
    showReviewCommentCard,
  } = useRestrictionPermissions(restriction, currentUser);
  const cancellationInProgress =
    restriction?.status === "Closing" ||
    restriction?.status === "CancellationApproved";
  const awarenessComplete =
    cancellationAwareness.length > 0 &&
    cancellationAwareness.every((status) => status.status !== "Pending");
  const availableCancellationStep =
    cancellationStep === "takeOutOfForce" && !awarenessComplete
      ? null
      : cancellationStep;

  if (loading) {
    return (
      <div className={pageClasses} role="status">
        <p className="flex items-center gap-2 text-[#6B6B6B]">
          <LoaderCircle className="size-4 animate-spin" aria-hidden />
          {t.loading}
        </p>
      </div>
    );
  }

  if (loadError || !restriction) {
    return <ErrorPage message={loadError ?? t.loadFailed} />;
  }

  const knownUsers = currentUser ? { [currentUser.id]: currentUser.name } : {};

  return (
    <main className={pageClasses}>
      <BackButton />

      {navNotification && (
        <SuccessAlert testId="navigation-notification">
          {navNotification}
        </SuccessAlert>
      )}

      {requestChangesSuccess && (
        <SuccessAlert testId="request-changes-success">
          {t.requestChangesSuccess}
        </SuccessAlert>
      )}

      {hasRequestedChanges && reviewComment && (
        <RequestedChangesNotice comment={reviewComment} />
      )}

      <RestrictionHeader restriction={restriction} />

      {showReviewCommentCard && reviewComment && (
        <ReviewCommentCard comment={reviewComment} />
      )}

      <RestrictionDetails restriction={restriction} knownUsers={knownUsers} />
      {(restriction.status === "Closing" ||
        restriction.status === "CancellationApproved" ||
        (restriction.status === "OutOfForce" &&
          cancellationAwareness.length > 0)) && (
        <CancellationAwarenessPanel
          key={restriction.id}
          statuses={cancellationAwareness}
          currentUser={currentUser}
          cancellationInProgress={Boolean(cancellationInProgress)}
          loading={cancellationAwarenessLoading}
          action={cancellationAwarenessAction}
          error={cancellationAwarenessError}
          success={cancellationAwarenessSuccess}
          onConfirm={handleConfirmCancellationAwareness}
          onOverride={handleMarkCancellationAwarenessUnobtainable}
        />
      )}

      <SignatureSection
        signatures={restriction.signatures}
        signatureStatuses={
          signatureStatusesError ? undefined : signatureStatuses
        }
        knownUsers={knownUsers}
        isDraft={restriction.status === "Draft"}
      />
      {approveSuccess && (
        <SuccessAlert testId="approve-success">{t.approveSuccess}</SuccessAlert>
      )}
      {signForImplementationSuccess && (
        <SuccessAlert testId="sign-for-implementation-success">
          {t.signForImplementationSuccess}
        </SuccessAlert>
      )}
      {cancellationSuccess && (
        <SuccessAlert testId="cancellation-success">
          {cancellationSuccess}
        </SuccessAlert>
      )}

      {signError && <ErrorAlert>{signError}</ErrorAlert>}
      {approveError && <ErrorAlert>{approveError}</ErrorAlert>}

      {signForImplementationAttempt.error && (
        <ErrorAlert>{signForImplementationAttempt.error}</ErrorAlert>
      )}

      {requestChangesError && <ErrorAlert>{requestChangesError}</ErrorAlert>}

      {outcomeUnknownAttempt && (
        <SigningOutcomeNotice
          checking={false}
          onCheck={() => void outcomeUnknownAttempt.checkOutcome()}
        />
      )}

      <RestrictionActions
        canSign={canSign && !outcomeUnknownAttempt}
        signing={signAttempt.phase === "signing"}
        onSign={handleSign}
        onEdit={() => navigate(`/restrictions/${restriction.id}/edit`)}
        canApprove={canApprove}
        approving={approving}
        onApprove={handleApprove}
        canRequestChanges={canRequestChanges}
        submittingChanges={requestingChanges}
        onRequestChanges={handleRequestChanges}
        canSignForImplementation={
          canSignForImplementation && !outcomeUnknownAttempt
        }
        signingForImplementation={
          signForImplementationAttempt.phase === "signing"
        }
        onSignForImplementation={handleSignForImplementation}
        cancellationStep={availableCancellationStep}
        cancelling={cancelling}
        onCancellationStep={handleCancellationStep}
      />
    </main>
  );
}

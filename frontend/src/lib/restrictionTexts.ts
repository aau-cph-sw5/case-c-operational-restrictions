// All user-facing text for the restriction detail view (Danish, per the design).
// Kept in one place so wording changes don't require touching the components.
export const restrictionTexts = {
  back: "Tilbage",
  screenLabel: "DRIFTSRESTRIKTION",
  idLabel: "Restriktions-ID",
  statusLabel: "Status",
  requestedChanges: "Der er anmodet om ændringer.",
  requestedChangesComment: "Kommentar fra DOM",
  startDate: "Startdato",
  endDate: "Slutdato",
  noEndDate: "–",
  description: "Om driftsrestriktionen",
  noDescription: "Ingen beskrivelse angivet.",
  utc: "UTC",
  local: "Lokal tid",
  signaturesHeading: "Underskrifter",
  unsignedDraft: "Ikke underskrevet kladde",
  notSignedYet: "Denne restriktion er endnu ikke underskrevet.",
  signedBy: "Underskrevet af",
  role: "Rolle",
  signedAt: "Tidspunkt",
  sign: "Underskriv",
  approve: "Godkend og send til implementering",
  approving: "Godkender...",
  approveSuccess: "Restriktionen er godkendt og afventer implementering.",
  approveForbidden:
    "Kun en Duty Operations Manager kan godkende denne restriktion.",
  approveConflict:
    "Restriktionen afventer ikke længere godkendelse. Genindlæs siden.",
  approveFailed: "Godkendelsen mislykkedes. Prøv igen.",
  title: "Titel",
  situation: "Situation",
  cancellationDescription: "Annullering",
  historyHeading: "Historik",
  historyEmpty: "Der er endnu ingen historik for denne restriktion.",
  historyCreated: "Oprettet",
  historyActor: "Aktør",
  signSubmit: "Underskriv og indsend til godkendelse",
  signing: "Underskriver...",
  edit: "Rediger",
  editDraft: "Rediger kladde",
  loading: "Henter restriktion...",
  backToHome: "Tilbage til forsiden",
  loadFailed: "Restriktionen kunne ikke hentes. Prøv igen.",
  notFound: "Restriktionen blev ikke fundet.",
  forbiddenView: "Du har ikke adgang til at se denne restriktion.",
  sessionExpired: "Din session er udløbet. Log ind igen.",
  signBadRequest:
    "Restriktionen er ikke komplet. Startdato, slutdato og beskrivelse skal udfyldes, før den kan underskrives.",
  signForbidden: "Kun restriktionens originator kan underskrive den.",
  signConflict:
    "Restriktionen er ikke længere en kladde og kan ikke underskrives.",
  signFailed: "Underskrivningen mislykkedes. Prøv igen.",
  signNotRecorded: "Din underskrift blev ikke registreret. Du kan prøve igen.",
  signOutcomeUnknown:
    "Vi kunne ikke bekræfte, om din underskrift blev registreret. Tjek igen, når du har forbindelse. Du kan ikke underskrive igen, før svaret er kendt.",
  signCheckAgain: "Tjek igen",
  signChecking: "Tjekker...",
  signedButRefreshFailed:
    "Din underskrift er registreret, men siden kunne ikke opdateres. Genindlæs siden.",
  signedFromDevice: "Enhed",
  deviceClassPhone: "Telefon",
  deviceClassTablet: "Tablet",
  deviceClassDesktop: "Computer",
  signForImplementation: "Underskriv for implementering",
  signForImplementationSuccess:
    "Restriktionen er underskrevet for implementering og er nu aktiv.",
  signForImplementationForbidden:
    "Kun en kontrolrumschef kan underskrive for implementering.",
  signForImplementationConflict:
    "Restriktionen afventer ikke længere kontrolrumsgodkendelse. Genindlæs siden.",
  requestChangesHeading: "Anmod om ændringer",
  requestChangesLabel: "Kommentar til originator",
  requestChangesHelper:
    "Hvis restriktionen ikke kan godkendes, returneres den til originator med en kommentar, så den kan rettes.",
  requestChanges: "Anmod om ændringer",
  requestingChanges: "Sender...",
  requestChangesCommentRequired: "Skriv en kommentar til originator.",
  requestChangesSuccess:
    "Restriktionen er returneret til originator med din kommentar.",
  requestChangesBadRequest: "En kommentar er påkrævet.",
  requestChangesForbidden:
    "Kun en Duty Operations Manager kan anmode om ændringer.",
  requestChangesConflict:
    "Restriktionen afventer ikke længere godkendelse eller er blevet ændret. Genindlæs siden.",
  requestChangesFailed: "Anmodningen mislykkedes. Prøv igen.",
  startCancellation: "Annuller restriktion",
  startingCancellation: "Annullerer...",
  startCancellationSuccess: "Restriktionen afventer nu annullering.",
  startCancellationForbidden:
    "Kun restriktionens originator kan starte en annullering.",
  startCancellationConflict:
    "Kun aktive restriktioner kan annulleres. Genindlæs siden.",
  approveCancellation: "Godkend annullering",
  approvingCancellation: "Godkender annullering...",
  approveCancellationSuccess:
    "Annulleringen er godkendt og afventer kontrolrummet.",
  approveCancellationForbidden:
    "Kun en Duty Operations Manager kan godkende en annullering.",
  approveCancellationConflict:
    "Restriktionen afventer ikke længere annullering. Genindlæs siden.",
  takeOutOfForce: "Tag ud af kraft",
  takingOutOfForce: "Tager ud af kraft...",
  outOfForceSuccess: "Restriktionen er ikke længere i kraft.",
  takeOutOfForceForbidden:
    "Kun en kontrolrumschef kan tage restriktionen ud af kraft.",
  takeOutOfForceConflict:
    "Restriktionen afventer ikke længere kontrolrummet. Genindlæs siden.",
  cancellationFailed: "Annulleringen mislykkedes. Prøv igen.",
  cancellationAwarenessHeading: "Bekræftelse af annullering",
  cancellationAwarenessPending: "Afventer bekræftelse",
  cancellationAwarenessConfirmed: "Bekræftet",
  cancellationAwarenessUnobtainable: "Bekræftelse kan ikke indhentes",
  cancellationAwarenessNotTracked: "Historisk annullering — ikke registreret",
  cancellationAwarenessSigner: "Implementeringsansvarlig",
  cancellationAwarenessRecordedBy: "Registreret af",
  cancellationAwarenessRecordedAt: "Registreret",
  cancellationAwarenessReason: "Begrundelse",
  cancellationAwarenessConfirm: "Bekræft kendskab til annulleringen",
  cancellationAwarenessConfirming: "Registrerer bekræftelse...",
  cancellationAwarenessOverriding: "Registrerer undtagelse...",
  cancellationAwarenessOverride: "Markér bekræftelse som uopnåelig",
  cancellationAwarenessOverrideReason:
    "Begrundelse for, at bekræftelsen ikke kan indhentes",
  cancellationAwarenessReasonRequired: "Skriv en begrundelse.",
  cancellationAwarenessConfirmSuccess: "Din bekræftelse er registreret.",
  cancellationAwarenessOverrideSuccess:
    "Bekræftelsen er markeret som uopnåelig.",
  cancellationAwarenessForbidden:
    "Du har ikke tilladelse til at registrere denne handling.",
  cancellationAwarenessConflict:
    "Handlingen er ikke længere mulig for denne annullering. Genindlæs siden.",
  cancellationAwarenessFailed:
    "Bekræftelsen kunne ikke registreres. Prøv igen.",
  cancellationAwarenessLoading: "Henter bekræftelsesstatus...",
  cancellationAwarenessLoadFailed:
    "Implementeringsansvarlig kunne ikke identificeres. Annulleringen kan ikke afsluttes.",
} as const;

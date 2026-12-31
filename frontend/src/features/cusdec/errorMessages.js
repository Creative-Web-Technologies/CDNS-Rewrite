// Maps error codes from the CusDec API to user-visible messages.

export const GATE_CODES = new Set([
  'SubscriptionNotFound',
  'SubscriptionInactive',
  'SubscriptionExpired',
  'CompanyInactive',
  'SubscriptionKeyInvalid',
  'SubscriptionAcknowledgementOnly',
]);

export function isGateError(code) {
  return GATE_CODES.has(code);
}

const GATE_MESSAGES = {
  SubscriptionInactive:         { title: 'Subscription inactive',    message: 'This subscription is currently inactive. Contact the company administrator.' },
  SubscriptionExpired:          { title: 'Subscription expired',     message: 'This subscription has expired. Renew it to continue using the workspace.' },
  CompanyInactive:              { title: 'Company account inactive', message: 'The company account associated with this subscription is inactive.' },
  SubscriptionKeyInvalid:       { title: 'Invalid subscription key', message: 'The subscription key is not valid. Contact the company administrator.' },
  SubscriptionAcknowledgementOnly: { title: 'Containers unavailable', message: "Containers aren't available on an Acknowledgement Only plan." },
};

export function gateBlockedInfo(code) {
  return GATE_MESSAGES[code] ?? { title: 'Access denied', message: 'You do not have access to this subscription.' };
}

// Acknowledge and Disclaim share one conflict message. The earlier action may be the
// member's own, from another tab, so the wording does not name a colleague.
const ALREADY_HANDLED =
  'This declaration was already acknowledged or disclaimed, so your change was not saved. The list has been refreshed.';

const CUSDEC_MESSAGES = {
  CusDecNotFound:    'This declaration could not be found.',
  AlreadyDisclaimed: ALREADY_HANDLED,
  AlreadyClaimed:    ALREADY_HANDLED,
  // Complete is offered only to the member who acknowledged it, so the claim was removed since.
  NotClaimed:        'This declaration is not acknowledged. It may have been released by your company administrator.',
  NotClaimant:       'Only the member who acknowledged this declaration can complete or reopen it.',
  NotReadyToComplete: 'This declaration has not reached a status that allows completion yet.',
};

export function cusDecErrorMessage(code) {
  return CUSDEC_MESSAGES[code] ?? 'Something went wrong. Please try again.';
}

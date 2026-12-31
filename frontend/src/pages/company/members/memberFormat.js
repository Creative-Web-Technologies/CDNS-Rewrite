// Shared display rules for the Master "Members & Subscriptions" pages.
// Thresholds and windows come from the API (each flag carries its own threshold and window),
// so nothing about the rules is hard-coded here.

export const STATUS_OPTIONS = [
  { value: '', label: 'All statuses' },
  { value: 'active', label: 'Active' },
  { value: 'pending', label: 'Pending' },
  { value: 'inactive', label: 'Inactive' },
  { value: 'rejected', label: 'Rejected' },
];

export const HIDDEN_REASON = 'Activity is shown only for members with a subscription under your companies.';

const STATUS_TONES = {
  Active: 'green',
  Pending: 'amber',
  Rejected: 'red',
  Deactivated: 'red',
  Suspended: 'amber',
  Expired: 'grey',
  'Payment pending': 'blue',
  Cancelled: 'grey',
};

export function statusTone(label) {
  return STATUS_TONES[label] ?? 'grey';
}

export const FLAG_RULES = [
  { key: 'repeatedFailedLogins', label: 'Repeated failed logins' },
  { key: 'accountLockout', label: 'Account locked' },
  { key: 'manyDisclaims', label: 'Many disclaims' },
];

// Plain-language description of a rule, built from the threshold the API returned.
export function describeRule(key, rule) {
  if (!rule) return '';
  if (key === 'accountLockout') return 'Any lockout in the last 7 days';
  const window = rule.windowMinutes ? `within ${rule.windowMinutes} min` : 'in the last 7 days';
  const noun = key === 'repeatedFailedLogins' ? 'failed logins' : 'disclaims';
  return `${rule.threshold} or more ${noun} ${window}`;
}

export function flaggedRules(flags) {
  if (!flags) return [];
  return FLAG_RULES.filter((r) => flags[r.key]?.flagged);
}

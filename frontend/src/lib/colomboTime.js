// Date/time helpers pinned to Asia/Colombo, so notification grouping and
// relative time read the same regardless of the viewer's browser timezone.

const COLOMBO = 'Asia/Colombo';

// 'YYYY-MM-DD' for the given instant, in Colombo local time.
function colomboDayKey(value) {
  const d = new Date(value);
  if (Number.isNaN(d.getTime())) return '';
  return d.toLocaleDateString('en-CA', { timeZone: COLOMBO });
}

// Calendar days in Colombo from today to an ISO date: 0 on the last day, never below 0.
export function daysUntil(iso) {
  return Math.max(0, Math.round((Date.parse(colomboDayKey(iso)) - Date.parse(colomboDayKey(Date.now()))) / 86_400_000));
}

// "Today" / "Yesterday" / "Earlier" bucket for an ISO timestamp (Colombo day).
export function groupLabel(iso) {
  const key = colomboDayKey(iso);
  if (!key) return 'Earlier';
  const today = colomboDayKey(Date.now());
  const yesterday = colomboDayKey(Date.now() - 86_400_000);
  if (key === today) return 'Today';
  if (key === yesterday) return 'Yesterday';
  return 'Earlier';
}

// Short relative time ("just now", "5 mins ago", "3 h ago", "2 days ago"),
// falling back to an absolute Colombo date beyond a week.
export function relativeTime(iso) {
  const then = new Date(iso).getTime();
  if (Number.isNaN(then)) return '';
  const secs = Math.round((Date.now() - then) / 1000);
  if (secs < 45) return 'just now';
  const mins = Math.round(secs / 60);
  if (mins < 60) return `${mins} min${mins === 1 ? '' : 's'} ago`;
  const hrs = Math.round(mins / 60);
  if (hrs < 24) return `${hrs} h ago`;
  const days = Math.round(hrs / 24);
  if (days < 7) return `${days} day${days === 1 ? '' : 's'} ago`;
  return colomboDateTime(iso, false);
}

// "15 Nov 2026, 14:30" (or without time) in Colombo.
export function colomboDateTime(iso, withTime = true) {
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return '';
  return d.toLocaleString('en-GB', {
    timeZone: COLOMBO,
    day: '2-digit', month: 'short', year: 'numeric',
    ...(withTime ? { hour: '2-digit', minute: '2-digit' } : {}),
  });
}

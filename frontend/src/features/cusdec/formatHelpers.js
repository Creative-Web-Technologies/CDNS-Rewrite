const COLOMBO = 'Asia/Colombo';

const dateFormatter = new Intl.DateTimeFormat('en-GB', {
  timeZone: COLOMBO,
  day: 'numeric',
  month: 'short',
  year: 'numeric',
});

const dateFormatter2d = new Intl.DateTimeFormat('en-GB', {
  timeZone: COLOMBO,
  day: '2-digit',
  month: 'short',
  year: 'numeric',
});

const dateFormatterCompact = new Intl.DateTimeFormat('en-GB', {
  timeZone: COLOMBO,
  day: 'numeric',
  month: 'short',
});

const timeFormatter = new Intl.DateTimeFormat('en-GB', {
  timeZone: COLOMBO,
  hour: '2-digit',
  minute: '2-digit',
  hour12: false,
});

// "18 Nov 2026"
export function formatDate(iso) {
  if (!iso) return '—';
  try {
    return dateFormatter.format(new Date(iso));
  } catch {
    return '—';
  }
}

// "18 Nov 2026, 14:05"
export function formatDatetime(iso) {
  if (!iso) return '—';
  try {
    const d = new Date(iso);
    const datePart = dateFormatter2d.format(d);
    const timePart = timeFormatter.format(d);
    return `${datePart}, ${timePart}`;
  } catch {
    return '—';
  }
}

// "20 Nov, 00:09" — no year, single-line, for compact Status tile sub-text
export function formatDatetimeCompact(iso) {
  if (!iso) return '—';
  try {
    const d = new Date(iso);
    const datePart = dateFormatterCompact.format(d);
    const timePart = timeFormatter.format(d);
    return `${datePart}, ${timePart}`;
  } catch {
    return '—';
  }
}

// "Last day" or "5d", for the expiry badge. `days` comes from daysUntil in lib/colomboTime.
export function daysLeftBadge(days) {
  return days === 0 ? 'Last day' : `${days}d`;
}

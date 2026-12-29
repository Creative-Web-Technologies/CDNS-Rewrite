// Small formatting helpers shared by the dashboard widgets.
import { colomboDateTime } from '../../lib/colomboTime';

// Token hex mirrors of tokens.css, for SVG fills/strokes (CSS custom properties
// do not resolve inside SVG presentation attributes, so recharts needs literals).
export const COLORS = {
  primary: '#1C4E5E',
  chart: '#2F6F7E',
  muted: '#536974',
  line: '#E1EAEF',
  ink: '#0F2A35',
  surface: '#FFFFFF',
};

// Height of both charts, sized with the row height in dashboard.css.
export const CHART_HEIGHT = 170;

// Shared look of the numbers on the charts. The outline in the card colour keeps a number
// readable where a chart line passes behind it.
export const CHART_LABEL = {
  fill: COLORS.ink,
  fontSize: 11,
  fontWeight: 600,
  stroke: COLORS.surface,
  strokeWidth: 3,
  style: { paintOrder: 'stroke' },
};

const MONTH_INITIALS = ['J', 'F', 'M', 'A', 'M', 'J', 'J', 'A', 'S', 'O', 'N', 'D'];

export function monthInitial(month /* 1..12 */) {
  return MONTH_INITIALS[(month - 1) % 12];
}

// "January": the full name, for screen readers.
export function monthName(month /* 1..12 */) {
  return new Date(2000, month - 1).toLocaleDateString('en-GB', { month: 'long' });
}

const lkr = new Intl.NumberFormat('en-LK', {
  style: 'currency', currency: 'LKR', maximumFractionDigits: 0,
});

export function formatLkr(value) {
  return lkr.format(Number(value) || 0);
}

export function formatNumber(value) {
  return new Intl.NumberFormat('en-LK').format(Number(value) || 0);
}

// "1 CusDec", "6 CusDecs".
export function countOf(n, noun) {
  return `${formatNumber(n)} ${noun}${n === 1 ? '' : 's'}`;
}

// Whole-number percentages that always add up to 100. Each is rounded down, then the points
// left over go to the largest fractions. A count above zero shows at least 1%, taken from the
// largest share when needed. All zeros when there is nothing to share.
export function sharesOf(counts) {
  const total = counts.reduce((sum, n) => sum + n, 0);
  if (total === 0) return counts.map(() => 0);

  const exact = counts.map((n) => (n * 100) / total);
  const shares = exact.map((x) => (x > 0 ? Math.max(1, Math.floor(x)) : 0));
  const left = 100 - shares.reduce((sum, n) => sum + n, 0);

  if (left < 0) {
    shares[shares.indexOf(Math.max(...shares))] += left;
  } else {
    exact
      .map((x, i) => ({ i, fraction: x - shares[i] }))
      .sort((p, q) => q.fraction - p.fraction)
      .slice(0, left)
      .forEach(({ i }) => { shares[i] += 1; });
  }
  return shares;
}

// Human clearance duration; returns null when not derivable.
// e.g. 18 → "18 h", 18.5 → "18.5 h", 72 → "3 days", 57.6 → "2.4 days"
export function formatHours(hours) {
  if (hours == null) return null;
  if (hours < 48) return `${formatNumber(hours.toFixed(1))} h`;
  return `${formatNumber((hours / 24).toFixed(1))} days`;
}

// "19 Oct" for a yyyy-mm-dd week-start string.
export function formatWeekStart(dateStr) {
  const d = new Date(dateStr);
  if (Number.isNaN(d.getTime())) return dateStr;
  return d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short' });
}

const DAY_MS = 86_400_000;

// 'yyyy-mm-dd' of an instant in Colombo.
const colomboDay = (value) => new Date(value).toLocaleDateString('en-CA', { timeZone: 'Asia/Colombo' });

// Calendar days in Colombo from today to an ISO date: 0 on the last day.
export function daysUntil(iso) {
  return Math.max(0, Math.round((Date.parse(colomboDay(iso)) - Date.parse(colomboDay(Date.now()))) / DAY_MS));
}

// "just now", "5 minutes ago", "2 hours ago", "3 days ago"; the Colombo date from 7 days on.
export function formatTimeAgo(iso) {
  const elapsed = Date.now() - new Date(iso).getTime();
  if (Number.isNaN(elapsed)) return '';
  if (elapsed >= 7 * DAY_MS) return colomboDateTime(iso, false);
  if (elapsed < 60_000) return 'just now';
  if (elapsed < 3_600_000) return `${countOf(Math.floor(elapsed / 60_000), 'minute')} ago`;
  if (elapsed < DAY_MS) return `${countOf(Math.floor(elapsed / 3_600_000), 'hour')} ago`;
  return `${countOf(Math.floor(elapsed / DAY_MS), 'day')} ago`;
}

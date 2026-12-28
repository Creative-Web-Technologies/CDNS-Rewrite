import { Timer } from 'lucide-react';
import { Card, EmptyState } from '../ui';
import Skeleton from './Skeleton';
import { formatNumber, formatHours } from './format';

// Total hours shown to one decimal place, with thousands separators.
const hoursFormat = new Intl.NumberFormat('en-LK', { maximumFractionDigits: 1 });

// MemberTotalClearances — member-only clearance card. Average registration→exit time
// is the headline; the total of the same times and the declaration count sit under it.
// Separate from TotalClearances, which the Master dashboard still uses unchanged.
export default function MemberTotalClearances({ clearances, loading }) {
  const c = clearances ?? {};
  const declarations = c.declarations ?? 0;
  const avg = formatHours(c.avgClearanceHours ?? null);
  const totalHours = c.totalHours ?? 0;

  return (
    <Card eyebrow="Clearances" title="Total clearances">
      {loading ? (
        <div className="dash-clear">
          <Skeleton h={44} w={120} />
          <Skeleton h={14} w={160} style={{ marginTop: 8 }} />
        </div>
      ) : declarations === 0 || !avg ? (
        <div className="dash-card-empty">
          <EmptyState
            icon={Timer}
            title="No clearances yet"
            message="Average clearance time will appear once declarations you claimed or completed have fully exited."
            className="dash-empty--compact"
          />
        </div>
      ) : (
        <div className="dash-clear">
          <span className="dash-clear__num">{avg}</span>
          <span className="dash-clear__label">Average clearance time</span>
          <p className="dash-clear__sub">
            {hoursFormat.format(totalHours)} h in total across {formatNumber(declarations)} {declarations === 1 ? 'declaration' : 'declarations'}
          </p>
        </div>
      )}
    </Card>
  );
}

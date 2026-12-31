import { Timer } from 'lucide-react';
import { Card, EmptyState } from '../ui';
import ClearanceFigures from './ClearanceFigures';
import { countOf } from './format';

// MemberTotalClearances — Member's "Average clearance time" card: registration→exit time of
// the CusDecs the member claimed or completed that have exited. A CusDec that is claimed but
// not completed counts too, so the card says "exited" and not "completed".
export default function MemberTotalClearances({ clearances, loading }) {
  const c = clearances ?? {};
  const declarations = c.declarations ?? 0;
  const avgHours = c.avgClearanceHours ?? null;

  return (
    <Card title="Average clearance time">
      {loading ? (
        <ClearanceFigures loading />
      ) : declarations === 0 || avgHours === null ? (
        <div className="dash-card-empty">
          <EmptyState
            icon={Timer}
            title="No exited CusDecs yet"
            message="The average appears once a CusDec you claimed or completed has exited."
            className="dash-empty--compact"
          />
        </div>
      ) : (
        <ClearanceFigures
          avgHours={avgHours}
          totalHours={c.totalHours ?? 0}
          basis={countOf(declarations, 'exited CusDec')}
        />
      )}
    </Card>
  );
}

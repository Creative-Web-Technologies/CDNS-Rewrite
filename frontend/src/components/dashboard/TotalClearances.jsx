import { Timer } from 'lucide-react';
import { Card, EmptyState } from '../ui';
import ClearanceFigures from './ClearanceFigures';
import { countOf } from './format';

// TotalClearances — Master's "Average clearance time" card: registration→exit time of the
// CusDecs completed for the master's companies that have exited.
export default function TotalClearances({ clearances, loading }) {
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
            message="The average appears once a CusDec completed for your companies has exited."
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

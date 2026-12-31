import SectionLabel from './SectionLabel';
import PerformanceAnnually from './PerformanceAnnually';
import WeeklyComparison from './WeeklyComparison';
import StatusCard from './StatusCard';

// WorkspaceActivity — the shared "LIVE PERFORMANCE" section and its 3-column
// row (annual performance, weekly comparison, status), used by both portals.
// Pass `statusRows` to override the default Master row labels (e.g. for Member).
// Pass `weeklyMetric="completed"` for the Member portal's weekly card wording.
// Pass `annualMetric="company"` for the Master portal's annual card wording.
export default function WorkspaceActivity({ summary, loading, statusRows, weeklyMetric, annualMetric }) {
  return (
    <>
      <SectionLabel eyebrow="Live performance" title="Workspace activity" />
      <div className="dash-row">
        <PerformanceAnnually data={summary?.monthlyCompleted} loading={loading} metric={annualMetric} />
        <WeeklyComparison
          data={summary?.weekly}
          average={summary?.weeklyAverage}
          loading={loading}
          metric={weeklyMetric}
        />
        <StatusCard counts={summary?.cusDecs} rows={statusRows} loading={loading} />
      </div>
    </>
  );
}

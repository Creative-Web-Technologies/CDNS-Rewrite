import { useMemo } from 'react';
import { AreaChart, Area, LabelList, XAxis, ReferenceLine, ResponsiveContainer } from 'recharts';
import { Card, EmptyState } from '../ui';
import Skeleton from './Skeleton';
import { CHART_HEIGHT, CHART_LABEL, COLORS, formatNumber, formatWeekStart } from './format';

// Wording per metric. 'registered' (Master, by registration date) is the default;
// 'completed' (Member, by the member's own completions) changes only the words.
const METRIC_TEXT = {
  registered: {
    legend: 'Registered',
    empty: 'No declarations registered in the last 4 weeks',
    message: 'Weekly registrations will appear here as declarations come in.',
    aria: 'declarations registered',
  },
  completed: {
    legend: 'Completed',
    empty: 'No completed CusDecs in the last 4 weeks',
    message: 'Weekly completions will appear here once CusDecs are completed.',
    aria: 'declarations completed',
  },
};

// WeeklyComparison — area chart of declarations over the last four weeks, with a
// dashed line at the weekly average and a small legend. `metric` picks the wording.
export default function WeeklyComparison({ data, average, loading, metric = 'registered' }) {
  const text = METRIC_TEXT[metric] ?? METRIC_TEXT.registered;
  const weeks = data ?? [];
  const avg = average ?? 0;
  // Memoised: new data restarts the chart animation, which hides the labels while it runs.
  const chartData = useMemo(
    () => (data ?? []).map((w) => ({ label: formatWeekStart(w.weekStart), registered: w.registered ?? 0 })),
    [data],
  );
  const hasData = weeks.some((w) => (w.registered ?? 0) > 0);

  return (
    <Card title="Weekly comparison">
      {loading ? (
        <Skeleton h={CHART_HEIGHT} radius={8} />
      ) : !hasData ? (
        <div className="dash-chart-empty">
          <EmptyState
            title={text.empty}
            message={text.message}
            className="dash-empty--compact"
          />
        </div>
      ) : (
        <figure
          className="dash-figure"
          role="img"
          aria-label={`Area chart of ${text.aria} over the last ${weeks.length} weeks. Weekly average ${avg}.`}
        >
          <div className="dash-figure__chart">
            <ResponsiveContainer width="100%" height={CHART_HEIGHT}>
              <AreaChart data={chartData} margin={{ top: 22, right: 20, bottom: 0, left: 20 }}>
                <defs>
                  <linearGradient id="weeklyFill" x1="0" y1="0" x2="0" y2="1">
                    <stop offset="0%" stopColor={COLORS.chart} stopOpacity={0.28} />
                    <stop offset="100%" stopColor={COLORS.chart} stopOpacity={0.02} />
                  </linearGradient>
                </defs>
                <XAxis
                  dataKey="label"
                  tickLine={false}
                  axisLine={false}
                  tick={{ fontSize: 11, fill: COLORS.muted }}
                />
                <ReferenceLine y={avg} stroke={COLORS.muted} strokeDasharray="4 3" />
                <Area
                  type="monotone"
                  dataKey="registered"
                  stroke={COLORS.primary}
                  strokeWidth={2}
                  fill="url(#weeklyFill)"
                  dot={{ r: 3, fill: COLORS.primary, fillOpacity: 1, strokeWidth: 0 }}
                  animationDuration={400}
                >
                  <LabelList dataKey="registered" position="top" offset={8} formatter={formatNumber} {...CHART_LABEL} />
                </Area>
              </AreaChart>
            </ResponsiveContainer>
          </div>
          <div className="dash-legend">
            <span className="dash-legend__item">
              <span className="dash-legend__swatch" style={{ background: COLORS.primary }} />
              {text.legend}
            </span>
            <span className="dash-legend__item">
              <span className="dash-legend__swatch dash-legend__swatch--dash" />
              Average ({avg})
            </span>
          </div>
        </figure>
      )}
    </Card>
  );
}

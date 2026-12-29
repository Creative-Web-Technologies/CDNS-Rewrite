import { useMemo } from 'react';
import { BarChart, Bar, LabelList, XAxis, ResponsiveContainer } from 'recharts';
import { Card, EmptyState } from '../ui';
import Skeleton from './Skeleton';
import { CHART_HEIGHT, CHART_LABEL, COLORS, monthInitial, monthName, formatNumber } from './format';

// The number above each bar. A month with none shows nothing.
const barLabel = (count) => (count ? formatNumber(count) : '');

// Wording per metric. 'member' (Member portal, default) keeps the existing text.
// 'company' (Master portal) says the counts are completions by the company's members.
const METRIC_TEXT = {
  member: {
    caption: 'Total this year',
    message: 'CusDecs you complete this year will appear here.',
  },
  company: {
    caption: 'Completed this year',
    message: 'CusDecs completed for your companies this year will appear here.',
  },
};

// PerformanceAnnually — bar chart of declarations completed per month, with the
// year total underneath. `metric` picks the wording only; the counts come from the API.
export default function PerformanceAnnually({ data, loading, metric = 'member' }) {
  const text = METRIC_TEXT[metric] ?? METRIC_TEXT.member;
  const months = data ?? [];
  // The axis shows one letter per month, so the chart's label gives the full names.
  const spoken = months.map((m) => `${monthName(m.month)} ${m.count ?? 0}`).join(', ');
  const total = months.reduce((sum, m) => sum + (m.count ?? 0), 0);
  // Memoised: new data restarts the chart animation, which hides the labels while it runs.
  const chartData = useMemo(
    () => (data ?? []).map((m) => ({ label: monthInitial(m.month), count: m.count ?? 0 })),
    [data],
  );

  return (
    <Card title="Performance annually">
      {loading ? (
        <Skeleton h={CHART_HEIGHT} radius={8} />
      ) : total === 0 ? (
        <div className="dash-chart-empty">
          <EmptyState
            title="No completed CusDecs yet"
            message={text.message}
            className="dash-empty--compact"
          />
        </div>
      ) : (
        <figure
          className="dash-figure"
          role="img"
          aria-label={`Bar chart of declarations completed in each month this year. Total of ${total} completed. ${spoken}.`}
        >
          <div className="dash-figure__chart">
            <ResponsiveContainer width="100%" height={CHART_HEIGHT}>
              <BarChart data={chartData} margin={{ top: 20, right: 4, bottom: 0, left: 0 }}>
                <XAxis
                  dataKey="label"
                  interval={0}
                  tickLine={false}
                  axisLine={false}
                  tick={{ fontSize: 11, fill: COLORS.muted }}
                />
                <Bar dataKey="count" radius={[4, 4, 0, 0]} fill={COLORS.chart} maxBarSize={22}>
                  <LabelList dataKey="count" position="top" formatter={barLabel} {...CHART_LABEL} />
                </Bar>
              </BarChart>
            </ResponsiveContainer>
          </div>
          <figcaption className="dash-figure__caption">
            {text.caption}: <strong>{formatNumber(total)}</strong>
          </figcaption>
        </figure>
      )}
    </Card>
  );
}

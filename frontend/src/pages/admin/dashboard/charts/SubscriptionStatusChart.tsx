import {
  Bar,
  BarChart,
  CartesianGrid,
  Cell,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
  type TooltipContentProps,
} from "recharts";
import {
  AXIS_STYLE,
  CHART_COLORS,
  CHART_FORMAT,
  GRID_STROKE,
} from "../dashboardTheme";
import type { SubscriptionStatusData } from "../types";
import { ChartFrame, type ChartQueryProps } from "./ChartFrame";

type Props = ChartQueryProps<SubscriptionStatusData> & {
  data: SubscriptionStatusData | null;
};

function CustomTooltip({ active, payload }: TooltipContentProps<number, string>) {
  if (!active || !payload?.length) return null;

  const { payload: entry, value, color } = payload[0];
  const name = entry.name;
  const isActiveSlice = name === "Active";

  return (
    <div
      style={{
        display: "flex",
        alignItems: "center",
        gap: 8,
        padding: "8px 12px",
        border: "1px solid #e3eaf2",
        borderRadius: 6,
        background: "#ffffff",
        boxShadow: "0 4px 12px rgba(0,0,0,0.1)",
        color: "#17324f",
        fontSize: 14,
        fontWeight: 500,
        transform: isActiveSlice ? "translateX(-100%)" : undefined,
      }}
    >
      <span
        aria-hidden="true"
        style={{
          width: 8,
          height: 8,
          flex: "0 0 8px",
          borderRadius: "50%",
          backgroundColor: color,
        }}
      />
      <span>
        {String(name)} : {CHART_FORMAT.number.format(Number(value))}
      </span>
    </div>
  );
}

export function SubscriptionStatusChart({ data, loading, error, refetch }: Props) {
  const total = data ? data.pending + data.active + data.expired : 0;
  const chartData = data
    ? [
        { name: "Active", value: data.active, fill: CHART_COLORS.teal },
        { name: "Expired", value: data.expired, fill: CHART_COLORS.red },
        { name: "Pending", value: data.pending, fill: CHART_COLORS.amber },
      ].filter((item) => item.value > 0)
    : [];

  return (
    <ChartFrame
      title="Subscription Status"
      ariaLabel="Subscription status column chart"
      loading={loading}
      error={error}
      empty={data !== null && total === 0}
      refetch={refetch}
    >
      <div className="dashboard-chart__visual">
        <ResponsiveContainer width="100%" height="100%">
          <BarChart
            data={chartData}
            margin={{ top: 20, right: 20, left: 0, bottom: 0 }}
          >
            <CartesianGrid
              stroke={GRID_STROKE}
              strokeDasharray="3 3"
              vertical={false}
            />
            <XAxis
              dataKey="name"
              tick={AXIS_STYLE.tick}
              axisLine={AXIS_STYLE.axisLine}
              tickLine={AXIS_STYLE.tickLine}
            />
            <YAxis
              allowDecimals={false}
              tick={AXIS_STYLE.tick}
              axisLine={false}
              tickLine={false}
              width={36}
            />
            <Tooltip
              allowEscapeViewBox={{ x: true, y: true }}
              cursor={{ fill: "rgba(50, 120, 139, 0.05)" }}
              content={<CustomTooltip />}
            />
            <Bar dataKey="value" radius={[6, 6, 0, 0]}>
              {chartData.map((item) => <Cell key={item.name} fill={item.fill} />)}
            </Bar>
          </BarChart>
        </ResponsiveContainer>
      </div>
    </ChartFrame>
  );
}

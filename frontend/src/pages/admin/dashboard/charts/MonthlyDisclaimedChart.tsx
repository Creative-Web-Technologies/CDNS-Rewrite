import {
  CartesianGrid,
  Line,
  LineChart,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from "recharts";
import { AXIS_STYLE, CHART_COLORS, CHART_FORMAT, GRID_STROKE, TOOLTIP_STYLE } from "../dashboardTheme";
import type { MonthlyDisclaimedItem } from "../types";
import { ChartFrame, type ChartQueryProps } from "./ChartFrame";

type Props = ChartQueryProps<MonthlyDisclaimedItem[]> & {
  data: MonthlyDisclaimedItem[] | null;
};

export function MonthlyDisclaimedChart({ data, loading, error, refetch }: Props) {
  return (
    <ChartFrame
      title="Monthly Disclaimed CusDecs"
      ariaLabel="Monthly disclaimed CusDecs line chart"
      loading={loading}
      error={error}
      empty={data?.length === 0 || data?.every((item) => item.count === 0) === true}
      refetch={refetch}
    >
      <ResponsiveContainer width="100%" height="100%">
        <LineChart data={data ?? []} margin={{ top: 12, right: 12, bottom: 4, left: 0 }}>
          <CartesianGrid stroke={GRID_STROKE} strokeDasharray="3 3" />
          <XAxis
            dataKey="month"
            tick={AXIS_STYLE.tick}
            axisLine={AXIS_STYLE.axisLine}
            tickLine={AXIS_STYLE.tickLine}
            minTickGap={18}
          />
          <YAxis
            allowDecimals={false}
            tick={AXIS_STYLE.tick}
            axisLine={false}
            tickLine={false}
            width={34}
          />
          <Tooltip
            contentStyle={TOOLTIP_STYLE.contentStyle}
            itemStyle={TOOLTIP_STYLE.itemStyle}
            labelStyle={TOOLTIP_STYLE.labelStyle}
            formatter={(value) => [CHART_FORMAT.number.format(Number(value)), "Disclaimed"]}
          />
          <Line
            type="monotone"
            dataKey="count"
            stroke={CHART_COLORS.teal}
            strokeWidth={3}
            dot={{ r: 3, fill: CHART_COLORS.teal }}
            activeDot={{ r: 5, fill: CHART_COLORS.teal }}
          />
        </LineChart>
      </ResponsiveContainer>
    </ChartFrame>
  );
}

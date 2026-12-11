export const CHART_COLORS = {
  teal: "#32788b",
  teal2: "#5ba3b8",
  blueGrey: "#94b0c3",
  cyan: "#06b6d4",
  amber: "#f59e0b",
  green: "#16a34a",
  red: "#ef4444",
  redSoft: "#ef5c65",
} as const;

export const CHART_TEXT = {
  axis: "#17324f",
  muted: "#64748b",
} as const;

export const GRID_STROKE = "rgba(50, 120, 139, 0.12)";

export const AXIS_STYLE = {
  tick: { fill: CHART_TEXT.axis, fontSize: 11 },
  axisLine: { stroke: GRID_STROKE },
  tickLine: { stroke: GRID_STROKE },
} as const;

export const TOOLTIP_STYLE = {
  contentStyle: {
    backgroundColor: "#ffffff",
    border: "1px solid #e3eaf2",
    borderRadius: 8,
    color: CHART_TEXT.axis,
    boxShadow: "0 8px 24px rgba(25, 47, 77, 0.12)",
  },
  itemStyle: { color: CHART_TEXT.axis, fontSize: 12 },
  labelStyle: { color: CHART_TEXT.axis, fontWeight: 600, fontSize: 12 },
} as const;

export const CHART_FORMAT = {
  fontFamily: "Inter, system-ui, sans-serif",
  number: new Intl.NumberFormat("en-LK"),
  currency: (value: number, currencyCode: string) =>
    currencyCode === "LKR"
      ? `Rs ${value.toLocaleString("en-LK")}`
      : `${currencyCode} ${value.toLocaleString("en-LK")}`,
  compactRupees: (value: number) => `Rs ${Math.round(value / 1000)}k`,
} as const;

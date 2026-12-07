import type { ReactNode } from "react";
import type { DashboardQuery } from "../types";

type ChartFrameProps = {
  title: string;
  ariaLabel: string;
  loading: boolean;
  error: string | null;
  empty: boolean;
  refetch: () => void;
  children: ReactNode;
};

export function ChartFrame({
  title,
  ariaLabel,
  loading,
  error,
  empty,
  refetch,
  children,
}: ChartFrameProps) {
  return (
    <section className="dashboard-chart" aria-label={title}>
      <h3 className="dashboard-chart__title">{title}</h3>
      <div className="dashboard-chart__body">
        {loading ? (
          <div className="dashboard-chart__loading" aria-label="Loading chart">
            <span className="dashboard-chart__skeleton dashboard-chart__skeleton--wide" />
            <span className="dashboard-chart__skeleton" />
            <span className="dashboard-chart__skeleton dashboard-chart__skeleton--short" />
          </div>
        ) : error ? (
          <div className="dashboard-chart__error" role="alert">
            <span>{error}</span>
            <button type="button" onClick={refetch}>Retry</button>
          </div>
        ) : empty ? (
          <div className="dashboard-chart__empty" role="status">
            No data to display.
          </div>
        ) : (
          <div
            className="dashboard-chart__plot"
            role="img"
            aria-label={ariaLabel}
            tabIndex={0}
          >
            {children}
          </div>
        )}
      </div>
    </section>
  );
}

export type ChartQueryProps<T> = Pick<DashboardQuery<T>, "loading" | "error" | "refetch">;

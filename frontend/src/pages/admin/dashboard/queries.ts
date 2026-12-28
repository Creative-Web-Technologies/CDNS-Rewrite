import { useCallback, useEffect, useRef, useState } from "react";
import {
  getMonthlyDisclaimed12,
  getSubscriptionStatus,
} from "./api";
import type { DashboardQuery } from "./types";

const STALE_TIME_MS = 60_000;

function useDashboardQuery<T>(fetcher: () => Promise<T>): DashboardQuery<T> {
  const [data, setData] = useState<T | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [refreshKey, setRefreshKey] = useState(0);
  const lastFetchedAt = useRef(0);

  const refetch = useCallback(() => {
    setLoading(true);
    setError(null);
    setRefreshKey((key) => key + 1);
  }, []);

  useEffect(() => {
    let active = true;
    fetcher()
      .then((result) => {
        if (active) setData(result);
      })
      .catch((cause: unknown) => {
        if (!active) return;
        setError(cause instanceof Error ? cause.message : "The dashboard request failed.");
      })
      .finally(() => {
        if (!active) return;
        lastFetchedAt.current = Date.now();
        setLoading(false);
      });

    return () => {
      active = false;
    };
  }, [fetcher, refreshKey]);

  useEffect(() => {
    const handleFocus = () => {
      if (lastFetchedAt.current > 0 && Date.now() - lastFetchedAt.current >= STALE_TIME_MS) {
        refetch();
      }
    };
    window.addEventListener("focus", handleFocus);
    return () => window.removeEventListener("focus", handleFocus);
  }, [refetch]);

  return { data, loading, error, refetch };
}

export const useSubscriptionStatus = () => useDashboardQuery(getSubscriptionStatus);
export const useMonthlyDisclaimed = () => useDashboardQuery(getMonthlyDisclaimed12);

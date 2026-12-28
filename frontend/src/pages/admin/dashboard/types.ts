export type SubscriptionStatusData = {
  pending: number;
  active: number;
  expired: number;
};

export type MonthlyDisclaimedItem = {
  month: string;
  count: number;
};

export type DashboardQuery<T> = {
  data: T | null;
  loading: boolean;
  error: string | null;
  refetch: () => void;
};

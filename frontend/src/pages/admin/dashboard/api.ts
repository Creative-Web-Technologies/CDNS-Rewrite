import { apiGet } from "../../../lib/api.js";
import type {
  MonthlyDisclaimedItem,
  SubscriptionStatusData,
} from "./types";

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null;
}

function isFiniteNumber(value: unknown): value is number {
  return typeof value === "number" && Number.isFinite(value);
}

function isCount(value: unknown): value is number {
  return isFiniteNumber(value) && Number.isInteger(value) && value >= 0;
}

function isSubscriptionStatus(value: unknown): value is SubscriptionStatusData {
  return (
    isRecord(value) &&
    isCount(value.pending) &&
    isCount(value.active) &&
    isCount(value.expired)
  );
}

function isMonthlyDisclaimedItem(value: unknown): value is MonthlyDisclaimedItem {
  return (
    isRecord(value) &&
    typeof value.month === "string" &&
    /^\d{4}-\d{2}$/.test(value.month) &&
    isCount(value.count)
  );
}

async function fetchValidated<T>(
  path: string,
  validate: (value: unknown) => value is T,
): Promise<T> {
  const result: unknown = await apiGet<unknown>(path);
  if (!validate(result)) {
    throw new Error("The server returned an invalid dashboard response.");
  }
  return result;
}

export const getSubscriptionStatus = () =>
  fetchValidated("/api/admin/dashboard/charts/subscription-status", isSubscriptionStatus);

export const getMonthlyDisclaimed = (months = 12) =>
  fetchValidated(
    `/api/admin/dashboard/charts/disclaimed-trend?months=${encodeURIComponent(months)}`,
    (value): value is MonthlyDisclaimedItem[] =>
      Array.isArray(value) && value.every(isMonthlyDisclaimedItem),
  );

export const getMonthlyDisclaimed12 = () => getMonthlyDisclaimed(12);

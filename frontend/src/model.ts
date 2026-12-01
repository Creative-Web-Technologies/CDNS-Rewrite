export interface Employee {
  id: string;
  firstName: string;
  lastName: string;
  email: string;
  code: string;
  directorate: string;
  active: boolean;
}

export interface NamedRecord {
  id: string;
  name: string;
}

export interface Declaration {
  id: string;
  number: string;
  declarant: string;
  consignee: string;
  value: number;
  items: number;
  bill: string;
  status: string;
}

export interface Subscription {
  id: string;
  name: string;
  action: string;
  amount: number;
  duration: number;
  type: string;
  active: boolean;
}

export interface Rule {
  id: string;
  title: string;
  office: string;
  items: number;
  allItems: boolean;
  allConsignees: boolean;
  consignees: string[];
}

export interface SubscriptionStatus {
  all: number;
  pending: number;
  active: number;
  expired: number;
  pendingPercentage: number;
  activePercentage: number;
  expiredPercentage: number;
}

export interface MemberDashboard {
  totalMembers: number;
  companyMembers: number;
  otherMembers: number;
  byStatus: Record<string, number>;
}

export interface CusDecDashboard {
  totalCusDecs: number;
  acknowledgedCusDecs: number;
  disclaimedCusDecs: number;
  pendingCusDecs: number;
}

export interface SyncStatusItem {
  appName: string;
  lastRunTime: string | null;
  successStatus: boolean;
  errorText: string | null;
}

export function formatNumber(value: number | null | undefined): string {
  return new Intl.NumberFormat("en-US").format(value ?? 0);
}

export function formatDateTime(value: string | null | undefined): string {
  if (!value) return "Not available";
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return value;
  const parts = new Intl.DateTimeFormat("en-GB", {
    day: "2-digit",
    month: "2-digit",
    year: "numeric",
    hour: "2-digit",
    minute: "2-digit",
    hourCycle: "h23",
  }).formatToParts(date);
  const part = (type: Intl.DateTimeFormatPartTypes) =>
    parts.find((item) => item.type === type)?.value ?? "";
  return `${part("day")}/${part("month")}/${part("year")} ${part("hour")}:${part("minute")}`;
}

export function exportCsv(name: string, rows: Record<string, unknown>[]): void {
  if (rows.length === 0) return;
  const fields = Object.keys(rows[0]);
  const quote = (value: unknown) => {
    let text = String(value ?? "");
    if (/^[=+@\-\t\r]/.test(text)) text = `'${text}`;
    return `"${text.replaceAll('"', '""')}"`;
  };
  const csv =
    "\uFEFF" +
    [
      fields.map(quote).join(","),
      ...rows.map((row) => fields.map((field) => quote(row[field])).join(",")),
    ].join("\r\n");
  const url = URL.createObjectURL(
    new Blob([csv], { type: "text/csv;charset=utf-8;" }),
  );
  const link = document.createElement("a");
  link.href = url;
  link.download = `${name}.csv`;
  link.click();
  window.setTimeout(() => URL.revokeObjectURL(url), 1000);
}

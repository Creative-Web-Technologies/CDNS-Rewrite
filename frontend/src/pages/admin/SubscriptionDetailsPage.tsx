import { useEffect, useState } from "react";
import {
  RefreshCw,
  Search,
  UsersRound,
} from "lucide-react";
import { useNavigate } from "react-router-dom";
import { Pagination } from "../../components";
import { apiGet } from "../../lib/api.js";
import { formatNumber } from "../../model";
import {
  ExportDropdown,
  exportAdminRows,
  type AdminExportFormat,
} from "./SubscriptionPage";
import { AdminPageHeader } from "./AdminProfilePage";
import "./SubscriptionDetailsPage.css";

type SubscriptionReportRow = {
  id: number;
  name: string;
  actionName: string;
  amount: number;
  duration: number;
  durationType: number | null;
  typeName: string;
  statusName: string;
  usage: number;
  totalPaidAmount: number;
};

type PagedResponse<T> = {
  rows: T[];
  totalCount: number;
  page: number;
  pageSize: number;
};

function isSubscriptionReportRow(value: unknown): value is SubscriptionReportRow {
  if (!value || typeof value !== "object") return false;
  const row = value as Partial<SubscriptionReportRow>;
  return (
    typeof row.id === "number" &&
    typeof row.name === "string" &&
    typeof row.actionName === "string" &&
    typeof row.amount === "number" &&
    typeof row.duration === "number" &&
    (row.durationType === null || typeof row.durationType === "number") &&
    typeof row.typeName === "string" &&
    typeof row.statusName === "string" &&
    typeof row.usage === "number" &&
    typeof row.totalPaidAmount === "number"
  );
}

function isPagedResponse<T>(
  value: unknown,
  isRow: (row: unknown) => row is T,
): value is PagedResponse<T> {
  if (!value || typeof value !== "object") return false;
  const response = value as Partial<PagedResponse<T>>;
  return (
    Array.isArray(response.rows) &&
    response.rows.every(isRow) &&
    Number.isInteger(response.totalCount) &&
    Number.isInteger(response.page) &&
    Number.isInteger(response.pageSize)
  );
}

function formatAmount(amount: number): string {
  return `Rs ${new Intl.NumberFormat("en-LK", {
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  }).format(amount)}`;
}

function formatDuration(duration: number, durationType: number | null): string {
  const units: Record<number, string> = {
    1: "Day(s)",
    2: "Month(s)",
    3: "Year(s)",
  };
  return `${duration} ${units[durationType ?? 1] ?? "Day(s)"}`;
}

export default function SubscriptionDetailsPage() {
  const navigate = useNavigate();
  const [rows, setRows] = useState<SubscriptionReportRow[]>([]);
  const [totalCount, setTotalCount] = useState(0);
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(
    () => (window.innerWidth >= 1000 ? 10 : 5),
  );
  const [searchText, setSearchText] = useState("");
  const [searchTerm, setSearchTerm] = useState("");
  const [refreshKey, setRefreshKey] = useState(0);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");

  useEffect(() => {
    const breakpoint = window.matchMedia("(min-width: 1000px)");
    const handleBreakpointChange = (event: MediaQueryListEvent) => {
      setPageSize(event.matches ? 10 : 5);
      setPage(1);
    };
    breakpoint.addEventListener("change", handleBreakpointChange);
    return () =>
      breakpoint.removeEventListener("change", handleBreakpointChange);
  }, []);

  useEffect(() => {
    const timer = window.setTimeout(() => {
      setPage(1);
      setSearchTerm(searchText.trim());
    }, 250);
    return () => window.clearTimeout(timer);
  }, [searchText]);

  useEffect(() => {
    let active = true;
    const params = new URLSearchParams({
      page: String(page),
      pageSize: String(pageSize),
      search: searchTerm,
    });

    setLoading(true);
    setError("");
    apiGet<unknown>(
      `/api/admin/portal/subscription-details/search?${params.toString()}`,
    )
      .then((response) => {
        if (!isPagedResponse(response, isSubscriptionReportRow)) {
          throw new Error("The server returned an invalid subscription report.");
        }
        if (!active) return;
        const pageCount = Math.max(1, Math.ceil(response.totalCount / pageSize));
        if (page > pageCount) {
          setPage(pageCount);
          return;
        }
        setRows(response.rows);
        setTotalCount(response.totalCount);
      })
      .catch((cause: unknown) => {
        if (active) {
          setRows([]);
          setTotalCount(0);
          setError(
            cause instanceof Error
              ? cause.message
              : "Subscription details could not be loaded.",
          );
        }
      })
      .finally(() => {
        if (active) setLoading(false);
      });

    return () => {
      active = false;
    };
  }, [page, pageSize, refreshKey, searchTerm]);

  function getExportRows() {
    return rows.map((row) => ({
        "Subscription Name": row.name,
        "Subscription Action": row.actionName,
        Amount: formatAmount(row.amount),
        "No Of Active Duration": formatDuration(row.duration, row.durationType),
        "Subscription Type": row.typeName,
        "Subscription Status": row.statusName,
        Usage: row.usage === 0 ? "No usage" : row.usage,
        "Total Paid Amount": formatAmount(row.totalPaidAmount),
      }));
  }

  function exportCurrentPage(format: AdminExportFormat) {
    return exportAdminRows(format, "subscription-details", getExportRows());
  }

  return (
    <section className="subscription-report" aria-labelledby="subscription-report-title">
      <AdminPageHeader
        title="Subscription Details"
        count={totalCount}
        titleId="subscription-report-title"
      >
        <div className="subscription-report__actions">
          <label className="subscription-report__search">
            <Search size={16} aria-hidden="true" />
            <span className="sr-only">Search subscription details</span>
            <input
              type="search"
              value={searchText}
              placeholder="Quick search..."
              maxLength={120}
              onChange={(event) => {
                setSearchText(event.target.value);
                setPage(1);
              }}
            />
          </label>
          <button
            type="button"
            className="subscription-report__icon-button"
            aria-label="Refresh subscription details"
            disabled={loading}
            onClick={() => setRefreshKey((current) => current + 1)}
          >
            <RefreshCw size={16} aria-hidden="true" />
          </button>
          <ExportDropdown
            disabled={loading || rows.length === 0}
            onExport={exportCurrentPage}
          />
        </div>
      </AdminPageHeader>

      {error && (
        <div className="subscription-report__state is-error" role="alert">
          <span>{error}</span>
          <button
            type="button"
            onClick={() => setRefreshKey((current) => current + 1)}
          >
            Try again
          </button>
        </div>
      )}

      {loading ? (
        <div className="subscription-report__state" role="status">
          Loading subscription details…
        </div>
      ) : error ? null : rows.length === 0 ? (
        <div className="subscription-report__state" role="status">
          {searchTerm
            ? "No subscription plans match your search."
            : "No subscription plans are available."}
        </div>
      ) : (
        <div className="subscription-report__list" aria-live="polite">
          {rows.map((row) => (
            <article className="subscription-report-card" key={row.id}>
              <div className="subscription-report-card__heading">
                <div className="subscription-report-card__primary">
                  <div className="subscription-report__field">
                    <span>Subscription Name</span>
                    <strong>{row.name}</strong>
                  </div>
                  <div className="subscription-report__field">
                    <span>Subscription Action</span>
                    <strong>{row.actionName}</strong>
                  </div>
                </div>
                <button
                  type="button"
                  className="subscription-report__members-button"
                  onClick={() =>
                    navigate(`/admin/reports/subscriptions/${row.id}/members`)
                  }
                >
                  <UsersRound size={14} aria-hidden="true" />
                  View Members
                </button>
              </div>
              <div className="subscription-report-card__details">
                <div className="subscription-report-card__column">
                  <div className="subscription-report__field">
                    <span>Amount</span>
                    <strong>{formatAmount(row.amount)}</strong>
                  </div>
                  <div className="subscription-report__field">
                    <span>Usage</span>
                    <strong>{row.usage === 0 ? "No usage" : formatNumber(row.usage)}</strong>
                  </div>
                </div>
                <div className="subscription-report-card__column">
                  <div className="subscription-report__field">
                    <span>No of Active Duration</span>
                    <strong>{formatDuration(row.duration, row.durationType)}</strong>
                  </div>
                  <div className="subscription-report__field">
                    <span>Total Paid Amount</span>
                    <strong>{formatAmount(row.totalPaidAmount)}</strong>
                  </div>
                </div>
                <div className="subscription-report__field">
                  <span>Subscription Type</span>
                  <strong>{row.typeName}</strong>
                </div>
                <div className="subscription-report__field">
                  <span>Subscription Status</span>
                  <strong>
                    <span
                      className={`subscription-report__status${row.statusName === "Active" ? " is-active" : " is-inactive"}`}
                    >
                      {row.statusName}
                    </span>
                  </strong>
                </div>
              </div>
            </article>
          ))}
        </div>
      )}

      <Pagination
        count={totalCount}
        page={page}
        size={pageSize}
        setPage={setPage}
        setSize={setPageSize}
        disabled={loading}
      />
    </section>
  );
}

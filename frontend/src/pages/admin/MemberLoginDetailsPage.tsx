import { useEffect, useState } from "react";
import { RefreshCw, Search } from "lucide-react";
import { Pagination } from "../../components";
import { apiGet } from "../../lib/api.js";
import { formatDateTime } from "../../model";
import {
  ExportDropdown,
  exportAdminRows,
  type AdminExportFormat,
} from "./SubscriptionPage";
import { AdminPageHeader } from "./AdminProfilePage";
import "./MemberLoginDetailsPage.css";

type MemberLoginRow = {
  id: number;
  fullName: string;
  email: string | null;
  loginDateTime: string;
  ipAddress: string | null;
  userAgent: string | null;
};

type PagedMemberLoginResponse = {
  rows: MemberLoginRow[];
  totalCount: number;
  page: number;
  pageSize: number;
};

function isMemberLoginRow(value: unknown): value is MemberLoginRow {
  if (!value || typeof value !== "object") return false;
  const row = value as Partial<MemberLoginRow>;
  return (
    typeof row.id === "number" &&
    typeof row.fullName === "string" &&
    (row.email === null || typeof row.email === "string") &&
    typeof row.loginDateTime === "string" &&
    (row.ipAddress === null || typeof row.ipAddress === "string") &&
    (row.userAgent === null || typeof row.userAgent === "string")
  );
}

function isPagedMemberLoginResponse(
  value: unknown,
): value is PagedMemberLoginResponse {
  if (!value || typeof value !== "object") return false;
  const response = value as Partial<PagedMemberLoginResponse>;
  return (
    Array.isArray(response.rows) &&
    response.rows.every(isMemberLoginRow) &&
    Number.isInteger(response.totalCount) &&
    Number.isInteger(response.page) &&
    Number.isInteger(response.pageSize)
  );
}

function displayMemberName(fullName: string): string {
  return fullName.trim() || "Unknown member";
}

export default function MemberLoginDetailsPage() {
  const [rows, setRows] = useState<MemberLoginRow[]>([]);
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
    apiGet<PagedMemberLoginResponse>(
      `/api/admin/portal/member-login-details/search?${params.toString()}`,
    )
      .then((response) => {
        if (!isPagedMemberLoginResponse(response)) {
          throw new Error("The server returned an invalid login report.");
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
              : "Member login details could not be loaded.",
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
        "Member Name": displayMemberName(row.fullName),
        Email: row.email || "",
        "Login Date/Time": formatDateTime(row.loginDateTime),
        "IP Address": row.ipAddress || "",
        "User Agent": row.userAgent || "",
      }));
  }

  function exportCurrentPage(format: AdminExportFormat) {
    return exportAdminRows(format, "member-login-details", getExportRows());
  }

  return (
    <section className="member-login-page" aria-labelledby="member-login-title">
      <AdminPageHeader
        title="Member Login Details"
        count={totalCount}
        titleId="member-login-title"
      >
        <div className="member-login-actions">
          <label className="member-login-search">
            <Search size={16} aria-hidden="true" />
            <span className="sr-only">Search member login details</span>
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
            className="member-login-icon-button"
            aria-label="Refresh login details"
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
        <div className="member-login-state is-error" role="alert">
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
        <div className="member-login-state" role="status">
          Loading member login details…
        </div>
      ) : error ? null : rows.length === 0 ? (
        <div className="member-login-state" role="status">
          {searchTerm
            ? "No member login details match your search."
            : "No member login history is available."}
        </div>
      ) : (
        <div className="member-login-list" aria-live="polite">
          {rows.map((row) => (
            <article className="member-login-card" key={row.id}>
              <div className="member-login-card__name">
                <span>Full name</span>
                <strong>{displayMemberName(row.fullName)}</strong>
              </div>
              <div className="member-login-card__metadata">
                <div className="member-login-field">
                  <span>Email</span>
                  <strong>{row.email || "—"}</strong>
                </div>
                <div className="member-login-field">
                  <span>IP address</span>
                  <strong>{row.ipAddress || "—"}</strong>
                </div>
                <div className="member-login-field">
                  <span>Login date time</span>
                  <strong>{formatDateTime(row.loginDateTime)}</strong>
                </div>
              </div>
              <div className="member-login-card__details">
                <span>Details</span>
                <strong>{row.userAgent || "Device details unavailable"}</strong>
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

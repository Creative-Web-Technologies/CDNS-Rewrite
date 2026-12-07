import { useEffect, useState } from "react";
import {
  ChevronLeft,
  RefreshCw,
  Search,
  UserRound,
} from "lucide-react";
import { useNavigate } from "react-router-dom";
import { Pagination } from "../../components";
import { apiGet } from "../../lib/api.js";
import {
  ExportDropdown,
  exportAdminRows,
  type AdminExportFormat,
} from "./SubscriptionPage";
import { AdminPageHeader } from "./AdminProfilePage";
import "./SubscriptionDetailsPage.css";

type SubscriptionMember = {
  id: number;
  memberId: number;
  fullName: string;
  email: string | null;
  mobile: string | null;
  memberType: string;
  statusName: string;
  companyName: string | null;
  tinNumber: string | null;
};

type PagedMembers = {
  subscriptionName: string;
  rows: SubscriptionMember[];
  totalCount: number;
  page: number;
  pageSize: number;
};

function isSubscriptionMember(value: unknown): value is SubscriptionMember {
  if (!value || typeof value !== "object") return false;
  const row = value as Partial<SubscriptionMember>;
  return (
    typeof row.id === "number" &&
    typeof row.memberId === "number" &&
    typeof row.fullName === "string" &&
    (row.email === null || typeof row.email === "string") &&
    (row.mobile === null || typeof row.mobile === "string") &&
    typeof row.memberType === "string" &&
    typeof row.statusName === "string" &&
    (row.companyName === null || typeof row.companyName === "string") &&
    (row.tinNumber === null || typeof row.tinNumber === "string")
  );
}

function isPagedMembers(value: unknown): value is PagedMembers {
  if (!value || typeof value !== "object") return false;
  const response = value as Partial<PagedMembers>;
  return (
    typeof response.subscriptionName === "string" &&
    Array.isArray(response.rows) &&
    response.rows.every(isSubscriptionMember) &&
    Number.isInteger(response.totalCount) &&
    Number.isInteger(response.page) &&
    Number.isInteger(response.pageSize)
  );
}

export default function SubscriptionMembersPage({
  subscriptionId,
}: {
  subscriptionId: number;
}) {
  const navigate = useNavigate();
  const [response, setResponse] = useState<PagedMembers | null>(null);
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
      `/api/admin/portal/subscription-details/${subscriptionId}/members/search?${params.toString()}`,
    )
      .then((result) => {
        if (!isPagedMembers(result)) {
          throw new Error("The server returned an invalid subscription member list.");
        }
        if (!active) return;
        const pageCount = Math.max(1, Math.ceil(result.totalCount / pageSize));
        if (page > pageCount) {
          setPage(pageCount);
          return;
        }
        setResponse(result);
      })
      .catch((cause: unknown) => {
        if (active) {
          setResponse(null);
          setError(
            cause instanceof Error
              ? cause.message
              : "Subscription members could not be loaded.",
          );
        }
      })
      .finally(() => {
        if (active) setLoading(false);
      });

    return () => {
      active = false;
    };
  }, [page, pageSize, refreshKey, searchTerm, subscriptionId]);

  const rows = response?.rows ?? [];
  const totalCount = response?.totalCount ?? 0;

  function getExportRows() {
    return rows.map((row) => ({
        "Full Name": row.fullName,
        Email: row.email ?? "",
        Mobile: row.mobile ?? "",
        "Member Type": row.memberType,
        Status: row.statusName,
        "Company Name": row.companyName ?? "",
        "TIN Number": row.tinNumber ?? "",
      }));
  }

  function exportCurrentPage(format: AdminExportFormat) {
    return exportAdminRows(format, "subscription-members", getExportRows());
  }

  return (
    <section className="subscription-report" aria-labelledby="subscription-members-title">
      <AdminPageHeader
        title={`Subscription - ${response?.subscriptionName ?? "Members"}`}
        count={totalCount}
        titleId="subscription-members-title"
      >
        <div className="subscription-report__actions">
          <label className="subscription-report__search">
            <Search size={16} aria-hidden="true" />
            <span className="sr-only">Search subscription members</span>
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
            aria-label="Refresh subscription members"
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

      <button
        type="button"
        className="subscription-report__back"
        onClick={() => navigate("/admin/reports/subscriptions")}
      >
        <ChevronLeft size={15} aria-hidden="true" />
        Back to Subscription Details
      </button>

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
          Loading subscription members…
        </div>
      ) : error ? null : rows.length === 0 ? (
        <div className="subscription-report__state" role="status">
          {searchTerm
            ? "No members match your search."
            : "No members are assigned to this subscription."}
        </div>
      ) : (
        <div className="subscription-report__list" aria-live="polite">
          {rows.map((row) => (
            <article className="subscription-member-card" key={row.id}>
              <div className="subscription-member-card__heading">
                <div className="subscription-report__field">
                  <span>Full Name</span>
                  <strong>{row.fullName || "Unknown member"}</strong>
                </div>
                <button
                  type="button"
                  className="subscription-report__members-button"
                  onClick={() =>
                    navigate(
                      `/admin/reports/subscriptions/${subscriptionId}/members/${row.memberId}`,
                    )
                  }
                >
                  <UserRound size={14} aria-hidden="true" />
                  View Profile
                </button>
              </div>
              <div className="subscription-member-card__metadata">
                <div className="subscription-report__field">
                  <span>Email</span>
                  <strong>{row.email || "—"}</strong>
                </div>
                <div className="subscription-report__field">
                  <span>Mobile</span>
                  <strong>{row.mobile || "—"}</strong>
                </div>
                <div className="subscription-report__field">
                  <span>Member Type</span>
                  <strong>{row.memberType}</strong>
                </div>
                <div className="subscription-report__field">
                  <span>Status</span>
                  <strong>
                    <span
                      className={`subscription-report__status${row.statusName === "Active" ? " is-active" : " is-inactive"}`}
                    >
                      {row.statusName}
                    </span>
                  </strong>
                </div>
                <div className="subscription-report__field">
                  <span>Company Name</span>
                  <strong>{row.companyName || "—"}</strong>
                </div>
                <div className="subscription-report__field">
                  <span>TIN Number</span>
                  <strong>{row.tinNumber || "—"}</strong>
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

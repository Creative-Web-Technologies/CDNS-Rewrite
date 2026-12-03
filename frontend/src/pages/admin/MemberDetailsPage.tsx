import { useEffect, useState, type FormEvent } from "react";
import { Link } from "react-router-dom";
import { RefreshCw, Search } from "lucide-react";
import { Button, Field, Modal, Pagination } from "../../components";
import { apiGet, apiMutation } from "../../lib/api.js";
import { formatDateTime } from "../../model";
import {
  ExportDropdown,
  exportAdminRows,
  type AdminExportFormat,
} from "./SubscriptionPage";
import { AdminPageHeader } from "./AdminProfilePage";
import "./MemberDetailsPage.css";

type MemberDetailsRow = {
  id: number;
  fullName: string;
  email: string | null;
  mobile: string | null;
  memberType: string;
  status: string;
  active: boolean;
  companyName: string | null;
  tinNumber: string | null;
  createdDateTime: string | null;
};

type MemberDetailsResponse = {
  rows: MemberDetailsRow[];
  totalCount: number;
  page: number;
  pageSize: number;
};

function isMemberDetailsResponse(value: unknown): value is MemberDetailsResponse {
  if (!value || typeof value !== "object") return false;
  const response = value as Partial<MemberDetailsResponse>;
  return (
    Array.isArray(response.rows) &&
    Number.isInteger(response.totalCount) &&
    Number.isInteger(response.page) &&
    Number.isInteger(response.pageSize) &&
    response.rows.every(
      (row) =>
        typeof row.id === "number" &&
        typeof row.fullName === "string" &&
        typeof row.memberType === "string" &&
        typeof row.status === "string" &&
        typeof row.active === "boolean",
    )
  );
}

export default function MemberDetailsPage() {
  const [rows, setRows] = useState<MemberDetailsRow[]>([]);
  const [totalCount, setTotalCount] = useState(0);
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(
    () => (window.innerWidth >= 1000 ? 10 : 5),
  );
  const [searchText, setSearchText] = useState("");
  const [searchTerm, setSearchTerm] = useState("");
  const [memberType, setMemberType] = useState("");
  const [refreshKey, setRefreshKey] = useState(0);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [passwordTarget, setPasswordTarget] = useState<MemberDetailsRow | null>(
    null,
  );
  const [password, setPassword] = useState("");
  const [actionError, setActionError] = useState("");
  const [actionSubmitting, setActionSubmitting] = useState(false);
  const [toast, setToast] = useState("");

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
    if (memberType) params.set("memberType", memberType);

    setLoading(true);
    setError("");
    apiGet<unknown>(`/api/admin/portal/members/search?${params.toString()}`)
      .then((result) => {
        if (!isMemberDetailsResponse(result)) {
          throw new Error("The server returned an invalid member report.");
        }
        if (!active) return;
        const lastPage = Math.max(1, Math.ceil(result.totalCount / pageSize));
        if (page > lastPage) {
          setPage(lastPage);
          return;
        }
        setRows(result.rows);
        setTotalCount(result.totalCount);
      })
      .catch((cause: unknown) => {
        if (active) {
          setRows([]);
          setTotalCount(0);
          setError(
            cause instanceof Error
              ? cause.message
              : "The member report could not be loaded.",
          );
        }
      })
      .finally(() => {
        if (active) setLoading(false);
      });

    return () => {
      active = false;
    };
  }, [memberType, page, pageSize, refreshKey, searchTerm]);

  function getExportRows() {
    return rows.map((row) => ({
        "Full Name": row.fullName,
        Email: row.email ?? "",
        Mobile: row.mobile ?? "",
        "Member Type": row.memberType,
        Status: row.status,
        Company: row.companyName ?? "",
        TIN: row.tinNumber ?? "",
        "Created Date Time": formatDateTime(row.createdDateTime),
      }));
  }

  function exportRows(format: AdminExportFormat) {
    return exportAdminRows(format, "member-details", getExportRows());
  }

  async function submitPasswordReset(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!passwordTarget || actionSubmitting) return;
    setActionError("");
    setActionSubmitting(true);
    try {
      await apiMutation(
        `/api/admin/portal/members/${passwordTarget.id}/password`,
        "POST",
        { password },
      );
      setPasswordTarget(null);
      setPassword("");
      setToast("Member password reset");
    } catch (cause) {
      setActionError(
        cause instanceof Error ? cause.message : "Password reset failed.",
      );
    } finally {
      setActionSubmitting(false);
    }
  }

  return (
    <section className="member-details" aria-labelledby="member-details-title">
      <AdminPageHeader
        title="Member Details"
        count={totalCount}
        titleId="member-details-title"
      >
        <div className="member-details__actions">
          <label className="member-details__search">
            <Search size={17} aria-hidden="true" />
            <span className="sr-only">Search member details</span>
            <input
              type="search"
              value={searchText}
              placeholder="Quick search..."
              maxLength={120}
              onChange={(event) => setSearchText(event.target.value)}
            />
          </label>
          <label className="member-details__filter">
            <span className="sr-only">Filter by member type</span>
            <select
              value={memberType}
              onChange={(event) => {
                setMemberType(event.target.value);
                setPage(1);
              }}
            >
              <option value="">All member types</option>
              <option value="1">Member</option>
              <option value="2">Master Member</option>
            </select>
          </label>
          <button
            type="button"
            className="member-details__icon-button"
            aria-label="Refresh member details"
            disabled={loading}
            onClick={() => setRefreshKey((current) => current + 1)}
          >
            <RefreshCw size={17} aria-hidden="true" />
          </button>
          <ExportDropdown
            disabled={loading || rows.length === 0}
            onExport={exportRows}
          />
        </div>
      </AdminPageHeader>

      {error && (
        <div className="member-details__state is-error" role="alert">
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
        <div className="member-details__state" role="status">
          Loading member details…
        </div>
      ) : error ? null : rows.length === 0 ? (
        <div className="member-details__state" role="status">
          {searchTerm || memberType
            ? "No members match these filters."
            : "No member details are available."}
        </div>
      ) : (
        <div className="member-details__list">
          {rows.map((row) => (
            <article className="member-details-card" key={row.id}>
              <header className="member-details-card__heading">
                <div>
                  <span className="member-details__label">Full Name</span>
                  <h2>{row.fullName || "Unknown member"}</h2>
                </div>
                <div className="member-details-card__actions">
                  <Link
                    className="member-details__profile-button"
                    to={`/admin/reports/members/${row.id}`}
                  >
                    View Profile
                  </Link>
                  <button
                    type="button"
                    className="member-details__password-button"
                    disabled={row.status === "No account"}
                    onClick={() => {
                      setActionError("");
                      setPassword("");
                      setPasswordTarget(row);
                    }}
                  >
                    Reset Password
                  </button>
                </div>
              </header>
              <div className="member-details-card__fields">
                <MemberDetailField label="Email" value={row.email} />
                <MemberDetailField label="Mobile" value={row.mobile} />
                <MemberDetailField label="Member Type" value={row.memberType} />
                <div className="member-details__field">
                  <span className="member-details__label">Status</span>
                  <strong
                    className={`member-details__status${
                      row.active
                        ? " is-active"
                        : row.status === "No account"
                          ? " is-neutral"
                          : " is-inactive"
                    }`}
                  >
                    {row.status}
                  </strong>
                </div>
                <MemberDetailField label="Company Name" value={row.companyName} />
                <MemberDetailField label="TIN Number" value={row.tinNumber} />
                <MemberDetailField
                  label="Created Date Time"
                  value={
                    row.createdDateTime
                      ? formatDateTime(row.createdDateTime)
                      : "—"
                  }
                />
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
        setSize={(size) => {
          setPageSize(size);
          setPage(1);
        }}
        disabled={loading}
      />

      {passwordTarget && (
        <Modal
          title={`Reset password for ${passwordTarget.fullName || "member"}`}
          onClose={() => {
            if (actionSubmitting) return;
            setPasswordTarget(null);
            setPassword("");
            setActionError("");
          }}
          className="employee-modal"
          footer={
            <>
              <Button
                disabled={actionSubmitting}
                onClick={() => {
                  setPasswordTarget(null);
                  setPassword("");
                  setActionError("");
                }}
              >
                Cancel
              </Button>
              <Button
                type="submit"
                form="member-details-password-reset-form"
                tone="primary"
                disabled={actionSubmitting}
              >
                {actionSubmitting ? "Resetting…" : "Reset Password"}
              </Button>
            </>
          }
        >
          <form
            id="member-details-password-reset-form"
            className="employee-form"
            onSubmit={(event) => void submitPasswordReset(event)}
          >
            <p>
              Enter a temporary password with at least 12 characters. Share it
              with the member using a secure channel.
            </p>
            <Field label="Temporary password" required>
              <input
                type="password"
                autoComplete="new-password"
                minLength={12}
                maxLength={100}
                required
                value={password}
                onChange={(event) => setPassword(event.target.value)}
              />
            </Field>
            {actionError && (
              <p className="request-error-message" role="alert">
                {actionError}
              </p>
            )}
          </form>
        </Modal>
      )}
      {toast && (
        <div className="toast" role="status">
          {toast}
          <button
            type="button"
            aria-label="Dismiss notification"
            onClick={() => setToast("")}
          >
            ×
          </button>
        </div>
      )}
    </section>
  );
}

function MemberDetailField({
  label,
  value,
}: {
  label: string;
  value: string | null;
}) {
  return (
    <div className="member-details__field">
      <span className="member-details__label">{label}</span>
      <strong>{value || "—"}</strong>
    </div>
  );
}

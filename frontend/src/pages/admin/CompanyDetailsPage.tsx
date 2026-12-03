import { useEffect, useState, type FormEvent } from "react";
import { RefreshCw, Search } from "lucide-react";
import { Button, Field, Modal, Pagination } from "../../components";
import { apiGet, apiMutation } from "../../lib/api.js";
import {
  ExportDropdown,
  exportAdminRows,
  type AdminExportFormat,
} from "./SubscriptionPage";
import { AdminPageHeader } from "./AdminProfilePage";
import "./CompanyDetailsPage.css";

type CompanyDetailsRow = {
  id: number;
  companyId: number;
  memberId: number | null;
  companyName: string;
  tinNumber: string;
  memberEmail: string | null;
  mobile: string | null;
  memberName: string | null;
  designation: string | null;
  status: string;
  active: boolean;
  memberHasAccount: boolean;
};

type CompanyDetailsResponse = {
  rows: CompanyDetailsRow[];
  totalCount: number;
  page: number;
  pageSize: number;
};

type CompanyFilters = {
  search: string;
};

const emptyFilters: CompanyFilters = {
  search: "",
};

function isCompanyDetailsResponse(value: unknown): value is CompanyDetailsResponse {
  if (!value || typeof value !== "object") return false;
  const response = value as Partial<CompanyDetailsResponse>;
  return (
    Array.isArray(response.rows) &&
    Number.isInteger(response.totalCount) &&
    Number.isInteger(response.page) &&
    Number.isInteger(response.pageSize) &&
    response.rows.every(
      (row) =>
        typeof row.id === "number" &&
        typeof row.companyId === "number" &&
        typeof row.companyName === "string" &&
        typeof row.tinNumber === "string" &&
        typeof row.status === "string" &&
        typeof row.active === "boolean" &&
        typeof row.memberHasAccount === "boolean",
    )
  );
}

export default function CompanyDetailsPage({
  canActivateCompany,
  canSuspendCompany,
  canResetPassword,
}: {
  canActivateCompany: boolean;
  canSuspendCompany: boolean;
  canResetPassword: boolean;
}) {
  const [rows, setRows] = useState<CompanyDetailsRow[]>([]);
  const [totalCount, setTotalCount] = useState(0);
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(
    () => (window.innerWidth >= 1000 ? 10 : 5),
  );
  const [filterInputs, setFilterInputs] = useState<CompanyFilters>(emptyFilters);
  const [filters, setFilters] = useState<CompanyFilters>(emptyFilters);
  const [refreshKey, setRefreshKey] = useState(0);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [pendingStatus, setPendingStatus] = useState<{
    row: CompanyDetailsRow;
    active: boolean;
  } | null>(null);
  const [passwordTarget, setPasswordTarget] =
    useState<CompanyDetailsRow | null>(null);
  const [password, setPassword] = useState("");
  const [actionError, setActionError] = useState("");
  const [actionSubmitting, setActionSubmitting] = useState(false);
  const [toast, setToast] = useState("");

  useEffect(() => {
    const breakpoint = window.matchMedia("(min-width: 1000px)");
    const handleBreakpointChange = (event: MediaQueryListEvent) => {
      setLoading(true);
      setError("");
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
      setFilters({
        search: filterInputs.search.trim(),
      });
    }, 300);
    return () => window.clearTimeout(timer);
  }, [filterInputs]);

  useEffect(() => {
    let active = true;
    const params = new URLSearchParams({
      page: String(page),
      pageSize: String(pageSize),
      ...filters,
    });

    apiGet<unknown>(`/api/admin/portal/companies/search?${params.toString()}`)
      .then((result) => {
        if (!isCompanyDetailsResponse(result)) {
          throw new Error("The server returned an invalid company report.");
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
              : "Company details could not be loaded.",
          );
        }
      })
      .finally(() => {
        if (active) setLoading(false);
      });

    return () => {
      active = false;
    };
  }, [filters, page, pageSize, refreshKey]);

  function setFilter(key: keyof CompanyFilters, value: string) {
    setLoading(true);
    setError("");
    setFilterInputs((current) => ({ ...current, [key]: value }));
  }

  function changePage(nextPage: number) {
    setLoading(true);
    setError("");
    setPage(nextPage);
  }

  function changePageSize(nextPageSize: number) {
    setLoading(true);
    setError("");
    setPageSize(nextPageSize);
    setPage(1);
  }

  function refresh() {
    setLoading(true);
    setError("");
    setRefreshKey((current) => current + 1);
  }

  function getExportRows() {
    return rows.map((row) => ({
        "Company Name": row.companyName,
        TIN: row.tinNumber,
        "Member Email": row.memberEmail ?? "",
        Mobile: row.mobile ?? "",
        "Member Name": row.memberName ?? "",
        Designation: row.designation ?? "",
        Status: row.status,
      }));
  }

  function exportRows(format: AdminExportFormat) {
    return exportAdminRows(format, "company-details", getExportRows());
  }

  async function submitStatusChange() {
    if (!pendingStatus || actionSubmitting) return;
    setActionError("");
    setActionSubmitting(true);
    try {
      await apiMutation(
        `/api/admin/portal/companies/${pendingStatus.row.companyId}/status`,
        "PATCH",
        { active: pendingStatus.active },
      );
      setToast(
        pendingStatus.active
          ? "Company activated"
          : "Company suspended",
      );
      setPendingStatus(null);
      refresh();
    } catch (cause) {
      setActionError(
        cause instanceof Error
          ? cause.message
          : "Company status could not be changed.",
      );
    } finally {
      setActionSubmitting(false);
    }
  }

  async function submitPasswordReset(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!passwordTarget?.memberId || actionSubmitting) return;
    setActionError("");
    setActionSubmitting(true);
    try {
      await apiMutation(
        `/api/admin/portal/members/${passwordTarget.memberId}/password`,
        "POST",
        { password },
      );
      setToast("Member password reset");
      setPasswordTarget(null);
      setPassword("");
    } catch (cause) {
      setActionError(
        cause instanceof Error ? cause.message : "Password reset failed.",
      );
    } finally {
      setActionSubmitting(false);
    }
  }

  return (
    <section
      className="company-details-page"
      aria-labelledby="company-details-title"
    >
      <AdminPageHeader
        title="Company Details"
        count={totalCount}
        titleId="company-details-title"
      >
        <div className="company-details-toolbar__actions">
          <label className="company-details-search">
            <Search size={17} aria-hidden="true" />
            <span className="sr-only">Quick search companies and members</span>
            <input
              type="search"
              maxLength={120}
              placeholder="Quick search..."
              value={filterInputs.search}
              onChange={(event) => setFilter("search", event.target.value)}
            />
          </label>
          <button
            type="button"
            className="company-details-icon-button"
            aria-label="Refresh company details"
            disabled={loading}
            onClick={refresh}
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
        <div className="company-details-state is-error" role="alert">
          <span>{error}</span>
          <button
            type="button"
            onClick={refresh}
          >
            Try again
          </button>
        </div>
      )}
      {loading ? (
        <div className="company-details-state" role="status">
          Loading company details…
        </div>
      ) : error ? null : rows.length === 0 ? (
        <div className="company-details-state" role="status">
          {Object.values(filters).some(Boolean)
            ? "No companies match these filters."
            : "No company details are available."}
        </div>
      ) : (
        <div className="company-details-list" aria-live="polite">
          {rows.map((row) => {
            const canChangeStatus = row.active
              ? canSuspendCompany
              : canActivateCompany;
            return (
              <article className="company-details-card" key={row.id}>
                <header className="company-details-card__heading">
                  <CompanyField
                    label="Company Name"
                    value={row.companyName}
                    prominent
                  />
                  <div className="company-details-card__actions">
                    <Button
                      tone="amber"
                      disabled={!canChangeStatus || actionSubmitting}
                      title={
                        canChangeStatus
                          ? undefined
                          : "You do not have permission to change company status."
                      }
                      onClick={() => {
                        setActionError("");
                        setPendingStatus({ row, active: !row.active });
                      }}
                    >
                      {row.active ? "Suspend" : "Activate"}
                    </Button>
                    <Button
                      tone="purple"
                      disabled={
                        !canResetPassword ||
                        !row.memberHasAccount ||
                        !row.memberId ||
                        actionSubmitting
                      }
                      title={
                        !canResetPassword
                          ? "You do not have permission to reset this member's password."
                          : !row.memberHasAccount
                            ? "This member has no sign-in account."
                            : undefined
                      }
                      onClick={() => {
                        setActionError("");
                        setPassword("");
                        setPasswordTarget(row);
                      }}
                    >
                      Reset Password
                    </Button>
                  </div>
                </header>
                <div className="company-details-card__fields">
                  <CompanyField label="TIN Number" value={row.tinNumber} />
                  <CompanyField label="Email" value={row.memberEmail} />
                  <CompanyField label="Mobile" value={row.mobile} />
                  <div className="company-details-field">
                    <span className="company-details-label">Status</span>
                    <strong
                      className={`company-details-status${
                        row.active ? " is-active" : " is-inactive"
                      }`}
                    >
                      {row.status}
                    </strong>
                  </div>
                  <CompanyField label="Member Name" value={row.memberName} />
                  <CompanyField label="Designation" value={row.designation} />
                </div>
              </article>
            );
          })}
        </div>
      )}

      <Pagination
        count={totalCount}
        page={page}
        size={pageSize}
        setPage={changePage}
        setSize={changePageSize}
        disabled={loading}
      />

      {pendingStatus && (
        <Modal
          title={
            pendingStatus.active ? "Activate company?" : "Suspend company?"
          }
          onClose={() => {
            if (actionSubmitting) return;
            setPendingStatus(null);
            setActionError("");
          }}
          className="company-details-modal"
          footer={
            <>
              <Button
                disabled={actionSubmitting}
                onClick={() => {
                  setPendingStatus(null);
                  setActionError("");
                }}
              >
                Cancel
              </Button>
              <Button
                tone={pendingStatus.active ? "primary" : "amber"}
                disabled={actionSubmitting}
                onClick={() => void submitStatusChange()}
              >
                {actionSubmitting
                  ? "Saving…"
                  : pendingStatus.active
                    ? "Activate Company"
                    : "Suspend Company"}
              </Button>
            </>
          }
        >
          <p>
            {pendingStatus.active
              ? `Activate ${pendingStatus.row.companyName}? Member accounts suspended by this company's suspension will also be restored.`
              : `Suspend ${pendingStatus.row.companyName}? Active member accounts linked to this company will also be suspended.`}
          </p>
          {actionError && (
            <p className="company-details-modal__error" role="alert">
              {actionError}
            </p>
          )}
        </Modal>
      )}

      {passwordTarget && (
        <Modal
          title={`Reset password for ${passwordTarget.memberName || "member"}`}
          onClose={() => {
            if (actionSubmitting) return;
            setPasswordTarget(null);
            setPassword("");
            setActionError("");
          }}
          className="company-details-modal"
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
                form="company-member-password-reset-form"
                tone="primary"
                disabled={actionSubmitting}
              >
                {actionSubmitting ? "Resetting…" : "Reset Password"}
              </Button>
            </>
          }
        >
          <form
            id="company-member-password-reset-form"
            className="company-details-password-form"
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
              <p className="company-details-modal__error" role="alert">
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

function CompanyField({
  label,
  value,
  prominent = false,
}: {
  label: string;
  value: string | null | undefined;
  prominent?: boolean;
}) {
  return (
    <div
      className={`company-details-field${
        prominent ? " company-details-field--prominent" : ""
      }`}
    >
      <span className="company-details-label">{label}</span>
      <strong>{value?.trim() || "—"}</strong>
    </div>
  );
}

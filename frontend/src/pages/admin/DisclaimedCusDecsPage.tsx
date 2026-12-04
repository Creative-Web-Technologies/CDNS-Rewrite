import { useEffect, useState } from "react";
import {
  FolderPlus,
  RefreshCw,
  Search,
} from "lucide-react";
import { Pagination } from "../../components";
import { apiGet } from "../../lib/api.js";
import { formatDateTime } from "../../model";
import {
  ExportDropdown,
  exportAdminRows,
  type AdminExportFormat,
} from "./SubscriptionPage";
import { AdminPageHeader } from "./AdminProfilePage";
import "./DisclaimedCusDecsPage.css";

type DisclaimedCusDecRow = {
  id: number;
  cusDecNumber: string | null;
  officeCode: string | null;
  declarantTinNumber: string | null;
  consigneeTinNumber: string | null;
  declarantDisclaimed: boolean;
  declarantDisclaimedBy: string | null;
  declarantDisclaimedDateTime: string | null;
  consigneeDisclaimed: boolean;
  consigneeDisclaimedBy: string | null;
  consigneeDisclaimedDateTime: string | null;
};

type PagedDisclaimedCusDecResponse = {
  rows: DisclaimedCusDecRow[];
  totalCount: number;
  page: number;
  pageSize: number;
};

function isDisclaimedCusDecRow(value: unknown): value is DisclaimedCusDecRow {
  if (!value || typeof value !== "object") return false;
  const row = value as Partial<DisclaimedCusDecRow>;
  return (
    typeof row.id === "number" &&
    (row.cusDecNumber === null || typeof row.cusDecNumber === "string") &&
    (row.officeCode === null || typeof row.officeCode === "string") &&
    (row.declarantTinNumber === null || typeof row.declarantTinNumber === "string") &&
    (row.consigneeTinNumber === null || typeof row.consigneeTinNumber === "string") &&
    typeof row.declarantDisclaimed === "boolean" &&
    (row.declarantDisclaimedBy === null || typeof row.declarantDisclaimedBy === "string") &&
    (row.declarantDisclaimedDateTime === null ||
      typeof row.declarantDisclaimedDateTime === "string") &&
    typeof row.consigneeDisclaimed === "boolean" &&
    (row.consigneeDisclaimedBy === null || typeof row.consigneeDisclaimedBy === "string") &&
    (row.consigneeDisclaimedDateTime === null ||
      typeof row.consigneeDisclaimedDateTime === "string")
  );
}

function isPagedDisclaimedCusDecResponse(
  value: unknown,
): value is PagedDisclaimedCusDecResponse {
  if (!value || typeof value !== "object") return false;
  const response = value as Partial<PagedDisclaimedCusDecResponse>;
  return (
    Array.isArray(response.rows) &&
    response.rows.every(isDisclaimedCusDecRow) &&
    Number.isInteger(response.totalCount) &&
    Number.isInteger(response.page) &&
    Number.isInteger(response.pageSize)
  );
}

function displayDisclaimant(disclaimed: boolean, name: string | null): string {
  if (!disclaimed) return "Not disclaimed";
  return name?.trim() || "Member unavailable";
}

function displayDisclaimerDate(
  disclaimed: boolean,
  dateTime: string | null,
): string {
  if (!disclaimed) return "—";
  return dateTime ? formatDateTime(dateTime) : "Not recorded";
}

export default function DisclaimedCusDecsPage() {
  const [rows, setRows] = useState<DisclaimedCusDecRow[]>([]);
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
      setLoading(true);
      setError("");
      setPageSize(event.matches ? 10 : 5);
      setPage(1);
    };
    breakpoint.addEventListener("change", handleBreakpointChange);
    return () =>
      breakpoint.removeEventListener("change", handleBreakpointChange);
  }, []);

  function beginLoading() {
    setLoading(true);
    setError("");
  }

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

    apiGet<PagedDisclaimedCusDecResponse>(
      `/api/admin/portal/disclaimed-cusdecs/search?${params.toString()}`,
    )
      .then((response) => {
        if (!isPagedDisclaimedCusDecResponse(response)) {
          throw new Error("The server returned an invalid disclaimed CusDec report.");
        }

        if (!active) return;
        if (response.page !== page) setPage(response.page);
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
              : "Disclaimed CusDec details could not be loaded.",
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
        "CusDec Number": row.cusDecNumber || "",
        Office: row.officeCode || "",
        "Declarant TIN": row.declarantTinNumber || "",
        "Consignee TIN": row.consigneeTinNumber || "",
        "Disclaiming Declarant": displayDisclaimant(
          row.declarantDisclaimed,
          row.declarantDisclaimedBy,
        ),
        "Declarant Disclaimer Date/Time": displayDisclaimerDate(
          row.declarantDisclaimed,
          row.declarantDisclaimedDateTime,
        ),
        "Disclaiming Consignee": displayDisclaimant(
          row.consigneeDisclaimed,
          row.consigneeDisclaimedBy,
        ),
        "Consignee Disclaimer Date/Time": displayDisclaimerDate(
          row.consigneeDisclaimed,
          row.consigneeDisclaimedDateTime,
        ),
      }));
  }

  function exportCurrentPage(format: AdminExportFormat) {
    return exportAdminRows(format, "disclaimed-cusdecs", getExportRows());
  }

  return (
    <section
      className="disclaimed-cusdecs-page"
      aria-labelledby="disclaimed-cusdecs-title"
    >
      <AdminPageHeader
        title="Disclaimed CusDecs"
        count={totalCount}
        titleId="disclaimed-cusdecs-title"
      >
        <div className="disclaimed-cusdecs-actions">
          <label className="disclaimed-cusdecs-search">
            <Search size={16} aria-hidden="true" />
            <span className="disclaimed-cusdecs-sr-only">
              Search disclaimed CusDecs
            </span>
            <input
              type="search"
              value={searchText}
              placeholder="Quick search..."
              maxLength={120}
              onChange={(event) => {
                const nextSearchText = event.target.value;
                if (nextSearchText.trim() !== searchTerm || page !== 1) {
                  beginLoading();
                }
                setSearchText(nextSearchText);
                setPage(1);
              }}
            />
          </label>
          <button
            type="button"
            className="disclaimed-cusdecs-icon-button"
            aria-label="Refresh disclaimed CusDecs"
            disabled={loading}
            onClick={() => {
              beginLoading();
              setRefreshKey((current) => current + 1);
            }}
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
        <div className="disclaimed-cusdecs-state is-error" role="alert">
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
        <div className="disclaimed-cusdecs-state" role="status">
          Loading disclaimed CusDecs…
        </div>
      ) : error ? null : rows.length === 0 ? (
        <div className="disclaimed-cusdecs-empty" role="status">
          <div className="disclaimed-cusdecs-empty-icon">
            <FolderPlus size={23} aria-hidden="true" />
          </div>
          <strong>
            {searchTerm
              ? "No disclaimed CusDecs match your search"
              : "No disclaimed CusDecs found"}
          </strong>
          <span>
            {searchTerm
              ? "Try a different search term."
              : "Disclaimed declaration details will appear here."}
          </span>
        </div>
      ) : (
        <div className="disclaimed-cusdecs-list" aria-live="polite">
          {rows.map((row) => (
            <article className="disclaimed-cusdec-card" key={row.id}>
              <div className="disclaimed-cusdec-card__heading">
                <span>CusDec Number</span>
                <strong>{row.cusDecNumber || "—"}</strong>
              </div>
              <div className="disclaimed-cusdec-card__fields">
                <div className="disclaimed-cusdec-field">
                  <span>Office</span>
                  <strong>{row.officeCode || "—"}</strong>
                </div>
                <div className="disclaimed-cusdec-field">
                  <span>Declarant TIN</span>
                  <strong>{row.declarantTinNumber || "—"}</strong>
                </div>
                <div className="disclaimed-cusdec-field">
                  <span>Consignee TIN</span>
                  <strong>{row.consigneeTinNumber || "—"}</strong>
                </div>
                <div className="disclaimed-cusdec-field">
                  <span>Disclaiming Declarant</span>
                  <strong>
                    {displayDisclaimant(
                      row.declarantDisclaimed,
                      row.declarantDisclaimedBy,
                    )}
                  </strong>
                </div>
                <div className="disclaimed-cusdec-field">
                  <span>Declarant Disclaimer Date/Time</span>
                  <strong>
                    {displayDisclaimerDate(
                      row.declarantDisclaimed,
                      row.declarantDisclaimedDateTime,
                    )}
                  </strong>
                </div>
                <div className="disclaimed-cusdec-field">
                  <span>Disclaiming Consignee</span>
                  <strong>
                    {displayDisclaimant(
                      row.consigneeDisclaimed,
                      row.consigneeDisclaimedBy,
                    )}
                  </strong>
                </div>
                <div className="disclaimed-cusdec-field">
                  <span>Consignee Disclaimer Date/Time</span>
                  <strong>
                    {displayDisclaimerDate(
                      row.consigneeDisclaimed,
                      row.consigneeDisclaimedDateTime,
                    )}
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
        setPage={(nextPage) => {
          beginLoading();
          setPage(nextPage);
        }}
        setSize={setPageSize}
        disabled={loading}
      />
    </section>
  );
}

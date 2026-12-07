import { useEffect, useRef, useState, type FormEvent } from "react";
import { useNavigate } from "react-router-dom";
import {
  ChevronDown,
  Copy,
  Download,
  File,
  FileSpreadsheet,
  FileText,
  Printer,
} from "lucide-react";
import {
  Button,
  Asset,
  DesignScreen,
  Field,
  Modal,
  Pagination,
  Toolbar,
} from "../../components";
import { apiGet, apiMutation } from "../../lib/api.js";
import { exportCsv } from "../../model";
import { AdminPageHeader } from "./AdminProfilePage";
import "./SubscriptionPage.css";

export type AdminExportFormat = "print" | "csv" | "excel" | "pdf" | "copy";

type ZipEntry = { name: string; data: Uint8Array };

function crc32(data: Uint8Array): number {
  let crc = 0xffffffff;
  for (const byte of data) {
    crc ^= byte;
    for (let bit = 0; bit < 8; bit += 1) {
      crc = (crc >>> 1) ^ (crc & 1 ? 0xedb88320 : 0);
    }
  }
  return (crc ^ 0xffffffff) >>> 0;
}

function createZip(entries: ZipEntry[]): ArrayBuffer {
  const encoder = new TextEncoder();
  const prepared = entries.map((entry) => ({
    name: encoder.encode(entry.name),
    data: entry.data,
    crc: crc32(entry.data),
  }));
  const localSize = prepared.reduce(
    (size, entry) => size + 30 + entry.name.length + entry.data.length,
    0,
  );
  const centralSize = prepared.reduce(
    (size, entry) => size + 46 + entry.name.length,
    0,
  );
  const buffer = new ArrayBuffer(localSize + centralSize + 22);
  const bytes = new Uint8Array(buffer);
  const view = new DataView(buffer);
  const localOffsets: number[] = [];
  let offset = 0;

  for (const entry of prepared) {
    localOffsets.push(offset);
    view.setUint32(offset, 0x04034b50, true);
    view.setUint16(offset + 4, 20, true);
    view.setUint16(offset + 6, 0x0800, true);
    view.setUint16(offset + 8, 0, true);
    view.setUint16(offset + 12, 33, true);
    view.setUint32(offset + 14, entry.crc, true);
    view.setUint32(offset + 18, entry.data.length, true);
    view.setUint32(offset + 22, entry.data.length, true);
    view.setUint16(offset + 26, entry.name.length, true);
    view.setUint16(offset + 28, 0, true);
    bytes.set(entry.name, offset + 30);
    bytes.set(entry.data, offset + 30 + entry.name.length);
    offset += 30 + entry.name.length + entry.data.length;
  }

  const centralOffset = offset;
  prepared.forEach((entry, index) => {
    view.setUint32(offset, 0x02014b50, true);
    view.setUint16(offset + 4, 20, true);
    view.setUint16(offset + 6, 20, true);
    view.setUint16(offset + 8, 0x0800, true);
    view.setUint16(offset + 10, 0, true);
    view.setUint16(offset + 14, 33, true);
    view.setUint32(offset + 16, entry.crc, true);
    view.setUint32(offset + 20, entry.data.length, true);
    view.setUint32(offset + 24, entry.data.length, true);
    view.setUint16(offset + 28, entry.name.length, true);
    view.setUint16(offset + 30, 0, true);
    view.setUint16(offset + 32, 0, true);
    view.setUint16(offset + 34, 0, true);
    view.setUint16(offset + 36, 0, true);
    view.setUint32(offset + 38, 0, true);
    view.setUint32(offset + 42, localOffsets[index], true);
    bytes.set(entry.name, offset + 46);
    offset += 46 + entry.name.length;
  });

  const centralLength = offset - centralOffset;
  view.setUint32(offset, 0x06054b50, true);
  view.setUint16(offset + 4, 0, true);
  view.setUint16(offset + 6, 0, true);
  view.setUint16(offset + 8, prepared.length, true);
  view.setUint16(offset + 10, prepared.length, true);
  view.setUint32(offset + 12, centralLength, true);
  view.setUint32(offset + 16, centralOffset, true);
  view.setUint16(offset + 20, 0, true);
  return buffer;
}

function createXlsx(rows: Record<string, unknown>[]): ArrayBuffer {
  const columns = Object.keys(rows[0] ?? {});
  const escapeXml = (value: unknown) =>
    Array.from(String(value ?? ""))
      .filter((character) => {
        const code = character.charCodeAt(0);
        return code >= 0x20 || code === 0x09 || code === 0x0a || code === 0x0d;
      })
      .join("")
      .replaceAll("&", "&amp;")
      .replaceAll("<", "&lt;")
      .replaceAll(">", "&gt;")
      .replaceAll('"', "&quot;")
      .replaceAll("'", "&apos;");
  const columnName = (index: number) => {
    let value = index + 1;
    let name = "";
    while (value > 0) {
      value -= 1;
      name = String.fromCharCode(65 + (value % 26)) + name;
      value = Math.floor(value / 26);
    }
    return name;
  };
  const records = [columns, ...rows.map((row) => columns.map((key) => row[key]))];
  const sheetRows = records
    .map(
      (record, rowIndex) =>
        `<row r="${rowIndex + 1}">${record
          .map((value, columnIndex) => {
            const reference = `${columnName(columnIndex)}${rowIndex + 1}`;
            if (typeof value === "number" && Number.isFinite(value)) {
              return `<c r="${reference}"><v>${value}</v></c>`;
            }
            if (typeof value === "boolean") {
              return `<c r="${reference}" t="b"><v>${value ? 1 : 0}</v></c>`;
            }
            return `<c r="${reference}" t="inlineStr"><is><t xml:space="preserve">${escapeXml(value)}</t></is></c>`;
          })
          .join("")}</row>`,
    )
    .join("");
  const files = [
    {
      name: "[Content_Types].xml",
      content:
        '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/></Types>',
    },
    {
      name: "_rels/.rels",
      content:
        '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>',
    },
    {
      name: "xl/workbook.xml",
      content:
        '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Data" sheetId="1" r:id="rId1"/></sheets></workbook>',
    },
    {
      name: "xl/_rels/workbook.xml.rels",
      content:
        '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/></Relationships>',
    },
    {
      name: "xl/worksheets/sheet1.xml",
      content: `<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>${sheetRows}</sheetData></worksheet>`,
    },
  ];
  const encoder = new TextEncoder();
  return createZip(
    files.map((file) => ({
      name: file.name,
      data: encoder.encode(file.content),
    })),
  );
}

// Shared export behavior stays in this allowed page file to avoid adding files.
// eslint-disable-next-line react/only-export-components
export function exportAdminRows(
  format: AdminExportFormat,
  fileName: string,
  rows: Record<string, unknown>[],
): void | Promise<void> {
  if (rows.length === 0) return;
  const columns = Object.keys(rows[0]);
  const escapeHtml = (value: unknown) =>
    String(value ?? "")
      .replaceAll("&", "&amp;")
      .replaceAll("<", "&lt;")
      .replaceAll(">", "&gt;")
      .replaceAll('"', "&quot;")
      .replaceAll("'", "&#39;");
  const table = `<table><thead><tr>${columns
    .map((column) => `<th>${escapeHtml(column)}</th>`)
    .join("")}</tr></thead><tbody>${rows
    .map(
      (row) =>
        `<tr>${columns
          .map((column) => `<td>${escapeHtml(row[column])}</td>`)
          .join("")}</tr>`,
    )
    .join("")}</tbody></table>`;

  if (format === "csv") {
    exportCsv(fileName, rows);
    return;
  }

  if (format === "excel") {
    const url = URL.createObjectURL(
      new Blob([createXlsx(rows)], {
        type: "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
      }),
    );
    const link = document.createElement("a");
    link.href = url;
    link.download = `${fileName}.xlsx`;
    document.body.append(link);
    link.click();
    link.remove();
    window.setTimeout(() => URL.revokeObjectURL(url), 1000);
    return;
  }

  if (format === "copy") {
    const text = [
      columns.join("\t"),
      ...rows.map((row) =>
        columns.map((column) => String(row[column] ?? "")).join("\t"),
      ),
    ].join("\n");
    return navigator.clipboard.writeText(text);
  }

  const printWindow = window.open("", "_blank");
  if (!printWindow) {
    throw new Error("The browser blocked the export print window.");
  }
  printWindow.document.open();
  printWindow.document.write(
    `<!doctype html><html><head><meta charset="utf-8"><title>${escapeHtml(fileName)}</title><style>body{font:14px Arial,sans-serif;padding:24px}h1{font-size:20px}table{border-collapse:collapse;width:100%}th,td{border:1px solid #cbd5e1;padding:8px;text-align:left}th{background:#f1f5f9}</style></head><body><h1>${escapeHtml(fileName)}</h1>${table}</body></html>`,
  );
  printWindow.document.close();
  printWindow.focus();
  printWindow.print();
}

export function ExportDropdown({
  onExport,
  disabled = false,
}: {
  onExport: (format: AdminExportFormat) => void | Promise<void>;
  disabled?: boolean;
}) {
  const dropdownRef = useRef<HTMLDivElement>(null);
  const [isOpen, setIsOpen] = useState(false);
  const [status, setStatus] = useState("");
  const statusTimeoutRef = useRef<number | null>(null);

  useEffect(() => {
    const handleClickOutside = (event: MouseEvent) => {
      if (
        dropdownRef.current &&
        !dropdownRef.current.contains(event.target as Node)
      ) {
        setIsOpen(false);
      }
    };
    document.addEventListener("mousedown", handleClickOutside);
    return () => {
      document.removeEventListener("mousedown", handleClickOutside);
      if (statusTimeoutRef.current !== null) {
        window.clearTimeout(statusTimeoutRef.current);
      }
    };
  }, []);

  const options = [
    { label: "Print", icon: <Printer size={16} aria-hidden="true" />, value: "print" },
    { label: "CSV", icon: <FileText size={16} aria-hidden="true" />, value: "csv" },
    {
      label: "Excel",
      icon: <FileSpreadsheet size={16} aria-hidden="true" />,
      value: "excel",
    },
    { label: "PDF", icon: <File size={16} aria-hidden="true" />, value: "pdf" },
    { label: "Copy", icon: <Copy size={16} aria-hidden="true" />, value: "copy" },
  ] as const;

  async function selectExport(format: AdminExportFormat) {
    setIsOpen(false);
    if (statusTimeoutRef.current !== null) {
      window.clearTimeout(statusTimeoutRef.current);
      statusTimeoutRef.current = null;
    }
    setStatus("");
    try {
      await onExport(format);
      if (format === "copy") {
        setStatus("Copied to clipboard successfully");
        statusTimeoutRef.current = window.setTimeout(() => {
          setStatus("");
          statusTimeoutRef.current = null;
        }, 3000);
      }
    } catch (cause) {
      setStatus(
        cause instanceof Error
          ? cause.message
          : "The export could not be completed.",
      );
    }
  }

  return (
    <div className="admin-export-dropdown" ref={dropdownRef}>
      <button
        type="button"
        className="btn-standard export-btn admin-export-dropdown__trigger"
        aria-expanded={isOpen}
        aria-haspopup="menu"
        disabled={disabled}
        onClick={() => setIsOpen((open) => !open)}
      >
        <Download size={16} aria-hidden="true" />
        Export
        <ChevronDown size={14} aria-hidden="true" />
      </button>
      {isOpen && (
        <div className="admin-export-dropdown__menu" role="menu">
          {options.map((option) => (
            <button
              type="button"
              className="admin-export-dropdown__option"
              key={option.value}
              role="menuitem"
              disabled={disabled}
              onClick={() => void selectExport(option.value)}
            >
              {option.icon}
              {option.label}
            </button>
          ))}
        </div>
      )}
      {status && (
        <span className="admin-export-dropdown__status" role="status">
          {status}
        </span>
      )}
    </div>
  );
}

type SubscriptionPlan = {
  id: number;
  name: string;
  description: string;
  action: number;
  actionName: string;
  amount: number;
  duration: number;
  durationType: number | null;
  type: number | null;
  typeName: string;
  status: number;
  statusName: string;
  isDefault: boolean;
};

type PlanDraft = {
  name: string;
  description: string;
  amount: string;
  duration: string;
  durationType: string;
  action: string;
  type: string;
};

type ConfirmAction = { plan: SubscriptionPlan; active: boolean };

const EMPTY_DRAFT: PlanDraft = {
  name: "",
  description: "",
  amount: "",
  duration: "",
  durationType: "1",
  action: "0",
  type: "1",
};

function formatAmount(amount: number) {
  return amount === 0 ? "FREE" : `Rs ${amount.toFixed(2)}`;
}

function formatDuration(duration: number, durationType: number | null) {
  const units: Record<number, string> = {
    1: "Day(s)",
    2: "Month(s)",
    3: "Year(s)",
  };
  return `${duration} ${units[durationType ?? 1] ?? "Day(s)"}`;
}

export default function SubscriptionPage({
  canManage,
  route,
}: {
  canManage: boolean;
  route: string;
}) {
  const navigate = useNavigate();
  const [plans, setPlans] = useState<SubscriptionPlan[]>([]);
  const [loading, setLoading] = useState(route !== "/subscriptions/new");
  const [error, setError] = useState("");
  const [exportNotice, setExportNotice] = useState("");
  const exportNoticeTimeoutRef = useRef<number | null>(null);
  const [query, setQuery] = useState("");
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(
    () => (window.innerWidth >= 1000 ? 10 : 5),
  );
  const [refreshKey, setRefreshKey] = useState(0);
  const [draft, setDraft] = useState<PlanDraft>(EMPTY_DRAFT);
  const [formError, setFormError] = useState("");
  const [saving, setSaving] = useState(false);
  const [confirmAction, setConfirmAction] = useState<ConfirmAction | null>(null);
  const [confirmError, setConfirmError] = useState("");
  const [confirming, setConfirming] = useState(false);

  useEffect(
    () => () => {
      if (exportNoticeTimeoutRef.current !== null) {
        window.clearTimeout(exportNoticeTimeoutRef.current);
      }
    },
    [],
  );

  const isNewRoute = route === "/subscriptions/new";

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
    if (isNewRoute) return;

    let active = true;
    setLoading(true);
    setError("");
    apiGet("/api/admin/portal/subscriptions")
      .then((result: unknown) => {
        if (!Array.isArray(result)) {
          throw new Error("The server returned an invalid subscription list.");
        }
        if (active) setPlans(result as SubscriptionPlan[]);
      })
      .catch((cause: unknown) => {
        if (active) {
          setError(cause instanceof Error ? cause.message : "The request failed.");
        }
      })
      .finally(() => {
        if (active) setLoading(false);
      });
    return () => {
      active = false;
    };
  }, [isNewRoute, refreshKey]);

  const normalizedQuery = query.trim().toLowerCase();
  const filteredPlans = plans.filter((plan) =>
    [
      plan.name,
      plan.actionName,
      formatAmount(plan.amount),
      String(plan.amount),
      formatDuration(plan.duration, plan.durationType),
      plan.typeName,
      plan.statusName || (plan.status === 1 ? "Active" : "Inactive"),
    ]
      .join(" ")
      .toLowerCase()
      .includes(normalizedQuery),
  );
  const pageCount = Math.max(1, Math.ceil(filteredPlans.length / pageSize));
  const visiblePlans = filteredPlans.slice((page - 1) * pageSize, page * pageSize);

  useEffect(() => {
    if (page > pageCount) setPage(pageCount);
  }, [page, pageCount]);

  function cancelCreate() {
    navigate("/admin/subscriptions");
  }

  function refreshPlans() {
    setQuery("");
    setPage(1);
    setRefreshKey((value) => value + 1);
  }

  function getPlanExportRows() {
    return filteredPlans.map((plan) => ({
        "Subscription Name": plan.name,
        "Subscription Action": plan.actionName,
        Amount: formatAmount(plan.amount),
        "No. of Active Duration": formatDuration(plan.duration, plan.durationType),
        "Subscription Type": plan.typeName || "",
        "Subscription Status":
          plan.statusName || (plan.status === 1 ? "Active" : "Inactive"),
      }));
  }

  async function exportPlans(format: AdminExportFormat) {
    try {
      await exportAdminRows(format, "subscriptions", getPlanExportRows());
      if (format === "copy") {
        if (exportNoticeTimeoutRef.current !== null) {
          window.clearTimeout(exportNoticeTimeoutRef.current);
        }
        setExportNotice("Copied to clipboard successfully");
        exportNoticeTimeoutRef.current = window.setTimeout(() => {
          setExportNotice("");
          exportNoticeTimeoutRef.current = null;
        }, 3000);
      }
    } catch (cause) {
      setError(
        cause instanceof Error
          ? cause.message
          : "The subscription export could not be completed.",
      );
    }
  }

  async function savePlan(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setFormError("");
    setSaving(true);
    try {
      const requestBody = {
        name: draft.name.trim(),
        description: draft.description.trim(),
        amount: Number(draft.amount),
        duration: Number(draft.duration),
        durationType: Number(draft.durationType),
        action: Number(draft.action),
        type: Number(draft.type),
      };
      await apiMutation("/api/admin/portal/subscriptions", "POST", requestBody);
      navigate("/admin/subscriptions");
    } catch (cause) {
      setFormError(cause instanceof Error ? cause.message : "The subscription could not be saved.");
    } finally {
      setSaving(false);
    }
  }

  async function runConfirmedAction() {
    if (!confirmAction) return;
    setConfirmError("");
    setConfirming(true);
    try {
      const { plan, active } = confirmAction;
      await apiMutation(
        `/api/admin/portal/subscriptions/${plan.id}/status`,
        "PATCH",
        { active },
      );
      setConfirmAction(null);
      setRefreshKey((value) => value + 1);
    } catch (cause) {
      setConfirmError(cause instanceof Error ? cause.message : "The action failed.");
    } finally {
      setConfirming(false);
    }
  }

  if (isNewRoute) {
    if (!canManage) {
      return (
        <section className="card admin-state request-error" role="alert">
          <h2>Permission required</h2>
          <p>You do not have permission to create subscription plans.</p>
        </section>
      );
    }

    return (
      <>
        <AdminPageHeader title="Add New Subscription" />
        <section className="subscription-create-card">
          <form className="subscription-create-form" onSubmit={savePlan}>
            {formError && (
              <p className="subscription-form-error" role="alert">{formError}</p>
            )}
            <div className="subscription-create-grid">
              <Field label="Subscription Name" required>
                <input
                  required
                  maxLength={200}
                  value={draft.name}
                  onChange={(event) => setDraft({ ...draft, name: event.target.value })}
                  placeholder="e.g. Colombo Port Fast-Track Consignments"
                />
              </Field>
              <Field label="Amount" required>
                <input
                  required
                  type="number"
                  min="0"
                  max="99999999999999.9999"
                  step="0.01"
                  value={draft.amount}
                  onChange={(event) => setDraft({ ...draft, amount: event.target.value })}
                  placeholder="1000"
                />
              </Field>
              <Field label="Description" required className="subscription-description-field">
                <textarea
                  required
                  maxLength={5000}
                  value={draft.description}
                  onChange={(event) => setDraft({ ...draft, description: event.target.value })}
                  placeholder="Description"
                  rows={4}
                />
              </Field>
              <Field label="Subscription Action" required>
                <select
                  required
                  value={draft.action}
                  onChange={(event) => setDraft({ ...draft, action: event.target.value })}
                >
                  <option value="0">General</option>
                  <option value="1">Only For Acknowledgement</option>
                </select>
              </Field>
              <Field label="Subscription Type" required>
                <select
                  required
                  value={draft.type}
                  onChange={(event) => setDraft({ ...draft, type: event.target.value })}
                >
                  <option value="1">CHA Agent (Declarant)</option>
                  <option value="2">Importer/Exporter (Consignee)</option>
                </select>
              </Field>
              <Field label="Subscription Duration" required className="subscription-duration-field">
                <div className="subscription-duration-inputs">
                  <input
                    required
                    type="number"
                    min="1"
                    step="1"
                    value={draft.duration}
                    onChange={(event) => setDraft({ ...draft, duration: event.target.value })}
                    placeholder="No Of Active Duration"
                  />
                  <div className="select-control subscription-duration-unit">
                    <select
                      aria-label="Duration unit"
                      value={draft.durationType}
                      onChange={(event) =>
                        setDraft({ ...draft, durationType: event.target.value })
                      }
                    >
                      <option value="1">Day(s)</option>
                      <option value="2">Month(s)</option>
                      <option value="3">Year(s)</option>
                    </select>
                    <span className="select-arrow">
                      <Asset name="imgImage" screen={175} />
                    </span>
                  </div>
                </div>
              </Field>
            </div>
            <footer className="subscription-create-footer">
              <Button onClick={cancelCreate} disabled={saving}>Cancel</Button>
              <Button type="submit" tone="primary" disabled={saving}>
                {saving ? "Saving…" : "Save Subscription"}
              </Button>
            </footer>
          </form>
        </section>
      </>
    );
  }

  return (
    <>
      {exportNotice && (
        <div className="subscription-export-toast" role="status">
          {exportNotice}
        </div>
      )}
      <div className="subscription-page-heading">
        <AdminPageHeader
          title="Subscription"
          count={plans.length}
        >
          <div className="subscription-title-actions">
            {canManage && (
              <Button
                tone="primary"
                onClick={() => navigate("/admin/subscriptions/new")}
              >
                + New Subscription
              </Button>
            )}
            <DesignScreen.Provider value={167}>
              <Toolbar
                query={query}
                onQuery={(value) => {
                  setQuery(value);
                  setPage(1);
                }}
                onRefresh={refreshPlans}
                onExport={() => void exportPlans("csv")}
                exportOptions={(
                  ["print", "csv", "excel", "pdf", "copy"] as const
                ).map((format) => ({
                  label:
                    format === "print"
                      ? "Print"
                      : format === "csv"
                        ? "CSV"
                        : format === "excel"
                          ? "Excel"
                          : format === "pdf"
                            ? "PDF"
                            : "Copy",
                  onExport: () => void exportPlans(format),
                }))}
                canExport={filteredPlans.length > 0}
              />
            </DesignScreen.Provider>
          </div>
        </AdminPageHeader>
      </div>

      {error && (
        <section className="card admin-state request-error" role="alert">
          <h2>Subscription request failed</h2>
          <p>{error}</p>
          <Button onClick={() => setRefreshKey((value) => value + 1)}>Retry</Button>
        </section>
      )}
      {!error && loading && (
        <section className="card admin-state" aria-live="polite">
          Loading subscriptions…
        </section>
      )}
      {!error && !loading && plans.length === 0 && (
        <section className="card empty-state">
          <h2>No subscription plans available</h2>
          <p>Subscription plans will appear here when available from the server.</p>
        </section>
      )}
      {!error && !loading && plans.length > 0 && filteredPlans.length === 0 && (
        <section className="card empty-state">
          <h2>No subscriptions match your search</h2>
          <p>Try a different name, action, amount, duration, type, or status.</p>
        </section>
      )}
      {!error && !loading && visiblePlans.length > 0 && (
        <>
          <div className="subscription-plan-list">
            {visiblePlans.map((plan) => {
              const isActive = plan.status === 1;
              return (
                <article className="subscription-plan-card" key={plan.id}>
                  <div className="subscription-plan-main">
                    <div className="subscription-plan-field">
                      <span>Subscription Name</span>
                      <strong>{plan.name}</strong>
                    </div>
                    <div className="subscription-plan-field">
                      <span>Subscription Action</span>
                      <strong>{plan.actionName}</strong>
                    </div>
                    {canManage && (
                      <Button
                        tone="amber"
                        className="subscription-status-action"
                        onClick={() =>
                          setConfirmAction({ plan, active: !isActive })
                        }
                      >
                        {isActive ? "Suspend" : "Active"}
                      </Button>
                    )}
                  </div>

                  <div className="subscription-plan-details">
                    <div className="subscription-plan-field">
                      <span>Amount</span>
                      <strong>{formatAmount(plan.amount)}</strong>
                    </div>
                    <div className="subscription-plan-field">
                      <span>No. of Active Duration</span>
                      <strong>{formatDuration(plan.duration, plan.durationType)}</strong>
                    </div>
                    <div className="subscription-plan-field">
                      <span>Subscription Type</span>
                      <strong>{plan.typeName || "—"}</strong>
                    </div>
                    <div className="subscription-plan-field">
                      <span>Subscription Status</span>
                      <strong className={`subscription-status ${isActive ? "is-active" : "is-inactive"}`}>
                        {plan.statusName || (isActive ? "Active" : "Inactive")}
                      </strong>
                    </div>
                  </div>
                </article>
              );
            })}
          </div>
          <Pagination
            count={filteredPlans.length}
            page={page}
            size={pageSize}
            setPage={setPage}
            setSize={setPageSize}
          />
        </>
      )}

      {confirmAction && (
        <Modal
          title={confirmAction.active ? "Activate Subscription" : "Suspend Subscription"}
          onClose={() => setConfirmAction(null)}
          className="subscription-modal"
          footer={
            <>
              <Button onClick={() => setConfirmAction(null)} disabled={confirming}>Cancel</Button>
              <Button
                tone="primary"
                onClick={runConfirmedAction}
                disabled={confirming}
              >
                {confirming ? "Saving…" : "Confirm"}
              </Button>
            </>
          }
        >
          <p className="subscription-confirm-copy">
            Are you sure you want to {confirmAction.active ? "activate" : "suspend"} “{confirmAction.plan.name}”?
          </p>
          {confirmError && <p className="subscription-form-error" role="alert">{confirmError}</p>}
        </Modal>
      )}
    </>
  );
}

import { useEffect, useRef, useState } from "react";
import { useNavigate } from "react-router-dom";
import { ChevronDown, Copy, Download, File, FileSpreadsheet, FileText, Printer } from "lucide-react";
import { Button, Asset, DesignScreen, Field, Modal, Pagination, Toolbar } from "../../components";
import { apiGet, apiMutation } from "../../lib/api.js";
import { exportCsv } from "../../model";
import { AdminPageHeader } from "./AdminProfilePage";
import "./SubscriptionPage.css";
import { jsx as _jsx, jsxs as _jsxs, Fragment as _Fragment } from "react/jsx-runtime";
function crc32(data) {
	let crc = 4294967295;
	for (const byte of data) {
		crc ^= byte;
		for (let bit = 0; bit < 8; bit += 1) {
			crc = crc >>> 1 ^ (crc & 1 ? 3988292384 : 0);
		}
	}
	return (crc ^ 4294967295) >>> 0;
}
function createZip(entries) {
	const encoder = new TextEncoder();
	const prepared = entries.map((entry) => ({
		name: encoder.encode(entry.name),
		data: entry.data,
		crc: crc32(entry.data)
	}));
	const localSize = prepared.reduce((size, entry) => size + 30 + entry.name.length + entry.data.length, 0);
	const centralSize = prepared.reduce((size, entry) => size + 46 + entry.name.length, 0);
	const buffer = new ArrayBuffer(localSize + centralSize + 22);
	const bytes = new Uint8Array(buffer);
	const view = new DataView(buffer);
	const localOffsets = [];
	let offset = 0;
	for (const entry of prepared) {
		localOffsets.push(offset);
		view.setUint32(offset, 67324752, true);
		view.setUint16(offset + 4, 20, true);
		view.setUint16(offset + 6, 2048, true);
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
		view.setUint32(offset, 33639248, true);
		view.setUint16(offset + 4, 20, true);
		view.setUint16(offset + 6, 20, true);
		view.setUint16(offset + 8, 2048, true);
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
	view.setUint32(offset, 101010256, true);
	view.setUint16(offset + 4, 0, true);
	view.setUint16(offset + 6, 0, true);
	view.setUint16(offset + 8, prepared.length, true);
	view.setUint16(offset + 10, prepared.length, true);
	view.setUint32(offset + 12, centralLength, true);
	view.setUint32(offset + 16, centralOffset, true);
	view.setUint16(offset + 20, 0, true);
	return buffer;
}
function createXlsx(rows) {
	const columns = Object.keys(rows[0] ?? {});
	const escapeXml = (value) => Array.from(String(value ?? "")).filter((character) => {
		const code = character.charCodeAt(0);
		return code >= 32 || code === 9 || code === 10 || code === 13;
	}).join("").replaceAll("&", "&amp;").replaceAll("<", "&lt;").replaceAll(">", "&gt;").replaceAll("\"", "&quot;").replaceAll("'", "&apos;");
	const columnName = (index) => {
		let value = index + 1;
		let name = "";
		while (value > 0) {
			value -= 1;
			name = String.fromCharCode(65 + value % 26) + name;
			value = Math.floor(value / 26);
		}
		return name;
	};
	const records = [columns, ...rows.map((row) => columns.map((key) => row[key]))];
	const sheetRows = records.map((record, rowIndex) => `<row r="${rowIndex + 1}">${record.map((value, columnIndex) => {
		const reference = `${columnName(columnIndex)}${rowIndex + 1}`;
		if (typeof value === "number" && Number.isFinite(value)) {
			return `<c r="${reference}"><v>${value}</v></c>`;
		}
		if (typeof value === "boolean") {
			return `<c r="${reference}" t="b"><v>${value ? 1 : 0}</v></c>`;
		}
		return `<c r="${reference}" t="inlineStr"><is><t xml:space="preserve">${escapeXml(value)}</t></is></c>`;
	}).join("")}</row>`).join("");
	const files = [
		{
			name: "[Content_Types].xml",
			content: "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/></Types>"
		},
		{
			name: "_rels/.rels",
			content: "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>"
		},
		{
			name: "xl/workbook.xml",
			content: "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"Data\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>"
		},
		{
			name: "xl/_rels/workbook.xml.rels",
			content: "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>"
		},
		{
			name: "xl/worksheets/sheet1.xml",
			content: `<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>${sheetRows}</sheetData></worksheet>`
		}
	];
	const encoder = new TextEncoder();
	return createZip(files.map((file) => ({
		name: file.name,
		data: encoder.encode(file.content)
	})));
}
// Shared export behavior stays in this allowed page file to avoid adding files.
// eslint-disable-next-line react/only-export-components
export function exportAdminRows(format, fileName, rows) {
	if (rows.length === 0) return;
	const columns = Object.keys(rows[0]);
	const escapeHtml = (value) => String(value ?? "").replaceAll("&", "&amp;").replaceAll("<", "&lt;").replaceAll(">", "&gt;").replaceAll("\"", "&quot;").replaceAll("'", "&#39;");
	const table = `<table><thead><tr>${columns.map((column) => `<th>${escapeHtml(column)}</th>`).join("")}</tr></thead><tbody>${rows.map((row) => `<tr>${columns.map((column) => `<td>${escapeHtml(row[column])}</td>`).join("")}</tr>`).join("")}</tbody></table>`;
	if (format === "csv") {
		exportCsv(fileName, rows);
		return;
	}
	if (format === "excel") {
		const url = URL.createObjectURL(new Blob([createXlsx(rows)], { type: "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" }));
		const link = document.createElement("a");
		link.href = url;
		link.download = `${fileName}.xlsx`;
		document.body.append(link);
		link.click();
		link.remove();
		window.setTimeout(() => URL.revokeObjectURL(url), 1e3);
		return;
	}
	if (format === "copy") {
		const text = [columns.join("	"), ...rows.map((row) => columns.map((column) => String(row[column] ?? "")).join("	"))].join("\n");
		return navigator.clipboard.writeText(text);
	}
	const printWindow = window.open("", "_blank");
	if (!printWindow) {
		throw new Error("The browser blocked the export print window.");
	}
	printWindow.document.open();
	printWindow.document.write(`<!doctype html><html><head><meta charset="utf-8"><title>${escapeHtml(fileName)}</title><style>body{font:14px Arial,sans-serif;padding:24px}h1{font-size:20px}table{border-collapse:collapse;width:100%}th,td{border:1px solid #cbd5e1;padding:8px;text-align:left}th{background:#f1f5f9}</style></head><body><h1>${escapeHtml(fileName)}</h1>${table}</body></html>`);
	printWindow.document.close();
	printWindow.focus();
	printWindow.print();
}
export function ExportDropdown({ onExport, disabled = false }) {
	const dropdownRef = useRef(null);
	const [isOpen, setIsOpen] = useState(false);
	const [status, setStatus] = useState("");
	const statusTimeoutRef = useRef(null);
	useEffect(() => {
		const handleClickOutside = (event) => {
			if (dropdownRef.current && !dropdownRef.current.contains(event.target)) {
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
		{
			label: "Print",
			icon: /* @__PURE__ */ _jsx(Printer, {
				size: 16,
				"aria-hidden": "true"
			}),
			value: "print"
		},
		{
			label: "CSV",
			icon: /* @__PURE__ */ _jsx(FileText, {
				size: 16,
				"aria-hidden": "true"
			}),
			value: "csv"
		},
		{
			label: "Excel",
			icon: /* @__PURE__ */ _jsx(FileSpreadsheet, {
				size: 16,
				"aria-hidden": "true"
			}),
			value: "excel"
		},
		{
			label: "PDF",
			icon: /* @__PURE__ */ _jsx(File, {
				size: 16,
				"aria-hidden": "true"
			}),
			value: "pdf"
		},
		{
			label: "Copy",
			icon: /* @__PURE__ */ _jsx(Copy, {
				size: 16,
				"aria-hidden": "true"
			}),
			value: "copy"
		}
	];
	async function selectExport(format) {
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
				}, 3e3);
			}
		} catch (cause) {
			setStatus(cause instanceof Error ? cause.message : "The export could not be completed.");
		}
	}
	return /* @__PURE__ */ _jsxs("div", {
		className: "admin-export-dropdown",
		ref: dropdownRef,
		children: [
			/* @__PURE__ */ _jsxs("button", {
				type: "button",
				className: "btn-standard export-btn admin-export-dropdown__trigger",
				"aria-expanded": isOpen,
				"aria-haspopup": "menu",
				disabled,
				onClick: () => setIsOpen((open) => !open),
				children: [
					/* @__PURE__ */ _jsx(Download, {
						size: 16,
						"aria-hidden": "true"
					}),
					"Export",
					/* @__PURE__ */ _jsx(ChevronDown, {
						size: 14,
						"aria-hidden": "true"
					})
				]
			}),
			isOpen && /* @__PURE__ */ _jsx("div", {
				className: "admin-export-dropdown__menu",
				role: "menu",
				children: options.map((option) => /* @__PURE__ */ _jsxs("button", {
					type: "button",
					className: "admin-export-dropdown__option",
					role: "menuitem",
					disabled,
					onClick: () => void selectExport(option.value),
					children: [option.icon, option.label]
				}, option.value))
			}),
			status && /* @__PURE__ */ _jsx("span", {
				className: "admin-export-dropdown__status",
				role: "status",
				children: status
			})
		]
	});
}
const EMPTY_DRAFT = {
	name: "",
	description: "",
	amount: "",
	duration: "",
	durationType: "1",
	action: "0",
	type: "1"
};
function formatAmount(amount) {
	return amount === 0 ? "FREE" : `Rs ${amount.toFixed(2)}`;
}
function formatDuration(duration, durationType) {
	const units = {
		1: "Day(s)",
		2: "Month(s)",
		3: "Year(s)"
	};
	return `${duration} ${units[durationType ?? 1] ?? "Day(s)"}`;
}
export default function SubscriptionPage({ canManage, route }) {
	const navigate = useNavigate();
	const [plans, setPlans] = useState([]);
	const [loading, setLoading] = useState(route !== "/subscriptions/new");
	const [error, setError] = useState("");
	const [exportNotice, setExportNotice] = useState("");
	const exportNoticeTimeoutRef = useRef(null);
	const [query, setQuery] = useState("");
	const [expandedCards, setExpandedCards] = useState(() => new Set());
	const [page, setPage] = useState(1);
	const [pageSize, setPageSize] = useState(() => window.innerWidth >= 1e3 ? 10 : 5);
	const [refreshKey, setRefreshKey] = useState(0);
	const [draft, setDraft] = useState(EMPTY_DRAFT);
	const [formError, setFormError] = useState("");
	const [saving, setSaving] = useState(false);
	const [confirmAction, setConfirmAction] = useState(null);
	const [confirmError, setConfirmError] = useState("");
	const [confirming, setConfirming] = useState(false);
	useEffect(() => () => {
		if (exportNoticeTimeoutRef.current !== null) {
			window.clearTimeout(exportNoticeTimeoutRef.current);
		}
	}, []);
	const isNewRoute = route === "/subscriptions/new";
	useEffect(() => {
		const breakpoint = window.matchMedia("(min-width: 1000px)");
		const handleBreakpointChange = (event) => {
			setPageSize(event.matches ? 10 : 5);
			setPage(1);
		};
		breakpoint.addEventListener("change", handleBreakpointChange);
		return () => breakpoint.removeEventListener("change", handleBreakpointChange);
	}, []);
	useEffect(() => {
		if (isNewRoute) return;
		let active = true;
		setLoading(true);
		setError("");
		apiGet("/api/admin/portal/subscriptions").then((result) => {
			if (!Array.isArray(result)) {
				throw new Error("The server returned an invalid subscription list.");
			}
			if (active) setPlans(result);
		}).catch((cause) => {
			if (active) {
				setError(cause instanceof Error ? cause.message : "The request failed.");
			}
		}).finally(() => {
			if (active) setLoading(false);
		});
		return () => {
			active = false;
		};
	}, [isNewRoute, refreshKey]);
	const normalizedQuery = query.trim().toLowerCase();
	const filteredPlans = plans.filter((plan) => [
		plan.name,
		plan.actionName,
		formatAmount(plan.amount),
		String(plan.amount),
		formatDuration(plan.duration, plan.durationType),
		plan.typeName,
		plan.statusName || (plan.status === 1 ? "Active" : "Inactive")
	].join(" ").toLowerCase().includes(normalizedQuery));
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
			"Subscription Status": plan.statusName || (plan.status === 1 ? "Active" : "Inactive")
		}));
	}
	async function exportPlans(format) {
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
				}, 3e3);
			}
		} catch (cause) {
			setError(cause instanceof Error ? cause.message : "The subscription export could not be completed.");
		}
	}
	async function savePlan(event) {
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
				type: Number(draft.type)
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
			await apiMutation(`/api/admin/portal/subscriptions/${plan.id}/status`, "PATCH", { active });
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
			return /* @__PURE__ */ _jsxs("section", {
				className: "card admin-state request-error",
				role: "alert",
				children: [/* @__PURE__ */ _jsx("h2", { children: "Permission required" }), /* @__PURE__ */ _jsx("p", { children: "You do not have permission to create subscription plans." })]
			});
		}
		return /* @__PURE__ */ _jsxs(_Fragment, { children: [/* @__PURE__ */ _jsx(AdminPageHeader, { title: "Add New Subscription" }), /* @__PURE__ */ _jsx("section", {
			className: "subscription-create-card",
			children: /* @__PURE__ */ _jsxs("form", {
				className: "subscription-create-form",
				onSubmit: savePlan,
				children: [
					formError && /* @__PURE__ */ _jsx("p", {
						className: "subscription-form-error",
						role: "alert",
						children: formError
					}),
					/* @__PURE__ */ _jsxs("div", {
						className: "subscription-create-grid",
						children: [
							/* @__PURE__ */ _jsx(Field, {
								label: "Subscription Name",
								required: true,
								children: /* @__PURE__ */ _jsx("input", {
									required: true,
									maxLength: 200,
									value: draft.name,
									onChange: (event) => setDraft({
										...draft,
										name: event.target.value
									}),
									placeholder: "e.g. Colombo Port Fast-Track Consignments"
								})
							}),
							/* @__PURE__ */ _jsx(Field, {
								label: "Amount",
								required: true,
								children: /* @__PURE__ */ _jsx("input", {
									required: true,
									type: "number",
									min: "0",
									max: "99999999999999.9999",
									step: "0.01",
									value: draft.amount,
									onChange: (event) => setDraft({
										...draft,
										amount: event.target.value
									}),
									placeholder: "1000"
								})
							}),
							/* @__PURE__ */ _jsx(Field, {
								label: "Description",
								required: true,
								className: "subscription-description-field",
								children: /* @__PURE__ */ _jsx("textarea", {
									required: true,
									maxLength: 5e3,
									value: draft.description,
									onChange: (event) => setDraft({
										...draft,
										description: event.target.value
									}),
									placeholder: "Description",
									rows: 4
								})
							}),
							/* @__PURE__ */ _jsx(Field, {
								label: "Subscription Action",
								required: true,
								children: /* @__PURE__ */ _jsxs("select", {
									required: true,
									value: draft.action,
									onChange: (event) => setDraft({
										...draft,
										action: event.target.value
									}),
									children: [/* @__PURE__ */ _jsx("option", {
										value: "0",
										children: "General"
									}), /* @__PURE__ */ _jsx("option", {
										value: "1",
										children: "Only For Acknowledgement"
									})]
								})
							}),
							/* @__PURE__ */ _jsx(Field, {
								label: "Subscription Type",
								required: true,
								children: /* @__PURE__ */ _jsxs("select", {
									required: true,
									value: draft.type,
									onChange: (event) => setDraft({
										...draft,
										type: event.target.value
									}),
									children: [/* @__PURE__ */ _jsx("option", {
										value: "1",
										children: "CHA Agent (Declarant)"
									}), /* @__PURE__ */ _jsx("option", {
										value: "2",
										children: "Importer/Exporter (Consignee)"
									})]
								})
							}),
							/* @__PURE__ */ _jsx(Field, {
								label: "Subscription Duration",
								required: true,
								className: "subscription-duration-field",
								children: /* @__PURE__ */ _jsxs("div", {
									className: "subscription-duration-inputs",
									children: [/* @__PURE__ */ _jsx("input", {
										required: true,
										type: "number",
										min: "1",
										step: "1",
										value: draft.duration,
										onChange: (event) => setDraft({
											...draft,
											duration: event.target.value
										}),
										placeholder: "No Of Active Duration"
									}), /* @__PURE__ */ _jsxs("div", {
										className: "select-control subscription-duration-unit",
										children: [/* @__PURE__ */ _jsxs("select", {
											"aria-label": "Duration unit",
											value: draft.durationType,
											onChange: (event) => setDraft({
												...draft,
												durationType: event.target.value
											}),
											children: [
												/* @__PURE__ */ _jsx("option", {
													value: "1",
													children: "Day(s)"
												}),
												/* @__PURE__ */ _jsx("option", {
													value: "2",
													children: "Month(s)"
												}),
												/* @__PURE__ */ _jsx("option", {
													value: "3",
													children: "Year(s)"
												})
											]
										}), /* @__PURE__ */ _jsx("span", {
											className: "select-arrow",
											children: /* @__PURE__ */ _jsx(Asset, {
												name: "imgImage",
												screen: 175
											})
										})]
									})]
								})
							})
						]
					}),
					/* @__PURE__ */ _jsxs("footer", {
						className: "subscription-create-footer",
						children: [/* @__PURE__ */ _jsx(Button, {
							onClick: cancelCreate,
							disabled: saving,
							children: "Cancel"
						}), /* @__PURE__ */ _jsx(Button, {
							type: "submit",
							tone: "primary",
							disabled: saving,
							children: saving ? "Saving…" : "Save Subscription"
						})]
					})
				]
			})
		})] });
	}
	return /* @__PURE__ */ _jsxs(_Fragment, { children: [
		exportNotice && /* @__PURE__ */ _jsx("div", {
			className: "subscription-export-toast",
			role: "status",
			children: exportNotice
		}),
		/* @__PURE__ */ _jsx("div", {
			className: "subscription-page-heading",
			children: /* @__PURE__ */ _jsx(AdminPageHeader, {
				title: "Subscription",
				count: plans.length,
				children: /* @__PURE__ */ _jsxs("div", {
					className: "subscription-title-actions",
					children: [canManage && /* @__PURE__ */ _jsx(Button, {
						tone: "primary",
						onClick: () => navigate("/admin/subscriptions/new"),
						children: "+ New Subscription"
					}), /* @__PURE__ */ _jsx(DesignScreen.Provider, {
						value: 167,
						children: /* @__PURE__ */ _jsx(Toolbar, {
							query,
							onQuery: (value) => {
								setQuery(value);
								setPage(1);
							},
							onRefresh: refreshPlans,
							onExport: () => void exportPlans("csv"),
							exportOptions: [
								"print",
								"csv",
								"excel",
								"pdf",
								"copy"
							].map((format) => ({
								label: format === "print" ? "Print" : format === "csv" ? "CSV" : format === "excel" ? "Excel" : format === "pdf" ? "PDF" : "Copy",
								onExport: () => void exportPlans(format)
							})),
							canExport: filteredPlans.length > 0
						})
					})]
				})
			})
		}),
		error && /* @__PURE__ */ _jsxs("section", {
			className: "card admin-state request-error",
			role: "alert",
			children: [
				/* @__PURE__ */ _jsx("h2", { children: "Subscription request failed" }),
				/* @__PURE__ */ _jsx("p", { children: error }),
				/* @__PURE__ */ _jsx(Button, {
					onClick: () => setRefreshKey((value) => value + 1),
					children: "Retry"
				})
			]
		}),
		!error && loading && /* @__PURE__ */ _jsx("section", {
			className: "card admin-state",
			"aria-live": "polite",
			children: "Loading subscriptions…"
		}),
		!error && !loading && plans.length === 0 && /* @__PURE__ */ _jsxs("section", {
			className: "card empty-state",
			children: [/* @__PURE__ */ _jsx("h2", { children: "No subscription plans available" }), /* @__PURE__ */ _jsx("p", { children: "Subscription plans will appear here when available from the server." })]
		}),
		!error && !loading && plans.length > 0 && filteredPlans.length === 0 && /* @__PURE__ */ _jsxs("section", {
			className: "card empty-state",
			children: [/* @__PURE__ */ _jsx("h2", { children: "No subscriptions match your search" }), /* @__PURE__ */ _jsx("p", { children: "Try a different name, action, amount, duration, type, or status." })]
		}),
		!error && !loading && visiblePlans.length > 0 && /* @__PURE__ */ _jsxs(_Fragment, { children: [/* @__PURE__ */ _jsx("div", {
			className: "subscription-plan-list",
			children: visiblePlans.map((plan) => {
				const isActive = plan.status === 1;
				const detailsId = `subscription-details-${plan.id}`;
				const isExpanded = expandedCards.has(plan.id);
				const requestStatusChange = () => setConfirmAction({
					plan,
					active: !isActive
				});
				const suspendButton = (placement) => /* @__PURE__ */ _jsx(Button, {
					tone: "amber",
					className: `subscription-status-action admin-action-button ${placement}`,
					onClick: requestStatusChange,
					children: isActive ? "Suspend" : "Active"
				});
				return /* @__PURE__ */ _jsxs("article", {
					className: `subscription-plan-card${isExpanded ? " is-expanded" : ""}`,
					children: [/* @__PURE__ */ _jsxs("div", {
						className: `subscription-plan-main${canManage ? " has-suspend-action" : ""}`,
						children: [
							/* @__PURE__ */ _jsxs("div", {
								className: "subscription-plan-field subscription-plan-name",
								children: [
									/* @__PURE__ */ _jsxs("div", {
										className: "subscription-plan-content subscription-plan-content-name",
										children: [/* @__PURE__ */ _jsx("span", { children: "Subscription Name" }), /* @__PURE__ */ _jsx("strong", { children: plan.name })]
									})
								]
							}), canManage && suspendButton("subscription-suspend-mobile"),
							/* @__PURE__ */ _jsxs("div", {
								className: "subscription-plan-field subscription-plan-action",
								children: [
									/* @__PURE__ */ _jsxs("div", {
										className: "subscription-plan-content subscription-plan-content-action",
										children: [
											/* @__PURE__ */ _jsx("span", { children: "Subscription Action" }),
											/* @__PURE__ */ _jsx("strong", { className: "subscription-plan-action-value", children: plan.actionName }),
										]
									})
								]
							}), /* @__PURE__ */ _jsx(Button, {
								tone: "amber",
								className: "admin-action-button subscription-details-toggle",
								"aria-expanded": isExpanded,
								"aria-controls": detailsId,
								onClick: () => setExpandedCards((current) => {
									const next = new Set(current);
									if (next.has(plan.id)) next.delete(plan.id);
									else next.add(plan.id);
									return next;
								}),
								children: isExpanded ? "Hide Details" : "Show Details"
							})
						]
					}), canManage && suspendButton("subscription-suspend-tablet"), /* @__PURE__ */ _jsxs("div", {
						className: "subscription-plan-details",
						id: detailsId,
						children: [
							/* @__PURE__ */ _jsxs("div", {
								className: "subscription-plan-field",
								children: [/* @__PURE__ */ _jsx("span", { children: "Amount" }), /* @__PURE__ */ _jsx("strong", { children: formatAmount(plan.amount) })]
							}),
							/* @__PURE__ */ _jsxs("div", {
								className: "subscription-plan-field",
								children: [/* @__PURE__ */ _jsx("span", { children: "No. of Active Duration" }), /* @__PURE__ */ _jsx("strong", { children: formatDuration(plan.duration, plan.durationType) })]
							}),
							/* @__PURE__ */ _jsxs("div", {
								className: "subscription-plan-field subscription-plan-type",
								children: [/* @__PURE__ */ _jsx("span", { children: "Subscription Type" }), /* @__PURE__ */ _jsx("strong", { children: plan.typeName || "—" })]
							}),
							/* @__PURE__ */ _jsxs("div", {
								className: "subscription-plan-field",
								children: [/* @__PURE__ */ _jsx("span", { children: "Subscription Status" }), /* @__PURE__ */ _jsx("strong", {
									className: `subscription-status ${isActive ? "is-active" : "is-inactive"}`,
									children: plan.statusName || (isActive ? "Active" : "Inactive")
								})]
							})
						]
					}), canManage && suspendButton("subscription-suspend-desktop")]
				}, plan.id);
			})
		}), /* @__PURE__ */ _jsx(Pagination, {
			count: filteredPlans.length,
			page,
			size: pageSize,
			setPage,
			setSize: setPageSize
		})] }),
		confirmAction && /* @__PURE__ */ _jsxs(Modal, {
			title: confirmAction.active ? "Activate Subscription" : "Suspend Subscription",
			onClose: () => setConfirmAction(null),
			className: "subscription-modal",
			footer: /* @__PURE__ */ _jsxs(_Fragment, { children: [/* @__PURE__ */ _jsx(Button, {
				onClick: () => setConfirmAction(null),
				disabled: confirming,
				children: "Cancel"
			}), /* @__PURE__ */ _jsx(Button, {
				tone: "primary",
				onClick: runConfirmedAction,
				disabled: confirming,
				children: confirming ? "Saving…" : "Confirm"
			})] }),
			children: [/* @__PURE__ */ _jsxs("p", {
				className: "subscription-confirm-copy",
				children: [
					"Are you sure you want to ",
					confirmAction.active ? "activate" : "suspend",
					" “",
					confirmAction.plan.name,
					"”?"
				]
			}), confirmError && /* @__PURE__ */ _jsx("p", {
				className: "subscription-form-error",
				role: "alert",
				children: confirmError
			})]
		})
	] });
}

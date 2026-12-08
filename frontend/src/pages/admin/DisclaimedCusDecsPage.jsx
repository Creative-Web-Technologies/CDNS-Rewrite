import { useEffect, useState } from "react";
import { FolderPlus, RefreshCw, Search } from "lucide-react";
import { Pagination } from "../../components";
import { apiGet } from "../../lib/api.js";
import { formatDateTime } from "../../model";
import { ExportDropdown, exportAdminRows } from "./SubscriptionPage";
import { AdminPageHeader } from "./AdminProfilePage";
import "./DisclaimedCusDecsPage.css";
import { jsx as _jsx, jsxs as _jsxs } from "react/jsx-runtime";
function isDisclaimedCusDecRow(value) {
	if (!value || typeof value !== "object") return false;
	const row = value;
	return typeof row.id === "number" && (row.cusDecNumber === null || typeof row.cusDecNumber === "string") && (row.officeCode === null || typeof row.officeCode === "string") && (row.declarantTinNumber === null || typeof row.declarantTinNumber === "string") && (row.consigneeTinNumber === null || typeof row.consigneeTinNumber === "string") && typeof row.declarantDisclaimed === "boolean" && (row.declarantDisclaimedBy === null || typeof row.declarantDisclaimedBy === "string") && (row.declarantDisclaimedDateTime === null || typeof row.declarantDisclaimedDateTime === "string") && typeof row.consigneeDisclaimed === "boolean" && (row.consigneeDisclaimedBy === null || typeof row.consigneeDisclaimedBy === "string") && (row.consigneeDisclaimedDateTime === null || typeof row.consigneeDisclaimedDateTime === "string");
}
function isPagedDisclaimedCusDecResponse(value) {
	if (!value || typeof value !== "object") return false;
	const response = value;
	return Array.isArray(response.rows) && response.rows.every(isDisclaimedCusDecRow) && Number.isInteger(response.totalCount) && Number.isInteger(response.page) && Number.isInteger(response.pageSize);
}
function displayDisclaimant(disclaimed, name) {
	if (!disclaimed) return "Not disclaimed";
	return name?.trim() || "Member unavailable";
}
function displayDisclaimerDate(disclaimed, dateTime) {
	if (!disclaimed) return "—";
	return dateTime ? formatDateTime(dateTime) : "Not recorded";
}
export default function DisclaimedCusDecsPage() {
	const [rows, setRows] = useState([]);
	const [totalCount, setTotalCount] = useState(0);
	const [page, setPage] = useState(1);
	const [pageSize, setPageSize] = useState(() => window.innerWidth >= 1e3 ? 10 : 5);
	const [searchText, setSearchText] = useState("");
	const [searchTerm, setSearchTerm] = useState("");
	const [refreshKey, setRefreshKey] = useState(0);
	const [loading, setLoading] = useState(true);
	const [error, setError] = useState("");
	useEffect(() => {
		const breakpoint = window.matchMedia("(min-width: 1000px)");
		const handleBreakpointChange = (event) => {
			setLoading(true);
			setError("");
			setPageSize(event.matches ? 10 : 5);
			setPage(1);
		};
		breakpoint.addEventListener("change", handleBreakpointChange);
		return () => breakpoint.removeEventListener("change", handleBreakpointChange);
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
			search: searchTerm
		});
		apiGet(`/api/admin/portal/disclaimed-cusdecs/search?${params.toString()}`).then((response) => {
			if (!isPagedDisclaimedCusDecResponse(response)) {
				throw new Error("The server returned an invalid disclaimed CusDec report.");
			}
			if (!active) return;
			if (response.page !== page) setPage(response.page);
			setRows(response.rows);
			setTotalCount(response.totalCount);
		}).catch((cause) => {
			if (active) {
				setRows([]);
				setTotalCount(0);
				setError(cause instanceof Error ? cause.message : "Disclaimed CusDec details could not be loaded.");
			}
		}).finally(() => {
			if (active) setLoading(false);
		});
		return () => {
			active = false;
		};
	}, [
		page,
		pageSize,
		refreshKey,
		searchTerm
	]);
	function getExportRows() {
		return rows.map((row) => ({
			"CusDec Number": row.cusDecNumber || "",
			Office: row.officeCode || "",
			"Declarant TIN": row.declarantTinNumber || "",
			"Consignee TIN": row.consigneeTinNumber || "",
			"Disclaiming Declarant": displayDisclaimant(row.declarantDisclaimed, row.declarantDisclaimedBy),
			"Declarant Disclaimer Date/Time": displayDisclaimerDate(row.declarantDisclaimed, row.declarantDisclaimedDateTime),
			"Disclaiming Consignee": displayDisclaimant(row.consigneeDisclaimed, row.consigneeDisclaimedBy),
			"Consignee Disclaimer Date/Time": displayDisclaimerDate(row.consigneeDisclaimed, row.consigneeDisclaimedDateTime)
		}));
	}
	function exportCurrentPage(format) {
		return exportAdminRows(format, "disclaimed-cusdecs", getExportRows());
	}
	return /* @__PURE__ */ _jsxs("section", {
		className: "disclaimed-cusdecs-page",
		"aria-labelledby": "disclaimed-cusdecs-title",
		children: [
			/* @__PURE__ */ _jsx(AdminPageHeader, {
				title: "Disclaimed CusDecs",
				count: totalCount,
				titleId: "disclaimed-cusdecs-title",
				children: /* @__PURE__ */ _jsxs("div", {
					className: "disclaimed-cusdecs-actions",
					children: [
						/* @__PURE__ */ _jsxs("label", {
							className: "disclaimed-cusdecs-search",
							children: [
								/* @__PURE__ */ _jsx(Search, {
									size: 16,
									"aria-hidden": "true"
								}),
								/* @__PURE__ */ _jsx("span", {
									className: "disclaimed-cusdecs-sr-only",
									children: "Search disclaimed CusDecs"
								}),
								/* @__PURE__ */ _jsx("input", {
									type: "search",
									value: searchText,
									placeholder: "Quick search...",
									maxLength: 120,
									onChange: (event) => {
										const nextSearchText = event.target.value;
										if (nextSearchText.trim() !== searchTerm || page !== 1) {
											beginLoading();
										}
										setSearchText(nextSearchText);
										setPage(1);
									}
								})
							]
						}),
						/* @__PURE__ */ _jsx("button", {
							type: "button",
							className: "disclaimed-cusdecs-icon-button",
							"aria-label": "Refresh disclaimed CusDecs",
							disabled: loading,
							onClick: () => {
								beginLoading();
								setRefreshKey((current) => current + 1);
							},
							children: /* @__PURE__ */ _jsx(RefreshCw, {
								size: 16,
								"aria-hidden": "true"
							})
						}),
						/* @__PURE__ */ _jsx(ExportDropdown, {
							disabled: loading || rows.length === 0,
							onExport: exportCurrentPage
						})
					]
				})
			}),
			error && /* @__PURE__ */ _jsxs("div", {
				className: "disclaimed-cusdecs-state is-error",
				role: "alert",
				children: [/* @__PURE__ */ _jsx("span", { children: error }), /* @__PURE__ */ _jsx("button", {
					type: "button",
					onClick: () => setRefreshKey((current) => current + 1),
					children: "Try again"
				})]
			}),
			loading ? /* @__PURE__ */ _jsx("div", {
				className: "disclaimed-cusdecs-state",
				role: "status",
				children: "Loading disclaimed CusDecs…"
			}) : error ? null : rows.length === 0 ? /* @__PURE__ */ _jsxs("div", {
				className: "disclaimed-cusdecs-empty",
				role: "status",
				children: [
					/* @__PURE__ */ _jsx("div", {
						className: "disclaimed-cusdecs-empty-icon",
						children: /* @__PURE__ */ _jsx(FolderPlus, {
							size: 23,
							"aria-hidden": "true"
						})
					}),
					/* @__PURE__ */ _jsx("strong", { children: searchTerm ? "No disclaimed CusDecs match your search" : "No disclaimed CusDecs found" }),
					/* @__PURE__ */ _jsx("span", { children: searchTerm ? "Try a different search term." : "Disclaimed declaration details will appear here." })
				]
			}) : /* @__PURE__ */ _jsx("div", {
				className: "disclaimed-cusdecs-list",
				"aria-live": "polite",
				children: rows.map((row) => /* @__PURE__ */ _jsxs("article", {
					className: "disclaimed-cusdec-card",
					children: [/* @__PURE__ */ _jsxs("div", {
						className: "disclaimed-cusdec-card__heading",
						children: [/* @__PURE__ */ _jsx("span", { children: "CusDec Number" }), /* @__PURE__ */ _jsx("strong", { children: row.cusDecNumber || "—" })]
					}), /* @__PURE__ */ _jsxs("div", {
						className: "disclaimed-cusdec-card__fields",
						children: [
							/* @__PURE__ */ _jsxs("div", {
								className: "disclaimed-cusdec-field",
								children: [/* @__PURE__ */ _jsx("span", { children: "Office" }), /* @__PURE__ */ _jsx("strong", { children: row.officeCode || "—" })]
							}),
							/* @__PURE__ */ _jsxs("div", {
								className: "disclaimed-cusdec-field",
								children: [/* @__PURE__ */ _jsx("span", { children: "Declarant TIN" }), /* @__PURE__ */ _jsx("strong", { children: row.declarantTinNumber || "—" })]
							}),
							/* @__PURE__ */ _jsxs("div", {
								className: "disclaimed-cusdec-field",
								children: [/* @__PURE__ */ _jsx("span", { children: "Consignee TIN" }), /* @__PURE__ */ _jsx("strong", { children: row.consigneeTinNumber || "—" })]
							}),
							/* @__PURE__ */ _jsxs("div", {
								className: "disclaimed-cusdec-field",
								children: [/* @__PURE__ */ _jsx("span", { children: "Disclaiming Declarant" }), /* @__PURE__ */ _jsx("strong", { children: displayDisclaimant(row.declarantDisclaimed, row.declarantDisclaimedBy) })]
							}),
							/* @__PURE__ */ _jsxs("div", {
								className: "disclaimed-cusdec-field",
								children: [/* @__PURE__ */ _jsx("span", { children: "Declarant Disclaimer Date/Time" }), /* @__PURE__ */ _jsx("strong", { children: displayDisclaimerDate(row.declarantDisclaimed, row.declarantDisclaimedDateTime) })]
							}),
							/* @__PURE__ */ _jsxs("div", {
								className: "disclaimed-cusdec-field",
								children: [/* @__PURE__ */ _jsx("span", { children: "Disclaiming Consignee" }), /* @__PURE__ */ _jsx("strong", { children: displayDisclaimant(row.consigneeDisclaimed, row.consigneeDisclaimedBy) })]
							}),
							/* @__PURE__ */ _jsxs("div", {
								className: "disclaimed-cusdec-field",
								children: [/* @__PURE__ */ _jsx("span", { children: "Consignee Disclaimer Date/Time" }), /* @__PURE__ */ _jsx("strong", { children: displayDisclaimerDate(row.consigneeDisclaimed, row.consigneeDisclaimedDateTime) })]
							})
						]
					})]
				}, row.id))
			}),
			/* @__PURE__ */ _jsx(Pagination, {
				count: totalCount,
				page,
				size: pageSize,
				setPage: (nextPage) => {
					beginLoading();
					setPage(nextPage);
				},
				setSize: setPageSize,
				disabled: loading
			})
		]
	});
}

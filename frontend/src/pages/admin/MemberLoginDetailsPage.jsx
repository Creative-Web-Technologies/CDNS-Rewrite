import { useEffect, useState } from "react";
import { RefreshCw, Search } from "lucide-react";
import { Pagination } from "../../components";
import { apiGet } from "../../lib/api.js";
import { formatDateTime } from "../../model";
import { ExportDropdown, exportAdminRows } from "./SubscriptionPage";
import { AdminPageHeader } from "./AdminProfilePage";
import "./MemberLoginDetailsPage.css";
import { jsx as _jsx, jsxs as _jsxs } from "react/jsx-runtime";
function isMemberLoginRow(value) {
	if (!value || typeof value !== "object") return false;
	const row = value;
	return typeof row.id === "number" && typeof row.fullName === "string" && (row.email === null || typeof row.email === "string") && typeof row.loginDateTime === "string" && (row.ipAddress === null || typeof row.ipAddress === "string") && (row.userAgent === null || typeof row.userAgent === "string");
}
function isPagedMemberLoginResponse(value) {
	if (!value || typeof value !== "object") return false;
	const response = value;
	return Array.isArray(response.rows) && response.rows.every(isMemberLoginRow) && Number.isInteger(response.totalCount) && Number.isInteger(response.page) && Number.isInteger(response.pageSize);
}
function displayMemberName(fullName) {
	return fullName.trim() || "Unknown member";
}
export default function MemberLoginDetailsPage() {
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
			setPageSize(event.matches ? 10 : 5);
			setPage(1);
		};
		breakpoint.addEventListener("change", handleBreakpointChange);
		return () => breakpoint.removeEventListener("change", handleBreakpointChange);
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
			search: searchTerm
		});
		setLoading(true);
		setError("");
		apiGet(`/api/admin/portal/member-login-details/search?${params.toString()}`).then((response) => {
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
		}).catch((cause) => {
			if (active) {
				setRows([]);
				setTotalCount(0);
				setError(cause instanceof Error ? cause.message : "Member login details could not be loaded.");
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
			"Member Name": displayMemberName(row.fullName),
			Email: row.email || "",
			"Login Date/Time": formatDateTime(row.loginDateTime),
			"IP Address": row.ipAddress || "",
			"User Agent": row.userAgent || ""
		}));
	}
	function exportCurrentPage(format) {
		return exportAdminRows(format, "member-login-details", getExportRows());
	}
	return /* @__PURE__ */ _jsxs("section", {
		className: "member-login-page",
		"aria-labelledby": "member-login-title",
		children: [
			/* @__PURE__ */ _jsx(AdminPageHeader, {
				title: "Member Login Details",
				count: totalCount,
				titleId: "member-login-title",
				children: /* @__PURE__ */ _jsxs("div", {
					className: "member-login-actions",
					children: [
						/* @__PURE__ */ _jsxs("label", {
							className: "member-login-search",
							children: [
								/* @__PURE__ */ _jsx(Search, {
									size: 16,
									"aria-hidden": "true"
								}),
								/* @__PURE__ */ _jsx("span", {
									className: "sr-only",
									children: "Search member login details"
								}),
								/* @__PURE__ */ _jsx("input", {
									type: "search",
									value: searchText,
									placeholder: "Quick search...",
									maxLength: 120,
									onChange: (event) => {
										setSearchText(event.target.value);
										setPage(1);
									}
								})
							]
						}),
						/* @__PURE__ */ _jsx("button", {
							type: "button",
							className: "member-login-icon-button",
							"aria-label": "Refresh login details",
							disabled: loading,
							onClick: () => setRefreshKey((current) => current + 1),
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
				className: "member-login-state is-error",
				role: "alert",
				children: [/* @__PURE__ */ _jsx("span", { children: error }), /* @__PURE__ */ _jsx("button", {
					type: "button",
					onClick: () => setRefreshKey((current) => current + 1),
					children: "Try again"
				})]
			}),
			loading ? /* @__PURE__ */ _jsx("div", {
				className: "member-login-state",
				role: "status",
				children: "Loading member login details…"
			}) : error ? null : rows.length === 0 ? /* @__PURE__ */ _jsx("div", {
				className: "member-login-state",
				role: "status",
				children: searchTerm ? "No member login details match your search." : "No member login history is available."
			}) : /* @__PURE__ */ _jsx("div", {
				className: "member-login-list",
				"aria-live": "polite",
				children: rows.map((row) => /* @__PURE__ */ _jsxs("article", {
					className: "member-login-card",
					children: [
						/* @__PURE__ */ _jsxs("div", {
							className: "member-login-card__name",
							children: [/* @__PURE__ */ _jsx("span", { children: "Full name" }), /* @__PURE__ */ _jsx("strong", { children: displayMemberName(row.fullName) })]
						}),
						/* @__PURE__ */ _jsxs("div", {
							className: "member-login-card__metadata",
							children: [
								/* @__PURE__ */ _jsxs("div", {
									className: "member-login-field",
									children: [/* @__PURE__ */ _jsx("span", { children: "Email" }), /* @__PURE__ */ _jsx("strong", { children: row.email || "—" })]
								}),
								/* @__PURE__ */ _jsxs("div", {
									className: "member-login-field",
									children: [/* @__PURE__ */ _jsx("span", { children: "IP address" }), /* @__PURE__ */ _jsx("strong", { children: row.ipAddress || "—" })]
								}),
								/* @__PURE__ */ _jsxs("div", {
									className: "member-login-field",
									children: [/* @__PURE__ */ _jsx("span", { children: "Login date time" }), /* @__PURE__ */ _jsx("strong", { children: formatDateTime(row.loginDateTime) })]
								})
							]
						}),
						/* @__PURE__ */ _jsxs("div", {
							className: "member-login-card__details",
							children: [/* @__PURE__ */ _jsx("span", { children: "Details" }), /* @__PURE__ */ _jsx("strong", { children: row.userAgent || "Device details unavailable" })]
						})
					]
				}, row.id))
			}),
			/* @__PURE__ */ _jsx(Pagination, {
				count: totalCount,
				page,
				size: pageSize,
				setPage,
				setSize: setPageSize,
				disabled: loading
			})
		]
	});
}

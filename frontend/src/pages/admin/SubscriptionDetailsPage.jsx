import { useEffect, useState } from "react";
import { Eye, EyeOff, RefreshCw, Search, UsersRound } from "lucide-react";
import { useNavigate } from "react-router-dom";
import { Pagination } from "../../components";
import { apiGet } from "../../lib/api.js";
import { formatNumber } from "../../model";
import { ExportDropdown, exportAdminRows } from "./SubscriptionPage";
import { AdminPageHeader } from "./AdminProfilePage";
import "./SubscriptionDetailsPage.css";
import { jsx as _jsx, jsxs as _jsxs } from "react/jsx-runtime";
function isSubscriptionReportRow(value) {
	if (!value || typeof value !== "object") return false;
	const row = value;
	return typeof row.id === "number" && typeof row.name === "string" && typeof row.actionName === "string" && typeof row.amount === "number" && typeof row.duration === "number" && (row.durationType === null || typeof row.durationType === "number") && typeof row.typeName === "string" && typeof row.statusName === "string" && typeof row.usage === "number" && typeof row.totalPaidAmount === "number";
}
function isPagedResponse(value, isRow) {
	if (!value || typeof value !== "object") return false;
	const response = value;
	return Array.isArray(response.rows) && response.rows.every(isRow) && Number.isInteger(response.totalCount) && Number.isInteger(response.page) && Number.isInteger(response.pageSize);
}
function formatAmount(amount) {
	return `Rs ${new Intl.NumberFormat("en-LK", {
		minimumFractionDigits: 2,
		maximumFractionDigits: 2
	}).format(amount)}`;
}
function formatDuration(duration, durationType) {
	const units = {
		1: "Day(s)",
		2: "Month(s)",
		3: "Year(s)"
	};
	return `${duration} ${units[durationType ?? 1] ?? "Day(s)"}`;
}
function SubscriptionReportCard({ row, onViewMembers }) {
	const [detailsExpanded, setDetailsExpanded] = useState(false);
	const detailsId = `subscription-report-details-${row.id}`;
	return /* @__PURE__ */ _jsxs("article", {
		className: "subscription-report-card",
		children: [/* @__PURE__ */ _jsxs("div", {
			className: "subscription-report-card__heading",
			children: [/* @__PURE__ */ _jsxs("div", {
				className: "subscription-report-card__primary",
				children: [/* @__PURE__ */ _jsxs("div", {
					className: "subscription-report__field subscription-report-card__name",
					children: [/* @__PURE__ */ _jsx("span", { children: "Subscription Name" }), /* @__PURE__ */ _jsx("strong", { children: row.name })]
				}), /* @__PURE__ */ _jsxs("div", {
					className: "subscription-report__field subscription-report-card__action",
					children: [/* @__PURE__ */ _jsx("span", { children: "Subscription Action" }), /* @__PURE__ */ _jsx("strong", { children: row.actionName })]
				})]
			}), /* @__PURE__ */ _jsx("button", {
				type: "button",
				className: "subscription-report__members-button admin-action-button",
				onClick: onViewMembers,
				children: [/* @__PURE__ */ _jsx(UsersRound, {
					size: 14,
					"aria-hidden": "true"
				}), "View Members"]
			}), /* @__PURE__ */ _jsx("button", {
				type: "button",
				className: "subscription-report__members-button admin-action-button subscription-report-card__details-toggle",
				"aria-expanded": detailsExpanded,
				"aria-controls": detailsId,
				onClick: () => setDetailsExpanded((expanded) => !expanded),
				children: [
					detailsExpanded ? /* @__PURE__ */ _jsx(EyeOff, {
						size: 14,
						"aria-hidden": "true"
					}) : /* @__PURE__ */ _jsx(Eye, {
						size: 14,
						"aria-hidden": "true"
					}),
					detailsExpanded ? "Hide Details" : "Show Details"
				]
			})]
		}), /* @__PURE__ */ _jsxs("div", {
			className: `subscription-report-card__details${detailsExpanded ? " is-expanded" : ""}`,
			id: detailsId,
			children: [
				/* @__PURE__ */ _jsxs("div", {
					className: "subscription-report__field subscription-report-card__amount",
					children: [/* @__PURE__ */ _jsx("span", { children: "Amount" }), /* @__PURE__ */ _jsx("strong", { children: formatAmount(row.amount) })]
				}),
				/* @__PURE__ */ _jsxs("div", {
					className: "subscription-report__field subscription-report-card__usage",
					children: [/* @__PURE__ */ _jsx("span", { children: "Usage" }), /* @__PURE__ */ _jsx("strong", { children: row.usage === 0 ? "No usage" : formatNumber(row.usage) })]
				}),
				/* @__PURE__ */ _jsxs("div", {
					className: "subscription-report__field subscription-report-card__duration",
					children: [/* @__PURE__ */ _jsx("span", { children: "No of Active Duration" }), /* @__PURE__ */ _jsx("strong", { children: formatDuration(row.duration, row.durationType) })]
				}),
				/* @__PURE__ */ _jsxs("div", {
					className: "subscription-report__field subscription-report-card__paid",
					children: [/* @__PURE__ */ _jsx("span", { children: "Total Paid Amount" }), /* @__PURE__ */ _jsx("strong", { children: formatAmount(row.totalPaidAmount) })]
				}),
				/* @__PURE__ */ _jsxs("div", {
					className: "subscription-report__field subscription-report-card__type",
					children: [/* @__PURE__ */ _jsx("span", { children: "Subscription Type" }), /* @__PURE__ */ _jsx("strong", { children: row.typeName })]
				}),
				/* @__PURE__ */ _jsxs("div", {
					className: "subscription-report__field subscription-report-card__status",
					children: [/* @__PURE__ */ _jsx("span", { children: "Subscription Status" }), /* @__PURE__ */ _jsx("strong", { children: /* @__PURE__ */ _jsx("span", {
						className: `subscription-report__status${row.statusName === "Active" ? " is-active" : " is-inactive"}`,
						children: row.statusName
					}) })]
				})
			]
		})]
	});
}
export default function SubscriptionDetailsPage() {
	const navigate = useNavigate();
	const [rows, setRows] = useState([]);
	const [totalCount, setTotalCount] = useState(0);
	const [page, setPage] = useState(1);
	const [pageSize, setPageSize] = useState(10);
	const [searchText, setSearchText] = useState("");
	const [searchTerm, setSearchTerm] = useState("");
	const [refreshKey, setRefreshKey] = useState(0);
	const [loading, setLoading] = useState(true);
	const [error, setError] = useState("");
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
		apiGet(`/api/admin/portal/subscription-details/search?${params.toString()}`).then((response) => {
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
		}).catch((cause) => {
			if (active) {
				setRows([]);
				setTotalCount(0);
				setError(cause instanceof Error ? cause.message : "Subscription details could not be loaded.");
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
			"Subscription Name": row.name,
			"Subscription Action": row.actionName,
			Amount: formatAmount(row.amount),
			"No Of Active Duration": formatDuration(row.duration, row.durationType),
			"Subscription Type": row.typeName,
			"Subscription Status": row.statusName,
			Usage: row.usage === 0 ? "No usage" : row.usage,
			"Total Paid Amount": formatAmount(row.totalPaidAmount)
		}));
	}
	function exportCurrentPage(format) {
		return exportAdminRows(format, "subscription-details", getExportRows());
	}
	return /* @__PURE__ */ _jsxs("section", {
		className: "subscription-report",
		"aria-labelledby": "subscription-report-title",
		children: [
			/* @__PURE__ */ _jsx(AdminPageHeader, {
				title: "Subscription Details",
				count: totalCount,
				titleId: "subscription-report-title",
				children: /* @__PURE__ */ _jsxs("div", {
					className: "subscription-report__actions",
					children: [
						/* @__PURE__ */ _jsxs("label", {
							className: "subscription-report__search",
							children: [
								/* @__PURE__ */ _jsx(Search, {
									size: 16,
									"aria-hidden": "true"
								}),
								/* @__PURE__ */ _jsx("span", {
									className: "sr-only",
									children: "Search subscription details"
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
							className: "subscription-report__icon-button",
							"aria-label": "Refresh subscription details",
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
				className: "subscription-report__state is-error",
				role: "alert",
				children: [/* @__PURE__ */ _jsx("span", { children: error }), /* @__PURE__ */ _jsx("button", {
					type: "button",
					onClick: () => setRefreshKey((current) => current + 1),
					children: "Try again"
				})]
			}),
			loading ? /* @__PURE__ */ _jsx("div", {
				className: "subscription-report__state",
				role: "status",
				children: "Loading subscription details…"
			}) : error ? null : rows.length === 0 ? /* @__PURE__ */ _jsx("div", {
				className: "subscription-report__state",
				role: "status",
				children: searchTerm ? "No subscription plans match your search." : "No subscription plans are available."
			}) : /* @__PURE__ */ _jsx("div", {
				className: "subscription-report__list",
				"aria-live": "polite",
				children: rows.map((row) => /* @__PURE__ */ _jsx(SubscriptionReportCard, {
					row,
					onViewMembers: () => navigate(`/admin/reports/subscriptions/${row.id}/members`)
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

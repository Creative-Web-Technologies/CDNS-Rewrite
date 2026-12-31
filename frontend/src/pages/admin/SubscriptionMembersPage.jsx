import { useEffect, useState } from "react";
import { ChevronDown, ChevronLeft, ChevronUp, RefreshCw, Search, UserRound } from "lucide-react";
import { useNavigate } from "react-router-dom";
import { Pagination } from "../../components";
import { apiGet } from "../../lib/api.js";
import { ExportDropdown, exportAdminRows } from "./SubscriptionPage";
import { AdminPageHeader } from "./AdminProfilePage";
import "./SubscriptionDetailsPage.css";
import "./SubscriptionMembersPage.css";
import { jsx as _jsx, jsxs as _jsxs } from "react/jsx-runtime";

function SubscriptionMemberStatus({ row, className = "" }) {
	return /* @__PURE__ */ _jsxs("div", {
		className: `subscription-report__field${className ? ` ${className}` : ""}`,
		children: [/* @__PURE__ */ _jsx("span", { children: "Status" }), /* @__PURE__ */ _jsx("strong", { children: /* @__PURE__ */ _jsx("span", {
			className: `subscription-report__status${row.statusName === "Active" ? " is-active" : " is-inactive"}`,
			children: row.statusName
		}) })]
	});
}

function SubscriptionMemberCard({ row, subscriptionId, navigate }) {
	const [detailsExpanded, setDetailsExpanded] = useState(false);
	const detailsId = `subscription-member-details-${row.id}`;
	const DetailsIcon = detailsExpanded ? ChevronUp : ChevronDown;
	return /* @__PURE__ */ _jsxs("article", {
		className: "subscription-member-card",
		children: [/* @__PURE__ */ _jsxs("div", {
			className: "subscription-member-card__heading",
			children: [/* @__PURE__ */ _jsxs("div", {
				className: "subscription-report__field",
				children: [/* @__PURE__ */ _jsx("span", { children: "Full Name" }), /* @__PURE__ */ _jsx("strong", { children: row.fullName || "Unknown member" })]
			}), /* @__PURE__ */ _jsx(SubscriptionMemberStatus, {
				row,
				className: "subscription-member-card__mobile-status"
			}), /* @__PURE__ */ _jsxs("button", {
				type: "button",
				className: "subscription-report__members-button admin-action-button",
				onClick: () => navigate(`/admin/reports/subscriptions/${subscriptionId}/members/${row.memberId}`),
				children: [/* @__PURE__ */ _jsx(UserRound, {
					size: 14,
					"aria-hidden": "true"
				}), "View Profile"]
			}), /* @__PURE__ */ _jsxs("button", {
				type: "button",
				className: "subscription-report__members-button admin-action-button subscription-member-card__details-toggle",
				"aria-expanded": detailsExpanded,
				"aria-controls": detailsId,
				onClick: () => setDetailsExpanded((expanded) => !expanded),
				children: [/* @__PURE__ */ _jsx(DetailsIcon, {
					size: 14,
					"aria-hidden": "true"
				}), detailsExpanded ? "Hide Details" : "Show Details"]
			})]
		}), /* @__PURE__ */ _jsxs("div", {
			id: detailsId,
			className: `subscription-member-card__metadata${detailsExpanded ? " is-expanded" : ""}`,
			children: [
				/* @__PURE__ */ _jsxs("div", {
					className: "subscription-report__field",
					children: [/* @__PURE__ */ _jsx("span", { children: "Email" }), /* @__PURE__ */ _jsx("strong", { children: row.email || "—" })]
				}),
				/* @__PURE__ */ _jsxs("div", {
					className: "subscription-report__field",
					children: [/* @__PURE__ */ _jsx("span", { children: "Mobile" }), /* @__PURE__ */ _jsx("strong", { children: row.mobile || "—" })]
				}),
				/* @__PURE__ */ _jsxs("div", {
					className: "subscription-report__field",
					children: [/* @__PURE__ */ _jsx("span", { children: "Member Type" }), /* @__PURE__ */ _jsx("strong", { children: row.memberType })]
				}),
					/* @__PURE__ */ _jsx(SubscriptionMemberStatus, {
						row
				}),
				/* @__PURE__ */ _jsxs("div", {
					className: "subscription-report__field",
					children: [/* @__PURE__ */ _jsx("span", { children: "Company Name" }), /* @__PURE__ */ _jsx("strong", { children: row.companyName || "—" })]
				}),
				/* @__PURE__ */ _jsxs("div", {
					className: "subscription-report__field",
					children: [/* @__PURE__ */ _jsx("span", { children: "TIN Number" }), /* @__PURE__ */ _jsx("strong", { children: row.tinNumber || "—" })]
				})
			]
		})]
	});
}

function isSubscriptionMember(value) {
	if (!value || typeof value !== "object") return false;
	const row = value;
	return typeof row.id === "number" && typeof row.memberId === "number" && typeof row.fullName === "string" && (row.email === null || typeof row.email === "string") && (row.mobile === null || typeof row.mobile === "string") && typeof row.memberType === "string" && typeof row.statusName === "string" && (row.companyName === null || typeof row.companyName === "string") && (row.tinNumber === null || typeof row.tinNumber === "string");
}
function isPagedMembers(value) {
	if (!value || typeof value !== "object") return false;
	const response = value;
	return typeof response.subscriptionName === "string" && Array.isArray(response.rows) && response.rows.every(isSubscriptionMember) && Number.isInteger(response.totalCount) && Number.isInteger(response.page) && Number.isInteger(response.pageSize);
}
export default function SubscriptionMembersPage({ subscriptionId }) {
	const navigate = useNavigate();
	const [response, setResponse] = useState(null);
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
		apiGet(`/api/admin/portal/subscription-details/${subscriptionId}/members/search?${params.toString()}`).then((result) => {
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
		}).catch((cause) => {
			if (active) {
				setResponse(null);
				setError(cause instanceof Error ? cause.message : "Subscription members could not be loaded.");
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
		searchTerm,
		subscriptionId
	]);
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
			"TIN Number": row.tinNumber ?? ""
		}));
	}
	function exportCurrentPage(format) {
		return exportAdminRows(format, "subscription-members", getExportRows());
	}
	return /* @__PURE__ */ _jsxs("section", {
		className: "subscription-report",
		"aria-labelledby": "subscription-members-title",
		children: [
			/* @__PURE__ */ _jsx(AdminPageHeader, {
				title: `Subscription - ${response?.subscriptionName ?? "Members"}`,
				count: totalCount,
				titleId: "subscription-members-title",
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
									children: "Search subscription members"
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
							"aria-label": "Refresh subscription members",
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
			/* @__PURE__ */ _jsxs("button", {
				type: "button",
				className: "subscription-report__back",
				onClick: () => navigate("/admin/reports/subscriptions"),
				children: [/* @__PURE__ */ _jsx(ChevronLeft, {
					size: 15,
					"aria-hidden": "true"
				}), "Back to Subscription Details"]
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
				children: "Loading subscription members…"
			}) : error ? null : rows.length === 0 ? /* @__PURE__ */ _jsx("div", {
				className: "subscription-report__state",
				role: "status",
				children: searchTerm ? "No members match your search." : "No members are assigned to this subscription."
			}) : /* @__PURE__ */ _jsx("div", {
				className: "subscription-report__list",
				"aria-live": "polite",
				children: rows.map((row) => /* @__PURE__ */ _jsx(SubscriptionMemberCard, {
					row,
					subscriptionId,
					navigate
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

import { useEffect, useState } from "react";
import { RefreshCw, Search } from "lucide-react";
import { Button, Field, Modal, Pagination } from "../../components";
import { apiGet, apiMutation } from "../../lib/api.js";
import { ExportDropdown, exportAdminRows } from "./SubscriptionPage";
import { AdminPageHeader } from "./AdminProfilePage";
import "./CompanyDetailsPage.css";
import { jsx as _jsx, jsxs as _jsxs, Fragment as _Fragment } from "react/jsx-runtime";
const emptyFilters = { search: "" };
function isCompanyDetailsResponse(value) {
	if (!value || typeof value !== "object") return false;
	const response = value;
	return Array.isArray(response.rows) && Number.isInteger(response.totalCount) && Number.isInteger(response.page) && Number.isInteger(response.pageSize) && response.rows.every((row) => typeof row.id === "number" && typeof row.companyId === "number" && typeof row.companyName === "string" && typeof row.tinNumber === "string" && typeof row.status === "string" && typeof row.active === "boolean" && typeof row.memberHasAccount === "boolean");
}
export default function CompanyDetailsPage({ canActivateCompany, canSuspendCompany, canResetPassword }) {
	const [rows, setRows] = useState([]);
	const [totalCount, setTotalCount] = useState(0);
	const [page, setPage] = useState(1);
	const [pageSize, setPageSize] = useState(() => window.innerWidth >= 1e3 ? 10 : 5);
	const [filterInputs, setFilterInputs] = useState(emptyFilters);
	const [filters, setFilters] = useState(emptyFilters);
	const [refreshKey, setRefreshKey] = useState(0);
	const [loading, setLoading] = useState(true);
	const [error, setError] = useState("");
	const [pendingStatus, setPendingStatus] = useState(null);
	const [passwordTarget, setPasswordTarget] = useState(null);
	const [password, setPassword] = useState("");
	const [actionError, setActionError] = useState("");
	const [actionSubmitting, setActionSubmitting] = useState(false);
	const [toast, setToast] = useState("");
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
	useEffect(() => {
		const timer = window.setTimeout(() => {
			setPage(1);
			setFilters({ search: filterInputs.search.trim() });
		}, 300);
		return () => window.clearTimeout(timer);
	}, [filterInputs]);
	useEffect(() => {
		let active = true;
		const params = new URLSearchParams({
			page: String(page),
			pageSize: String(pageSize),
			...filters
		});
		apiGet(`/api/admin/portal/companies/search?${params.toString()}`).then((result) => {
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
		}).catch((cause) => {
			if (active) {
				setRows([]);
				setTotalCount(0);
				setError(cause instanceof Error ? cause.message : "Company details could not be loaded.");
			}
		}).finally(() => {
			if (active) setLoading(false);
		});
		return () => {
			active = false;
		};
	}, [
		filters,
		page,
		pageSize,
		refreshKey
	]);
	function setFilter(key, value) {
		setLoading(true);
		setError("");
		setFilterInputs((current) => ({
			...current,
			[key]: value
		}));
	}
	function changePage(nextPage) {
		setLoading(true);
		setError("");
		setPage(nextPage);
	}
	function changePageSize(nextPageSize) {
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
			Status: row.status
		}));
	}
	function exportRows(format) {
		return exportAdminRows(format, "company-details", getExportRows());
	}
	async function submitStatusChange() {
		if (!pendingStatus || actionSubmitting) return;
		setActionError("");
		setActionSubmitting(true);
		try {
			await apiMutation(`/api/admin/portal/companies/${pendingStatus.row.companyId}/status`, "PATCH", { active: pendingStatus.active });
			setToast(pendingStatus.active ? "Company activated" : "Company suspended");
			setPendingStatus(null);
			refresh();
		} catch (cause) {
			setActionError(cause instanceof Error ? cause.message : "Company status could not be changed.");
		} finally {
			setActionSubmitting(false);
		}
	}
	async function submitPasswordReset(event) {
		event.preventDefault();
		if (!passwordTarget?.memberId || actionSubmitting) return;
		setActionError("");
		setActionSubmitting(true);
		try {
			await apiMutation(`/api/admin/portal/members/${passwordTarget.memberId}/password`, "POST", { password });
			setToast("Member password reset");
			setPasswordTarget(null);
			setPassword("");
		} catch (cause) {
			setActionError(cause instanceof Error ? cause.message : "Password reset failed.");
		} finally {
			setActionSubmitting(false);
		}
	}
	return /* @__PURE__ */ _jsxs("section", {
		className: "company-details-page",
		"aria-labelledby": "company-details-title",
		children: [
			/* @__PURE__ */ _jsx(AdminPageHeader, {
				title: "Company Details",
				count: totalCount,
				titleId: "company-details-title",
				children: /* @__PURE__ */ _jsxs("div", {
					className: "company-details-toolbar__actions",
					children: [
						/* @__PURE__ */ _jsxs("label", {
							className: "company-details-search",
							children: [
								/* @__PURE__ */ _jsx(Search, {
									size: 17,
									"aria-hidden": "true"
								}),
								/* @__PURE__ */ _jsx("span", {
									className: "sr-only",
									children: "Quick search companies and members"
								}),
								/* @__PURE__ */ _jsx("input", {
									type: "search",
									maxLength: 120,
									placeholder: "Quick search...",
									value: filterInputs.search,
									onChange: (event) => setFilter("search", event.target.value)
								})
							]
						}),
						/* @__PURE__ */ _jsx("button", {
							type: "button",
							className: "company-details-icon-button",
							"aria-label": "Refresh company details",
							disabled: loading,
							onClick: refresh,
							children: /* @__PURE__ */ _jsx(RefreshCw, {
								size: 17,
								"aria-hidden": "true"
							})
						}),
						/* @__PURE__ */ _jsx(ExportDropdown, {
							disabled: loading || rows.length === 0,
							onExport: exportRows
						})
					]
				})
			}),
			error && /* @__PURE__ */ _jsxs("div", {
				className: "company-details-state is-error",
				role: "alert",
				children: [/* @__PURE__ */ _jsx("span", { children: error }), /* @__PURE__ */ _jsx("button", {
					type: "button",
					onClick: refresh,
					children: "Try again"
				})]
			}),
			loading ? /* @__PURE__ */ _jsx("div", {
				className: "company-details-state",
				role: "status",
				children: "Loading company details…"
			}) : error ? null : rows.length === 0 ? /* @__PURE__ */ _jsx("div", {
				className: "company-details-state",
				role: "status",
				children: Object.values(filters).some(Boolean) ? "No companies match these filters." : "No company details are available."
			}) : /* @__PURE__ */ _jsx("div", {
				className: "company-details-list",
				"aria-live": "polite",
				children: rows.map((row) => {
					const canChangeStatus = row.active ? canSuspendCompany : canActivateCompany;
					return /* @__PURE__ */ _jsxs("article", {
						className: "company-details-card",
						children: [/* @__PURE__ */ _jsxs("header", {
							className: "company-details-card__heading",
							children: [/* @__PURE__ */ _jsx(CompanyField, {
								label: "Company Name",
								value: row.companyName,
								prominent: true
							}), /* @__PURE__ */ _jsxs("div", {
								className: "company-details-card__actions",
								children: [/* @__PURE__ */ _jsx(Button, {
									tone: "amber",
									className: "admin-action-button",
									disabled: !canChangeStatus || actionSubmitting,
									title: canChangeStatus ? undefined : "You do not have permission to change company status.",
									onClick: () => {
										setActionError("");
										setPendingStatus({
											row,
											active: !row.active
										});
									},
									children: row.active ? "Suspend" : "Activate"
								}), /* @__PURE__ */ _jsx(Button, {
									tone: "purple",
									className: "admin-action-button",
									disabled: !canResetPassword || !row.memberHasAccount || !row.memberId || actionSubmitting,
									title: !canResetPassword ? "You do not have permission to reset this member's password." : !row.memberHasAccount ? "This member has no sign-in account." : undefined,
									onClick: () => {
										setActionError("");
										setPassword("");
										setPasswordTarget(row);
									},
									children: "Reset Password"
								})]
							})]
						}), /* @__PURE__ */ _jsxs("div", {
							className: "company-details-card__fields",
							children: [
								/* @__PURE__ */ _jsx(CompanyField, {
									label: "TIN Number",
									value: row.tinNumber
								}),
								/* @__PURE__ */ _jsx(CompanyField, {
									label: "Email",
									value: row.memberEmail
								}),
								/* @__PURE__ */ _jsx(CompanyField, {
									label: "Mobile",
									value: row.mobile
								}),
								/* @__PURE__ */ _jsxs("div", {
									className: "company-details-field",
									children: [/* @__PURE__ */ _jsx("span", {
										className: "company-details-label",
										children: "Status"
									}), /* @__PURE__ */ _jsx("strong", {
										className: `company-details-status${row.active ? " is-active" : " is-inactive"}`,
										children: row.status
									})]
								}),
								/* @__PURE__ */ _jsx(CompanyField, {
									label: "Member Name",
									value: row.memberName
								}),
								/* @__PURE__ */ _jsx(CompanyField, {
									label: "Designation",
									value: row.designation
								})
							]
						})]
					}, row.id);
				})
			}),
			/* @__PURE__ */ _jsx(Pagination, {
				count: totalCount,
				page,
				size: pageSize,
				setPage: changePage,
				setSize: changePageSize,
				disabled: loading
			}),
			pendingStatus && /* @__PURE__ */ _jsxs(Modal, {
				title: pendingStatus.active ? "Activate company?" : "Suspend company?",
				onClose: () => {
					if (actionSubmitting) return;
					setPendingStatus(null);
					setActionError("");
				},
				className: "company-details-modal",
				footer: /* @__PURE__ */ _jsxs(_Fragment, { children: [/* @__PURE__ */ _jsx(Button, {
					disabled: actionSubmitting,
					onClick: () => {
						setPendingStatus(null);
						setActionError("");
					},
					children: "Cancel"
				}), /* @__PURE__ */ _jsx(Button, {
					tone: pendingStatus.active ? "primary" : "amber",
					disabled: actionSubmitting,
					onClick: () => void submitStatusChange(),
					children: actionSubmitting ? "Saving…" : pendingStatus.active ? "Activate Company" : "Suspend Company"
				})] }),
				children: [/* @__PURE__ */ _jsx("p", { children: pendingStatus.active ? `Activate ${pendingStatus.row.companyName}? Member accounts suspended by this company's suspension will also be restored.` : `Suspend ${pendingStatus.row.companyName}? Active member accounts linked to this company will also be suspended.` }), actionError && /* @__PURE__ */ _jsx("p", {
					className: "company-details-modal__error",
					role: "alert",
					children: actionError
				})]
			}),
			passwordTarget && /* @__PURE__ */ _jsx(Modal, {
				title: `Reset password for ${passwordTarget.memberName || "member"}`,
				onClose: () => {
					if (actionSubmitting) return;
					setPasswordTarget(null);
					setPassword("");
					setActionError("");
				},
				className: "company-details-modal",
				footer: /* @__PURE__ */ _jsxs(_Fragment, { children: [/* @__PURE__ */ _jsx(Button, {
					disabled: actionSubmitting,
					onClick: () => {
						setPasswordTarget(null);
						setPassword("");
						setActionError("");
					},
					children: "Cancel"
				}), /* @__PURE__ */ _jsx(Button, {
					type: "submit",
					form: "company-member-password-reset-form",
					tone: "primary",
					disabled: actionSubmitting,
					children: actionSubmitting ? "Resetting…" : "Reset Password"
				})] }),
				children: /* @__PURE__ */ _jsxs("form", {
					id: "company-member-password-reset-form",
					className: "company-details-password-form",
					onSubmit: (event) => void submitPasswordReset(event),
					children: [
						/* @__PURE__ */ _jsx("p", { children: "Enter a temporary password with at least 12 characters. Share it with the member using a secure channel." }),
						/* @__PURE__ */ _jsx(Field, {
							label: "Temporary password",
							required: true,
							children: /* @__PURE__ */ _jsx("input", {
								type: "password",
								autoComplete: "new-password",
								minLength: 12,
								maxLength: 100,
								required: true,
								value: password,
								onChange: (event) => setPassword(event.target.value)
							})
						}),
						actionError && /* @__PURE__ */ _jsx("p", {
							className: "company-details-modal__error",
							role: "alert",
							children: actionError
						})
					]
				})
			}),
			toast && /* @__PURE__ */ _jsxs("div", {
				className: "toast",
				role: "status",
				children: [toast, /* @__PURE__ */ _jsx("button", {
					type: "button",
					"aria-label": "Dismiss notification",
					onClick: () => setToast(""),
					children: "×"
				})]
			})
		]
	});
}
function CompanyField({ label, value, prominent = false }) {
	return /* @__PURE__ */ _jsxs("div", {
		className: `company-details-field${prominent ? " company-details-field--prominent" : ""}`,
		children: [/* @__PURE__ */ _jsx("span", {
			className: "company-details-label",
			children: label
		}), /* @__PURE__ */ _jsx("strong", { children: value?.trim() || "—" })]
	});
}

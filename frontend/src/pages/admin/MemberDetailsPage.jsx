import { useEffect, useState } from "react";
import { Link } from "react-router-dom";
import { ChevronDown, ChevronUp, RefreshCw, Search } from "lucide-react";
import { Button, Field, Modal, Pagination } from "../../components";
import { apiGet, apiMutation } from "../../lib/api.js";
import { formatDateTime } from "../../model";
import { ExportDropdown, exportAdminRows } from "./SubscriptionPage";
import { AdminPageHeader } from "./AdminProfilePage";
import "./MemberDetailsPage.css";
import { jsx as _jsx, jsxs as _jsxs, Fragment as _Fragment } from "react/jsx-runtime";
function isMemberDetailsResponse(value) {
	if (!value || typeof value !== "object") return false;
	const response = value;
	return Array.isArray(response.rows) && Number.isInteger(response.totalCount) && Number.isInteger(response.page) && Number.isInteger(response.pageSize) && response.rows.every((row) => typeof row.id === "number" && typeof row.fullName === "string" && typeof row.memberType === "string" && typeof row.status === "string" && typeof row.active === "boolean");
}
export default function MemberDetailsPage() {
	const [rows, setRows] = useState([]);
	const [totalCount, setTotalCount] = useState(0);
	const [page, setPage] = useState(1);
	const [pageSize, setPageSize] = useState(10);
	const [searchText, setSearchText] = useState("");
	const [searchTerm, setSearchTerm] = useState("");
	const [memberType, setMemberType] = useState("");
	const [refreshKey, setRefreshKey] = useState(0);
	const [loading, setLoading] = useState(true);
	const [error, setError] = useState("");
	const [passwordTarget, setPasswordTarget] = useState(null);
	const [password, setPassword] = useState("");
	const [actionError, setActionError] = useState("");
	const [actionSubmitting, setActionSubmitting] = useState(false);
	const [toast, setToast] = useState("");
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
		if (memberType) params.set("memberType", memberType);
		setLoading(true);
		setError("");
		apiGet(`/api/admin/portal/members/search?${params.toString()}`).then((result) => {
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
		}).catch((cause) => {
			if (active) {
				setRows([]);
				setTotalCount(0);
				setError(cause instanceof Error ? cause.message : "The member report could not be loaded.");
			}
		}).finally(() => {
			if (active) setLoading(false);
		});
		return () => {
			active = false;
		};
	}, [
		memberType,
		page,
		pageSize,
		refreshKey,
		searchTerm
	]);
	function getExportRows() {
		return rows.map((row) => ({
			"Full Name": row.fullName,
			Email: row.email ?? "",
			Mobile: row.mobile ?? "",
			"Member Type": row.memberType,
			Status: row.status,
			Company: row.companyName ?? "",
			TIN: row.tinNumber ?? "",
			"Created Date Time": formatDateTime(row.createdDateTime)
		}));
	}
	function exportRows(format) {
		return exportAdminRows(format, "member-details", getExportRows());
	}
	async function submitPasswordReset(event) {
		event.preventDefault();
		if (!passwordTarget || actionSubmitting) return;
		setActionError("");
		setActionSubmitting(true);
		try {
			await apiMutation(`/api/admin/portal/members/${passwordTarget.id}/password`, "POST", { password });
			setPasswordTarget(null);
			setPassword("");
			setToast("Member password reset");
		} catch (cause) {
			setActionError(cause instanceof Error ? cause.message : "Password reset failed.");
		} finally {
			setActionSubmitting(false);
		}
	}
	return /* @__PURE__ */ _jsxs("section", {
		className: "member-details",
		"aria-labelledby": "member-details-title",
		children: [
			/* @__PURE__ */ _jsx(AdminPageHeader, {
				title: "Member Details",
				count: totalCount,
				titleId: "member-details-title",
				children: /* @__PURE__ */ _jsxs("div", {
					className: "member-details__actions",
					children: [
						/* @__PURE__ */ _jsxs("label", {
							className: "member-details__search",
							children: [
								/* @__PURE__ */ _jsx(Search, {
									size: 17,
									"aria-hidden": "true"
								}),
								/* @__PURE__ */ _jsx("span", {
									className: "sr-only",
									children: "Search member details"
								}),
								/* @__PURE__ */ _jsx("input", {
									type: "search",
									value: searchText,
									placeholder: "Quick search...",
									maxLength: 120,
									onChange: (event) => setSearchText(event.target.value)
								})
							]
						}),
						/* @__PURE__ */ _jsx("button", {
							type: "button",
							className: "member-details__icon-button",
							"aria-label": "Refresh member details",
							disabled: loading,
							onClick: () => setRefreshKey((current) => current + 1),
							children: /* @__PURE__ */ _jsx(RefreshCw, {
								size: 17,
								"aria-hidden": "true"
							})
						}),
						/* @__PURE__ */ _jsxs("label", {
							className: "member-details__filter",
							children: [/* @__PURE__ */ _jsx("span", {
								className: "sr-only",
								children: "Filter by member type"
							}), /* @__PURE__ */ _jsxs("select", {
								value: memberType,
								onChange: (event) => {
									setMemberType(event.target.value);
									setPage(1);
								},
								children: [
									/* @__PURE__ */ _jsx("option", {
										value: "",
										children: "All member types"
									}),
									/* @__PURE__ */ _jsx("option", {
										value: "1",
										children: "Member"
									}),
									/* @__PURE__ */ _jsx("option", {
										value: "2",
										children: "Master Member"
									})
								]
							})]
						}),
						/* @__PURE__ */ _jsx(ExportDropdown, {
							disabled: loading || rows.length === 0,
							onExport: exportRows
						})
					]
				})
			}),
			error && /* @__PURE__ */ _jsxs("div", {
				className: "member-details__state is-error",
				role: "alert",
				children: [/* @__PURE__ */ _jsx("span", { children: error }), /* @__PURE__ */ _jsx("button", {
					type: "button",
					onClick: () => setRefreshKey((current) => current + 1),
					children: "Try again"
				})]
			}),
			loading ? /* @__PURE__ */ _jsx("div", {
				className: "member-details__state",
				role: "status",
				children: "Loading member details…"
			}) : error ? null : rows.length === 0 ? /* @__PURE__ */ _jsx("div", {
				className: "member-details__state",
				role: "status",
				children: searchTerm || memberType ? "No members match these filters." : "No member details are available."
			}) : /* @__PURE__ */ _jsx("div", {
				className: "member-details__list",
				children: rows.map((row) => /* @__PURE__ */ _jsx(MemberDetailsCard, {
					row,
					onResetPassword: (member) => {
						setActionError("");
						setPassword("");
						setPasswordTarget(member);
					}
				}, row.id))
			}),
			/* @__PURE__ */ _jsx(Pagination, {
				count: totalCount,
				page,
				size: pageSize,
				setPage,
				setSize: (size) => {
					setPageSize(size);
					setPage(1);
				},
				disabled: loading
			}),
			passwordTarget && /* @__PURE__ */ _jsx(Modal, {
				title: `Reset password for ${passwordTarget.fullName || "member"}`,
				onClose: () => {
					if (actionSubmitting) return;
					setPasswordTarget(null);
					setPassword("");
					setActionError("");
				},
				className: "employee-modal",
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
					form: "member-details-password-reset-form",
					tone: "primary",
					disabled: actionSubmitting,
					children: actionSubmitting ? "Resetting…" : "Reset Password"
				})] }),
				children: /* @__PURE__ */ _jsxs("form", {
					id: "member-details-password-reset-form",
					className: "employee-form",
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
							className: "request-error-message",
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
function MemberDetailsCard({ row, onResetPassword }) {
	const [detailsExpanded, setDetailsExpanded] = useState(false);
	const detailsId = `member-details-fields-${row.id}`;
	const DetailsIcon = detailsExpanded ? ChevronUp : ChevronDown;
	return /* @__PURE__ */ _jsxs("article", {
		className: "member-details-card",
		children: [/* @__PURE__ */ _jsxs("header", {
			className: "member-details-card__heading",
			children: [
				/* @__PURE__ */ _jsxs("div", {
					className: "member-details-card__identity",
					children: [/* @__PURE__ */ _jsx("span", {
						className: "member-details__label",
						children: "Full Name"
					}), /* @__PURE__ */ _jsx("h2", {
						children: row.fullName || "Unknown member"
					})]
				}),
				/* @__PURE__ */ _jsxs("div", {
					className: "member-details-card__actions member-details-card__desktop-actions",
					children: [/* @__PURE__ */ _jsx(Link, {
						className: "member-details__profile-button admin-action-button",
						to: `/admin/reports/members/${row.id}`,
						children: "View Profile"
					}), /* @__PURE__ */ _jsx("button", {
						type: "button",
						className: "member-details__password-button admin-action-button",
						disabled: row.status === "No account",
						onClick: () => onResetPassword(row),
						children: "Reset Password"
					})]
				}),
				/* @__PURE__ */ _jsxs("div", {
					className: "member-details__field member-details-card__mobile-status",
					children: [/* @__PURE__ */ _jsx("span", {
						className: "member-details__label",
						children: "Status"
					}), /* @__PURE__ */ _jsx("strong", {
						className: `member-details__status${row.active ? " is-active" : row.status === "No account" ? " is-neutral" : " is-inactive"}`,
						children: row.status
					})]
				}),
				/* @__PURE__ */ _jsxs("div", {
					className: "member-details-card__actions member-details-card__mobile-actions",
					children: [/* @__PURE__ */ _jsxs("details", {
						className: "member-details-card__action-menu",
						children: [/* @__PURE__ */ _jsxs("summary", {
							className: "member-details__profile-button admin-action-button",
							children: ["Action", /* @__PURE__ */ _jsx(ChevronDown, {
								size: 14,
								"aria-hidden": "true"
							})]
						}), /* @__PURE__ */ _jsxs("div", {
							className: "member-details-card__action-menu-items",
							children: [/* @__PURE__ */ _jsx(Link, {
								className: "member-details__profile-button admin-action-button",
								to: `/admin/reports/members/${row.id}`,
								children: "View Profile"
							}), /* @__PURE__ */ _jsx("button", {
								type: "button",
								className: "member-details__password-button admin-action-button",
								disabled: row.status === "No account",
								onClick: (event) => {
									event.currentTarget.closest("details").open = false;
									onResetPassword(row);
								},
								children: "Reset Password"
							})]
						})]
					}), /* @__PURE__ */ _jsxs("button", {
						type: "button",
						className: "member-details__profile-button admin-action-button member-details-card__details-toggle",
						"aria-expanded": detailsExpanded,
						"aria-controls": detailsId,
						onClick: () => setDetailsExpanded((expanded) => !expanded),
						children: [/* @__PURE__ */ _jsx(DetailsIcon, {
							size: 14,
							"aria-hidden": "true"
						}), detailsExpanded ? "Hide Details" : "View Details"]
					})]
				})
			]
		}), /* @__PURE__ */ _jsxs("div", {
			id: detailsId,
			className: `member-details-card__fields${detailsExpanded ? " is-expanded" : ""}`,
			children: [
				/* @__PURE__ */ _jsx(MemberDetailField, {
					label: "Email",
					value: row.email
				}),
				/* @__PURE__ */ _jsx(MemberDetailField, {
					label: "Mobile",
					value: row.mobile
				}),
				/* @__PURE__ */ _jsx(MemberDetailField, {
					label: "Member Type",
					value: row.memberType
				}),
				/* @__PURE__ */ _jsxs("div", {
					className: "member-details__field",
					children: [/* @__PURE__ */ _jsx("span", {
						className: "member-details__label",
						children: "Status"
					}), /* @__PURE__ */ _jsx("strong", {
						className: `member-details__status${row.active ? " is-active" : row.status === "No account" ? " is-neutral" : " is-inactive"}`,
						children: row.status
					})]
				}),
				/* @__PURE__ */ _jsx(MemberDetailField, {
					label: "Company Name",
					value: row.companyName
				}),
				/* @__PURE__ */ _jsx(MemberDetailField, {
					label: "TIN Number",
					value: row.tinNumber
				}),
				/* @__PURE__ */ _jsx(MemberDetailField, {
					label: "Created Date Time",
					value: row.createdDateTime ? formatDateTime(row.createdDateTime) : "—"
				})
			]
		})]
	});
}
function MemberDetailField({ label, value }) {
	return /* @__PURE__ */ _jsxs("div", {
		className: "member-details__field",
		children: [/* @__PURE__ */ _jsx("span", {
			className: "member-details__label",
			children: label
		}), /* @__PURE__ */ _jsx("strong", { children: value || "—" })]
	});
}

import { useEffect, useState } from "react";
import { Building2, BriefcaseBusiness, Contact, Hash, Mail, Phone, RefreshCw, Search, Users } from "lucide-react";
import { Button, Field, Modal, Pagination } from "../../components";
import { apiGet, apiMutation } from "../../lib/api.js";
import { formatDateTime } from "../../model";
import { ExportDropdown, exportAdminRows } from "./SubscriptionPage";
import { AdminPageHeader } from "./AdminProfilePage";
import "./SubscriptionDetailsPage.css";
import { jsx as _jsx, jsxs as _jsxs, Fragment as _Fragment } from "react/jsx-runtime";
function isMemberProfileResponse(value) {
	if (!value || typeof value !== "object") return false;
	const response = value;
	const profile = response.profile;
	const loginDetails = response.loginDetails;
	return !!profile && typeof profile.id === "number" && typeof profile.fullName === "string" && typeof profile.memberType === "string" && typeof profile.status === "string" && typeof profile.otpStatus === "string" && (profile.email === null || typeof profile.email === "string") && (profile.notificationEmail === null || typeof profile.notificationEmail === "string") && (profile.mobile === null || typeof profile.mobile === "string") && (profile.idNumber === null || typeof profile.idNumber === "string") && (profile.designation === null || typeof profile.designation === "string") && Array.isArray(response.subscriptions) && !!loginDetails && Array.isArray(loginDetails.rows) && Number.isInteger(loginDetails.totalCount) && Number.isInteger(loginDetails.page) && Number.isInteger(loginDetails.pageSize);
}
function subscriptionStatus(status) {
	const statuses = {
		0: "Payment Pending",
		1: "Active",
		2: "Inactive",
		3: "Suspended",
		4: "Expired",
		5: "Payment In Progress"
	};
	return statuses[status] ?? `Status ${status}`;
}
function formatAmount(amount) {
	return `Rs ${new Intl.NumberFormat("en-LK", {
		minimumFractionDigits: 2,
		maximumFractionDigits: 2
	}).format(amount)}`;
}
export default function SubscriptionMemberProfilePage({ memberId, subscriptionId }) {
	const [response, setResponse] = useState(null);
	const [loginPage, setLoginPage] = useState(1);
	const [pageSize, setPageSize] = useState(() => window.innerWidth >= 1e3 ? 10 : 5);
	const [subscriptionSearchText, setSubscriptionSearchText] = useState("");
	const [searchText, setSearchText] = useState("");
	const [searchTerm, setSearchTerm] = useState("");
	const [refreshKey, setRefreshKey] = useState(0);
	const [loading, setLoading] = useState(true);
	const [error, setError] = useState("");
	const [resetPasswordOpen, setResetPasswordOpen] = useState(false);
	const [resetPassword, setResetPassword] = useState("");
	const [accountStatusTarget, setAccountStatusTarget] = useState(null);
	const [subscriptionTypeTarget, setSubscriptionTypeTarget] = useState(null);
	const [subscriptionType, setSubscriptionType] = useState("1");
	const [actionError, setActionError] = useState("");
	const [actionSubmitting, setActionSubmitting] = useState(false);
	const [toast, setToast] = useState("");
	useEffect(() => {
		const breakpoint = window.matchMedia("(min-width: 1000px)");
		const handleBreakpointChange = (event) => {
			setPageSize(event.matches ? 10 : 5);
			setLoginPage(1);
		};
		breakpoint.addEventListener("change", handleBreakpointChange);
		return () => breakpoint.removeEventListener("change", handleBreakpointChange);
	}, []);
	useEffect(() => {
		const timer = window.setTimeout(() => {
			setLoginPage(1);
			setSearchTerm(searchText.trim());
		}, 250);
		return () => window.clearTimeout(timer);
	}, [searchText]);
	useEffect(() => {
		let active = true;
		const params = new URLSearchParams({
			loginPage: String(loginPage),
			pageSize: String(pageSize),
			search: searchTerm
		});
		setLoading(true);
		setError("");
		const profileEndpoint = subscriptionId === undefined ? `/api/admin/portal/members/${memberId}/profile` : `/api/admin/portal/subscription-details/${subscriptionId}/members/${memberId}/profile`;
		apiGet(`${profileEndpoint}?${params.toString()}`).then((result) => {
			if (!isMemberProfileResponse(result)) {
				throw new Error("The server returned an invalid member profile.");
			}
			if (!active) return;
			const pageCount = Math.max(1, Math.ceil(result.loginDetails.totalCount / pageSize));
			if (loginPage > pageCount) {
				setLoginPage(pageCount);
				return;
			}
			setResponse(result);
		}).catch((cause) => {
			if (active) {
				setResponse(null);
				setError(cause instanceof Error ? cause.message : "The member profile could not be loaded.");
			}
		}).finally(() => {
			if (active) setLoading(false);
		});
		return () => {
			active = false;
		};
	}, [
		loginPage,
		memberId,
		pageSize,
		refreshKey,
		searchTerm,
		subscriptionId
	]);
	const profile = response?.profile;
	const company = response?.company;
	const hasMemberAccount = Boolean(profile && profile.status.toLowerCase() !== "no account");
	const isMemberActive = profile?.status.toLowerCase() === "active";
	const subscriptions = response?.subscriptions ?? [];
	const subscriptionSearchTerm = subscriptionSearchText.trim().toLowerCase();
	const filteredSubscriptions = subscriptions.filter((subscription) => [
		subscription.name,
		subscription.type,
		subscription.number,
		subscriptionStatus(subscription.status),
		subscription.companyName,
		subscription.tinNumber
	].some((value) => value?.toLowerCase().includes(subscriptionSearchTerm)));
	const logins = response?.loginDetails.rows ?? [];
	const loginCount = response?.loginDetails.totalCount ?? 0;
	const initials = profile?.fullName.split(/\s+/).filter(Boolean).slice(0, 2).map((part) => part[0]).join("").toUpperCase() ?? "?";
	function getLoginExportRows() {
		return logins.map((row) => ({
			"Login Date/Time": formatDateTime(row.loginDateTime),
			"IP Address": row.ipAddress ?? "",
			"User Agent": row.userAgent ?? ""
		}));
	}
	function exportLogins(format) {
		return exportAdminRows(format, "member-login-details", getLoginExportRows());
	}
	function getSubscriptionExportRows() {
		return filteredSubscriptions.map((subscription) => ({
			"Subscription Name": subscription.name,
			"Subscription Type": subscription.type,
			"Subscription For": subscription.subscriptionFor,
			"Subscription Number": subscription.number ?? "",
			"Start Date": formatDateTime(subscription.startDate),
			"Expiry Date": subscription.expiryDate ? formatDateTime(subscription.expiryDate) : "",
			Status: subscriptionStatus(subscription.status),
			"Company Name": subscription.companyName ?? "",
			"TIN Number": subscription.tinNumber ?? "",
			"Paid Amount (LKR)": formatAmount(subscription.paidAmount)
		}));
	}
	function exportSubscriptions(format) {
		return exportAdminRows(format, "member-subscriptions", getSubscriptionExportRows());
	}
	async function submitPasswordReset(event) {
		event.preventDefault();
		if (!profile || actionSubmitting) return;
		setActionError("");
		setActionSubmitting(true);
		try {
			await apiMutation(`/api/admin/portal/members/${memberId}/password`, "POST", { password: resetPassword });
			setResetPasswordOpen(false);
			setResetPassword("");
			setToast("Member password reset");
		} catch (cause) {
			setActionError(cause instanceof Error ? cause.message : "Password reset failed.");
		} finally {
			setActionSubmitting(false);
		}
	}
	async function submitAccountStatusChange() {
		if (!profile || accountStatusTarget === null || actionSubmitting) return;
		setActionError("");
		setActionSubmitting(true);
		try {
			await apiMutation(`/api/admin/portal/members/${memberId}/status`, "PATCH", { active: accountStatusTarget });
			setAccountStatusTarget(null);
			setRefreshKey((current) => current + 1);
			setToast(accountStatusTarget ? "Member account activated" : "Member account blocked");
		} catch (cause) {
			setActionError(cause instanceof Error ? cause.message : "Account status update failed.");
		} finally {
			setActionSubmitting(false);
		}
	}
	async function submitSubscriptionTypeChange(event) {
		event.preventDefault();
		if (!subscriptionTypeTarget || actionSubmitting) return;
		setActionError("");
		setActionSubmitting(true);
		try {
			await apiMutation(`/api/admin/portal/members/${memberId}/subscriptions/${subscriptionTypeTarget.id}/type`, "PATCH", { type: Number(subscriptionType) });
			setSubscriptionTypeTarget(null);
			setRefreshKey((current) => current + 1);
			setToast("Subscription type updated");
		} catch (cause) {
			setActionError(cause instanceof Error ? cause.message : "Subscription type update failed.");
		} finally {
			setActionSubmitting(false);
		}
	}
	return /* @__PURE__ */ _jsxs("section", {
		className: "subscription-member-profile",
		"aria-labelledby": "member-profile-title",
		children: [
			/* @__PURE__ */ _jsx(AdminPageHeader, {
				title: "MY profile",
				titleId: "member-profile-title"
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
				children: "Loading member profile…"
			}) : error ? null : profile ? /* @__PURE__ */ _jsxs(_Fragment, { children: [
				/* @__PURE__ */ _jsxs("section", {
					className: "member-profile-hero",
					children: [/* @__PURE__ */ _jsx("div", { className: "member-profile-hero__banner" }), /* @__PURE__ */ _jsxs("div", {
						className: "member-profile-hero__identity",
						children: [/* @__PURE__ */ _jsx("span", {
							className: "member-profile-hero__avatar",
							"aria-hidden": "true",
							children: initials
						}), /* @__PURE__ */ _jsx("h2", { children: profile.fullName || "Unknown member" })]
					})]
				}),
				/* @__PURE__ */ _jsxs("div", {
					className: "member-profile-summary",
					children: [
						/* @__PURE__ */ _jsxs("section", {
							className: "member-profile-panel",
							"aria-labelledby": "member-account-title",
							children: [/* @__PURE__ */ _jsx("h2", {
								id: "member-account-title",
								children: "Account Details"
							}), /* @__PURE__ */ _jsxs("div", {
								className: "member-profile-details-grid",
								children: [
									/* @__PURE__ */ _jsx(ProfileField, {
										icon: /* @__PURE__ */ _jsx(Phone, {
											size: 17,
											strokeWidth: 1.8,
											"aria-hidden": "true"
										}),
										label: "Mobile number",
										value: profile.mobile
									}),
									/* @__PURE__ */ _jsx(ProfileField, {
										icon: /* @__PURE__ */ _jsx(Contact, {
											size: 17,
											strokeWidth: 1.8,
											"aria-hidden": "true"
										}),
										label: "ID Number",
										value: profile.idNumber
									}),
									/* @__PURE__ */ _jsx(ProfileField, {
										icon: /* @__PURE__ */ _jsx(Mail, {
											size: 17,
											strokeWidth: 1.8,
											"aria-hidden": "true"
										}),
										label: "Email",
										value: profile.email
									}),
									/* @__PURE__ */ _jsx(ProfileField, {
										icon: /* @__PURE__ */ _jsx(BriefcaseBusiness, {
											size: 17,
											strokeWidth: 1.8,
											"aria-hidden": "true"
										}),
										label: "Designation",
										value: profile.designation
									}),
									/* @__PURE__ */ _jsx(ProfileField, {
										icon: /* @__PURE__ */ _jsx(Mail, {
											size: 17,
											strokeWidth: 1.8,
											"aria-hidden": "true"
										}),
										label: "Notification Email",
										value: profile.notificationEmail
									}),
									/* @__PURE__ */ _jsx(ProfileField, {
										icon: /* @__PURE__ */ _jsx(Users, {
											size: 17,
											strokeWidth: 1.8,
											"aria-hidden": "true"
										}),
										label: "Member Type",
										value: profile.memberType
									})
								]
							})]
						}),
						/* @__PURE__ */ _jsxs("section", {
							className: "member-profile-panel member-profile-panel--security",
							"aria-labelledby": "member-security-title",
							children: [/* @__PURE__ */ _jsx("h2", {
								id: "member-security-title",
								children: "Security Details"
							}), /* @__PURE__ */ _jsxs("div", {
								className: "member-profile-security-list",
								children: [
									/* @__PURE__ */ _jsx(SecurityField, {
										icon: /* @__PURE__ */ _jsx(Contact, {
											size: 19,
											strokeWidth: 1.8,
											"aria-hidden": "true"
										}),
										label: "Status",
										value: profile.status
									}),
									/* @__PURE__ */ _jsx(SecurityField, {
										icon: /* @__PURE__ */ _jsx(Phone, {
											size: 19,
											strokeWidth: 1.8,
											"aria-hidden": "true"
										}),
										label: "OTP",
										value: profile.otpStatus
									}),
									/* @__PURE__ */ _jsxs("div", {
										className: "member-profile-account-actions",
										children: [/* @__PURE__ */ _jsx("button", {
											type: "button",
											className: "member-profile-account-action member-profile-account-action--reset admin-action-button",
											disabled: !hasMemberAccount || actionSubmitting,
											onClick: () => {
												setActionError("");
												setResetPassword("");
												setResetPasswordOpen(true);
											},
											children: "Reset Password"
										}), /* @__PURE__ */ _jsx("button", {
											type: "button",
											className: "member-profile-account-action member-profile-account-action--status admin-action-button",
											disabled: !hasMemberAccount || actionSubmitting,
											onClick: () => {
												setActionError("");
												setAccountStatusTarget(!isMemberActive);
											},
											children: isMemberActive ? "Block User" : "Activate User"
										})]
									})
								]
							})]
						}),
						/* @__PURE__ */ _jsxs("section", {
							className: "member-profile-panel",
							"aria-labelledby": "member-company-title",
							children: [/* @__PURE__ */ _jsx("h2", {
								id: "member-company-title",
								children: "Company Details"
							}), /* @__PURE__ */ _jsxs("div", {
								className: "member-profile-details-grid member-profile-details-grid--single",
								children: [/* @__PURE__ */ _jsx(ProfileField, {
									icon: /* @__PURE__ */ _jsx(Building2, {
										size: 17,
										strokeWidth: 1.8,
										"aria-hidden": "true"
									}),
									label: "Company Name",
									value: company?.companyName
								}), /* @__PURE__ */ _jsx(ProfileField, {
									icon: /* @__PURE__ */ _jsx(Hash, {
										size: 17,
										strokeWidth: 1.8,
										"aria-hidden": "true"
									}),
									label: "TIN Number",
									value: company?.tinNumber
								})]
							})]
						})
					]
				}),
				/* @__PURE__ */ _jsxs("section", {
					className: "member-profile-section",
					"aria-labelledby": "member-subscriptions-title",
					children: [/* @__PURE__ */ _jsxs("header", {
						className: "member-profile-section__toolbar",
						children: [/* @__PURE__ */ _jsx("h2", {
							id: "member-subscriptions-title",
							children: "Subscriptions Details"
						}), /* @__PURE__ */ _jsxs("div", {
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
											children: "Search member subscriptions"
										}),
										/* @__PURE__ */ _jsx("input", {
											type: "search",
											value: subscriptionSearchText,
											placeholder: "Quick search...",
											maxLength: 120,
											onChange: (event) => setSubscriptionSearchText(event.target.value)
										})
									]
								}),
								/* @__PURE__ */ _jsx("button", {
									type: "button",
									className: "subscription-report__icon-button",
									"aria-label": "Refresh member subscriptions",
									disabled: loading,
									onClick: () => setRefreshKey((current) => current + 1),
									children: /* @__PURE__ */ _jsx(RefreshCw, {
										size: 16,
										"aria-hidden": "true"
									})
								}),
								/* @__PURE__ */ _jsx(ExportDropdown, {
									disabled: loading || filteredSubscriptions.length === 0,
									onExport: exportSubscriptions
								})
							]
						})]
					}), filteredSubscriptions.length === 0 ? /* @__PURE__ */ _jsx("p", {
						className: "subscription-report__state",
						children: subscriptionSearchTerm ? "No subscriptions match your search." : "No subscription history is available for this member."
					}) : /* @__PURE__ */ _jsx("div", {
						className: "member-profile-subscriptions",
						children: filteredSubscriptions.map((subscription) => /* @__PURE__ */ _jsxs("article", {
							className: "member-profile-subscription",
							children: [/* @__PURE__ */ _jsxs("div", {
								className: "member-profile-subscription__heading",
								children: [
									/* @__PURE__ */ _jsx(ProfileField, {
										label: "Subscription Name",
										value: subscription.name
									}),
									/* @__PURE__ */ _jsx(ProfileField, {
										label: "Subscription Type",
										value: subscription.type
									}),
									subscription.status === 1 && /* @__PURE__ */ _jsx("button", {
										type: "button",
										className: "member-profile-subscription__change-type admin-action-button",
										"aria-label": `Change subscription type for ${subscription.name}`,
										onClick: () => {
											setActionError("");
											setSubscriptionType(String(subscription.typeId));
											setSubscriptionTypeTarget({
												id: subscription.id,
												typeId: subscription.typeId,
												name: subscription.name
											});
										},
										children: "Change Type"
									})
								]
							}), /* @__PURE__ */ _jsxs("div", {
								className: "member-profile-subscription__metadata",
								children: [
									/* @__PURE__ */ _jsx(ProfileField, {
										label: "Subscription Number",
										value: subscription.number
									}),
									/* @__PURE__ */ _jsx(ProfileField, {
										label: "Start Date",
										value: formatDateTime(subscription.startDate)
									}),
									/* @__PURE__ */ _jsx(ProfileField, {
										label: "Expiry Date",
										value: subscription.expiryDate ? formatDateTime(subscription.expiryDate) : "—"
									}),
									/* @__PURE__ */ _jsxs("div", {
										className: "member-profile-subscription__status",
										children: [/* @__PURE__ */ _jsx("span", { children: "Status" }), /* @__PURE__ */ _jsx("strong", {
											className: `subscription-report__status${subscription.status === 1 ? " is-active" : " is-inactive"}`,
											children: subscriptionStatus(subscription.status)
										})]
									}),
									/* @__PURE__ */ _jsx(ProfileField, {
										label: "Company Name",
										value: subscription.companyName
									}),
									/* @__PURE__ */ _jsx(ProfileField, {
										label: "TIN Number",
										value: subscription.tinNumber
									}),
									/* @__PURE__ */ _jsx(ProfileField, {
										label: "Paid Amount (LKR)",
										value: formatAmount(subscription.paidAmount)
									}),
									/* @__PURE__ */ _jsx(ProfileField, {
										label: "Subscription For",
										value: subscription.subscriptionFor
									})
								]
							})]
						}, subscription.id))
					})]
				}),
				/* @__PURE__ */ _jsxs("section", {
					className: "member-profile-section",
					"aria-labelledby": "member-logins-title",
					children: [
						/* @__PURE__ */ _jsxs("header", {
							className: "member-profile-section__toolbar",
							children: [/* @__PURE__ */ _jsx("h2", {
								id: "member-logins-title",
								children: "Login Details"
							}), /* @__PURE__ */ _jsxs("div", {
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
												children: "Search member login details"
											}),
											/* @__PURE__ */ _jsx("input", {
												type: "search",
												value: searchText,
												placeholder: "Quick search...",
												maxLength: 120,
												onChange: (event) => {
													setSearchText(event.target.value);
													setLoginPage(1);
												}
											})
										]
									}),
									/* @__PURE__ */ _jsx("button", {
										type: "button",
										className: "subscription-report__icon-button",
										"aria-label": "Refresh login details",
										disabled: loading,
										onClick: () => setRefreshKey((current) => current + 1),
										children: /* @__PURE__ */ _jsx(RefreshCw, {
											size: 16,
											"aria-hidden": "true"
										})
									}),
									/* @__PURE__ */ _jsx(ExportDropdown, {
										disabled: loading || logins.length === 0,
										onExport: exportLogins
									})
								]
							})]
						}),
						logins.length === 0 ? /* @__PURE__ */ _jsx("p", {
							className: "subscription-report__state",
							children: searchTerm ? "No login details match your search." : "No login history is available."
						}) : /* @__PURE__ */ _jsx("div", {
							className: "member-profile-login-list",
							children: logins.map((login) => /* @__PURE__ */ _jsxs("article", {
								className: "member-profile-login",
								children: [
									/* @__PURE__ */ _jsx(ProfileField, {
										label: "Login Date Time",
										value: formatDateTime(login.loginDateTime)
									}),
									/* @__PURE__ */ _jsx(ProfileField, {
										label: "IP Address",
										value: login.ipAddress
									}),
									/* @__PURE__ */ _jsx(ProfileField, {
										label: "User Agent",
										value: login.userAgent || "Device details unavailable"
									})
								]
							}, login.id))
						}),
						/* @__PURE__ */ _jsx(Pagination, {
							count: loginCount,
							page: loginPage,
							size: pageSize,
							setPage: setLoginPage,
							setSize: setPageSize,
							disabled: loading
						})
					]
				})
			] }) : null,
			resetPasswordOpen && /* @__PURE__ */ _jsx(Modal, {
				title: `Reset password for ${profile?.fullName || "member"}`,
				onClose: () => {
					if (actionSubmitting) return;
					setResetPasswordOpen(false);
					setResetPassword("");
					setActionError("");
				},
				className: "employee-modal",
				footer: /* @__PURE__ */ _jsxs(_Fragment, { children: [/* @__PURE__ */ _jsx(Button, {
					disabled: actionSubmitting,
					onClick: () => {
						setResetPasswordOpen(false);
						setResetPassword("");
						setActionError("");
					},
					children: "Cancel"
				}), /* @__PURE__ */ _jsx(Button, {
					type: "submit",
					form: "member-password-reset-form",
					tone: "primary",
					disabled: actionSubmitting,
					children: actionSubmitting ? "Resetting…" : "Reset Password"
				})] }),
				children: /* @__PURE__ */ _jsxs("form", {
					id: "member-password-reset-form",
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
								value: resetPassword,
								onChange: (event) => setResetPassword(event.target.value)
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
			accountStatusTarget !== null && /* @__PURE__ */ _jsxs(Modal, {
				title: accountStatusTarget ? "Activate member account?" : "Block user?",
				onClose: () => {
					if (actionSubmitting) return;
					setAccountStatusTarget(null);
					setActionError("");
				},
				className: "employee-modal",
				footer: /* @__PURE__ */ _jsxs(_Fragment, { children: [/* @__PURE__ */ _jsx(Button, {
					disabled: actionSubmitting,
					onClick: () => {
						setAccountStatusTarget(null);
						setActionError("");
					},
					children: "Cancel"
				}), /* @__PURE__ */ _jsx(Button, {
					tone: accountStatusTarget ? "primary" : "danger",
					disabled: actionSubmitting,
					onClick: () => void submitAccountStatusChange(),
					children: actionSubmitting ? "Saving…" : accountStatusTarget ? "Activate User" : "Block User"
				})] }),
				children: [/* @__PURE__ */ _jsx("p", { children: accountStatusTarget ? `This will restore sign-in access for ${profile?.fullName || "this member"}.` : `This will suspend sign-in access for ${profile?.fullName || "this member"}. Subscription and login history will be retained.` }), actionError && /* @__PURE__ */ _jsx("p", {
					className: "request-error-message",
					role: "alert",
					children: actionError
				})]
			}),
			subscriptionTypeTarget && /* @__PURE__ */ _jsx(Modal, {
				title: `Change subscription type`,
				onClose: () => {
					if (actionSubmitting) return;
					setSubscriptionTypeTarget(null);
					setActionError("");
				},
				className: "employee-modal",
				footer: /* @__PURE__ */ _jsxs(_Fragment, { children: [/* @__PURE__ */ _jsx(Button, {
					disabled: actionSubmitting,
					onClick: () => {
						setSubscriptionTypeTarget(null);
						setActionError("");
					},
					children: "Cancel"
				}), /* @__PURE__ */ _jsx(Button, {
					type: "submit",
					form: "member-subscription-type-form",
					tone: "primary",
					disabled: actionSubmitting,
					children: actionSubmitting ? "Saving…" : "Save Type"
				})] }),
				children: /* @__PURE__ */ _jsxs("form", {
					id: "member-subscription-type-form",
					className: "employee-form",
					onSubmit: (event) => void submitSubscriptionTypeChange(event),
					children: [
						/* @__PURE__ */ _jsxs("p", { children: [
							"Choose the subscription type for ",
							subscriptionTypeTarget.name,
							"."
						] }),
						/* @__PURE__ */ _jsx(Field, {
							label: "Subscription type",
							required: true,
							children: /* @__PURE__ */ _jsxs("select", {
								required: true,
								value: subscriptionType,
								onChange: (event) => setSubscriptionType(event.target.value),
								children: [/* @__PURE__ */ _jsx("option", {
									value: "1",
									children: "CHA Agent (Declarant)"
								}), /* @__PURE__ */ _jsx("option", {
									value: "2",
									children: "Importer/Exporter (Consignee)"
								})]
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
function ProfileField({ icon, label, value }) {
	return /* @__PURE__ */ _jsxs("div", {
		className: `member-profile-field${icon ? " member-profile-field--with-icon" : ""}`,
		children: [icon && /* @__PURE__ */ _jsx("span", {
			className: "member-profile-field__icon",
			children: icon
		}), /* @__PURE__ */ _jsxs("div", {
			className: "member-profile-field__content",
			children: [/* @__PURE__ */ _jsx("span", { children: label }), /* @__PURE__ */ _jsx("strong", { children: value || "—" })]
		})]
	});
}
function SecurityField({ icon, label, value }) {
	return /* @__PURE__ */ _jsxs("div", {
		className: "member-profile-security-field",
		children: [/* @__PURE__ */ _jsx("span", {
			className: "member-profile-security-field__icon",
			children: icon
		}), /* @__PURE__ */ _jsxs("span", {
			className: "member-profile-security-field__content",
			children: [/* @__PURE__ */ _jsx("span", { children: label }), /* @__PURE__ */ _jsx("strong", { children: value || "—" })]
		})]
	});
}

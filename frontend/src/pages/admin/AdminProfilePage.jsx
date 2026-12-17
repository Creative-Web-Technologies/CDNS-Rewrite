import { useEffect, useRef, useState } from "react";
import { Building2, Camera, CreditCard, Eye, EyeOff, Mail, UserRound } from "lucide-react";
import { Button, Modal } from "../../components";
import { apiGetBlob, apiMutation, apiUpload } from "../../lib/api.js";
import "./AdminProfilePage.css";
import { jsx as _jsx, jsxs as _jsxs, Fragment as _Fragment } from "react/jsx-runtime";
const MAX_PROFILE_IMAGE_BYTES = 5 * 1024 * 1024;
const PROFILE_IMAGE_TYPES = new Set([
	"image/jpeg",
	"image/png",
	"image/webp",
	"image/gif"
]);
export function AdminPageHeader({ title, count, titleId, introActions, showIntro = false, greetingName, showPageHeading = true, children }) {
	const [now, setNow] = useState(() => new Date());
	useEffect(() => {
		if (!showIntro) return undefined;
		const intervalId = window.setInterval(() => setNow(new Date()), 6e4);
		return () => window.clearInterval(intervalId);
	}, [showIntro]);
	const formattedDate = now.toLocaleDateString("en-GB", {
		timeZone: "Asia/Colombo",
		weekday: "long",
		day: "numeric",
		month: "long",
		year: "numeric"
	}).toUpperCase();
	const hour = Number(new Intl.DateTimeFormat("en-GB", {
		timeZone: "Asia/Colombo",
		hour: "numeric",
		hourCycle: "h23"
	}).format(now));
	const greeting = hour < 12 ? "Good morning" : hour < 18 ? "Good afternoon" : "Good evening";
	return /* @__PURE__ */ _jsxs("header", {
		className: "admin-page-header",
		children: [(showIntro || introActions) && /* @__PURE__ */ _jsxs("div", {
			className: "admin-page-header__intro-row",
			children: [showIntro && /* @__PURE__ */ _jsxs("div", {
				className: "admin-page-header__intro",
				children: [
					/* @__PURE__ */ _jsx("p", {
						className: "admin-page-header__date",
						children: formattedDate
					}),
					/* @__PURE__ */ _jsxs("h2", {
						className: "admin-page-header__greeting",
						children: [
							greeting,
							", ",
							greetingName?.trim() || "Admin"
						]
					}),
					/* @__PURE__ */ _jsx("p", {
						className: "admin-page-header__subtitle",
						children: "Here's what's happening with your workspace today."
					})
				]
			}), introActions && /* @__PURE__ */ _jsx("div", {
				className: "admin-page-header__intro-actions",
				children: introActions
			})]
		}), showPageHeading ? /* @__PURE__ */ _jsxs("div", {
			className: "admin-page-header__content",
			children: [/* @__PURE__ */ _jsxs("div", {
				className: "admin-page-header__copy",
				children: [/* @__PURE__ */ _jsxs("div", {
					className: "admin-page-header__title-row",
					children: [/* @__PURE__ */ _jsx("h1", {
						id: titleId,
						children: title
					}), typeof count === "number" && /* @__PURE__ */ _jsxs("span", {
						className: "admin-page-header__count",
						children: [count, " total"]
					})]
				}), /* @__PURE__ */ _jsx("p", {
					className: "admin-page-header__action",
					children: "Check All the details"
				})]
			}), children && /* @__PURE__ */ _jsx("div", {
				className: "admin-page-header__controls",
				children
			})]
		}) : children && /* @__PURE__ */ _jsx("div", {
			className: "admin-page-header__controls",
			children
		})]
	});
}
export default function AdminProfilePage({ profile, profileError, canChangePassword, onProfileImageChange }) {
	const uploadInputRef = useRef(null);
	const temporaryImageRef = useRef(null);
	const imageRequestIdRef = useRef(0);
	const mountedRef = useRef(true);
	const [imagePreview, setImagePreview] = useState("");
	const [imageNotice, setImageNotice] = useState("");
	const [isUploadingImage, setIsUploadingImage] = useState(false);
	const [passwordDialogOpen, setPasswordDialogOpen] = useState(false);
	const [temporaryPassword, setTemporaryPassword] = useState("");
	const [confirmedPassword, setConfirmedPassword] = useState("");
	const [passwordVisible, setPasswordVisible] = useState(false);
	const [confirmationVisible, setConfirmationVisible] = useState(false);
	const [passwordError, setPasswordError] = useState("");
	const [passwordNotice, setPasswordNotice] = useState("");
	const [isSavingPassword, setIsSavingPassword] = useState(false);
	useEffect(() => {
		if (!profile?.profileImageUrl) return undefined;
		let active = true;
		const requestId = ++imageRequestIdRef.current;
		apiGetBlob(profile.profileImageUrl).then((blob) => {
			if (!active || imageRequestIdRef.current !== requestId) return;
			const previewUrl = URL.createObjectURL(blob);
			if (temporaryImageRef.current) {
				URL.revokeObjectURL(temporaryImageRef.current);
			}
			temporaryImageRef.current = previewUrl;
			setImagePreview(previewUrl);
		}).catch((cause) => {
			if (active && imageRequestIdRef.current === requestId) {
				setImageNotice(cause instanceof Error ? cause.message : "Could not load the profile image.");
			}
		});
		return () => {
			active = false;
		};
	}, [profile?.profileImageUrl]);
	useEffect(() => {
		mountedRef.current = true;
		return () => {
			mountedRef.current = false;
			imageRequestIdRef.current += 1;
			if (temporaryImageRef.current) {
				URL.revokeObjectURL(temporaryImageRef.current);
				temporaryImageRef.current = null;
			}
		};
	}, []);
	const name = profile?.name?.trim() || [profile?.firstName, profile?.lastName].filter(Boolean).join(" ").trim();
	async function handleImageSelection(file) {
		if (!file) return;
		if (!PROFILE_IMAGE_TYPES.has(file.type)) {
			setImageNotice("Choose a JPEG, PNG, WebP, or GIF image.");
			return;
		}
		if (file.size === 0 || file.size > MAX_PROFILE_IMAGE_BYTES) {
			setImageNotice("Choose an image that is no larger than 5 MB.");
			return;
		}
		const requestId = ++imageRequestIdRef.current;
		const previewUrl = URL.createObjectURL(file);
		setImagePreview(previewUrl);
		setImageNotice("");
		setIsUploadingImage(true);
		try {
			const formData = new FormData();
			formData.append("file", file);
			await apiUpload("/api/admin/portal/profile/image", formData);
			if (!mountedRef.current || imageRequestIdRef.current !== requestId) {
				URL.revokeObjectURL(previewUrl);
				return;
			}
			if (temporaryImageRef.current) {
				URL.revokeObjectURL(temporaryImageRef.current);
			}
			temporaryImageRef.current = previewUrl;
			onProfileImageChange?.();
			setImageNotice("Profile image updated.");
		} catch (cause) {
			URL.revokeObjectURL(previewUrl);
			if (mountedRef.current && imageRequestIdRef.current === requestId) {
				setImagePreview(temporaryImageRef.current ?? "");
				setImageNotice(cause instanceof Error ? cause.message : "Could not upload the profile image.");
			}
		} finally {
			if (mountedRef.current && imageRequestIdRef.current === requestId) {
				setIsUploadingImage(false);
			}
		}
	}
	function closePasswordDialog() {
		if (isSavingPassword) return;
		setPasswordDialogOpen(false);
		setTemporaryPassword("");
		setConfirmedPassword("");
		setPasswordVisible(false);
		setConfirmationVisible(false);
		setPasswordError("");
	}
	async function saveTemporaryPassword(event) {
		event.preventDefault();
		setPasswordError("");
		setPasswordNotice("");
		if (!profile) {
			setPasswordError("Profile details are unavailable.");
			return;
		}
		if (temporaryPassword.length < 12 || temporaryPassword.length > 100) {
			setPasswordError("Use a password between 12 and 100 characters.");
			return;
		}
		if (temporaryPassword !== confirmedPassword) {
			setPasswordError("The password entries do not match.");
			return;
		}
		setIsSavingPassword(true);
		try {
			await apiMutation(`/api/admin/portal/employees/${encodeURIComponent(String(profile.id))}/password`, "POST", { password: temporaryPassword });
			setPasswordDialogOpen(false);
			setTemporaryPassword("");
			setConfirmedPassword("");
			setPasswordVisible(false);
			setConfirmationVisible(false);
			setPasswordNotice("Temporary password updated.");
		} catch (cause) {
			setPasswordError(cause instanceof Error ? cause.message : "Could not update the temporary password.");
		} finally {
			setIsSavingPassword(false);
		}
	}
	return /* @__PURE__ */ _jsxs("section", {
		className: "admin-profile-page",
		"aria-labelledby": "admin-profile-title",
		children: [
			/* @__PURE__ */ _jsx(AdminPageHeader, {
				title: "MY profile",
				titleId: "admin-profile-title"
			}),
			profileError && /* @__PURE__ */ _jsxs("p", {
				className: "admin-profile-page__error",
				role: "status",
				children: ["Profile details could not be loaded: ", profileError]
			}),
			/* @__PURE__ */ _jsxs("div", {
				className: "admin-profile-page__grid",
				children: [/* @__PURE__ */ _jsxs("section", {
					className: "admin-profile-card admin-profile-identity",
					children: [/* @__PURE__ */ _jsx("div", { className: "admin-profile-identity__banner" }), /* @__PURE__ */ _jsxs("div", {
						className: "admin-profile-identity__body",
						children: [/* @__PURE__ */ _jsx("div", {
							className: "admin-profile-identity__avatar",
							"aria-hidden": "true",
							children: imagePreview && /* @__PURE__ */ _jsx("img", {
								src: imagePreview,
								alt: ""
							})
						}), /* @__PURE__ */ _jsx("h2", { children: name || "Profile details loading" })]
					})]
				}), /* @__PURE__ */ _jsxs("section", {
					className: "admin-profile-card admin-profile-details",
					children: [
						/* @__PURE__ */ _jsx("h2", { children: "Account Details" }),
						/* @__PURE__ */ _jsxs("div", {
							className: "admin-profile-details__grid",
							children: [
								/* @__PURE__ */ _jsx(ProfileDetail, {
									icon: /* @__PURE__ */ _jsx(UserRound, {
										size: 17,
										"aria-hidden": "true"
									}),
									label: "Full Name",
									value: name
								}),
								/* @__PURE__ */ _jsx(ProfileDetail, {
									icon: /* @__PURE__ */ _jsx(Mail, {
										size: 17,
										"aria-hidden": "true"
									}),
									label: "Email",
									value: profile?.email
								}),
								/* @__PURE__ */ _jsx(ProfileDetail, {
									icon: /* @__PURE__ */ _jsx(CreditCard, {
										size: 17,
										"aria-hidden": "true"
									}),
									label: "Employee Code",
									value: profile?.employeeCode
								}),
								/* @__PURE__ */ _jsx(ProfileDetail, {
									icon: /* @__PURE__ */ _jsx(Building2, {
										size: 17,
										"aria-hidden": "true"
									}),
									label: "Directorate",
									value: profile?.departmentName
								}),
								/* @__PURE__ */ _jsxs("div", {
									className: "admin-profile-details__upload",
									children: [
										/* @__PURE__ */ _jsx("span", {
											className: "admin-profile-details__icon",
											children: /* @__PURE__ */ _jsx(Camera, {
												size: 17,
												"aria-hidden": "true"
											})
										}),
										/* @__PURE__ */ _jsx("span", {
											className: "admin-profile-details__upload-label",
											children: "Change profile image"
										}),
										/* @__PURE__ */ _jsx("input", {
											ref: uploadInputRef,
											className: "admin-profile-details__file-input",
											type: "file",
											accept: "image/jpeg,image/png,image/webp,image/gif",
											"aria-label": "Choose a profile image",
											disabled: isUploadingImage,
											onChange: (event) => {
												const file = event.currentTarget.files?.[0];
												event.currentTarget.value = "";
												void handleImageSelection(file);
											}
										}),
										/* @__PURE__ */ _jsx("button", {
											type: "button",
											className: "admin-profile-details__upload-button admin-action-button",
											disabled: isUploadingImage,
											onClick: () => uploadInputRef.current?.click(),
											children: isUploadingImage ? "Uploading…" : "Upload"
										})
									]
								})
							]
						}),
						imageNotice && /* @__PURE__ */ _jsx("p", {
							className: "admin-profile-page__notice",
							role: "status",
							children: imageNotice
						})
					]
				})]
			}),
			/* @__PURE__ */ _jsxs("section", {
				className: "admin-profile-password",
				children: [
					/* @__PURE__ */ _jsx("strong", { children: "Change your password if necessary" }),
					/* @__PURE__ */ _jsx("button", {
						type: "button",
						className: "admin-profile-password__button admin-action-button",
						disabled: !canChangePassword,
						title: canChangePassword ? undefined : "Your account needs the Admin Portal Manage permission.",
						onClick: () => {
							setPasswordNotice("");
							setPasswordError("");
							setPasswordVisible(false);
							setConfirmationVisible(false);
							setPasswordDialogOpen(true);
						},
						children: "Change Password"
					}),
					passwordNotice && /* @__PURE__ */ _jsx("p", {
						role: "status",
						children: passwordNotice
					})
				]
			}),
			passwordDialogOpen && /* @__PURE__ */ _jsx(Modal, {
				title: "Set temporary password",
				className: "admin-profile-password-dialog",
				onClose: closePasswordDialog,
				footer: /* @__PURE__ */ _jsxs(_Fragment, { children: [/* @__PURE__ */ _jsx(Button, {
					disabled: isSavingPassword,
					onClick: closePasswordDialog,
					children: "Cancel"
				}), /* @__PURE__ */ _jsx(Button, {
					type: "submit",
					form: "admin-profile-password-form",
					tone: "primary",
					disabled: isSavingPassword,
					children: isSavingPassword ? "Saving…" : "Set temporary password"
				})] }),
				children: /* @__PURE__ */ _jsxs("form", {
					id: "admin-profile-password-form",
					className: "admin-profile-password-dialog__form",
					onSubmit: (event) => void saveTemporaryPassword(event),
					children: [
						/* @__PURE__ */ _jsx("p", { children: "Enter a temporary password for this account. It must contain between 12 and 100 characters. This sets the account password but does not force a change at the next sign-in." }),
						/* @__PURE__ */ _jsxs("div", {
							className: "admin-profile-password-dialog__field",
							children: [/* @__PURE__ */ _jsxs("label", {
								htmlFor: "admin-profile-temporary-password",
								children: ["Temporary password ", /* @__PURE__ */ _jsx("span", {
									"aria-hidden": "true",
									children: "*"
								})]
							}), /* @__PURE__ */ _jsxs("div", {
								className: "admin-profile-password-dialog__input-wrap",
								children: [/* @__PURE__ */ _jsx("input", {
									id: "admin-profile-temporary-password",
									type: passwordVisible ? "text" : "password",
									autoComplete: "new-password",
									minLength: 12,
									maxLength: 100,
									required: true,
									disabled: isSavingPassword,
									value: temporaryPassword,
									onChange: (event) => setTemporaryPassword(event.target.value)
								}), /* @__PURE__ */ _jsx("button", {
									type: "button",
									className: "admin-profile-password-dialog__visibility",
									"aria-label": passwordVisible ? "Hide temporary password" : "Show temporary password",
									"aria-controls": "admin-profile-temporary-password",
									"aria-pressed": passwordVisible,
									title: passwordVisible ? "Hide password" : "Show password",
									disabled: isSavingPassword,
									onClick: () => setPasswordVisible((visible) => !visible),
									children: passwordVisible ? /* @__PURE__ */ _jsx(EyeOff, {
										size: 18,
										"aria-hidden": "true"
									}) : /* @__PURE__ */ _jsx(Eye, {
										size: 18,
										"aria-hidden": "true"
									})
								})]
							})]
						}),
						/* @__PURE__ */ _jsxs("div", {
							className: "admin-profile-password-dialog__field",
							children: [/* @__PURE__ */ _jsxs("label", {
								htmlFor: "admin-profile-confirm-password",
								children: ["Confirm temporary password ", /* @__PURE__ */ _jsx("span", {
									"aria-hidden": "true",
									children: "*"
								})]
							}), /* @__PURE__ */ _jsxs("div", {
								className: "admin-profile-password-dialog__input-wrap",
								children: [/* @__PURE__ */ _jsx("input", {
									id: "admin-profile-confirm-password",
									type: confirmationVisible ? "text" : "password",
									autoComplete: "new-password",
									minLength: 12,
									maxLength: 100,
									required: true,
									disabled: isSavingPassword,
									value: confirmedPassword,
									onChange: (event) => setConfirmedPassword(event.target.value)
								}), /* @__PURE__ */ _jsx("button", {
									type: "button",
									className: "admin-profile-password-dialog__visibility",
									"aria-label": confirmationVisible ? "Hide confirmation password" : "Show confirmation password",
									"aria-controls": "admin-profile-confirm-password",
									"aria-pressed": confirmationVisible,
									title: confirmationVisible ? "Hide password" : "Show password",
									disabled: isSavingPassword,
									onClick: () => setConfirmationVisible((visible) => !visible),
									children: confirmationVisible ? /* @__PURE__ */ _jsx(EyeOff, {
										size: 18,
										"aria-hidden": "true"
									}) : /* @__PURE__ */ _jsx(Eye, {
										size: 18,
										"aria-hidden": "true"
									})
								})]
							})]
						}),
						passwordError && /* @__PURE__ */ _jsx("p", {
							className: "admin-profile-password-dialog__error",
							role: "alert",
							children: passwordError
						})
					]
				})
			})
		]
	});
}
function ProfileDetail({ icon, label, value }) {
	return /* @__PURE__ */ _jsxs("div", {
		className: "admin-profile-detail",
		children: [/* @__PURE__ */ _jsx("span", {
			className: "admin-profile-details__icon",
			children: icon
		}), /* @__PURE__ */ _jsxs("span", {
			className: "admin-profile-detail__copy",
			children: [/* @__PURE__ */ _jsx("span", { children: label }), /* @__PURE__ */ _jsx("strong", { children: value?.trim() || "—" })]
		})]
	});
}

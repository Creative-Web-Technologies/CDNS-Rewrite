import { useEffect, useRef, useState } from "react";
import {
	Building2,
	Camera,
	Check,
	CreditCard,
	Eye,
	EyeOff,
	Mail,
	Pencil,
	ShieldCheck,
	UserRound,
} from "lucide-react";
import { apiGetBlob, apiMutation, apiUpload } from "../../lib/api.js";
import "./AdminProfilePage.css";

const MAX_PROFILE_IMAGE_BYTES = 5 * 1024 * 1024;
const PROFILE_IMAGE_TYPES = new Set(["image/jpeg", "image/png", "image/webp", "image/gif"]);

function getProfileName(profile) {
	return profile?.name?.trim()
		|| [profile?.firstName, profile?.lastName].filter(Boolean).join(" ").trim();
}

function passwordIssues(password) {
	const issues = [];
	if (password.length < 8 || password.length > 128) issues.push("8–128 characters");
	if (!/[A-Z]/.test(password)) issues.push("an uppercase letter");
	if (!/[a-z]/.test(password)) issues.push("a lowercase letter");
	if (!/[0-9]/.test(password)) issues.push("a number");
	if (!/[^A-Za-z0-9]/.test(password)) issues.push("a special character");
	return issues;
}

export function AdminPageHeader({
	title,
	count,
	titleId,
	introActions,
	showIntro = false,
	greetingName,
	showPageHeading = true,
	subtitle = "Check All the details",
	children,
}) {
	const [now, setNow] = useState(() => new Date());
	useEffect(() => {
		if (!showIntro) return undefined;
		const intervalId = window.setInterval(() => setNow(new Date()), 60000);
		return () => window.clearInterval(intervalId);
	}, [showIntro]);

	const formattedDate = now.toLocaleDateString("en-GB", {
		timeZone: "Asia/Colombo",
		weekday: "long",
		day: "numeric",
		month: "long",
		year: "numeric",
	}).toUpperCase();
	const hour = Number(new Intl.DateTimeFormat("en-GB", {
		timeZone: "Asia/Colombo",
		hour: "numeric",
		hourCycle: "h23",
	}).format(now));
	const greeting = hour < 12 ? "Good morning" : hour < 18 ? "Good afternoon" : "Good evening";

	return (
		<header className="admin-page-header">
			{(showIntro || introActions) && (
				<div className="admin-page-header__intro-row">
					{showIntro && (
						<div className="admin-page-header__intro">
							<p className="admin-page-header__date">{formattedDate}</p>
							<h2 className="admin-page-header__greeting">
								{greeting}, {greetingName?.trim() || "Admin"}
							</h2>
							<p className="admin-page-header__subtitle">
								Here&apos;s what&apos;s happening with your workspace today.
							</p>
						</div>
					)}
					{introActions && (
						<div className="admin-page-header__intro-actions">
							{introActions}
						</div>
					)}
				</div>
			)}
			{showPageHeading ? (
				<div className="admin-page-header__content">
					<div className="admin-page-header__copy">
						<div className="admin-page-header__title-row">
							<h1 id={titleId}>{title}</h1>
							{typeof count === "number" && <span className="admin-page-header__count">{count} total</span>}
						</div>
						<p className="admin-page-header__action">{subtitle}</p>
					</div>
					{children && (
						<div className="admin-page-header__controls">
							{children}
						</div>
					)}
				</div>
			) : children ? (
				<div className="admin-page-header__controls">{children}</div>
			) : null}
		</header>
	);
}

export default function AdminProfilePage({
	profile,
	profileError,
	canEditProfile,
	onProfileChange,
	onProfileImageChange,
}) {
	const uploadInputRef = useRef(null);
	const temporaryImageRef = useRef(null);
	const imageRequestIdRef = useRef(0);
	const mountedRef = useRef(true);
	const [activeTab, setActiveTab] = useState("profile");
	const [imagePreview, setImagePreview] = useState("");
	const [imageNotice, setImageNotice] = useState("");
	const [isUploadingImage, setIsUploadingImage] = useState(false);
	const [isEditing, setIsEditing] = useState(false);
	const [firstName, setFirstName] = useState("");
	const [lastName, setLastName] = useState("");
	const [isSavingProfile, setIsSavingProfile] = useState(false);
	const [profileErrorMessage, setProfileErrorMessage] = useState("");
	const [profileNotice, setProfileNotice] = useState("");
	const [currentPassword, setCurrentPassword] = useState("");
	const [newPassword, setNewPassword] = useState("");
	const [confirmPassword, setConfirmPassword] = useState("");
	const [passwordVisibility, setPasswordVisibility] = useState([false, false, false]);
	const [isSavingPassword, setIsSavingPassword] = useState(false);
	const [passwordError, setPasswordError] = useState("");
	const [passwordNotice, setPasswordNotice] = useState("");

	useEffect(() => {
		if (!profile?.profileImageUrl) return undefined;
		let active = true;
		const requestId = ++imageRequestIdRef.current;
		apiGetBlob(profile.profileImageUrl).then((blob) => {
			if (!active || imageRequestIdRef.current !== requestId) return;
			const previewUrl = URL.createObjectURL(blob);
			if (temporaryImageRef.current) URL.revokeObjectURL(temporaryImageRef.current);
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
	}, [profile?.profileImageUrl, profile?.profileImageVersion]);

	useEffect(() => {
		mountedRef.current = true;
		return () => {
			mountedRef.current = false;
			imageRequestIdRef.current += 1;
			if (temporaryImageRef.current) URL.revokeObjectURL(temporaryImageRef.current);
		};
	}, []);

	const name = getProfileName(profile);
	const initials = name?.split(/\s+/).filter(Boolean).slice(0, 2).map((part) => part[0]).join("").toUpperCase() || "?";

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
			if (temporaryImageRef.current) URL.revokeObjectURL(temporaryImageRef.current);
			temporaryImageRef.current = previewUrl;
			onProfileImageChange?.();
			setImageNotice("Profile photo updated.");
		} catch (cause) {
			URL.revokeObjectURL(previewUrl);
			if (mountedRef.current && imageRequestIdRef.current === requestId) {
				setImagePreview(temporaryImageRef.current ?? "");
				setImageNotice(cause instanceof Error ? cause.message : "Could not upload the profile image.");
			}
		} finally {
			if (mountedRef.current && imageRequestIdRef.current === requestId) setIsUploadingImage(false);
		}
	}

	function cancelProfileEdit() {
		setFirstName(profile?.firstName ?? "");
		setLastName(profile?.lastName ?? "");
		setProfileErrorMessage("");
		setIsEditing(false);
	}

	async function saveProfile(event) {
		event.preventDefault();
		setProfileErrorMessage("");
		setProfileNotice("");
		if (!profile || !canEditProfile) {
			setProfileErrorMessage("You do not have permission to update your profile.");
			return;
		}
		if (!firstName.trim() || !lastName.trim()) {
			setProfileErrorMessage("First name and last name are required.");
			return;
		}

		setIsSavingProfile(true);
		try {
			await apiMutation(`/api/admin/portal/profile/${encodeURIComponent(String(profile.id))}`, "PUT", {
				firstName: firstName.trim(),
				lastName: lastName.trim(),
			});
			onProfileChange?.({
				...profile,
				firstName: firstName.trim(),
				lastName: lastName.trim(),
				name: `${firstName.trim()} ${lastName.trim()}`,
			});
			setIsEditing(false);
			setProfileNotice("Profile updated.");
		} catch (cause) {
			setProfileErrorMessage(cause instanceof Error ? cause.message : "Could not update your profile.");
		} finally {
			setIsSavingProfile(false);
		}
	}

	async function savePassword(event) {
		event.preventDefault();
		setPasswordError("");
		setPasswordNotice("");
		if (!currentPassword || !newPassword || !confirmPassword) {
			setPasswordError("Fill in all password fields.");
			return;
		}
		if (newPassword !== confirmPassword) {
			setPasswordError("Your new passwords do not match.");
			return;
		}
		if (passwordIssues(newPassword).length > 0) {
			setPasswordError("Use 8–128 characters with an uppercase letter, a lowercase letter, a number, and a special character.");
			return;
		}

		setIsSavingPassword(true);
		try {
			await apiMutation("/api/admin/portal/profile/change-password", "POST", {
				currentPassword,
				newPassword,
			});
			setCurrentPassword("");
			setNewPassword("");
			setConfirmPassword("");
			setPasswordVisibility([false, false, false]);
			setPasswordNotice("Your password has been updated.");
		} catch (cause) {
			const messages = {
				IncorrectCurrentPassword: "Your current password is incorrect.",
				SameAsCurrent: "Your new password must be different from your current password.",
				WeakPassword: "Your new password does not meet the password requirements.",
			};
			setPasswordError(cause?.code && messages[cause.code]
				? messages[cause.code]
				: cause instanceof Error ? cause.message : "Could not update your password.");
		} finally {
			setIsSavingPassword(false);
		}
	}

	return (
		<section className="admin-profile-page" aria-labelledby="admin-profile-title">
			<AdminPageHeader title="Settings" titleId="admin-profile-title" subtitle="Your account details." />
			{profileError && (
				<p className="admin-profile-page__error" role="status">
					Profile details could not be loaded: {profileError}
				</p>
			)}
			<div className="admin-profile-tabs" role="tablist" aria-label="Settings sections">
				<button
					type="button"
					role="tab"
					id="admin-profile-tab"
					aria-selected={activeTab === "profile"}
					aria-controls="admin-profile-panel"
					className={activeTab === "profile" ? "is-active" : ""}
					onClick={() => setActiveTab("profile")}
				>
					Profile
				</button>
				<button
					type="button"
					role="tab"
					id="admin-security-tab"
					aria-selected={activeTab === "security"}
					aria-controls="admin-security-panel"
					className={activeTab === "security" ? "is-active" : ""}
					onClick={() => setActiveTab("security")}
				>
					Security
				</button>
			</div>

			{activeTab === "profile" ? (
				<section
					className="admin-settings-card"
					role="tabpanel"
					id="admin-profile-panel"
					aria-labelledby="admin-profile-tab"
				>
					<div className="admin-settings-card__header">
						<div>
							<p className="admin-settings-card__eyebrow">Account</p>
							<h2>Profile</h2>
						</div>
						{isEditing ? (
							<div className="admin-settings-card__actions">
								<button
									type="submit"
									form="admin-profile-edit-form"
									className="admin-settings-button admin-settings-button--primary"
									disabled={isSavingProfile}
								>
									<Check size={17} aria-hidden="true" />
									{isSavingProfile ? "Saving…" : "Save"}
								</button>
								<button
									type="button"
									className="admin-settings-button"
									disabled={isSavingProfile}
									onClick={cancelProfileEdit}
								>
									Cancel
								</button>
							</div>
						) : (
							<button
								type="button"
								className="admin-settings-button"
								disabled={!canEditProfile}
								title={canEditProfile ? undefined : "Your account needs the Admin Portal Manage permission."}
								onClick={() => {
									setProfileErrorMessage("");
									setProfileNotice("");
									setFirstName(profile?.firstName ?? "");
									setLastName(profile?.lastName ?? "");
									setIsEditing(true);
								}}
							>
								<Pencil size={16} aria-hidden="true" />
								Edit
							</button>
						)}
					</div>

					<div className="admin-profile-identity">
						<div className="admin-profile-identity__avatar" aria-hidden="true">
							{imagePreview ? <img src={imagePreview} alt="" /> : <span>{initials}</span>}
						</div>
						<div className="admin-profile-identity__copy">
							<h3>{name || "Profile details loading"}</h3>
							<p>{profile?.employeeCode || "Admin account"}</p>
						</div>
						<div className="admin-profile-identity__photo-actions">
							<input
								ref={uploadInputRef}
								className="admin-profile-visually-hidden"
								type="file"
								accept="image/jpeg,image/png,image/webp,image/gif"
								aria-label="Choose a profile photo"
								disabled={isUploadingImage}
								onChange={(event) => {
									const file = event.currentTarget.files?.[0];
									event.currentTarget.value = "";
									void handleImageSelection(file);
								}}
							/>
							<button
								type="button"
								className="admin-settings-button"
								disabled={isUploadingImage}
								onClick={() => uploadInputRef.current?.click()}
							>
								<Camera size={16} aria-hidden="true" />
								{isUploadingImage ? "Uploading…" : imagePreview ? "Change photo" : "Upload photo"}
							</button>
							<p>JPG, PNG, WebP, or GIF · up to 5 MB</p>
						</div>
					</div>

					{imageNotice && <p className="admin-settings-message" role="status">{imageNotice}</p>}
					<form id="admin-profile-edit-form" onSubmit={(event) => void saveProfile(event)}>
						<div className="admin-profile-details">
							{isEditing ? (
								<>
									<label className="admin-profile-field">
										<span><UserRound size={16} aria-hidden="true" /> First name</span>
										<input
											autoComplete="given-name"
											maxLength={100}
											required
											disabled={isSavingProfile}
											value={firstName}
											onChange={(event) => setFirstName(event.target.value)}
										/>
									</label>
									<label className="admin-profile-field">
										<span><UserRound size={16} aria-hidden="true" /> Last name</span>
										<input
											autoComplete="family-name"
											maxLength={100}
											required
											disabled={isSavingProfile}
											value={lastName}
											onChange={(event) => setLastName(event.target.value)}
										/>
									</label>
								</>
							) : (
								<>
									<ProfileDetail icon={UserRound} label="First name" value={profile?.firstName} />
									<ProfileDetail icon={UserRound} label="Last name" value={profile?.lastName} />
								</>
							)}
							<ProfileDetail icon={Mail} label="Email" value={profile?.email} />
							<ProfileDetail icon={CreditCard} label="Employee code" value={profile?.employeeCode} />
							<ProfileDetail icon={Building2} label="Directorate" value={profile?.departmentName} />
						</div>
					</form>
					{profileErrorMessage && <p className="admin-settings-message admin-settings-message--error" role="alert">{profileErrorMessage}</p>}
					{profileNotice && <p className="admin-settings-message" role="status">{profileNotice}</p>}
				</section>
			) : (
				<section
					className="admin-settings-card admin-security-card"
					role="tabpanel"
					id="admin-security-panel"
					aria-labelledby="admin-security-tab"
				>
					<div className="admin-settings-card__header">
						<div>
							<p className="admin-settings-card__eyebrow">Security</p>
							<h2>Change password</h2>
						</div>
					</div>
					<form className="admin-security-form" onSubmit={(event) => void savePassword(event)}>
						{[
							{ id: "admin-current-password", label: "Current password", value: currentPassword, setValue: setCurrentPassword, autoComplete: "current-password" },
							{ id: "admin-new-password", label: "New password", value: newPassword, setValue: setNewPassword, autoComplete: "new-password" },
							{ id: "admin-confirm-password", label: "Confirm new password", value: confirmPassword, setValue: setConfirmPassword, autoComplete: "new-password" },
						].map((field, index) => (
							<label className="admin-security-field" htmlFor={field.id} key={field.id}>
								<span>{field.label}</span>
								<span className="admin-security-field__input-wrap">
									<input
										id={field.id}
										type={passwordVisibility[index] ? "text" : "password"}
										autoComplete={field.autoComplete}
										required
										maxLength={128}
										disabled={isSavingPassword}
										value={field.value}
										onChange={(event) => field.setValue(event.target.value)}
									/>
									<button
										type="button"
										className="admin-security-field__visibility"
										aria-label={passwordVisibility[index] ? `Hide ${field.label.toLowerCase()}` : `Show ${field.label.toLowerCase()}`}
										aria-controls={field.id}
										aria-pressed={passwordVisibility[index]}
										disabled={isSavingPassword}
										onClick={() => setPasswordVisibility((current) =>
											current.map((visible, currentIndex) => currentIndex === index ? !visible : visible))}
									>
										{passwordVisibility[index]
											? <EyeOff size={18} aria-hidden="true" />
											: <Eye size={18} aria-hidden="true" />}
									</button>
								</span>
							</label>
						))}
						{newPassword && passwordIssues(newPassword).length > 0 && (
							<p className="admin-security-form__hint">
								Must contain {passwordIssues(newPassword).join(", ")}.
							</p>
						)}
						{passwordError && <p className="admin-settings-message admin-settings-message--error" role="alert">{passwordError}</p>}
						{passwordNotice && <p className="admin-settings-message" role="status">{passwordNotice}</p>}
						<div className="admin-settings-card__actions">
							<button type="submit" className="admin-settings-button admin-settings-button--primary" disabled={isSavingPassword}>
								<ShieldCheck size={17} aria-hidden="true" />
								{isSavingPassword ? "Updating…" : "Update password"}
							</button>
						</div>
					</form>
				</section>
			)}
		</section>
	);
}

function ProfileDetail({ icon: Icon, label, value }) {
	return (
		<div className="admin-profile-detail">
			<span className="admin-profile-detail__label"><Icon size={16} aria-hidden="true" /> {label}</span>
			<strong>{value?.trim() || "—"}</strong>
		</div>
	);
}

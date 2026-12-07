import {
  useEffect,
  useRef,
  useState,
  type FormEvent,
  type ReactNode,
} from "react";
import {
  Building2,
  Camera,
  CreditCard,
  Eye,
  EyeOff,
  Mail,
  UserRound,
} from "lucide-react";
import { Button, Modal } from "../../components";
import { apiGetBlob, apiMutation, apiUpload } from "../../lib/api.js";
import "./AdminProfilePage.css";

const MAX_PROFILE_IMAGE_BYTES = 5 * 1024 * 1024;
const PROFILE_IMAGE_TYPES = new Set([
  "image/jpeg",
  "image/png",
  "image/webp",
  "image/gif",
]);

type AdminProfileData = {
  id: string | number;
  name?: string;
  firstName?: string;
  lastName?: string;
  email?: string;
  employeeCode?: string;
  departmentName?: string | null;
  profileImageUrl?: string | null;
  permissions?: string[];
};

type AdminProfilePageProps = {
  profile: AdminProfileData | null;
  profileError: string;
  canChangePassword: boolean;
  onProfileImageChange?: () => void;
};

export function AdminPageHeader({
  title,
  count,
  titleId,
  introActions,
  showIntro = false,
  greetingName,
  showPageHeading = true,
  children,
}: {
  title: string;
  count?: number;
  titleId?: string;
  introActions?: ReactNode;
  showIntro?: boolean;
  greetingName?: string;
  showPageHeading?: boolean;
  children?: ReactNode;
}) {
  const [now, setNow] = useState(() => new Date());

  useEffect(() => {
    if (!showIntro) return undefined;
    const intervalId = window.setInterval(() => setNow(new Date()), 60_000);
    return () => window.clearInterval(intervalId);
  }, [showIntro]);

  const formattedDate = now
    .toLocaleDateString("en-GB", {
      timeZone: "Asia/Colombo",
      weekday: "long",
      day: "numeric",
      month: "long",
      year: "numeric",
    })
    .toUpperCase();
  const hour = Number(
    new Intl.DateTimeFormat("en-GB", {
      timeZone: "Asia/Colombo",
      hour: "numeric",
      hourCycle: "h23",
    }).format(now),
  );
  const greeting =
    hour < 12 ? "Good morning" : hour < 18 ? "Good afternoon" : "Good evening";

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
              {typeof count === "number" && (
                <span className="admin-page-header__count">{count} total</span>
              )}
            </div>
            <p className="admin-page-header__action">Check All the details</p>
          </div>
          {children && (
            <div className="admin-page-header__controls">{children}</div>
          )}
        </div>
      ) : (
        children && (
          <div className="admin-page-header__controls">{children}</div>
        )
      )}
    </header>
  );
}

export default function AdminProfilePage({
  profile,
  profileError,
  canChangePassword,
  onProfileImageChange,
}: AdminProfilePageProps) {
  const uploadInputRef = useRef<HTMLInputElement>(null);
  const temporaryImageRef = useRef<string | null>(null);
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

    apiGetBlob(profile.profileImageUrl)
      .then((blob) => {
        if (!active || imageRequestIdRef.current !== requestId) return;
        const previewUrl = URL.createObjectURL(blob);
        if (temporaryImageRef.current) {
          URL.revokeObjectURL(temporaryImageRef.current);
        }
        temporaryImageRef.current = previewUrl;
        setImagePreview(previewUrl);
      })
      .catch((cause: unknown) => {
        if (active && imageRequestIdRef.current === requestId) {
          setImageNotice(
            cause instanceof Error
              ? cause.message
              : "Could not load the profile image.",
          );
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

  const name =
    profile?.name?.trim() ||
    [profile?.firstName, profile?.lastName].filter(Boolean).join(" ").trim();

  async function handleImageSelection(file?: File) {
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
    } catch (cause: unknown) {
      URL.revokeObjectURL(previewUrl);
      if (mountedRef.current && imageRequestIdRef.current === requestId) {
        setImagePreview(temporaryImageRef.current ?? "");
        setImageNotice(
          cause instanceof Error
            ? cause.message
            : "Could not upload the profile image.",
        );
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

  async function saveTemporaryPassword(event: FormEvent<HTMLFormElement>) {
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
      await apiMutation(
        `/api/admin/portal/employees/${encodeURIComponent(String(profile.id))}/password`,
        "POST",
        { password: temporaryPassword },
      );
      setPasswordDialogOpen(false);
      setTemporaryPassword("");
      setConfirmedPassword("");
      setPasswordVisible(false);
      setConfirmationVisible(false);
      setPasswordNotice("Temporary password updated.");
    } catch (cause: unknown) {
      setPasswordError(
        cause instanceof Error
          ? cause.message
          : "Could not update the temporary password.",
      );
    } finally {
      setIsSavingPassword(false);
    }
  }

  return (
    <section className="admin-profile-page" aria-labelledby="admin-profile-title">
      <AdminPageHeader title="MY profile" titleId="admin-profile-title" />

      {profileError && (
        <p className="admin-profile-page__error" role="status">
          Profile details could not be loaded: {profileError}
        </p>
      )}

      <div className="admin-profile-page__grid">
        <section className="admin-profile-card admin-profile-identity">
          <div className="admin-profile-identity__banner" />
          <div className="admin-profile-identity__body">
            <div className="admin-profile-identity__avatar" aria-hidden="true">
              {imagePreview && <img src={imagePreview} alt="" />}
            </div>
            <h2>{name || "Profile details loading"}</h2>
          </div>
        </section>

        <section className="admin-profile-card admin-profile-details">
          <h2>Account Details</h2>
          <div className="admin-profile-details__grid">
            <ProfileDetail
              icon={<UserRound size={17} aria-hidden="true" />}
              label="Full Name"
              value={name}
            />
            <ProfileDetail
              icon={<Mail size={17} aria-hidden="true" />}
              label="Email"
              value={profile?.email}
            />
            <ProfileDetail
              icon={<CreditCard size={17} aria-hidden="true" />}
              label="Employee Code"
              value={profile?.employeeCode}
            />
            <ProfileDetail
              icon={<Building2 size={17} aria-hidden="true" />}
              label="Directorate"
              value={profile?.departmentName}
            />
            <div className="admin-profile-details__upload">
              <span className="admin-profile-details__icon">
                <Camera size={17} aria-hidden="true" />
              </span>
              <span className="admin-profile-details__upload-label">
                Change profile image
              </span>
              <input
                ref={uploadInputRef}
                className="admin-profile-details__file-input"
                type="file"
                accept="image/jpeg,image/png,image/webp,image/gif"
                aria-label="Choose a profile image"
                disabled={isUploadingImage}
                onChange={(event) => {
                  const file = event.currentTarget.files?.[0];
                  event.currentTarget.value = "";
                  void handleImageSelection(file);
                }}
              />
              <button
                type="button"
                className="admin-profile-details__upload-button"
                disabled={isUploadingImage}
                onClick={() => uploadInputRef.current?.click()}
              >
                {isUploadingImage ? "Uploading…" : "Upload"}
              </button>
            </div>
          </div>
          {imageNotice && (
            <p className="admin-profile-page__notice" role="status">
              {imageNotice}
            </p>
          )}
        </section>
      </div>

      <section className="admin-profile-password">
        <strong>Change your password if necessary</strong>
        <button
          type="button"
          disabled={!canChangePassword}
          title={
            canChangePassword
              ? undefined
              : "Your account needs the Admin Portal Manage permission."
          }
          onClick={() => {
            setPasswordNotice("");
            setPasswordError("");
            setPasswordVisible(false);
            setConfirmationVisible(false);
            setPasswordDialogOpen(true);
          }}
        >
          Change Password
        </button>
        {passwordNotice && <p role="status">{passwordNotice}</p>}
      </section>

      {passwordDialogOpen && (
        <Modal
          title="Set temporary password"
          className="admin-profile-password-dialog"
          onClose={closePasswordDialog}
          footer={
            <>
              <Button disabled={isSavingPassword} onClick={closePasswordDialog}>
                Cancel
              </Button>
              <Button
                type="submit"
                form="admin-profile-password-form"
                tone="primary"
                disabled={isSavingPassword}
              >
                {isSavingPassword ? "Saving…" : "Set temporary password"}
              </Button>
            </>
          }
        >
          <form
            id="admin-profile-password-form"
            className="admin-profile-password-dialog__form"
            onSubmit={(event) => void saveTemporaryPassword(event)}
          >
            <p>
              Enter a temporary password for this account. It must contain
              between 12 and 100 characters. This sets the account password but
              does not force a change at the next sign-in.
            </p>
            <div className="admin-profile-password-dialog__field">
              <label htmlFor="admin-profile-temporary-password">
                Temporary password <span aria-hidden="true">*</span>
              </label>
              <div className="admin-profile-password-dialog__input-wrap">
                <input
                  id="admin-profile-temporary-password"
                  type={passwordVisible ? "text" : "password"}
                  autoComplete="new-password"
                  minLength={12}
                  maxLength={100}
                  required
                  disabled={isSavingPassword}
                  value={temporaryPassword}
                  onChange={(event) => setTemporaryPassword(event.target.value)}
                />
                <button
                  type="button"
                  className="admin-profile-password-dialog__visibility"
                  aria-label={
                    passwordVisible
                      ? "Hide temporary password"
                      : "Show temporary password"
                  }
                  aria-controls="admin-profile-temporary-password"
                  aria-pressed={passwordVisible}
                  title={passwordVisible ? "Hide password" : "Show password"}
                  disabled={isSavingPassword}
                  onClick={() => setPasswordVisible((visible) => !visible)}
                >
                  {passwordVisible ? (
                    <EyeOff size={18} aria-hidden="true" />
                  ) : (
                    <Eye size={18} aria-hidden="true" />
                  )}
                </button>
              </div>
            </div>
            <div className="admin-profile-password-dialog__field">
              <label htmlFor="admin-profile-confirm-password">
                Confirm temporary password <span aria-hidden="true">*</span>
              </label>
              <div className="admin-profile-password-dialog__input-wrap">
                <input
                  id="admin-profile-confirm-password"
                  type={confirmationVisible ? "text" : "password"}
                  autoComplete="new-password"
                  minLength={12}
                  maxLength={100}
                  required
                  disabled={isSavingPassword}
                  value={confirmedPassword}
                  onChange={(event) => setConfirmedPassword(event.target.value)}
                />
                <button
                  type="button"
                  className="admin-profile-password-dialog__visibility"
                  aria-label={
                    confirmationVisible
                      ? "Hide confirmation password"
                      : "Show confirmation password"
                  }
                  aria-controls="admin-profile-confirm-password"
                  aria-pressed={confirmationVisible}
                  title={confirmationVisible ? "Hide password" : "Show password"}
                  disabled={isSavingPassword}
                  onClick={() =>
                    setConfirmationVisible((visible) => !visible)
                  }
                >
                  {confirmationVisible ? (
                    <EyeOff size={18} aria-hidden="true" />
                  ) : (
                    <Eye size={18} aria-hidden="true" />
                  )}
                </button>
              </div>
            </div>
            {passwordError && (
              <p className="admin-profile-password-dialog__error" role="alert">
                {passwordError}
              </p>
            )}
          </form>
        </Modal>
      )}
    </section>
  );
}

function ProfileDetail({
  icon,
  label,
  value,
}: {
  icon: ReactNode;
  label: string;
  value?: string | null;
}) {
  return (
    <div className="admin-profile-detail">
      <span className="admin-profile-details__icon">{icon}</span>
      <span className="admin-profile-detail__copy">
        <span>{label}</span>
        <strong>{value?.trim() || "—"}</strong>
      </span>
    </div>
  );
}

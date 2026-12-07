import {
  useEffect,
  useState,
  type FormEvent,
  type ReactNode,
} from "react";
import {
  Building2,
  BriefcaseBusiness,
  Contact,
  Hash,
  Mail,
  Phone,
  RefreshCw,
  Search,
  Users,
} from "lucide-react";
import { Button, Field, Modal, Pagination } from "../../components";
import { apiGet, apiMutation } from "../../lib/api.js";
import { formatDateTime } from "../../model";
import {
  ExportDropdown,
  exportAdminRows,
  type AdminExportFormat,
} from "./SubscriptionPage";
import { AdminPageHeader } from "./AdminProfilePage";
import "./SubscriptionDetailsPage.css";

type MemberProfile = {
  id: number;
  fullName: string;
  email: string | null;
  notificationEmail: string | null;
  mobile: string | null;
  idNumber: string | null;
  designation: string | null;
  memberType: string;
  status: string;
  otpStatus: string;
};

type MemberSubscriptionRow = {
  id: number;
  name: string;
  typeId: number;
  type: string;
  subscriptionFor: string;
  number: string | null;
  startDate: string;
  expiryDate: string | null;
  status: number;
  paidAmount: number;
  companyName: string | null;
  tinNumber: string | null;
};

type LoginRow = {
  id: number;
  loginDateTime: string;
  ipAddress: string | null;
  userAgent: string | null;
};

type MemberProfileResponse = {
  profile: MemberProfile;
  company: { companyName: string; tinNumber: string } | null;
  subscriptions: MemberSubscriptionRow[];
  loginDetails: {
    rows: LoginRow[];
    totalCount: number;
    page: number;
    pageSize: number;
  };
};

function isMemberProfileResponse(value: unknown): value is MemberProfileResponse {
  if (!value || typeof value !== "object") return false;
  const response = value as Partial<MemberProfileResponse>;
  const profile = response.profile as Partial<MemberProfile> | undefined;
  const loginDetails = response.loginDetails as
    | Partial<MemberProfileResponse["loginDetails"]>
    | undefined;
  return (
    !!profile &&
    typeof profile.id === "number" &&
    typeof profile.fullName === "string" &&
    typeof profile.memberType === "string" &&
    typeof profile.status === "string" &&
    typeof profile.otpStatus === "string" &&
    (profile.email === null || typeof profile.email === "string") &&
    (profile.notificationEmail === null ||
      typeof profile.notificationEmail === "string") &&
    (profile.mobile === null || typeof profile.mobile === "string") &&
    (profile.idNumber === null || typeof profile.idNumber === "string") &&
    (profile.designation === null || typeof profile.designation === "string") &&
    Array.isArray(response.subscriptions) &&
    !!loginDetails &&
    Array.isArray(loginDetails.rows) &&
    Number.isInteger(loginDetails.totalCount) &&
    Number.isInteger(loginDetails.page) &&
    Number.isInteger(loginDetails.pageSize)
  );
}

function subscriptionStatus(status: number): string {
  const statuses: Record<number, string> = {
    0: "Payment Pending",
    1: "Active",
    2: "Inactive",
    3: "Suspended",
    4: "Expired",
    5: "Payment In Progress",
  };
  return statuses[status] ?? `Status ${status}`;
}

function formatAmount(amount: number): string {
  return `Rs ${new Intl.NumberFormat("en-LK", {
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  }).format(amount)}`;
}

export default function SubscriptionMemberProfilePage({
  memberId,
  subscriptionId,
}: {
  memberId: number;
  subscriptionId?: number;
}) {
  const [response, setResponse] = useState<MemberProfileResponse | null>(null);
  const [loginPage, setLoginPage] = useState(1);
  const [pageSize, setPageSize] = useState(
    () => (window.innerWidth >= 1000 ? 10 : 5),
  );
  const [subscriptionSearchText, setSubscriptionSearchText] = useState("");
  const [searchText, setSearchText] = useState("");
  const [searchTerm, setSearchTerm] = useState("");
  const [refreshKey, setRefreshKey] = useState(0);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [resetPasswordOpen, setResetPasswordOpen] = useState(false);
  const [resetPassword, setResetPassword] = useState("");
  const [accountStatusTarget, setAccountStatusTarget] = useState<boolean | null>(null);
  const [subscriptionTypeTarget, setSubscriptionTypeTarget] = useState<{
    id: number;
    typeId: number;
    name: string;
  } | null>(null);
  const [subscriptionType, setSubscriptionType] = useState("1");
  const [actionError, setActionError] = useState("");
  const [actionSubmitting, setActionSubmitting] = useState(false);
  const [toast, setToast] = useState("");

  useEffect(() => {
    const breakpoint = window.matchMedia("(min-width: 1000px)");
    const handleBreakpointChange = (event: MediaQueryListEvent) => {
      setPageSize(event.matches ? 10 : 5);
      setLoginPage(1);
    };
    breakpoint.addEventListener("change", handleBreakpointChange);
    return () =>
      breakpoint.removeEventListener("change", handleBreakpointChange);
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
      search: searchTerm,
    });

    setLoading(true);
    setError("");
    const profileEndpoint =
      subscriptionId === undefined
        ? `/api/admin/portal/members/${memberId}/profile`
        : `/api/admin/portal/subscription-details/${subscriptionId}/members/${memberId}/profile`;
    apiGet<unknown>(
      `${profileEndpoint}?${params.toString()}`,
    )
      .then((result) => {
        if (!isMemberProfileResponse(result)) {
          throw new Error("The server returned an invalid member profile.");
        }
        if (!active) return;
        const pageCount = Math.max(
          1,
          Math.ceil(result.loginDetails.totalCount / pageSize),
        );
        if (loginPage > pageCount) {
          setLoginPage(pageCount);
          return;
        }
        setResponse(result);
      })
      .catch((cause: unknown) => {
        if (active) {
          setResponse(null);
          setError(
            cause instanceof Error
              ? cause.message
              : "The member profile could not be loaded.",
          );
        }
      })
      .finally(() => {
        if (active) setLoading(false);
      });

    return () => {
      active = false;
    };
  }, [loginPage, memberId, pageSize, refreshKey, searchTerm, subscriptionId]);

  const profile = response?.profile;
  const company = response?.company;
  const hasMemberAccount = Boolean(
    profile && profile.status.toLowerCase() !== "no account",
  );
  const isMemberActive = profile?.status.toLowerCase() === "active";
  const subscriptions = response?.subscriptions ?? [];
  const subscriptionSearchTerm = subscriptionSearchText.trim().toLowerCase();
  const filteredSubscriptions = subscriptions.filter((subscription) =>
    [
      subscription.name,
      subscription.type,
      subscription.number,
      subscriptionStatus(subscription.status),
      subscription.companyName,
      subscription.tinNumber,
    ].some((value) => value?.toLowerCase().includes(subscriptionSearchTerm)),
  );
  const logins = response?.loginDetails.rows ?? [];
  const loginCount = response?.loginDetails.totalCount ?? 0;
  const initials =
    profile?.fullName
      .split(/\s+/)
      .filter(Boolean)
      .slice(0, 2)
      .map((part) => part[0])
      .join("")
      .toUpperCase() ?? "?";

  function getLoginExportRows() {
    return logins.map((row) => ({
        "Login Date/Time": formatDateTime(row.loginDateTime),
        "IP Address": row.ipAddress ?? "",
        "User Agent": row.userAgent ?? "",
      }));
  }

  function exportLogins(format: AdminExportFormat) {
    return exportAdminRows(
      format,
      "member-login-details",
      getLoginExportRows(),
    );
  }

  function getSubscriptionExportRows() {
    return filteredSubscriptions.map((subscription) => ({
        "Subscription Name": subscription.name,
        "Subscription Type": subscription.type,
        "Subscription For": subscription.subscriptionFor,
        "Subscription Number": subscription.number ?? "",
        "Start Date": formatDateTime(subscription.startDate),
        "Expiry Date": subscription.expiryDate
          ? formatDateTime(subscription.expiryDate)
          : "",
        Status: subscriptionStatus(subscription.status),
        "Company Name": subscription.companyName ?? "",
        "TIN Number": subscription.tinNumber ?? "",
        "Paid Amount (LKR)": formatAmount(subscription.paidAmount),
      }));
  }

  function exportSubscriptions(format: AdminExportFormat) {
    return exportAdminRows(
      format,
      "member-subscriptions",
      getSubscriptionExportRows(),
    );
  }

  async function submitPasswordReset(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!profile || actionSubmitting) return;
    setActionError("");
    setActionSubmitting(true);
    try {
      await apiMutation(
        `/api/admin/portal/members/${memberId}/password`,
        "POST",
        { password: resetPassword },
      );
      setResetPasswordOpen(false);
      setResetPassword("");
      setToast("Member password reset");
    } catch (cause) {
      setActionError(
        cause instanceof Error ? cause.message : "Password reset failed.",
      );
    } finally {
      setActionSubmitting(false);
    }
  }

  async function submitAccountStatusChange() {
    if (!profile || accountStatusTarget === null || actionSubmitting) return;
    setActionError("");
    setActionSubmitting(true);
    try {
      await apiMutation(
        `/api/admin/portal/members/${memberId}/status`,
        "PATCH",
        { active: accountStatusTarget },
      );
      setAccountStatusTarget(null);
      setRefreshKey((current) => current + 1);
      setToast(
        accountStatusTarget ? "Member account activated" : "Member account blocked",
      );
    } catch (cause) {
      setActionError(
        cause instanceof Error ? cause.message : "Account status update failed.",
      );
    } finally {
      setActionSubmitting(false);
    }
  }

  async function submitSubscriptionTypeChange(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!subscriptionTypeTarget || actionSubmitting) return;
    setActionError("");
    setActionSubmitting(true);
    try {
      await apiMutation(
        `/api/admin/portal/members/${memberId}/subscriptions/${subscriptionTypeTarget.id}/type`,
        "PATCH",
        { type: Number(subscriptionType) },
      );
      setSubscriptionTypeTarget(null);
      setRefreshKey((current) => current + 1);
      setToast("Subscription type updated");
    } catch (cause) {
      setActionError(
        cause instanceof Error
          ? cause.message
          : "Subscription type update failed.",
      );
    } finally {
      setActionSubmitting(false);
    }
  }

  return (
    <section className="subscription-member-profile" aria-labelledby="member-profile-title">
      <AdminPageHeader title="MY profile" titleId="member-profile-title" />

      {error && (
        <div className="subscription-report__state is-error" role="alert">
          <span>{error}</span>
          <button
            type="button"
            onClick={() => setRefreshKey((current) => current + 1)}
          >
            Try again
          </button>
        </div>
      )}
      {loading ? (
        <div className="subscription-report__state" role="status">
          Loading member profile…
        </div>
      ) : error ? null : profile ? (
        <>
          <section className="member-profile-hero">
            <div className="member-profile-hero__banner" />
            <div className="member-profile-hero__identity">
              <span className="member-profile-hero__avatar" aria-hidden="true">
                {initials}
              </span>
              <h2>{profile.fullName || "Unknown member"}</h2>
            </div>
          </section>

          <div className="member-profile-summary">
            <section className="member-profile-panel" aria-labelledby="member-account-title">
              <h2 id="member-account-title">Account Details</h2>
              <div className="member-profile-details-grid">
                <ProfileField
                  icon={<Phone size={17} strokeWidth={1.8} aria-hidden="true" />}
                  label="Mobile number"
                  value={profile.mobile}
                />
                <ProfileField
                  icon={<Contact size={17} strokeWidth={1.8} aria-hidden="true" />}
                  label="ID Number"
                  value={profile.idNumber}
                />
                <ProfileField
                  icon={<Mail size={17} strokeWidth={1.8} aria-hidden="true" />}
                  label="Email"
                  value={profile.email}
                />
                <ProfileField
                  icon={<BriefcaseBusiness size={17} strokeWidth={1.8} aria-hidden="true" />}
                  label="Designation"
                  value={profile.designation}
                />
                <ProfileField
                  icon={<Mail size={17} strokeWidth={1.8} aria-hidden="true" />}
                  label="Notification Email"
                  value={profile.notificationEmail}
                />
                <ProfileField
                  icon={<Users size={17} strokeWidth={1.8} aria-hidden="true" />}
                  label="Member Type"
                  value={profile.memberType}
                />
              </div>
            </section>
            <section
              className="member-profile-panel member-profile-panel--security"
              aria-labelledby="member-security-title"
            >
              <h2 id="member-security-title">Security Details</h2>
              <div className="member-profile-security-list">
                <SecurityField
                  icon={<Contact size={19} strokeWidth={1.8} aria-hidden="true" />}
                  label="Status"
                  value={profile.status}
                />
                <SecurityField
                  icon={<Phone size={19} strokeWidth={1.8} aria-hidden="true" />}
                  label="OTP"
                  value={profile.otpStatus}
                />
                <div className="member-profile-account-actions">
                  <button
                    type="button"
                    className="member-profile-account-action member-profile-account-action--reset"
                    disabled={!hasMemberAccount || actionSubmitting}
                    onClick={() => {
                      setActionError("");
                      setResetPassword("");
                      setResetPasswordOpen(true);
                    }}
                  >
                    Reset Password
                  </button>
                  <button
                    type="button"
                    className="member-profile-account-action member-profile-account-action--status"
                    disabled={!hasMemberAccount || actionSubmitting}
                    onClick={() => {
                      setActionError("");
                      setAccountStatusTarget(!isMemberActive);
                    }}
                  >
                    {isMemberActive ? "Block User" : "Activate User"}
                  </button>
                </div>
              </div>
            </section>
            <section className="member-profile-panel" aria-labelledby="member-company-title">
              <h2 id="member-company-title">Company Details</h2>
              <div className="member-profile-details-grid member-profile-details-grid--single">
                <ProfileField
                  icon={<Building2 size={17} strokeWidth={1.8} aria-hidden="true" />}
                  label="Company Name"
                  value={company?.companyName}
                />
                <ProfileField
                  icon={<Hash size={17} strokeWidth={1.8} aria-hidden="true" />}
                  label="TIN Number"
                  value={company?.tinNumber}
                />
              </div>
            </section>
          </div>

          <section className="member-profile-section" aria-labelledby="member-subscriptions-title">
            <header className="member-profile-section__toolbar">
              <h2 id="member-subscriptions-title">Subscriptions Details</h2>
              <div className="subscription-report__actions">
                <label className="subscription-report__search">
                  <Search size={16} aria-hidden="true" />
                  <span className="sr-only">Search member subscriptions</span>
                  <input
                    type="search"
                    value={subscriptionSearchText}
                    placeholder="Quick search..."
                    maxLength={120}
                    onChange={(event) => setSubscriptionSearchText(event.target.value)}
                  />
                </label>
                <button
                  type="button"
                  className="subscription-report__icon-button"
                  aria-label="Refresh member subscriptions"
                  disabled={loading}
                  onClick={() => setRefreshKey((current) => current + 1)}
                >
                  <RefreshCw size={16} aria-hidden="true" />
                </button>
                <ExportDropdown
                  disabled={loading || filteredSubscriptions.length === 0}
                  onExport={exportSubscriptions}
                />
              </div>
            </header>
            {filteredSubscriptions.length === 0 ? (
              <p className="subscription-report__state">
                {subscriptionSearchTerm
                  ? "No subscriptions match your search."
                  : "No subscription history is available for this member."}
              </p>
            ) : (
              <div className="member-profile-subscriptions">
                {filteredSubscriptions.map((subscription) => (
                  <article className="member-profile-subscription" key={subscription.id}>
                    <div className="member-profile-subscription__heading">
                      <ProfileField label="Subscription Name" value={subscription.name} />
                      <ProfileField label="Subscription Type" value={subscription.type} />
                      {subscription.status === 1 && (
                        <button
                          type="button"
                          className="member-profile-subscription__change-type"
                          aria-label={`Change subscription type for ${subscription.name}`}
                          onClick={() => {
                            setActionError("");
                            setSubscriptionType(String(subscription.typeId));
                            setSubscriptionTypeTarget({
                              id: subscription.id,
                              typeId: subscription.typeId,
                              name: subscription.name,
                            });
                          }}
                        >
                          Change Type
                        </button>
                      )}
                    </div>
                    <div className="member-profile-subscription__metadata">
                      <ProfileField label="Subscription Number" value={subscription.number} />
                      <ProfileField label="Start Date" value={formatDateTime(subscription.startDate)} />
                      <ProfileField label="Expiry Date" value={subscription.expiryDate ? formatDateTime(subscription.expiryDate) : "—"} />
                      <div className="member-profile-subscription__status">
                        <span>Status</span>
                        <strong
                          className={`subscription-report__status${subscription.status === 1 ? " is-active" : " is-inactive"}`}
                        >
                          {subscriptionStatus(subscription.status)}
                        </strong>
                      </div>
                      <ProfileField label="Company Name" value={subscription.companyName} />
                      <ProfileField label="TIN Number" value={subscription.tinNumber} />
                      <ProfileField label="Paid Amount (LKR)" value={formatAmount(subscription.paidAmount)} />
                      <ProfileField
                        label="Subscription For"
                        value={subscription.subscriptionFor}
                      />
                    </div>
                  </article>
                ))}
              </div>
            )}
          </section>

          <section className="member-profile-section" aria-labelledby="member-logins-title">
            <header className="member-profile-section__toolbar">
              <h2 id="member-logins-title">Login Details</h2>
              <div className="subscription-report__actions">
                <label className="subscription-report__search">
                  <Search size={16} aria-hidden="true" />
                  <span className="sr-only">Search member login details</span>
                  <input
                    type="search"
                    value={searchText}
                    placeholder="Quick search..."
                    maxLength={120}
                    onChange={(event) => {
                      setSearchText(event.target.value);
                      setLoginPage(1);
                    }}
                  />
                </label>
                <button
                  type="button"
                  className="subscription-report__icon-button"
                  aria-label="Refresh login details"
                  disabled={loading}
                  onClick={() => setRefreshKey((current) => current + 1)}
                >
                  <RefreshCw size={16} aria-hidden="true" />
                </button>
                <ExportDropdown
                  disabled={loading || logins.length === 0}
                  onExport={exportLogins}
                />
              </div>
            </header>
            {logins.length === 0 ? (
              <p className="subscription-report__state">
                {searchTerm
                  ? "No login details match your search."
                  : "No login history is available."}
              </p>
            ) : (
              <div className="member-profile-login-list">
                {logins.map((login) => (
                  <article className="member-profile-login" key={login.id}>
                    <ProfileField
                      label="Login Date Time"
                      value={formatDateTime(login.loginDateTime)}
                    />
                    <ProfileField label="IP Address" value={login.ipAddress} />
                    <ProfileField
                      label="User Agent"
                      value={login.userAgent || "Device details unavailable"}
                    />
                  </article>
                ))}
              </div>
            )}
            <Pagination
              count={loginCount}
              page={loginPage}
              size={pageSize}
              setPage={setLoginPage}
              setSize={setPageSize}
              disabled={loading}
            />
          </section>
        </>
      ) : null}
      {resetPasswordOpen && (
        <Modal
          title={`Reset password for ${profile?.fullName || "member"}`}
          onClose={() => {
            if (actionSubmitting) return;
            setResetPasswordOpen(false);
            setResetPassword("");
            setActionError("");
          }}
          className="employee-modal"
          footer={
            <>
              <Button
                disabled={actionSubmitting}
                onClick={() => {
                  setResetPasswordOpen(false);
                  setResetPassword("");
                  setActionError("");
                }}
              >
                Cancel
              </Button>
              <Button
                type="submit"
                form="member-password-reset-form"
                tone="primary"
                disabled={actionSubmitting}
              >
                {actionSubmitting ? "Resetting…" : "Reset Password"}
              </Button>
            </>
          }
        >
          <form
            id="member-password-reset-form"
            className="employee-form"
            onSubmit={(event) => void submitPasswordReset(event)}
          >
            <p>
              Enter a temporary password with at least 12 characters. Share it
              with the member using a secure channel.
            </p>
            <Field label="Temporary password" required>
              <input
                type="password"
                autoComplete="new-password"
                minLength={12}
                maxLength={100}
                required
                value={resetPassword}
                onChange={(event) => setResetPassword(event.target.value)}
              />
            </Field>
            {actionError && (
              <p className="request-error-message" role="alert">
                {actionError}
              </p>
            )}
          </form>
        </Modal>
      )}
      {accountStatusTarget !== null && (
        <Modal
          title={accountStatusTarget ? "Activate member account?" : "Block user?"}
          onClose={() => {
            if (actionSubmitting) return;
            setAccountStatusTarget(null);
            setActionError("");
          }}
          className="employee-modal"
          footer={
            <>
              <Button
                disabled={actionSubmitting}
                onClick={() => {
                  setAccountStatusTarget(null);
                  setActionError("");
                }}
              >
                Cancel
              </Button>
              <Button
                tone={accountStatusTarget ? "primary" : "danger"}
                disabled={actionSubmitting}
                onClick={() => void submitAccountStatusChange()}
              >
                {actionSubmitting
                  ? "Saving…"
                  : accountStatusTarget
                    ? "Activate User"
                    : "Block User"}
              </Button>
            </>
          }
        >
          <p>
            {accountStatusTarget
              ? `This will restore sign-in access for ${profile?.fullName || "this member"}.`
              : `This will suspend sign-in access for ${profile?.fullName || "this member"}. Subscription and login history will be retained.`}
          </p>
          {actionError && (
            <p className="request-error-message" role="alert">
              {actionError}
            </p>
          )}
        </Modal>
      )}
      {subscriptionTypeTarget && (
        <Modal
          title={`Change subscription type`}
          onClose={() => {
            if (actionSubmitting) return;
            setSubscriptionTypeTarget(null);
            setActionError("");
          }}
          className="employee-modal"
          footer={
            <>
              <Button
                disabled={actionSubmitting}
                onClick={() => {
                  setSubscriptionTypeTarget(null);
                  setActionError("");
                }}
              >
                Cancel
              </Button>
              <Button
                type="submit"
                form="member-subscription-type-form"
                tone="primary"
                disabled={actionSubmitting}
              >
                {actionSubmitting ? "Saving…" : "Save Type"}
              </Button>
            </>
          }
        >
          <form
            id="member-subscription-type-form"
            className="employee-form"
            onSubmit={(event) => void submitSubscriptionTypeChange(event)}
          >
            <p>
              Choose the subscription type for {subscriptionTypeTarget.name}.
            </p>
            <Field label="Subscription type" required>
              <select
                required
                value={subscriptionType}
                onChange={(event) => setSubscriptionType(event.target.value)}
              >
                <option value="1">CHA Agent (Declarant)</option>
                <option value="2">Importer/Exporter (Consignee)</option>
              </select>
            </Field>
            {actionError && (
              <p className="request-error-message" role="alert">
                {actionError}
              </p>
            )}
          </form>
        </Modal>
      )}
      {toast && (
        <div className="toast" role="status">
          {toast}
          <button type="button" aria-label="Dismiss notification" onClick={() => setToast("")}>
            ×
          </button>
        </div>
      )}
    </section>
  );
}

function ProfileField({
  icon,
  label,
  value,
}: {
  icon?: ReactNode;
  label: string;
  value: string | null | undefined;
}) {
  return (
    <div className={`member-profile-field${icon ? " member-profile-field--with-icon" : ""}`}>
      {icon && <span className="member-profile-field__icon">{icon}</span>}
      <div className="member-profile-field__content">
        <span>{label}</span>
        <strong>{value || "—"}</strong>
      </div>
    </div>
  );
}

function SecurityField({
  icon,
  label,
  value,
}: {
  icon: ReactNode;
  label: string;
  value: string | null | undefined;
}) {
  return (
    <div className="member-profile-security-field">
      <span className="member-profile-security-field__icon">{icon}</span>
      <span className="member-profile-security-field__content">
        <span>{label}</span>
        <strong>{value || "—"}</strong>
      </span>
    </div>
  );
}

import { useState, useEffect, useCallback, useRef } from 'react';
import {
  User, Mail, Phone, IdCard, Briefcase, AtSign, ShieldCheck,
  Camera, Trash2, AlertCircle, RefreshCw, Check,
} from 'lucide-react';
import { Button, Card, PageTransition, Pill } from '../../../components/ui';
import { useToast } from '../../../components/ui/Toast';
import { usePortalData } from '../../../components/portal/portalChrome';
import { apiGet, apiPost, apiPut, apiDelete, apiUpload } from '../../../lib/api';
import { formatCountdown, useCountdown, waitText } from '../../../lib/useCountdown';
import './profile.css';

const ACCEPTED = ['image/png', 'image/jpeg', 'image/webp'];
const MAX_BYTES = 2 * 1024 * 1024;

// Mirrors the backend PasswordPolicy (8–128, upper, lower, digit, special).
function passwordIssues(pw) {
  const issues = [];
  if (pw.length < 8 || pw.length > 128) issues.push('8–128 characters');
  if (!/[A-Z]/.test(pw)) issues.push('an uppercase letter');
  if (!/[a-z]/.test(pw)) issues.push('a lowercase letter');
  if (!/[0-9]/.test(pw)) issues.push('a number');
  if (!/[^A-Za-z0-9]/.test(pw)) issues.push('a special character');
  return issues;
}

function initialsOf(p) {
  const a = p?.firstName?.[0] ?? '';
  const b = p?.lastName?.[0] ?? '';
  return (a + b).toUpperCase() || (p?.userName?.[0]?.toUpperCase() ?? '?');
}

const CHANGE_PW_ERRORS = {
  IncorrectCurrentPassword: 'Your current password is incorrect.',
  SameAsCurrent: 'Your new password must differ from your current one.',
  WeakPassword: 'Your new password does not meet the requirements.',
  AccountLocked: 'Too many incorrect attempts. Try again in 20 minutes.',
};

export default function ProfilePage({ portal = 'member' }) {
  const { addToast } = useToast();
  const { photoVersion, bumpPhotoVersion } = usePortalData();
  const base = `/api/${portal}/profile`;

  const [profile, setProfile] = useState(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState(false);

  const load = useCallback(async () => {
    setLoading(true);
    setError(false);
    try {
      setProfile(await apiGet(base));
    } catch {
      setError(true);
    } finally {
      setLoading(false);
    }
  }, [base]);

  useEffect(() => { load(); }, [load]);

  if (loading) {
    return (
      <PageTransition>
        <div className="profile-grid">
          {[0, 1, 2].map((i) => <div key={i} className="profile-card-skeleton" />)}
        </div>
      </PageTransition>
    );
  }

  if (error || !profile) {
    return (
      <PageTransition>
        <Card>
          <div className="profile-state">
            <AlertCircle size={28} aria-hidden="true" />
            <p>Couldn’t load your profile.</p>
            <Button variant="secondary" size="sm" icon={RefreshCw} onClick={load}>Retry</Button>
          </div>
        </Card>
      </PageTransition>
    );
  }

  return (
    <PageTransition>
      <div className="profile-grid">
        <ProfileCard profile={profile} photoVersion={photoVersion} onChanged={load} bumpPhotoVersion={bumpPhotoVersion} addToast={addToast} base={base} />
        <SecurityCard addToast={addToast} base={base} />
        <SignInCodeCard profile={profile} setProfile={setProfile} addToast={addToast} base={base} />
        <AutoCompleteCard profile={profile} setProfile={setProfile} addToast={addToast} base={base} />
        <NotificationEmailCard profile={profile} setProfile={setProfile} addToast={addToast} base={base} />
      </div>
    </PageTransition>
  );
}

// ── Profile details + photo ──────────────────────────────────────────────────
function ProfileCard({ profile, photoVersion, onChanged, bumpPhotoVersion, addToast, base }) {
  const fileRef = useRef(null);
  const [busy, setBusy] = useState(false);
  // Remember which cache-buster version failed so a newer one is retried
  // (derived — avoids a setState-in-effect on photoVersion change).
  const [failedVersion, setFailedVersion] = useState(null);
  const imgOk = failedVersion !== photoVersion;

  async function onPick(e) {
    const file = e.target.files?.[0];
    e.target.value = ''; // allow re-selecting the same file
    if (!file) return;
    if (!ACCEPTED.includes(file.type)) {
      addToast({ type: 'error', message: 'Please choose a JPG, PNG or WebP image.' });
      return;
    }
    if (file.size > MAX_BYTES) {
      addToast({ type: 'error', message: 'That image is larger than 2 MB.' });
      return;
    }
    setBusy(true);
    try {
      const form = new FormData();
      form.append('file', file);
      await apiUpload(`${base}/photo`, form);
      bumpPhotoVersion();
      await onChanged();
      addToast({ type: 'success', message: 'Profile photo updated.' });
    } catch (err) {
      // 413 comes from the request-size limit before the controller runs; map it
      // to the same friendly "too large" message as the explicit size check.
      const msg = err.code === 'ImageTooLarge' || err.status === 413 ? 'That image is larger than 2 MB.'
        : err.code === 'InvalidImage' ? 'That file is not a supported image.'
        : 'Could not upload the photo. Please try again.';
      addToast({ type: 'error', message: msg });
    } finally {
      setBusy(false);
    }
  }

  async function onRemove() {
    setBusy(true);
    try {
      await apiDelete(`${base}/photo`);
      bumpPhotoVersion();
      await onChanged();
      addToast({ type: 'success', message: 'Profile photo removed.' });
    } catch {
      addToast({ type: 'error', message: 'Could not remove the photo. Please try again.' });
    } finally {
      setBusy(false);
    }
  }

  const rows = [
    { Icon: User, label: 'Full name', value: profile.fullName },
    { Icon: AtSign, label: 'Username', value: profile.userName },
    { Icon: Mail, label: 'Email', value: profile.email },
    { Icon: Phone, label: 'Mobile', value: profile.mobile },
    { Icon: IdCard, label: 'NIC', value: profile.nic },
    { Icon: Briefcase, label: 'Designation', value: profile.designation },
  ];

  return (
    <Card eyebrow="Account" title="Profile" className="profile-card">
      <div className="profile-photo">
        <div className="profile-photo__avatar">
          {imgOk && profile.hasProfileImage ? (
            <img
              src={`${base}/photo?v=${photoVersion}`}
              alt=""
              onError={() => setFailedVersion(photoVersion)}
            />
          ) : (
            <span className="profile-photo__initials">{initialsOf(profile)}</span>
          )}
        </div>
        <div className="profile-photo__actions">
          <input
            ref={fileRef}
            type="file"
            accept="image/png,image/jpeg,image/webp"
            className="profile-visually-hidden"
            onChange={onPick}
          />
          <Button variant="secondary" size="sm" icon={Camera} disabled={busy} onClick={() => fileRef.current?.click()}>
            {profile.hasProfileImage ? 'Change photo' : 'Upload photo'}
          </Button>
          {profile.hasProfileImage && (
            <Button variant="ghost" size="sm" icon={Trash2} disabled={busy} onClick={onRemove}>
              Remove
            </Button>
          )}
          <p className="profile-photo__hint">JPG, PNG or WebP · up to 2 MB</p>
        </div>
      </div>

      <dl className="profile-details">
        {rows.map(({ Icon, label, value }) => (
          <div key={label} className="profile-details__row">
            <dt><Icon size={16} aria-hidden="true" /> {label}</dt>
            <dd>{value || '—'}</dd>
          </div>
        ))}
      </dl>
    </Card>
  );
}

// ── Change password ──────────────────────────────────────────────────────────
function SecurityCard({ addToast, base }) {
  const [current, setCurrent] = useState('');
  const [next, setNext] = useState('');
  const [confirm, setConfirm] = useState('');
  const [busy, setBusy] = useState(false);

  const issues = passwordIssues(next);
  const mismatch = confirm.length > 0 && next !== confirm;
  const sameAsCurrent = current.length > 0 && next.length > 0 && current === next;
  const canSubmit = current && next && confirm && issues.length === 0 && !mismatch && !sameAsCurrent && !busy;

  async function submit(e) {
    e.preventDefault();
    if (!canSubmit) return;
    setBusy(true);
    try {
      await apiPost(`${base}/change-password`, { currentPassword: current, newPassword: next });
      setCurrent(''); setNext(''); setConfirm('');
      addToast({ type: 'success', message: 'Password changed. Other devices have been signed out.' });
    } catch (err) {
      addToast({ type: 'error', message: CHANGE_PW_ERRORS[err.code] ?? 'Could not change your password. Please try again.' });
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card eyebrow="Security" title="Change password" className="profile-card">
      <form className="profile-form" onSubmit={submit}>
        <label className="profile-field">
          <span>Current password</span>
          <input type="password" autoComplete="current-password" value={current} onChange={(e) => setCurrent(e.target.value)} />
        </label>
        <label className="profile-field">
          <span>New password</span>
          <input type="password" autoComplete="new-password" value={next} onChange={(e) => setNext(e.target.value)} />
        </label>
        <label className="profile-field">
          <span>Confirm new password</span>
          <input type="password" autoComplete="new-password" value={confirm} onChange={(e) => setConfirm(e.target.value)} />
          {mismatch && <span className="profile-field__error">Passwords don’t match.</span>}
          {sameAsCurrent && <span className="profile-field__error">New password must differ from the current one.</span>}
        </label>

        {next.length > 0 && issues.length > 0 && (
          <p className="profile-hint">Must contain {issues.join(', ')}.</p>
        )}

        <div className="profile-form__actions">
          <Button type="submit" size="sm" icon={ShieldCheck} disabled={!canSubmit}>Update password</Button>
        </div>
      </form>
    </Card>
  );
}

// ── Sign-in code (emailed after the password) ────────────────────────────────
function signInCodeError(err) {
  switch (err.code) {
    case 'IncorrectCurrentPassword': return 'Your current password is incorrect.';
    case 'AccountLocked': return 'Too many incorrect attempts. Try again in 20 minutes.';
    case 'EmailSendFailed': return 'We could not send the code. Please try again in a moment.';
    case 'TooManyRequests': return `We can’t send another code yet. Try again in ${waitText(err.retryAfterSeconds)}.`;
    case 'InvalidOtp': return 'That code is wrong. Check the latest email and try again.';
    case 'OtpExpired': return 'That code has expired. Request a new one.';
    default: return 'Something went wrong. Please try again.';
  }
}

function SignInCodeCard({ profile, setProfile, addToast, base }) {
  const on = profile.loginOtpEnabled;
  const [password, setPassword] = useState('');
  // Turning on takes two steps: null = password, { sentRecently } = the emailed code.
  const [sent, setSent] = useState(null);
  const [code, setCode] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [wait, startWait] = useCountdown();

  function finish(enabled, message) {
    setPassword(''); setCode(''); setSent(null); setError('');
    setProfile((p) => ({ ...p, loginOtpEnabled: enabled }));
    addToast({ type: 'success', message });
  }

  async function run(action) {
    setBusy(true);
    setError('');
    try {
      await action();
    } catch (err) {
      if (err.code === 'LoginOtpAlreadyOn') {
        finish(true, 'Sign-in codes are already on.');
        return;
      }
      if (err.code === 'TooManyRequests') startWait(err.retryAfterSeconds);
      setError(signInCodeError(err));
    } finally {
      setBusy(false);
    }
  }

  const sendCode = () => run(async () => {
    const res = await apiPost(`${base}/login-otp/send-code`, { currentPassword: password });
    setCode('');
    setSent({ sentRecently: res.sentRecently });
    startWait(res.resendAfterSeconds);
  });

  const turnOn = () => run(async () => {
    await apiPost(`${base}/login-otp/enable`, { otp: code });
    finish(true, 'Sign-in codes are on.');
  });

  const turnOff = () => run(async () => {
    await apiPost(`${base}/login-otp/disable`, { currentPassword: password });
    finish(false, 'Sign-in codes are off.');
  });

  function onSubmit(e) {
    e.preventDefault();
    if (busy) return;
    if (on) turnOff();
    else if (sent) turnOn();
    else sendCode();
  }

  const enteringCode = !on && sent;

  return (
    <Card eyebrow="Security" title="Sign-in code" className="profile-card">
      <p className="profile-effective">
        Sign-in codes are <strong>{on ? 'on' : 'off'}</strong>.{' '}
        {on
          ? <>After your password, we email a 6-digit code to <strong>{profile.loginOtpEmail}</strong>.</>
          : <>Turn them on to get a 6-digit code at <strong>{profile.loginOtpEmail}</strong> each time you sign in.</>}
      </p>

      <form className="profile-form" onSubmit={onSubmit} noValidate>
        {enteringCode ? (
          <label className="profile-field">
            <span>6-digit code</span>
            <input
              type="text"
              inputMode="numeric"
              autoComplete="one-time-code"
              maxLength={6}
              value={code}
              aria-invalid={error ? 'true' : undefined}
              onChange={(e) => { setCode(e.target.value.replace(/\D/g, '').slice(0, 6)); setError(''); }}
            />
            {error && <span className="profile-field__error" role="alert">{error}</span>}
          </label>
        ) : (
          <label className="profile-field">
            <span>Current password</span>
            <input
              type="password"
              autoComplete="current-password"
              value={password}
              aria-invalid={error ? 'true' : undefined}
              onChange={(e) => { setPassword(e.target.value); setError(''); }}
            />
            {error && <span className="profile-field__error" role="alert">{error}</span>}
          </label>
        )}

        <p className="profile-hint">
          {on && 'Enter your password to turn sign-in codes off.'}
          {!on && !sent && 'We will email you a code first, to check that the address works.'}
          {enteringCode && (sent.sentRecently
            ? 'We already sent you a code a short time ago. Enter that code.'
            : 'We sent you a code. Enter it to turn sign-in codes on.')}
        </p>

        <div className="profile-form__actions">
          {on && <Button type="submit" size="sm" disabled={busy || !password}>Turn off</Button>}
          {!on && !sent && <Button type="submit" size="sm" icon={Mail} disabled={busy || !password}>Send code</Button>}
          {enteringCode && (
            <>
              <Button type="submit" size="sm" icon={ShieldCheck} disabled={busy || code.length < 6}>Turn on</Button>
              <Button type="button" variant="secondary" size="sm" disabled={busy || wait > 0} onClick={sendCode}>
                {wait > 0 ? `Resend code in ${formatCountdown(wait)}` : 'Resend code'}
              </Button>
              <Button
                type="button" variant="ghost" size="sm" disabled={busy}
                onClick={() => { setSent(null); setCode(''); setPassword(''); setError(''); }}
              >
                Cancel
              </Button>
            </>
          )}
        </div>
      </form>
    </Card>
  );
}

// ── Automatic CusDec completion ──────────────────────────────────────────────
function AutoCompleteCard({ profile, setProfile, addToast, base }) {
  const on = profile.autoCompleteEnabled;
  const [busy, setBusy] = useState(false);

  async function toggle() {
    setBusy(true);
    try {
      const res = await apiPut(`${base}/auto-complete`, { enabled: !on });
      setProfile((p) => ({ ...p, autoCompleteEnabled: res.autoCompleteEnabled }));
      addToast({ type: 'success', message: `Auto-complete is ${res.autoCompleteEnabled ? 'on' : 'off'}.` });
    } catch {
      addToast({ type: 'error', message: 'Could not change this setting. Please try again.' });
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card eyebrow="CusDecs" title="Auto-complete CusDecs" className="profile-card"
      actions={<Pill tone={on ? 'green' : 'grey'}>{on ? 'On' : 'Off'}</Pill>}>
      <p className="profile-effective">
        When a CusDec you acknowledged reaches a final status, CDNS completes it for you. CusDecs that
        already have a final status, and any you reopen, are left for you to complete.
      </p>
      <div className="profile-form__actions">
        <Button type="button" size="sm" disabled={busy} onClick={toggle}>{on ? 'Turn off' : 'Turn on'}</Button>
      </div>
    </Card>
  );
}

// ── Notification email ───────────────────────────────────────────────────────
// Loose client-side shape check; the server (MailAddress) remains the source of
// truth and returns InvalidEmail, which maps to the same inline message.
const EMAIL_RE = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;
const INVALID_EMAIL_MSG = 'Please enter a valid email address.';

function NotificationEmailCard({ profile, setProfile, addToast, base }) {
  const [value, setValue] = useState(profile.notificationEmail ?? '');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');

  async function save(email) {
    setBusy(true);
    try {
      const res = await apiPut(`${base}/notification-email`, { email });
      setProfile((p) => ({ ...p, notificationEmail: res.notificationEmail, effectiveNotificationEmail: res.effectiveNotificationEmail }));
      setValue(res.notificationEmail ?? '');
      setError('');
      addToast({ type: 'success', message: 'Notification email updated.' });
    } catch (err) {
      if (err.code === 'InvalidEmail') {
        setError(INVALID_EMAIL_MSG);
      } else {
        addToast({ type: 'error', message: 'Could not update the notification email.' });
      }
    } finally {
      setBusy(false);
    }
  }

  function onSubmit(e) {
    e.preventDefault();
    const email = value.trim();
    if (email && !EMAIL_RE.test(email)) {
      setError(INVALID_EMAIL_MSG);
      return;
    }
    setError('');
    save(email);
  }

  return (
    <Card eyebrow="Notifications" title="Notification email" className="profile-card">
      <p className="profile-effective">
        Notifications are sent to <strong>{profile.effectiveNotificationEmail}</strong>
        {!profile.notificationEmail && <span className="profile-effective__note"> (your account email)</span>}.
      </p>

      <form className="profile-form" onSubmit={onSubmit} noValidate>
        <label className="profile-field">
          <span>Notification email</span>
          <input
            type="email"
            value={value}
            placeholder={profile.email ?? profile.userName}
            aria-invalid={error ? 'true' : undefined}
            onChange={(e) => { setValue(e.target.value); if (error) setError(''); }}
          />
          {error && <span className="profile-field__error">{error}</span>}
        </label>
        <p className="profile-hint">New addresses aren’t verified. Leave blank to use your account email.</p>
        <div className="profile-form__actions">
          <Button type="submit" size="sm" icon={Check} disabled={busy || value.trim() === (profile.notificationEmail ?? '')}>Save</Button>
          {profile.notificationEmail && (
            <Button type="button" variant="ghost" size="sm" disabled={busy} onClick={() => save('')}>Use account email</Button>
          )}
        </div>
      </form>
    </Card>
  );
}

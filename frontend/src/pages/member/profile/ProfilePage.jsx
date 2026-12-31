import { useState, useEffect, useCallback, useRef } from 'react';
import { useSearchParams } from 'react-router-dom';
import {
  Mail, Phone, IdCard, Briefcase, AtSign, ShieldCheck,
  Camera, Trash2, AlertCircle, RefreshCw, Check, Pencil,
} from 'lucide-react';
import { Button, Card, Modal, PageTransition, PasswordInput, Pill, PillTabs } from '../../../components/ui';
import { useToast } from '../../../components/ui/Toast';
import { usePortalData } from '../../../components/portal/portalChrome';
import { useAuth } from '../../../contexts/useAuth';
import { apiGet, apiPost, apiPut, apiDelete, apiUpload } from '../../../lib/api';
import { formatCountdown, useCountdown, waitText } from '../../../lib/useCountdown';
import { cleanDetails, DETAIL_FIELDS, DETAIL_MESSAGES, validateDetails } from '../../../utils/personalDetails';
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

const TABS = [
  { key: 'profile', label: 'Profile' },
  { key: 'security', label: 'Security' },
  { key: 'preferences', label: 'Preferences' },
];

// The open tab lives in the address (?tab=), so Refresh and Back keep it. Leaving the
// Profile tab with unsaved edits asks first, whether by a click or by Back and Forward.
function useSettingsTab() {
  const [searchParams, setSearchParams] = useSearchParams();
  const inLink = searchParams.get('tab');
  const linkTab = TABS.some((t) => t.key === inLink) ? inLink : 'profile';

  const [dirty, setDirty] = useState(false);
  const [clickedTab, setClickedTab] = useState(null); // clicked while there are unsaved edits

  // Edits that were saved or cancelled leave nothing to ask about.
  const onDirtyChange = useCallback((next) => {
    setDirty(next);
    if (!next) setClickedTab(null);
  }, []);

  function open(key) {
    setSearchParams((prev) => {
      const next = new URLSearchParams(prev);
      next.set('tab', key);
      return next;
    });
  }

  // Back and Forward change the address before the page can ask, so the Profile tab stays
  // on screen until the question is answered.
  const linkedAway = linkTab === 'profile' ? null : linkTab;
  const leavingTo = dirty ? (clickedTab ?? linkedAway) : null;

  return {
    tab: dirty ? 'profile' : linkTab,
    changeTab(key) {
      if (dirty && key !== 'profile') setClickedTab(key);
      else if (key !== linkTab) open(key);
    },
    asking: leavingTo !== null,
    keepEditing() {
      setClickedTab(null);
      if (linkedAway) open('profile');
    },
    discard() {
      onDirtyChange(false);
      if (leavingTo !== linkTab) open(leavingTo);
    },
    onDirtyChange,
  };
}

export default function ProfilePage({ portal = 'member' }) {
  const { addToast } = useToast();
  const { photoVersion, bumpPhotoVersion } = usePortalData();
  const base = `/api/${portal}/profile`;
  const { tab, changeTab, asking, keepEditing, discard, onDirtyChange } = useSettingsTab();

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

  function renderPanel(key) {
    if (loading) {
      return key === 'profile'
        ? <div className="profile-card-skeleton profile-card-skeleton--tall" />
        : <div className="profile-pair">{[0, 1].map((i) => <div key={i} className="profile-card-skeleton" />)}</div>;
    }

    if (error || !profile) {
      return (
        <Card>
          <div className="profile-state">
            <AlertCircle size={28} aria-hidden="true" />
            <p>Couldn’t load your profile.</p>
            <Button variant="secondary" size="sm" icon={RefreshCw} onClick={load}>Retry</Button>
          </div>
        </Card>
      );
    }

    const shared = { profile, setProfile, addToast, base };
    if (key === 'security') {
      return (
        <div className="profile-pair">
          <SecurityCard addToast={addToast} base={base} />
          <SignInCodeCard {...shared} />
        </div>
      );
    }
    if (key === 'preferences') {
      return (
        <div className="profile-pair">
          <AutoCompleteCard {...shared} />
          <NotificationEmailCard {...shared} />
        </div>
      );
    }
    // Closed with its tab, so that discarded edits are gone when the tab is opened again.
    return tab === 'profile' && (
      <ProfileCard {...shared} photoVersion={photoVersion} onChanged={load} bumpPhotoVersion={bumpPhotoVersion} onDirtyChange={onDirtyChange} />
    );
  }

  return (
    <PageTransition>
      <div className="profile-stack">
        <PillTabs idPrefix="settings" label="Settings" tabs={TABS} value={tab} onChange={changeTab} />

        {/* Security and Preferences stay mounted while hidden, so changing tab does not
            lose a sign-in code step or an address that is being typed. */}
        {TABS.map(({ key }) => (
          <div
            key={key}
            id={`settings-tabpanel-${key}`}
            role="tabpanel"
            aria-labelledby={`settings-tab-${key}`}
            aria-busy={loading}
            hidden={key !== tab}
          >
            {renderPanel(key)}
          </div>
        ))}
      </div>

      <Modal
        open={asking}
        onClose={keepEditing}
        title="Discard your changes?"
        size="sm"
        footer={(
          <div className="profile-dialog__actions">
            <Button variant="secondary" onClick={keepEditing}>Keep editing</Button>
            <Button variant="danger" onClick={discard}>Discard changes</Button>
          </div>
        )}
      >
        <p className="profile-dialog__body">
          You have edits to your profile that are not saved. If you leave this tab now, they will be lost.
        </p>
      </Modal>
    </PageTransition>
  );
}

// ── Profile details + photo ──────────────────────────────────────────────────
function ProfileCard({ profile, setProfile, photoVersion, onChanged, bumpPhotoVersion, onDirtyChange, addToast, base }) {
  const fileRef = useRef(null);
  const [busy, setBusy] = useState(false);
  // Remember which cache-buster version failed so a newer one is retried
  // (derived — avoids a setState-in-effect on photoVersion change).
  const [failedVersion, setFailedVersion] = useState(null);
  const imgOk = failedVersion !== photoVersion;

  const { updateUser } = useAuth();
  const [editing, setEditing] = useState(false);
  // Closing the form gives keyboard focus back to the Edit button that opened it.
  const editRef = useRef(null);
  const returnFocus = useRef(false);
  useEffect(() => {
    if (editing || !returnFocus.current) return;
    returnFocus.current = false;
    editRef.current?.focus();
  }, [editing]);

  function closeForm() {
    returnFocus.current = true;
    setEditing(false);
  }

  function onSaved(saved) {
    setProfile((p) => ({ ...p, ...saved }));
    updateUser({ firstName: saved.firstName, lastName: saved.lastName }); // sidebar and greeting
    closeForm();
    addToast({ type: 'success', message: 'Your details have been updated.' });
  }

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

  // A photo change reloads the page's data, which would throw away unsaved details.
  const photoLocked = busy || editing;

  // The full name is beside the photo. While editing, the form holds the editable rows
  // and the list keeps the read-only ones.
  const rows = [
    { Icon: AtSign, label: 'Username', value: profile.userName },
    { Icon: Mail, label: 'Email', value: profile.email },
    { Icon: Phone, label: 'Mobile', value: profile.mobile, editable: true },
    { Icon: IdCard, label: 'NIC', value: profile.nic },
    { Icon: Briefcase, label: 'Designation', value: profile.designation, editable: true },
  ].filter((row) => !editing || !row.editable);

  return (
    <Card eyebrow="Account" title="Profile" className="profile-card"
      actions={!editing && (
        <Button ref={editRef} variant="secondary" size="sm" icon={Pencil} disabled={busy} onClick={() => setEditing(true)}>
          Edit
        </Button>
      )}>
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
        <div className="profile-photo__main">
          <p className="profile-photo__name">{profile.fullName || '—'}</p>
          <div className="profile-photo__actions">
            <input
              ref={fileRef}
              type="file"
              accept="image/png,image/jpeg,image/webp"
              className="profile-visually-hidden"
              aria-label="Profile photo"
              tabIndex={-1}
              onChange={onPick}
            />
            <Button variant="secondary" size="sm" icon={Camera} disabled={photoLocked} onClick={() => fileRef.current?.click()}>
              {profile.hasProfileImage ? 'Change photo' : 'Upload photo'}
            </Button>
            {profile.hasProfileImage && (
              <Button variant="ghost" size="sm" icon={Trash2} disabled={photoLocked} onClick={onRemove}>
                Remove
              </Button>
            )}
          </div>
          <p className="profile-photo__hint">JPG, PNG or WebP · up to 2 MB</p>
        </div>
      </div>

      {editing && <DetailsForm profile={profile} base={base} onSaved={onSaved} onCancel={closeForm} onDirtyChange={onDirtyChange} />}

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

// ── Edit own details (inside the Profile card) ───────────────────────────────
const DETAIL_INPUTS = {
  firstName: { label: 'First name', autoComplete: 'given-name' },
  lastName: { label: 'Last name', autoComplete: 'family-name' },
  mobile: { label: 'Mobile', type: 'tel', autoComplete: 'tel' },
  designation: { label: 'Designation', autoComplete: 'organization-title' },
};

function DetailsForm({ profile, base, onSaved, onCancel, onDirtyChange }) {
  const formRef = useRef(null);
  const [values, setValues] = useState(() =>
    Object.fromEntries(DETAIL_FIELDS.map((f) => [f, profile[f] ?? ''])));
  const [errors, setErrors] = useState({}); // { field: message }
  const [saveError, setSaveError] = useState('');
  const [busy, setBusy] = useState(false);

  // Tells the page whether there is anything to lose; a closed form has nothing.
  const dirty = DETAIL_FIELDS.some((f) => values[f] !== (profile[f] ?? ''));
  useEffect(() => { onDirtyChange(dirty); }, [dirty, onDirtyChange]);
  useEffect(() => () => onDirtyChange(false), [onDirtyChange]);

  const focusField = (name) => formRef.current?.elements[name]?.focus();
  useEffect(() => { focusField(DETAIL_FIELDS[0]); }, []);

  function showErrors(next) {
    setErrors(next);
    focusField(DETAIL_FIELDS.find((f) => next[f]));
  }

  function onChange(e) {
    const { name, value } = e.target;
    setValues((v) => ({ ...v, [name]: value }));
    setErrors((prev) => ({ ...prev, [name]: undefined }));
    setSaveError('');
  }

  async function onSubmit(e) {
    e.preventDefault();
    if (busy) return;

    const details = cleanDetails(values);
    const invalid = validateDetails(details);
    setSaveError('');
    if (Object.keys(invalid).length > 0) {
      showErrors(invalid);
      return;
    }

    setErrors({});
    setBusy(true);
    try {
      onSaved(await apiPut(`${base}/details`, details));
    } catch (err) {
      // What was typed stays in the form.
      if (DETAIL_MESSAGES[err.field]) showErrors({ [err.field]: DETAIL_MESSAGES[err.field] });
      else setSaveError('Could not save your details. Please try again.');
      setBusy(false);
    }
  }

  return (
    <form ref={formRef} className="profile-form profile-form--details" onSubmit={onSubmit} noValidate aria-label="Edit your details">
      <div className="profile-form__grid">
        {DETAIL_FIELDS.map((name) => {
          const { label, type = 'text', autoComplete } = DETAIL_INPUTS[name];
          const id = `profile-${name}`;
          return (
            <div key={name} className="profile-field">
              <label htmlFor={id}>{label}</label>
              <input
                id={id}
                name={name}
                type={type}
                autoComplete={autoComplete}
                required
                readOnly={busy}
                value={values[name]}
                aria-invalid={errors[name] ? 'true' : undefined}
                aria-describedby={errors[name] ? `${id}-error` : undefined}
                onChange={onChange}
              />
              {errors[name] && <span id={`${id}-error`} className="profile-field__error" role="alert">{errors[name]}</span>}
            </div>
          );
        })}
      </div>

      {saveError && <p className="profile-form__error" role="alert">{saveError}</p>}

      <div className="profile-form__actions">
        <Button type="submit" size="sm" icon={Check} disabled={busy}>{busy ? 'Saving…' : 'Save'}</Button>
        <Button variant="ghost" size="sm" disabled={busy} onClick={onCancel}>Cancel</Button>
      </div>
    </form>
  );
}

// ── Change password ──────────────────────────────────────────────────────────
const ALL_HIDDEN = { current: false, next: false, confirm: false };

function SecurityCard({ addToast, base }) {
  const [current, setCurrent] = useState('');
  const [next, setNext] = useState('');
  const [confirm, setConfirm] = useState('');
  const [shown, setShown] = useState(ALL_HIDDEN);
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
      setShown(ALL_HIDDEN);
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
        <div className="profile-field">
          <label htmlFor="password-current">Current password</label>
          <PasswordInput
            id="password-current"
            autoComplete="current-password"
            value={current}
            onChange={(e) => setCurrent(e.target.value)}
            shown={shown.current}
            onShownChange={(on) => setShown((s) => ({ ...s, current: on }))}
          />
        </div>
        <div className="profile-field">
          <label htmlFor="password-new">New password</label>
          <PasswordInput
            id="password-new"
            autoComplete="new-password"
            value={next}
            onChange={(e) => setNext(e.target.value)}
            shown={shown.next}
            onShownChange={(on) => setShown((s) => ({ ...s, next: on }))}
          />
        </div>
        <div className="profile-field">
          <label htmlFor="password-confirm">Confirm new password</label>
          <PasswordInput
            id="password-confirm"
            autoComplete="new-password"
            value={confirm}
            onChange={(e) => setConfirm(e.target.value)}
            shown={shown.confirm}
            onShownChange={(on) => setShown((s) => ({ ...s, confirm: on }))}
            aria-describedby={[mismatch && 'password-mismatch', sameAsCurrent && 'password-same'].filter(Boolean).join(' ') || undefined}
          />
          {mismatch && <span id="password-mismatch" className="profile-field__error">Passwords don’t match.</span>}
          {sameAsCurrent && <span id="password-same" className="profile-field__error">New password must differ from the current one.</span>}
        </div>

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
  const [passwordShown, setPasswordShown] = useState(false);
  // Turning on takes two steps: null = password, { sentRecently } = the emailed code.
  const [sent, setSent] = useState(null);
  const [code, setCode] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [wait, startWait] = useCountdown();

  function finish(enabled, message) {
    setPassword(''); setPasswordShown(false); setCode(''); setSent(null); setError('');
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
    setPasswordShown(false);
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
          <div className="profile-field">
            <label htmlFor="login-otp-password">Current password</label>
            <PasswordInput
              id="login-otp-password"
              autoComplete="current-password"
              value={password}
              aria-invalid={error ? 'true' : undefined}
              aria-describedby={error ? 'login-otp-password-error' : undefined}
              onChange={(e) => { setPassword(e.target.value); setError(''); }}
              shown={passwordShown}
              onShownChange={setPasswordShown}
            />
            {error && <span id="login-otp-password-error" className="profile-field__error" role="alert">{error}</span>}
          </div>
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

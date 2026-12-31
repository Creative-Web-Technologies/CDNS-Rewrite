import { useState, useEffect, useRef } from 'react';
import { Link, useLocation, useNavigate } from 'react-router-dom';
import { motion } from 'motion/react';
import { AlertCircle, ArrowRight, Eye, EyeOff, Info, Lock, ArrowLeft, WifiOff } from 'lucide-react';
import AuthShell, { AuthLogoRow } from '../AuthShell';
import { apiPost } from '../../../lib/api';
import { formatCountdown, useCountdown, waitText } from '../../../lib/useCountdown';
import { useAuth } from '../../../contexts/useAuth';
import { checkPassword } from '../../../utils/passwordPolicy';
import TurnstileWidget from '../TurnstileWidget';
import shipSvg from '../../../assets/svg/ship.svg';
import './LoginPage.css';

function rateLimitedMessage(err) {
  return err.retryAfterSeconds
    ? `Too many attempts. Try again in ${waitText(err.retryAfterSeconds)}.`
    : 'Too many attempts. Please wait and try again.';
}

function Rise({ delay = 0, children }) {
  return (
    <motion.div
      initial={{ opacity: 0, y: 14 }}
      animate={{ opacity: 1, y: 0 }}
      transition={{ duration: 0.55, ease: [0.2, 0.7, 0.2, 1], delay }}
    >
      {children}
    </motion.div>
  );
}

function Banner({ variant, icon, title, body }) {
  const [shakeKey, setShakeKey] = useState(0);
  useEffect(() => { setShakeKey(k => k + 1); }, [title, body]);
  return (
    <div
      key={shakeKey}
      className={`auth-banner auth-banner--${variant} cd-shake`}
      role="alert"
    >
      <span className="auth-banner-icon">{icon}</span>
      <span>
        <strong className="auth-banner-title">{title}</strong>
        {' '}{body}
      </span>
    </div>
  );
}

function LoadingOverlay() {
  return (
    <div className="login-overlay login-overlay--fixed" role="status" aria-live="polite">
      <img
        src={shipSvg}
        alt=""
        aria-hidden="true"
        className="cd-bob-load"
        style={{ width: 64, height: 25, objectFit: 'fill' }}
      />
      <p className="login-overlay-stage">Signing you in…</p>
    </div>
  );
}

export default function LoginPage() {
  const navigate = useNavigate();
  const { refreshUser } = useAuth();
  // Set by MasterActivationPage when there is no activation ticket, or it has expired.
  const location = useLocation();
  const [notice] = useState(() => location.state?.notice ?? '');
  const [noticeTitle] = useState(() => location.state?.noticeTitle ?? '');
  useEffect(() => {
    // Show the notice once; a refresh should not bring it back.
    if (location.state?.notice) navigate(location.pathname, { replace: true, state: null });
  }, [location, navigate]);

  const [view, setView] = useState('login');
  const [showLoader, setShowLoader] = useState(false);

  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [showPassword, setShowPassword] = useState(false);
  const [loginLoading, setLoginLoading] = useState(false);
  // 'invalid' | 'locked' | 'ereg-unavailable' | 'network' | 'captcha' | 'empty-username' | 'empty-password'
  // | 'code-not-sent' | 'code-wait' | 'code-timeout' | 'rate-limited' | null
  const [loginError, setLoginError] = useState(null);
  // Turnstile tokens are single-use: cleared after every attempt and whenever the form is hidden.
  const [turnstileToken, setTurnstileToken] = useState('');
  const [turnstileError, setTurnstileError] = useState('');
  const turnstileRef = useRef(null);
  // Server CaptchaFailed message for the forgot/reset forms (login uses loginError === 'captcha').
  const [captchaMessage, setCaptchaMessage] = useState('');

  const [forgotUsername, setForgotUsername] = useState('');
  const [forgotLoading, setForgotLoading] = useState(false);
  const [forgotError, setForgotError] = useState(null);

  const [resetOtp, setResetOtp] = useState('');
  const [resetPassword, setResetPassword] = useState('');
  const [showResetPassword, setShowResetPassword] = useState(false);
  const [resetLoading, setResetLoading] = useState(false);
  const [resetOtpError, setResetOtpError] = useState(null);
  const [resetPwError, setResetPwError] = useState(null);

  // Emailed sign-in code. The ticket stays in memory only: never in the address or browser storage.
  const [codeStep, setCodeStep] = useState(null); // { ticket, maskedEmail, sentRecently } | null
  const [signInCode, setSignInCode] = useState('');
  const [codeError, setCodeError] = useState('');
  const [codeBusy, setCodeBusy] = useState(false);
  const [codeWait, startCodeWait] = useCountdown();
  const [retryAfter, setRetryAfter] = useState(0); // seconds, for the 'code-wait' and 'rate-limited' banners

  // Every view has its own widget instance, which unmounts with the view. Drop the
  // token on every switch so a token from one form is never sent by another.
  function switchView(next) {
    setTurnstileToken('');
    setTurnstileError('');
    setCaptchaMessage('');
    setView(next);
  }

  function goToForgot() {
    setForgotUsername(username);
    setForgotError(null);
    switchView('forgot');
  }

  function goToLogin() {
    setLoginError(null);
    setResetOtp('');
    setResetPassword('');
    setResetOtpError(null);
    setResetPwError(null);
    setCodeStep(null);
    setSignInCode('');
    setCodeError('');
    switchView('login');
  }

  // The session cookie is set: load the user and open their portal. The only place that shows
  // the full-screen loader; on success it stays up until this page is replaced.
  async function openPortal() {
    setShowLoader(true);
    const u = await refreshUser();
    if (!u) {
      setShowLoader(false);
      return false;
    }
    navigate(`/${u.portal.toLowerCase()}/dashboard`);
    return true;
  }

  // The token has been spent, whatever the outcome: request a fresh one.
  function spendTurnstileToken() {
    setTurnstileToken('');
    turnstileRef.current?.reset();
  }

  // ── Login ──
  async function handleLogin(e) {
    e.preventDefault();

    if (!username.trim()) { setLoginError('empty-username'); return; }
    if (!password.trim()) { setLoginError('empty-password'); return; }
    if (!turnstileToken) return;

    setLoginLoading(true);
    setLoginError(null);

    let leaving = false; // the button stays busy until the next page replaces this one
    try {
      const data = await apiPost(
        '/api/auth/login',
        { userName: username, password },
        { 'X-Turnstile-Token': turnstileToken },
      );

      if (data?.type === 'masterActivationRequired') {
        leaving = true;
        // In page state, not the address: addresses end up in web server logs and browser history.
        navigate('/master-activation', { state: { activationToken: data.activationToken } });
        return;
      }

      if (data?.type === 'otpRequired') {
        setPassword('');
        setSignInCode('');
        setCodeError('');
        setCodeStep({ ticket: data.ticket, maskedEmail: data.maskedEmail, sentRecently: data.sentRecently });
        startCodeWait(data.resendAfterSeconds);
        switchView('code');
        return;
      }

      leaving = await openPortal();
      if (!leaving) setLoginError('network');

    } catch (err) {
      if (err.code === 'CaptchaFailed') {
        setLoginError('captcha');
      } else if (err.code === 'EregUnavailable') {
        // A 503, so this must come before the generic server error below.
        setLoginError('ereg-unavailable');
      } else if (err.code === 'EmailSendFailed') {
        // Also a 503. The password was right, but there is no way past the code step.
        setLoginError('code-not-sent');
      } else if (err.code === 'TooManyRequests') {
        setRetryAfter(err.retryAfterSeconds);
        setLoginError('code-wait');
      } else if (err.status === 429) {
        setRetryAfter(err.retryAfterSeconds);
        setLoginError('rate-limited');
      } else if (!err.status || err.status >= 500) {
        setLoginError('network');
      } else if (err.code === 'AccountLocked') {
        setPassword('');
        setLoginError('locked');
      } else {
        setPassword('');
        setLoginError('invalid');
      }
    } finally {
      if (!leaving) setLoginLoading(false);
      // The token has been spent, whatever the outcome: request a fresh one.
      setTurnstileToken('');
      turnstileRef.current?.reset();
    }
  }

  // ── Sign-in code ──
  // Errors that end the code step. True when the user is back on the sign-in form.
  function leaveCodeStep(err) {
    const reason = { AccountLocked: 'locked', InvalidLoginTicket: 'code-timeout' }[err.code];
    if (!reason) return false;
    goToLogin();
    setLoginError(reason);
    return true;
  }

  async function handleSignInCode(e) {
    e.preventDefault();
    if (signInCode.length < 6) {
      setCodeError('Enter the 6-digit code from your email.');
      return;
    }
    setCodeBusy(true);
    setCodeError('');
    let leaving = false;
    try {
      await apiPost('/api/auth/login/verify-otp', { ticket: codeStep.ticket, otp: signInCode });
      leaving = await openPortal();
      if (!leaving) {
        goToLogin();
        setLoginError('network');
      }
    } catch (err) {
      if (leaveCodeStep(err)) return;
      setSignInCode('');
      if (err.code === 'InvalidOtp') {
        setCodeError('That code is wrong. Check the latest email and try again.');
      } else if (err.code === 'OtpExpired') {
        setCodeError('That code has expired. Request a new one.');
      } else if (err.status === 429) {
        setCodeError(rateLimitedMessage(err));
      } else {
        setCodeError('Something went wrong. Check your connection and try again.');
      }
    } finally {
      if (!leaving) setCodeBusy(false);
    }
  }

  async function handleResendCode() {
    if (codeWait > 0 || codeBusy) return;
    setCodeBusy(true);
    setCodeError('');
    try {
      const data = await apiPost('/api/auth/login/resend-otp', { ticket: codeStep.ticket });
      setSignInCode('');
      setCodeStep(step => ({ ...step, sentRecently: false }));
      startCodeWait(data.resendAfterSeconds);
    } catch (err) {
      if (leaveCodeStep(err)) return;
      if (err.code === 'TooManyRequests') {
        startCodeWait(err.retryAfterSeconds);
        setCodeError(`Too many codes requested. You can ask for another in ${waitText(err.retryAfterSeconds)}.`);
      } else if (err.code === 'RateLimited') {
        setCodeError(rateLimitedMessage(err));
      } else if (err.code === 'EmailSendFailed') {
        setCodeError('We could not send your sign-in code. Please try again in a moment.');
      } else {
        setCodeError('Something went wrong. Check your connection and try again.');
      }
    } finally {
      setCodeBusy(false);
    }
  }

  // ── Forgot: send reset code ──
  async function handleForgot(e) {
    e.preventDefault();
    if (!forgotUsername.trim()) {
      setForgotError('Enter your username.');
      return;
    }
    if (!turnstileToken) return;
    setForgotLoading(true);
    setForgotError(null);
    setCaptchaMessage('');
    try {
      await apiPost(
        '/api/auth/password-reset/forgot-password',
        { userName: forgotUsername },
        { 'X-Turnstile-Token': turnstileToken },
      );
      setResetOtp('');
      setResetPassword('');
      setResetOtpError(null);
      setResetPwError(null);
      switchView('reset');
    } catch (err) {
      if (err.code === 'CaptchaFailed') {
        setCaptchaMessage(err.message);
      } else if (err.code === 'RateLimited') {
        setForgotError(rateLimitedMessage(err));
      } else {
        setForgotError(
          !err.status || err.status >= 500
            ? 'Something went wrong. Check your connection and try again.'
            : 'Unable to send a reset code. Please try again.',
        );
      }
    } finally {
      setForgotLoading(false);
      spendTurnstileToken();
    }
  }

  // ── Reset: OTP + new password together ──
  async function handleReset(e) {
    e.preventDefault();
    let valid = true;

    if (resetOtp.length < 6) {
      setResetOtpError('Enter the 6-digit code from your email.');
      valid = false;
    } else {
      setResetOtpError(null);
    }

    if (!checkPassword(resetPassword).valid) {
      setResetPwError('That password does not meet the rules above.');
      valid = false;
    } else {
      setResetPwError(null);
    }

    if (!valid) return;

    // No bot check here: forgot-password had one, and the code itself is limited
    // (10 minutes, 5 wrong attempts, single use).
    setResetLoading(true);
    try {
      await apiPost(
        '/api/auth/password-reset/reset-password',
        {
          userName: forgotUsername,
          otp: resetOtp,
          newPassword: resetPassword,
        },
      );
      switchView('resetDone');
    } catch (err) {
      if (err.code === 'WeakPassword') {
        setResetPwError('That password does not meet the rules above.');
      } else if (err.code === 'RateLimited') {
        setResetOtpError(rateLimitedMessage(err));
      } else if (!err.status || err.status >= 500) {
        setResetOtpError('Something went wrong. Check your connection and try again.');
      } else {
        setResetOtpError('That code is wrong, expired or used up. Go back and request a new one.');
      }
    } finally {
      setResetLoading(false);
    }
  }

  // Widget for the forgot form; the sign-in form keeps its own block below.
  const turnstileField = (
    <div>
      <TurnstileWidget
        ref={turnstileRef}
        onToken={token => {
          // '' arrives on expiry; Turnstile refreshes the token by itself.
          setTurnstileToken(token);
          setTurnstileError('');
        }}
        onError={message => {
          setTurnstileToken('');
          setTurnstileError(message);
        }}
      />
      {turnstileError && (
        <p className="auth-field-error" role="alert">{turnstileError}</p>
      )}
    </div>
  );

  const captchaBanner = captchaMessage && (
    <Rise delay={0}>
      <Banner
        variant="warning"
        icon={<Info size={20} color="#6B3D06" />}
        title="Security check failed"
        body={captchaMessage}
      />
    </Rise>
  );

  const leftTop = (
    <>
      <Rise delay={0}><AuthLogoRow /></Rise>
      <div className="auth-left-copy">
        <Rise delay={0.08}>
          <h1>Every declaration, from ship to gate.</h1>
        </Rise>
        <Rise delay={0.16}>
          <p>
            The Customer Document Notification System keeps your company up to
            date on every CusDec and container as it moves through Customs.
          </p>
        </Rise>
      </div>
    </>
  );

  return (
    <AuthShell leftTop={leftTop} portal>
      {showLoader && <LoadingOverlay />}

      {/* ── login view ── */}
      {view === 'login' && (
        <div key="login" style={{ display: 'contents' }}>
          <Rise delay={0}>
            <div className="auth-heading-block">
              <h2>Sign in to CDNS</h2>
              <p>Use the username and password for your Member or Master account.</p>
            </div>
          </Rise>

          {notice && !loginError && (
            <Rise delay={0}>
              <Banner
                variant="warning"
                icon={<Info size={20} color="#6B3D06" />}
                title={noticeTitle}
                body={notice}
              />
            </Rise>
          )}

          {loginError === 'invalid' && (
            <Rise delay={0}>
              <Banner
                variant="error"
                icon={<AlertCircle size={20} color="#7A1C14" />}
                title="Incorrect username or password"
                body="Check your details and try again."
              />
            </Rise>
          )}
          {loginError === 'locked' && (
            <Rise delay={0}>
              <Banner
                variant="warning"
                icon={<Lock size={20} color="#6B3D06" />}
                title="Account locked"
                body="Too many failed attempts. Try again in 20 minutes, or reset your password."
              />
            </Rise>
          )}
          {loginError === 'ereg-unavailable' && (
            <Rise delay={0}>
              <Banner
                variant="warning"
                icon={<Info size={20} color="#6B3D06" />}
                title="eReg is not available right now"
                body="We couldn't check your eReg password, so your account is not activated yet. Please try again later."
              />
            </Rise>
          )}
          {loginError === 'code-not-sent' && (
            <Rise delay={0}>
              <Banner
                variant="error"
                icon={<AlertCircle size={20} color="#7A1C14" />}
                title="Code not sent"
                body="We could not send your sign-in code. Please try again in a moment."
              />
            </Rise>
          )}
          {loginError === 'code-wait' && (
            <Rise delay={0}>
              <Banner
                variant="warning"
                icon={<Info size={20} color="#6B3D06" />}
                title="Please wait before signing in"
                body={`We can't send another sign-in code yet. Try again in ${waitText(retryAfter)}.`}
              />
            </Rise>
          )}
          {loginError === 'code-timeout' && (
            <Rise delay={0}>
              <Banner
                variant="warning"
                icon={<Info size={20} color="#6B3D06" />}
                title="Your sign-in timed out"
                body="Please sign in again."
              />
            </Rise>
          )}
          {loginError === 'rate-limited' && (
            <Rise delay={0}>
              <Banner
                variant="warning"
                icon={<Info size={20} color="#6B3D06" />}
                title="Too many attempts."
                body={retryAfter ? `Try again in ${waitText(retryAfter)}.` : 'Please wait and try again.'}
              />
            </Rise>
          )}
          {loginError === 'network' && (
            <Rise delay={0}>
              <Banner
                variant="error"
                icon={<WifiOff size={20} color="#7A1C14" />}
                title="Something went wrong"
                body="We couldn't reach CDNS. Check your connection and try again."
              />
            </Rise>
          )}
          {loginError === 'captcha' && (
            <Rise delay={0}>
              <Banner
                variant="warning"
                icon={<Info size={20} color="#6B3D06" />}
                title="Security check failed"
                body="The system couldn't verify you as human. Please try again."
              />
            </Rise>
          )}

          <form onSubmit={handleLogin} noValidate style={{ display: 'contents' }}>
            <Rise delay={0.06}>
              <div>
                <label className="auth-label" htmlFor="login-username">Username</label>
                <input
                  id="login-username"
                  className={`auth-input${loginError === 'empty-username' ? ' auth-input--error' : ''}`}
                  type="text"
                  value={username}
                  onChange={e => { setUsername(e.target.value); if (loginError) setLoginError(null); }}
                  placeholder="name@company.lk"
                  autoComplete="username"
                  autoCapitalize="none"
                  autoCorrect="off"
                  spellCheck={false}
                  aria-invalid={loginError === 'empty-username' || loginError === 'invalid'}
                />
                {loginError === 'empty-username' && (
                  <p className="auth-field-error" role="alert">Enter your username.</p>
                )}
              </div>
            </Rise>

            <Rise delay={0.12}>
              <div>
                <div className="auth-label-row">
                  <label className="auth-label" htmlFor="login-password">Password</label>
                  <button type="button" className="auth-link-btn" onClick={goToForgot} disabled={loginLoading}>
                    Forgot password?
                  </button>
                </div>
                <div className="auth-pw-wrap">
                  <input
                    id="login-password"
                    className={`auth-input${loginError === 'empty-password' ? ' auth-input--error' : ''}`}
                    type={showPassword ? 'text' : 'password'}
                    value={password}
                    onChange={e => { setPassword(e.target.value); if (loginError) setLoginError(null); }}
                    placeholder="Enter your password"
                    autoComplete="current-password"
                    aria-invalid={loginError === 'empty-password' || loginError === 'invalid'}
                  />
                  <button
                    type="button"
                    className="auth-pw-toggle"
                    onClick={() => setShowPassword(v => !v)}
                    aria-label={showPassword ? 'Hide password' : 'Show password'}
                  >
                    {showPassword ? <EyeOff size={20} /> : <Eye size={20} />}
                  </button>
                </div>
                {loginError === 'empty-password' && (
                  <p className="auth-field-error" role="alert">Enter your password.</p>
                )}
              </div>
            </Rise>

            <Rise delay={0.15}>
              <div>
                <TurnstileWidget
                  ref={turnstileRef}
                  onToken={token => {
                    // '' arrives on expiry; Turnstile refreshes the token by itself.
                    setTurnstileToken(token);
                    setTurnstileError('');
                  }}
                  onError={message => {
                    // Turnstile retries on its own; just drop the token and explain.
                    setTurnstileToken('');
                    setTurnstileError(message);
                  }}
                />
                {turnstileError && (
                  <p className="auth-field-error" role="alert">{turnstileError}</p>
                )}
              </div>
            </Rise>

            <Rise delay={0.18}>
              {/* Sign in → (arrow to the RIGHT of label) */}
              <button type="submit" className="auth-btn" disabled={loginLoading || !turnstileToken}>
                {loginLoading ? <span className="auth-btn-spinner" /> : null}
                {loginLoading ? 'Signing in…' : 'Sign in'}
                {!loginLoading && <ArrowRight size={18} />}
              </button>
            </Rise>
          </form>

          <Rise delay={0.24}>
            <div className="auth-info-card">
              <Info size={20} color="var(--auth-primary)" />
              <span>
                Signing in as a company Master for the first time? Use your eReg password
                to activate the account.
              </span>
            </div>
          </Rise>

          <Rise delay={0.30}>
            <p className="login-signup-link">
              New to CDNS?{' '}
              <Link to="/signup" className="auth-link-btn" style={{ display: 'inline' }}>
                Create an account
              </Link>
            </p>
          </Rise>
        </div>
      )}

      {/* ── sign-in code view ── */}
      {view === 'code' && codeStep && (
        <div key="code" style={{ display: 'contents' }}>
          <Rise delay={0}>
            <div className="auth-heading-block">
              <h2>Enter your sign-in code</h2>
              <p>
                {codeStep.sentRecently
                  ? <>We already sent a 6-digit code to <strong>{codeStep.maskedEmail}</strong> a short time ago. Enter that code.</>
                  : <>Enter the 6-digit code we sent to <strong>{codeStep.maskedEmail}</strong>.</>}
              </p>
            </div>
          </Rise>

          <form onSubmit={handleSignInCode} noValidate style={{ display: 'contents' }}>
            <Rise delay={0.06}>
              <div>
                <label className="auth-label" htmlFor="login-code">6-digit code</label>
                <input
                  id="login-code"
                  className={`auth-input auth-input--otp${codeError ? ' auth-input--error' : ''}`}
                  type="text"
                  inputMode="numeric"
                  autoComplete="one-time-code"
                  value={signInCode}
                  onChange={e => { setSignInCode(e.target.value.replace(/\D/g, '').slice(0, 6)); setCodeError(''); }}
                  placeholder="000000"
                  maxLength={6}
                  aria-invalid={!!codeError}
                />
                {codeError && <p className="auth-field-error" role="alert">{codeError}</p>}
              </div>
            </Rise>

            <Rise delay={0.12}>
              <button type="submit" className="auth-btn" disabled={codeBusy}>
                {codeBusy && <span className="auth-btn-spinner" />}
                {codeBusy ? 'Please wait…' : 'Verify and sign in'}
              </button>
            </Rise>
          </form>

          <Rise delay={0.15}>
            <p className="login-signup-link">
              No email yet?{' '}
              <button
                type="button"
                className="auth-link-btn"
                style={{ display: 'inline' }}
                onClick={handleResendCode}
                disabled={codeWait > 0 || codeBusy}
              >
                {codeWait > 0 ? `Resend code in ${formatCountdown(codeWait)}` : 'Resend code'}
              </button>
            </p>
          </Rise>

          <Rise delay={0.18}>
            <button type="button" className="auth-link-btn auth-link-btn--block" onClick={goToLogin}>
              <ArrowLeft size={16} />
              Back to sign in
            </button>
          </Rise>
        </div>
      )}

      {/* ── forgot view ── */}
      {view === 'forgot' && (
        <div key="forgot" style={{ display: 'contents' }}>
          <Rise delay={0}>
            <div className="auth-heading-block">
              <h2>Reset your password</h2>
              <p>Enter your username and we will email you a 6-digit code.</p>
            </div>
          </Rise>

          {captchaBanner}
          {/* Only show banner for API-level errors, not for empty-field (#10) */}
          {forgotError && forgotError !== 'Enter your username.' && (
            <Rise delay={0}>
              <Banner
                variant="error"
                icon={<AlertCircle size={20} color="#7A1C14" />}
                title="Could not send code"
                body={forgotError}
              />
            </Rise>
          )}

          <form onSubmit={handleForgot} noValidate style={{ display: 'contents' }}>
            <Rise delay={0.06}>
              <div>
                <label className="auth-label" htmlFor="forgot-username">Username</label>
                <input
                  id="forgot-username"
                  className={`auth-input${forgotError ? ' auth-input--error' : ''}`}
                  type="text"
                  value={forgotUsername}
                  onChange={e => { setForgotUsername(e.target.value); setForgotError(null); }}
                  autoComplete="username"
                  autoCapitalize="none"
                  autoCorrect="off"
                  spellCheck={false}
                  aria-invalid={!!forgotError}
                />
                {/* Inline error only for empty-field case (#10 — no banner duplication) */}
                {forgotError === 'Enter your username.' && (
                  <p className="auth-field-error" role="alert">{forgotError}</p>
                )}
              </div>
            </Rise>

            <Rise delay={0.09}>
              {turnstileField}
            </Rise>

            <Rise delay={0.12}>
              <button type="submit" className="auth-btn" disabled={forgotLoading || !turnstileToken}>
                {forgotLoading && <span className="auth-btn-spinner" />}
                {forgotLoading ? 'Sending…' : 'Send reset code'}
              </button>
            </Rise>
          </form>

          <Rise delay={0.18}>
            <button type="button" className="auth-link-btn auth-link-btn--block" onClick={goToLogin}>
              <ArrowLeft size={16} />
              Back to sign in
            </button>
          </Rise>
        </div>
      )}

      {/* ── reset view ── */}
      {view === 'reset' && (
        <div key="reset" style={{ display: 'contents' }}>
          <Rise delay={0}>
            <div className="auth-heading-block">
              <h2>Check your email</h2>
              <p>
                If an account exists for that username, a 6-digit code is on its way.
                Enter it with your new password.
              </p>
            </div>
          </Rise>

          <form onSubmit={handleReset} noValidate style={{ display: 'contents' }}>
            <Rise delay={0.06}>
              <div>
                <label className="auth-label" htmlFor="reset-otp">6-digit code</label>
                <input
                  id="reset-otp"
                  className={`auth-input auth-input--otp${resetOtpError ? ' auth-input--error' : ''}`}
                  type="text"
                  inputMode="numeric"
                  autoComplete="one-time-code"
                  value={resetOtp}
                  onChange={e => { setResetOtp(e.target.value.replace(/\D/g, '').slice(0, 6)); setResetOtpError(null); }}
                  placeholder="000000"
                  maxLength={6}
                />
                {resetOtpError && <p className="auth-field-error" role="alert">{resetOtpError}</p>}
              </div>
            </Rise>

            <Rise delay={0.12}>
              <div>
                <label className="auth-label" htmlFor="reset-password">New password</label>
                <div className="auth-pw-wrap">
                  <input
                    id="reset-password"
                    className={`auth-input${resetPwError ? ' auth-input--error' : ''}`}
                    type={showResetPassword ? 'text' : 'password'}
                    value={resetPassword}
                    onChange={e => { setResetPassword(e.target.value); setResetPwError(null); }}
                    autoComplete="new-password"
                  />
                  <button
                    type="button"
                    className="auth-pw-toggle"
                    onClick={() => setShowResetPassword(v => !v)}
                    aria-label={showResetPassword ? 'Hide password' : 'Show password'}
                  >
                    {showResetPassword ? <EyeOff size={20} /> : <Eye size={20} />}
                  </button>
                </div>
                <p className="auth-field-hint">
                  At least 8 characters with an uppercase letter, a lowercase letter, a number and a symbol.
                </p>
                {resetPwError && <p className="auth-field-error" role="alert">{resetPwError}</p>}
              </div>
            </Rise>

            <Rise delay={0.15}>
              <button type="submit" className="auth-btn" disabled={resetLoading}>
                {resetLoading && <span className="auth-btn-spinner" />}
                {resetLoading ? 'Resetting…' : 'Reset password'}
              </button>
            </Rise>
          </form>

          <Rise delay={0.24}>
            <button type="button" className="auth-link-btn auth-link-btn--block" onClick={goToLogin}>
              <ArrowLeft size={16} />
              Back to sign in
            </button>
          </Rise>
        </div>
      )}

      {/* ── resetDone view ── */}
      {view === 'resetDone' && (
        <div key="resetDone" className="login-reset-done">
          <div className="auth-success-circle">
            <svg width="36" height="36" viewBox="0 0 36 36" fill="none" aria-hidden="true">
              <polyline
                points="8,19 15,26 28,12"
                stroke="#17694A"
                strokeWidth="3"
                strokeLinecap="round"
                strokeLinejoin="round"
                className="auth-success-check"
              />
            </svg>
          </div>
          <Rise delay={0}>
            <div className="auth-heading-block" style={{ textAlign: 'center' }}>
              <h2>Password updated</h2>
              <p>
                You have been signed out on every device. Sign in with your new password.
              </p>
            </div>
          </Rise>
          <Rise delay={0.08}>
            <button className="auth-btn" onClick={goToLogin}>
              Back to sign in
            </button>
          </Rise>
        </div>
      )}
    </AuthShell>
  );
}

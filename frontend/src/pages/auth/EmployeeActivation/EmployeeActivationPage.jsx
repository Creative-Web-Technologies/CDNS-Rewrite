import { useState } from 'react';
import { Link, useLocation, useNavigate, useParams } from 'react-router-dom';
import { Eye, EyeOff } from 'lucide-react';
import AuthShell, { AuthLogoRow } from '../AuthShell';
import { apiPost } from '../../../lib/api';
import { checkPassword } from '../../../utils/passwordPolicy';
import PasswordRequirements from '../../../components/auth/PasswordRequirements';

function ActivationField({ id, label, children }) {
  return (
    <div>
      <label className="auth-label" htmlFor={id}>{label}</label>
      {children}
    </div>
  );
}

export default function EmployeeActivationPage() {
  const { activationKey = '' } = useParams();
  const { pathname } = useLocation();
  const navigate = useNavigate();
  const isPasswordReset = pathname.startsWith('/AdminPortalLogin/PasswordSetup/');
  const [activationCode, setActivationCode] = useState('');
  const [password, setPassword] = useState('');
  const [confirmPassword, setConfirmPassword] = useState('');
  const [showPassword, setShowPassword] = useState(false);
  const [showConfirmPassword, setShowConfirmPassword] = useState(false);
  const [loading, setLoading] = useState(false);

  const leftTop = (
    <>
      <AuthLogoRow />
      <div className="auth-left-copy">
        <h1>{isPasswordReset ? 'Reset your password.' : 'Employee account activation.'}</h1>
        <p>{isPasswordReset ? 'Use the code from your email to set a new password.' : 'Set a password to finish activating your CDNS account.'}</p>
      </div>
    </>
  );

  async function handleSubmit(event) {
    event.preventDefault();
    if (!/^\d{6}$/.test(activationCode)) {
      window.alert('Enter the six-digit activation code from your email.');
      return;
    }
    if (!checkPassword(password).valid) {
      window.alert('Password does not meet the requirements below.');
      return;
    }
    if (password !== confirmPassword) {
      window.alert('Passwords do not match.');
      return;
    }

    setLoading(true);
    try {
      await apiPost(
        isPasswordReset
          ? '/api/auth/employee-activation/complete-password-reset'
          : '/api/auth/employee-activation/complete',
        {
          activationKey,
          activationCode,
          password,
        },
      );
      navigate('/AdminLogin', {
        replace: true,
        state: {
          activationSuccess: isPasswordReset
            ? 'Your password has been reset successfully. You can now sign in.'
            : 'Your account has been activated successfully. You can now sign in.',
        },
      });
    } catch (cause) {
      let message;
      if (cause.code === 'WeakPassword') {
        message = 'Password does not meet the requirements below.';
      } else if (cause.code === 'InvalidPasswordResetCode') {
        message = 'The password reset link or code is invalid or expired. Ask your administrator to resend the reset email.';
      } else if (cause.code === 'InvalidActivationCode') {
        message = 'The activation link or code is invalid or expired. Ask your administrator to resend the activation email.';
      } else if (cause.status === 404) {
        message = `The ${isPasswordReset ? 'password reset' : 'activation'} API endpoint was not found (HTTP 404). Restart the backend with the updated source and try again. No changes were made to your account.`;
      } else if (!cause.status || cause.status >= 500) {
        message = cause.message || `The server could not ${isPasswordReset ? 'reset the password' : 'activate the account'}. Check the backend and try again.`;
      } else {
        message = cause.message || `The password could not be ${isPasswordReset ? 'reset' : 'set'}. Check your details and try again.`;
      }
      window.alert(message);
    } finally {
      setLoading(false);
    }
  }

  if (!activationKey) {
    return (
      <AuthShell leftTop={leftTop}>
        <div className="auth-heading-block">
          <h2>Invalid {isPasswordReset ? 'password reset' : 'activation'} link</h2>
          <p>Open the activation link from your email, or ask your administrator to resend it.</p>
        </div>
        <Link className="auth-link-btn auth-link-btn--block" to="/AdminLogin">Go to Admin Login</Link>
      </AuthShell>
    );
  }

  return (
    <AuthShell leftTop={leftTop}>
      <div className="auth-heading-block">
        <h2>{isPasswordReset ? 'Reset your password' : 'Activate your account'}</h2>
        <p>Enter the code from your email and choose {isPasswordReset ? 'a new password' : 'a password'}.</p>
      </div>

      <form onSubmit={handleSubmit} noValidate style={{ display: 'contents' }}>
        <ActivationField id="employee-activation-code" label="Activation code">
          <input
            id="employee-activation-code"
            className="auth-input auth-input--otp"
            type="text"
            inputMode="numeric"
            autoComplete="one-time-code"
            maxLength={6}
            value={activationCode}
            onChange={(event) => {
              setActivationCode(event.target.value.replace(/\D/g, '').slice(0, 6));
            }}
            aria-label="Six-digit activation code"
          />
        </ActivationField>

        <ActivationField id="employee-activation-password" label="Password">
          <div className="auth-pw-wrap">
            <input
              id="employee-activation-password"
              className="auth-input"
              type={showPassword ? 'text' : 'password'}
              autoComplete="new-password"
              value={password}
              onChange={(event) => setPassword(event.target.value)}
            />
            <button
              type="button"
              className="auth-pw-toggle"
              onClick={() => setShowPassword((value) => !value)}
              aria-label={showPassword ? 'Hide password' : 'Show password'}
            >
              {showPassword ? <EyeOff size={20} /> : <Eye size={20} />}
            </button>
          </div>
          <PasswordRequirements value={password} />
        </ActivationField>

        <ActivationField id="employee-activation-confirm-password" label="Confirm password">
          <div className="auth-pw-wrap">
            <input
              id="employee-activation-confirm-password"
              className="auth-input"
              type={showConfirmPassword ? 'text' : 'password'}
              autoComplete="new-password"
              value={confirmPassword}
              onChange={(event) => setConfirmPassword(event.target.value)}
            />
            <button
              type="button"
              className="auth-pw-toggle"
              onClick={() => setShowConfirmPassword((value) => !value)}
              aria-label={showConfirmPassword ? 'Hide password' : 'Show password'}
            >
              {showConfirmPassword ? <EyeOff size={20} /> : <Eye size={20} />}
            </button>
          </div>
        </ActivationField>

        <button className="auth-btn" type="submit" disabled={loading}>
          {loading && <span className="auth-btn-spinner" />}
          {loading ? (isPasswordReset ? 'Resetting…' : 'Activating…') : (isPasswordReset ? 'Reset Password' : 'Activate Account')}
        </button>
      </form>
    </AuthShell>
  );
}

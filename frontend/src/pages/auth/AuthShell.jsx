import HarbourScene from './HarbourScene';
import './AuthShell.css';

export function AuthLogoRow() {
  return (
    <div className="auth-logo-row">
      <img src="/Customslogo.png" alt="Sri Lanka Customs" className="auth-logo-img" />
    </div>
  );
}

// `portal` marks the Member and Master sign-in pages. On phones they hide the harbour picture
// and use less empty space (AuthShell.css). The Admin sign-in does not set it.
export default function AuthShell({ leftTop, compact = false, wideForm = false, portal = false, children }) {
  return (
    <div className={`auth-shell${portal ? ' auth-shell--portal' : ''}`}>
      <section className="auth-left">
        <div className={`auth-left-top${compact ? ' auth-left-top--compact' : ''}`}>
          {leftTop}
        </div>
        <HarbourScene />
      </section>

      <main className="auth-right">
        <div className={`auth-right-inner${wideForm ? ' auth-right-inner--wide' : ''}`}>
          {children}
        </div>
        <p className="auth-panel-footer">
          Customer Document Notification System · Sri Lanka Customs
        </p>
      </main>
    </div>
  );
}

import { Eye, EyeOff } from 'lucide-react';
import './password-input.css';

// PasswordInput — a password field with a show/hide button. The form owns `shown`, so
// it can hide the password again after a successful submit. Other props go to the input.
export default function PasswordInput({ shown, onShownChange, ...inputProps }) {
  const Icon = shown ? EyeOff : Eye;
  return (
    <div className="ui-password">
      {/* While shown it is a text field: stop phones from changing what is typed. */}
      <input
        {...inputProps}
        className="ui-password__input"
        type={shown ? 'text' : 'password'}
        autoCapitalize="none"
        autoCorrect="off"
        spellCheck={false}
      />
      <button
        type="button"
        className="ui-password__toggle"
        aria-label={shown ? 'Hide password' : 'Show password'}
        onClick={() => onShownChange(!shown)}
      >
        <Icon size={18} aria-hidden="true" />
      </button>
    </div>
  );
}

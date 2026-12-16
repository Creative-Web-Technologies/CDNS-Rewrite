import { useId, useRef } from 'react';
import { motion, useReducedMotion } from 'motion/react';
import './pill-tabs.css';

// PillTabs — the CusDec pill tab bar, shared by every tab strip in the app.
// tabs: [{ key, label, count? }]. A count badge shows only when count is a number.
// Keyboard: arrows / Home / End move focus; Enter or Space activates (manual activation).
// size="compact" matches the popup tab bars (CusDec and Container modals): same
// padding and type size as the old modal tabs, so the popup keeps its size.
// Panels use id `${panelIdPrefix}-${key}` (default `${idPrefix}-tabpanel`).
export default function PillTabs({
  tabs, value, onChange, label, idPrefix, panelIdPrefix, size = 'default', className = '',
}) {
  const panelPrefix = panelIdPrefix ?? `${idPrefix}-tabpanel`;
  const shouldReduce = useReducedMotion();
  const layoutId = `pill-tabs-bg-${useId()}`;
  const refs = useRef({});

  function handleKeyDown(e, currentKey) {
    const idx = tabs.findIndex((t) => t.key === currentKey);
    let newIdx = -1;
    if (e.key === 'ArrowRight') newIdx = (idx + 1) % tabs.length;
    else if (e.key === 'ArrowLeft') newIdx = (idx - 1 + tabs.length) % tabs.length;
    else if (e.key === 'Home') newIdx = 0;
    else if (e.key === 'End') newIdx = tabs.length - 1;
    else if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); onChange(currentKey); return; }
    else return;
    e.preventDefault();
    refs.current[tabs[newIdx].key]?.focus();
  }

  return (
    <div
      className={`pill-tabs${size === 'compact' ? ' pill-tabs--compact' : ''} ${className}`.trim()}
      role="tablist"
      aria-label={label}
    >
      {tabs.map(({ key, label: text, count }) => {
        const isActive = value === key;
        return (
          <button
            key={key}
            ref={(el) => { refs.current[key] = el; }}
            type="button"
            role="tab"
            id={`${idPrefix}-tab-${key}`}
            aria-selected={isActive}
            aria-controls={`${panelPrefix}-${key}`}
            tabIndex={isActive ? 0 : -1}
            className={`pill-tab${isActive ? ' pill-tab--active' : ''}`}
            onClick={() => onChange(key)}
            onKeyDown={(e) => handleKeyDown(e, key)}
          >
            {isActive && !shouldReduce && (
              <motion.span
                layoutId={layoutId}
                className="pill-tab__bg"
                aria-hidden="true"
                transition={{ type: 'spring', stiffness: 500, damping: 50 }}
              />
            )}
            <span className="pill-tab__text">{text}</span>
            {typeof count === 'number' && (
              <span className="pill-tab-count" aria-hidden="true">{count}</span>
            )}
          </button>
        );
      })}
    </div>
  );
}

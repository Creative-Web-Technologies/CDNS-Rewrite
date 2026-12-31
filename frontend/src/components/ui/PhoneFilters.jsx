import { useId, useState } from 'react';
import { ChevronDown, ChevronUp, SlidersHorizontal } from 'lucide-react';
import Button from './Button';

// PhoneFilters: on phones, hides its filters behind one "Filters" button. Wider screens show
// the filters as if this were not here (see ui.css). The page keeps the values, so closing the
// panel loses nothing. `activeCount` is the number of filters in use on the list.
export default function PhoneFilters({ activeCount = 0, children }) {
  const [open, setOpen] = useState(false);
  const panelId = useId();

  return (
    <div className="ui-filters">
      <Button
        variant="secondary"
        icon={SlidersHorizontal}
        iconRight={open ? ChevronUp : ChevronDown}
        className="ui-filters__toggle"
        aria-expanded={open}
        aria-controls={panelId}
        onClick={() => setOpen((o) => !o)}
      >
        {activeCount > 0 ? `Filters (${activeCount})` : 'Filters'}
      </Button>
      <div id={panelId} className={`ui-filters__panel${open ? ' is-open' : ''}`}>
        {children}
      </div>
    </div>
  );
}

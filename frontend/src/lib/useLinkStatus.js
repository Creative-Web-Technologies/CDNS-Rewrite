import { useLocation, useSearchParams } from 'react-router-dom';

// For list pages that a dashboard tile opens with ?status=.

// A key for the list, new on every visit, so that a sidebar link to the page that is already
// open starts it again. saveStatus keeps the key, so a search or a reset does not.
export function useVisitKey() {
  const { key, state } = useLocation();
  return state?.visitKey ?? key;
}

// Returns the status in the link ('' when it is missing or not one of the options), and
// saveStatus, which puts the status now in use in the link. It replaces the history entry, so
// Refresh and Back do not bring back a filter that was cleared.
export function useLinkStatus(options) {
  const visitKey = useVisitKey();
  const [searchParams, setSearchParams] = useSearchParams();
  const inLink = searchParams.get('status') ?? '';
  const linkStatus = options.some((o) => o.value === inLink) ? inLink : '';

  function saveStatus(status) {
    if (status === inLink) return;
    setSearchParams(status === '' ? {} : { status }, { replace: true, state: { visitKey } });
  }

  return [linkStatus, saveStatus];
}

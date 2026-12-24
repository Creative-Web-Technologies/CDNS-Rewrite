import { useCallback, useEffect, useRef, useState } from 'react';
import { apiGet } from '../../lib/api';

// Fetches a dashboard summary, exposing a loading/ready/error status and a
// reload() for the inline error retry.
// On visibilitychange (tab becomes visible), performs a silent refetch:
// a failed silent refetch keeps the existing status and numbers intact —
// it never flips status to 'error'. Only the initial load and the Retry
// button show the skeleton + error screen.
export function useDashboardSummary(url) {
  const [summary, setSummary] = useState(null);
  const [status, setStatus] = useState('loading'); // 'loading' | 'ready' | 'error'

  // Tracks the sequence number of the most-recently-started fetch so an older
  // response arriving late cannot overwrite a newer one.
  const seqRef = useRef(0);
  // Prevents a second fetch from starting while one is already in flight.
  const inFlightRef = useRef(false);

  const load = useCallback((silent = false) => {
    if (silent && inFlightRef.current) return () => {};

    let alive = true;
    const seq = ++seqRef.current;
    inFlightRef.current = true;

    if (!silent) setStatus('loading');

    apiGet(url)
      .then((data) => {
        if (alive && seq === seqRef.current) {
          setSummary(data);
          setStatus('ready');
        }
      })
      .catch(() => {
        if (alive && seq === seqRef.current) {
          if (!silent) setStatus('error');
          // Silent refetch failure: keep existing status and numbers.
        }
      })
      .finally(() => {
        if (alive) inFlightRef.current = false;
      });

    return () => { alive = false; };
  }, [url]);

  // Initial load.
  useEffect(() => load(false), [load]);

  // Silent refetch when the tab regains visibility.
  useEffect(() => {
    function onVisibilityChange() {
      if (document.visibilityState === 'visible') load(true);
    }
    document.addEventListener('visibilitychange', onVisibilityChange);
    return () => document.removeEventListener('visibilitychange', onVisibilityChange);
  }, [load]);

  return { summary, status, reload: () => load(false) };
}

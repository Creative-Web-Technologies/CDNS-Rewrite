import { useCallback, useEffect, useRef, useState } from 'react';

// Seconds left until `start(seconds)` runs out. Counts to a fixed end time, so a tab the
// browser slowed down in the background still shows the right number.
export function useCountdown() {
  const [secondsLeft, setSecondsLeft] = useState(0);
  const timer = useRef(null);

  useEffect(() => () => clearInterval(timer.current), []);

  const start = useCallback((seconds) => {
    clearInterval(timer.current);
    const total = Math.max(0, Math.ceil(Number(seconds) || 0));
    setSecondsLeft(total);
    if (total === 0) return;

    const endsAt = Date.now() + total * 1000;
    timer.current = setInterval(() => {
      const left = Math.max(0, Math.ceil((endsAt - Date.now()) / 1000));
      setSecondsLeft(left);
      if (left === 0) clearInterval(timer.current);
    }, 1000);
  }, []);

  return [secondsLeft, start];
}

// 75 → "1:15"
export function formatCountdown(seconds) {
  return `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, '0')}`;
}

// For messages that do not tick: "42 seconds", "1 minute", "35 minutes".
export function waitText(seconds) {
  const s = Math.max(1, Math.ceil(Number(seconds) || 60));
  if (s < 60) return s === 1 ? '1 second' : `${s} seconds`;
  const m = Math.ceil(s / 60);
  return m === 1 ? '1 minute' : `${m} minutes`;
}

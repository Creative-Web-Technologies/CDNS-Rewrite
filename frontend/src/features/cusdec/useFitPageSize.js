import { useCallback, useEffect, useRef, useState } from 'react';
import { useMediaQuery } from '../../lib/useMediaQuery';

// Desktop (>= 769px): the page size is the number of whole cards that fit the
// list area. At 768px and below the page scrolls normally with a fixed size.
const FIT_QUERY = '(min-width: 769px)';
export const MOBILE_PAGE_SIZE = 10;

// Must match the `gap` of `.cd-list` in cusdec.css.
const LIST_GAP = 14;
const RESIZE_DEBOUNCE_MS = 150;

/**
 * Returns the CusDec list page size and a `measureCards` callback.
 *
 * - `pageSize` is `null` until the first measurement. The list must not fetch
 *   while it is null, so the first request is sent with the real size.
 * - Window/container resizes (`trigger 'resize'`) may grow or shrink the size.
 *   `onSizeChange(prevSize, nextSize)` is called so the caller can keep the
 *   first visible card on screen.
 * - Card-driven measurements (`trigger 'cards'`) may only shrink the size, so
 *   the size cannot oscillate between two values.
 * - Growth is allowed again after a tab change (`tab` prop), which is the
 *   other allowed reset point.
 * - The first measurement is not a resize: the caller keeps the URL page.
 */
export function useFitPageSize({ listEl, tab, onSizeChange }) {
  const fit = useMediaQuery(FIT_QUERY);
  const [pageSize, setPageSize] = useState(null);

  const sizeRef = useRef(null);
  const fitRef = useRef(fit);
  const onSizeChangeRef = useRef(onSizeChange);
  const growNextRef = useRef(false);
  const tabRef = useRef(tab);
  const timerRef = useRef(null);

  useEffect(() => {
    fitRef.current = fit;
    onSizeChangeRef.current = onSizeChange;
  });

  const commit = useCallback((next, remap) => {
    const prev = sizeRef.current;
    if (next === prev) return;
    sizeRef.current = next;
    setPageSize(next);
    if (remap && prev != null) onSizeChangeRef.current?.(prev, next);
  }, []);

  const measure = useCallback((trigger) => {
    if (!fitRef.current || !listEl) return;
    const height = listEl.clientHeight;
    let cardH = 0;
    listEl.querySelectorAll('.cd-row').forEach((el) => {
      cardH = Math.max(cardH, el.offsetHeight);
    });
    // No measurable card yet (e.g. empty state): nothing to decide.
    if (!height || !cardH) return;

    const candidate = Math.max(1, Math.floor((height + LIST_GAP) / (cardH + LIST_GAP)));
    const current = sizeRef.current;

    if (current == null) {
      commit(candidate, false);
      return;
    }
    if (trigger === 'resize') {
      commit(candidate, true);
      return;
    }
    // 'cards': shrink always; grow only after a tab change.
    if (candidate < current) {
      commit(candidate, false);
    } else if (candidate > current && growNextRef.current) {
      commit(candidate, false);
    }
    growNextRef.current = false;
  }, [listEl, commit]);

  const measureCards = useCallback(() => measure('cards'), [measure]);

  // Mobile: fixed size. Leaving mobile remaps the page like a resize does.
  useEffect(() => {
    if (!fit) commit(MOBILE_PAGE_SIZE, true);
  }, [fit, commit]);

  // Desktop: first measurement when the list area mounts or becomes fit.
  useEffect(() => {
    if (fit && listEl) measure(sizeRef.current == null ? 'initial' : 'resize');
  }, [fit, listEl, measure]);

  // Desktop: debounced re-measure on any change to the list area size.
  useEffect(() => {
    if (!fit || !listEl || typeof ResizeObserver === 'undefined') return undefined;
    const ro = new ResizeObserver(() => {
      clearTimeout(timerRef.current);
      timerRef.current = setTimeout(() => measure('resize'), RESIZE_DEBOUNCE_MS);
    });
    ro.observe(listEl);
    return () => {
      ro.disconnect();
      clearTimeout(timerRef.current);
    };
  }, [fit, listEl, measure]);

  // Tab change: allow the size to grow again on the next card measurement.
  useEffect(() => {
    if (tabRef.current === tab) return;
    tabRef.current = tab;
    growNextRef.current = true;
  }, [tab]);

  return { pageSize, fit, measureCards };
}

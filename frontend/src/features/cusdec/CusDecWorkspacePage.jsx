import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { FileText, AlertCircle, RefreshCw, ShieldOff } from 'lucide-react';
import { motion, AnimatePresence, useReducedMotion } from 'motion/react';
import { Button, Card, EmptyState, PageTransition, PillTabs } from '../../components/ui';
import DotPagination from '../../components/ui/DotPagination';
import { usePortalChrome } from '../../components/portal/portalChrome';
import { useToast } from '../../components/ui/Toast';
import { useDebounce } from '../../lib/useDebounce';
import {
  getStrip, getOffices, getSubscriptions,
  acknowledge, disclaim, complete, reopen,
} from './cusdecApi';
import { useCusDecList, isMineToggleVisible } from './useCusDecList';
import { useFitPageSize } from './useFitPageSize';
import { cusDecFeatures } from './features';
import { isGateError, gateBlockedInfo, cusDecErrorMessage } from './errorMessages';
import SubscriptionStrip from './SubscriptionStrip';
import FilterBar from './FilterBar';
import CusDecCard from './CusDecCard';
import CusDecModal from './CusDecModal';
import DisclaimDialog from './DisclaimDialog';
import './cusdec.css';

const TABS = [
  { key: 'tracking',   label: 'Tracking' },
  { key: 'completed',  label: 'Completed' },
  { key: 'disclaimed', label: 'Disclaimed' },
];

const VALID_TAB_KEYS = new Set(TABS.map((t) => t.key));

const INITIAL_FILTERS = {
  search: '', cusDecNumber: '', counterpartyTin: '',
  office: '', fromDate: '', toDate: '', sort: 'newest',
};

// Badges equal the list each one opens. With the toggle on, Tracking shows only my
// claims (the In progress count), while New stays company-wide.
function tabCount(counts, tab, onlyMine) {
  if (!counts) return null;
  if (tab === 'tracking') return onlyMine ? counts.trackingInProgress : counts.trackingNew + counts.trackingInProgress;
  if (tab === 'completed') return counts.completed;
  if (tab === 'disclaimed') return counts.disclaimed;
  return null;
}

function sortLabel(tab) {
  if (tab === 'completed') return 'Completed date';
  if (tab === 'disclaimed') return 'Disclaimed date';
  return 'Registered date';
}

function SkeletonCard() {
  return (
    <article className="cd-row cd-row--skeleton" aria-hidden="true">
      <div className="cd-row__identity">
        <div className="cd-skel cd-skel--title" />
        <div className="cd-skel cd-skel--line" style={{ marginTop: 6 }} />
      </div>
      <div className="cd-row__party">
        <div className="cd-skel cd-skel--row" />
        <div className="cd-skel cd-skel--line" style={{ marginTop: 6 }} />
      </div>
      <div className="cd-row__status">
        <div className="cd-skel cd-skel--row" style={{ width: 70 }} />
      </div>
      <div className="cd-row__actions">
        <div className="cd-skel cd-skel--actions" />
      </div>
    </article>
  );
}

export default function CusDecWorkspacePage({ portal }) {
  const { subscriptionId } = useParams();
  const subId = parseInt(subscriptionId, 10) || null;
  const navigate = useNavigate();
  const { addToast } = useToast();
  const shouldReduce = useReducedMotion();

  const [searchParams, setSearchParams] = useSearchParams();
  const rawTab = searchParams.get('tab') || 'tracking';
  const tab = VALID_TAB_KEYS.has(rawTab) ? rawTab : 'tracking';
  const rawPage = parseInt(searchParams.get('page') || '1', 10);
  const page = Number.isNaN(rawPage) || rawPage < 1 ? 1 : rawPage;

  const subsLink = `/${portal}/subscriptions`;
  const pickerLink = `/${portal}/cusdecs`;

  const [trackingState, setTrackingState] = useState('all');
  const [onlyMine, setOnlyMine] = useState(false);
  const [filters, setFilters] = useState(INITIAL_FILTERS);

  const debouncedSearch = useDebounce(filters.search, 300);
  const debouncedCusDecNumber = useDebounce(filters.cusDecNumber, 300);
  const debouncedTin = useDebounce(filters.counterpartyTin, 300);

  const appliedFilters = useMemo(() => ({
    search: debouncedSearch,
    cusDecNumber: debouncedCusDecNumber,
    counterpartyTin: debouncedTin,
    office: filters.office,
    fromDate: filters.fromDate,
    toDate: filters.toDate,
    sort: filters.sort,
  }), [debouncedSearch, debouncedCusDecNumber, debouncedTin, filters.office, filters.fromDate, filters.toDate, filters.sort]);

  // Refs that always hold the latest function identity so the load effect
  // can read them without listing them as deps (avoids spurious re-runs).
  // useLayoutEffect (not synchronous render assignment) keeps linter happy;
  // it flushes synchronously after render, before any useEffect fires.
  const setSearchParamsRef = useRef(setSearchParams);
  useLayoutEffect(() => { setSearchParamsRef.current = setSearchParams; });
  const prevSubIdRef = useRef(undefined);

  const mountedRef = useRef(false);
  const prevAppliedRef = useRef(appliedFilters);
  useEffect(() => {
    if (!mountedRef.current) { mountedRef.current = true; return; }
    if (prevAppliedRef.current === appliedFilters) return;
    prevAppliedRef.current = appliedFilters;
    setSearchParams((prev) => {
      const next = new URLSearchParams(prev);
      if (next.get('page') !== '1') { next.set('page', '1'); return next; }
      return prev;
    }, { replace: true });
  }, [appliedFilters, setSearchParams]);

  const [strip, setStrip] = useState(null);
  const [stripLoading, setStripLoading] = useState(false);
  const [stripError, setStripError] = useState(null);
  const [subscriptions, setSubscriptions] = useState([]);
  const [offices, setOffices] = useState([]);
  const [gateBlocked, setGateBlocked] = useState(null);
  const [busyCardId, setBusyCardId] = useState(null);
  const [highlightedCardId, setHighlightedCardId] = useState(null);

  // ── Page-change animation state ──────────────────────────────────────────
  // commitKey only advances when a load completes; AnimatePresence keys on it.
  // direction: +1 = forward, -1 = back, 0 = tab/filter change (fade only).
  const [commitKey, setCommitKey] = useState(() => `${tab}-${page}`);
  const [direction, setDirection] = useState(0);
  const [hasLoadedOnce, setHasLoadedOnce] = useState(false);
  const committedPageRef = useRef(page);
  const committedTabRef = useRef(tab);
  const isFirstCommitRef = useRef(true);

  const [disclaimTarget, setDisclaimTarget] = useState(null);
  const [disclaimBusy, setDisclaimBusy] = useState(false);
  const [modalTarget, setModalTarget] = useState(null); // { item, tab }

  usePortalChrome({ title: 'CusDecs' });

  const handleGateError = useCallback((code) => {
    if (code === 'SubscriptionNotFound') {
      navigate(pickerLink, { replace: true });
      addToast({ type: 'error', message: 'That subscription isn\'t available.' });
    } else if (isGateError(code)) {
      setGateBlocked(gateBlockedInfo(code));
    }
  }, [navigate, pickerLink, addToast]);

  const handleGateErrorRef = useRef(handleGateError);
  useLayoutEffect(() => { handleGateErrorRef.current = handleGateError; });

  // Latest toggle value for refetches triggered by actions. Refetches are numbered so a
  // slow response cannot overwrite a newer one (toggle flips, subscription switches).
  const onlyMineRef = useRef(false);
  useLayoutEffect(() => { onlyMineRef.current = onlyMine; });
  const stripReqRef = useRef(0);

  const refetchStrip = useCallback(async (mine = onlyMineRef.current) => {
    if (!subId) return;
    const reqId = ++stripReqRef.current;
    try {
      const data = await getStrip(subId, mine);
      if (reqId !== stripReqRef.current) return;
      setStrip(data);
    } catch (err) {
      const code = err?.code;
      if (isGateError(code) || code === 'SubscriptionNotFound') handleGateError(code);
    }
  }, [subId, handleGateError]);

  useEffect(() => {
    if (!subId) {
      navigate(pickerLink, { replace: true });
    }
  }, [subId, pickerLink, navigate]);

  // Runs only when subId changes. setSearchParamsRef / handleGateErrorRef are
  // "latest value" refs so their identity churn never re-triggers this effect.
  // prevSubIdRef distinguishes first mount (preserve URL) from a real subId
  // change (reset filters + URL). StrictMode's double-fire is safe: the second
  // invocation sees prevSubIdRef.current === subId → isSubIdChange = false.
  useEffect(() => {
    if (!subId) return;
    const isSubIdChange = prevSubIdRef.current !== undefined && prevSubIdRef.current !== subId;
    prevSubIdRef.current = subId;

    let alive = true;
    stripReqRef.current += 1; // drop any refetch still in flight for the previous subscription
    setStrip(null);
    setStripLoading(true);
    setStripError(null);
    setGateBlocked(null);
    setOffices([]);

    if (isSubIdChange) {
      setTrackingState('all');
      setFilters(INITIAL_FILTERS);
      setOnlyMine(false);
      setSearchParamsRef.current({ tab: 'tracking', page: '1' }, { replace: true });
    }

    Promise.all([
      getStrip(subId),
      getOffices(subId).catch(() => []),
      getSubscriptions().catch(() => []),
    ])
      .then(([stripData, officeList, subList]) => {
        if (!alive) return;
        setStrip(stripData);
        setOffices(officeList ?? []);
        setSubscriptions(subList ?? []);
      })
      .catch((err) => {
        if (!alive) return;
        const code = err.code;
        if (isGateError(code) || code === 'SubscriptionNotFound') {
          handleGateErrorRef.current(code);
        } else {
          setStripError(err);
        }
      })
      .finally(() => { if (alive) setStripLoading(false); });

    return () => { alive = false; };
  }, [subId]);

  // ── List page size ───────────────────────────────────────────────────────
  // Wide and tall screens: as many whole cards as fit the list area. Phones and
  // short screens: fixed 10. The exact sizes are in useFitPageSize.js.
  // pageSize is null until measured; the list does not fetch before then.
  const [listEl, setListEl] = useState(null);
  const pageRef = useRef(page);
  useLayoutEffect(() => { pageRef.current = page; });

  // Keep the first visible card on screen when the size changes on resize.
  const handleSizeChange = useCallback((prevSize, nextSize) => {
    const current = pageRef.current;
    const firstIndex = (current - 1) * prevSize;
    const nextPage = Math.floor(firstIndex / nextSize) + 1;
    if (nextPage === current) return;
    setSearchParamsRef.current((prev) => {
      const next = new URLSearchParams(prev);
      next.set('page', String(nextPage));
      return next;
    }, { replace: true });
  }, []);

  const { pageSize, measureCards } = useFitPageSize({
    listEl,
    tab,
    onSizeChange: handleSizeChange,
  });

  const {
    items, setItems, itemsSubId, totalCount,
    loading: listLoading, error: listError, refetch: refetchList,
  } = useCusDecList({
    subId,
    tab,
    trackingState,
    filters: appliedFilters,
    page,
    pageSize,
    subscriptionType: strip?.subscriptionType,
    onlyMine,
  });

  // Re-measure card height after the rendered cards change (shrink-only).
  useEffect(() => { measureCards(); }, [items, measureCards]);

  // Never land on a page past the end (e.g. Back from Containers, or a resize).
  // Guarded so a stale count from another subscription or an in-flight load
  // cannot move the page.
  useEffect(() => {
    if (listLoading || !hasLoadedOnce || pageSize == null) return;
    if (!strip || itemsSubId !== subId) return;
    const last = Math.max(1, Math.ceil(totalCount / pageSize));
    if (page <= last) return;
    setSearchParamsRef.current((prev) => {
      const next = new URLSearchParams(prev);
      next.set('page', String(last));
      return next;
    }, { replace: true });
  }, [listLoading, hasLoadedOnce, pageSize, totalCount, page, strip, itemsSubId, subId]);

  useEffect(() => {
    if (!listError) return;
    const code = listError?.code;
    if (isGateError(code) || code === 'SubscriptionNotFound') {
      handleGateError(code);
    }
  }, [listError, handleGateError]);

  useEffect(() => {
    if (!highlightedCardId) return;
    const t = setTimeout(() => setHighlightedCardId(null), 1800);
    return () => clearTimeout(t);
  }, [highlightedCardId]);

  // Commit animation key when load finishes; compute slide direction.
  // Runs on every load completion — including in-place row updates (acknowledge
  // etc.) where tab/page don't change, so commitKey value stays identical and
  // AnimatePresence sees no key change → no animation replay.
  useEffect(() => {
    if (listLoading) return;
    const newKey = `${tab}-${page}`;
    if (isFirstCommitRef.current) {
      isFirstCommitRef.current = false;
      committedPageRef.current = page;
      committedTabRef.current = tab;
      setCommitKey(newKey);
      setHasLoadedOnce(true);
      return;
    }
    if (committedTabRef.current !== tab) {
      setDirection(0);
    } else {
      setDirection(page > committedPageRef.current ? 1 : page < committedPageRef.current ? -1 : 0);
    }
    committedPageRef.current = page;
    committedTabRef.current = tab;
    setCommitKey(newKey);
    setHasLoadedOnce(true);
  }, [listLoading, tab, page]);

  function setPage(n) {
    setSearchParams((prev) => {
      const next = new URLSearchParams(prev);
      next.set('page', String(n));
      return next;
    });
  }

  // The toggle is a member-only filter. It is on the member portal, and only where it applies.
  const showMineToggle = portal === 'member' && isMineToggleVisible(tab, trackingState);

  // Turning the toggle on or off goes back to page 1 and refreshes the badge counts.
  function handleMineChange(value) {
    setOnlyMine(value);
    setPage(1);
    refetchStrip(value);
  }

  // The toggle stays on across tabs. It resets only on subscription change and Clear filters.
  function handleTabChange(newTab) {
    setFilters(INITIAL_FILTERS);
    setTrackingState('all');
    setSearchParams({ tab: newTab, page: '1' });
  }

  function handleFilterChange(key, value) {
    setFilters((prev) => ({ ...prev, [key]: value }));
  }

  function handleClearFilters() {
    setFilters(INITIAL_FILTERS);
    setTrackingState('all');
    setOnlyMine(false);
    setSearchParams((prev) => {
      const next = new URLSearchParams(prev);
      next.set('page', '1');
      return next;
    }, { replace: true });
  }

  function itemBelongsInView(it) {
    if (it.tab !== tab) return false;
    if (tab === 'tracking' && trackingState !== 'all' && it.state !== trackingState) return false;
    return true;
  }

  async function afterAction(cusDecId, updatedItem, actionLabel) {
    if (itemBelongsInView(updatedItem)) {
      setItems((prev) => prev.map((it) => it.cusDecId === cusDecId ? updatedItem : it));
      setHighlightedCardId(cusDecId);
    } else {
      setItems((prev) => prev.filter((it) => it.cusDecId !== cusDecId));
      if (items.length === 1 && page > 1) setPage(page - 1);
    }
    addToast({ type: 'success', message: `${updatedItem.cusDecNumber || 'CusDec'} ${actionLabel}.` });
    refetchStrip();
    setTimeout(() => refetchList(), 400);
  }

  // A 409 means a colleague got there first. Show the row as it is now, in the list and in the
  // open modal, then refresh the strip and tab counts. Nothing here is shown as a success.
  function refreshAfterConflict(cusDecId, item) {
    if (item) {
      if (itemBelongsInView(item)) {
        setItems((prev) => prev.map((it) => (it.cusDecId === cusDecId ? item : it)));
      } else {
        setItems((prev) => prev.filter((it) => it.cusDecId !== cusDecId));
      }
      setModalTarget((prev) => (prev?.item?.cusDecId === cusDecId ? { ...prev, item } : prev));
    }
    refetchStrip();
    refetchList();
  }

  async function handleAcknowledge(cusDecId) {
    if (busyCardId !== null) return;
    setBusyCardId(cusDecId);
    try {
      const result = await acknowledge(subId, cusDecId);
      await afterAction(cusDecId, result, 'acknowledged');
    } catch (err) {
      const code = err.code;
      if (isGateError(code) || code === 'SubscriptionNotFound') {
        handleGateError(code);
      } else if (err.status === 409 || code === 'CusDecNotFound') {
        addToast({ type: 'error', message: cusDecErrorMessage(code) });
        refreshAfterConflict(cusDecId, err.data?.item);
      } else {
        addToast({ type: 'error', message: 'Something went wrong. Please try again.' });
      }
    } finally {
      setBusyCardId(null);
    }
  }

  // Used by the CusDec modal footer — closes modal on success, keeps it open on failure.
  async function handleCompleteFromModal(cusDecId) {
    if (busyCardId !== null) return;
    setBusyCardId(cusDecId);
    try {
      const result = await complete(subId, cusDecId);
      setModalTarget(null);
      await afterAction(cusDecId, result, 'completed');
    } catch (err) {
      const code = err.code;
      if (isGateError(code) || code === 'SubscriptionNotFound') {
        setModalTarget(null);
        handleGateError(code);
      } else if (err.status === 409 || code === 'CusDecNotFound') {
        addToast({ type: 'error', message: cusDecErrorMessage(code) });
        refetchStrip();
        refetchList();
      } else {
        addToast({ type: 'error', message: 'Something went wrong. Please try again.' });
      }
    } finally {
      setBusyCardId(null);
    }
  }

  async function handleAcknowledgeFromModal(cusDecId) {
    if (busyCardId !== null) return;
    setBusyCardId(cusDecId);
    try {
      const result = await acknowledge(subId, cusDecId);
      setModalTarget((prev) => prev ? { ...prev, item: result } : prev);
      await afterAction(cusDecId, result, 'acknowledged');
    } catch (err) {
      const code = err.code;
      if (isGateError(code) || code === 'SubscriptionNotFound') {
        setModalTarget(null);
        handleGateError(code);
      } else if (err.status === 409 || code === 'CusDecNotFound') {
        addToast({ type: 'error', message: cusDecErrorMessage(code) });
        refreshAfterConflict(cusDecId, err.data?.item);
      } else {
        addToast({ type: 'error', message: 'Something went wrong. Please try again.' });
      }
    } finally {
      setBusyCardId(null);
    }
  }

  async function handleReopen(cusDecId) {
    if (busyCardId !== null) return;
    setBusyCardId(cusDecId);
    try {
      const result = await reopen(subId, cusDecId);
      await afterAction(cusDecId, result, 'reopened');
    } catch (err) {
      const code = err.code;
      if (isGateError(code) || code === 'SubscriptionNotFound') {
        handleGateError(code);
      } else if (err.status === 409 || code === 'CusDecNotFound') {
        addToast({ type: 'error', message: cusDecErrorMessage(code) });
        refetchStrip();
        refetchList();
      } else {
        addToast({ type: 'error', message: 'Something went wrong. Please try again.' });
      }
    } finally {
      setBusyCardId(null);
    }
  }

  async function handleDisclaimConfirm() {
    if (!disclaimTarget) return;
    const { cusDecId } = disclaimTarget;
    setDisclaimBusy(true);
    try {
      const result = await disclaim(subId, cusDecId);
      setDisclaimTarget(null);
      await afterAction(cusDecId, result, 'disclaimed');
    } catch (err) {
      const code = err.code;
      setDisclaimTarget(null);
      if (isGateError(code) || code === 'SubscriptionNotFound') {
        handleGateError(code);
      } else if (err.status === 409 || code === 'CusDecNotFound') {
        addToast({ type: 'error', message: cusDecErrorMessage(code) });
        refreshAfterConflict(cusDecId, err.data?.item);
      } else {
        addToast({ type: 'error', message: 'Something went wrong. Please try again.' });
      }
    } finally {
      setDisclaimBusy(false);
    }
  }

  const handleOpenModal = useCallback((cusDecId, modalTab) => {
    const foundItem = items.find((it) => it.cusDecId === cusDecId);
    if (foundItem) setModalTarget({ item: foundItem, tab: modalTab });
  }, [items]);

  // The popup just loaded newer status data: put it on the list row as well, so the row and
  // the popup always show the same status.
  const handleStatusLoaded = useCallback((data, cusDecId) => {
    const { currentStatus, currentDescription, lastUpdate, isExited, isCancelled } = data;
    const update = (it) => (it.cusDecId === cusDecId
      ? { ...it, currentStatus, currentDescription, lastUpdate, isExited, isCancelled }
      : it);
    setItems((prev) => prev.map(update));
    setModalTarget((prev) => (prev ? { ...prev, item: update(prev.item) } : prev));
  }, [setItems]);

  // The popup shows the list row itself. The stored copy is used only when the row has left
  // the list (for example, acknowledged while the New filter is on).
  const modalItem = modalTarget
    ? items.find((it) => it.cusDecId === modalTarget.item.cusDecId) ?? modalTarget.item
    : null;

  // ── Render ──────────────────────────────────────────────────────────────────

  if (!subId) return null;

  const counts = strip?.counts;
  const hasFilters = (showMineToggle && onlyMine) || Object.entries(appliedFilters).some(([k, v]) => k !== 'sort' ? v : v !== 'newest');

  // True only when the loaded list items belong to the same subscription the
  // strip belongs to. During a subscription switch the strip can resolve before
  // the list; until the list catches up, itemsSubId still points at the previous
  // subscription and this is false, so we must not render cards (every card
  // action would pair the new subId with an old cusDecId) or show the old list's
  // counts. The URL :subscriptionId param is the memberSubscriptionId, so both
  // sides are the same id-space. Tab/state-toggle counts come from the strip, not
  // the list, so they are left alone.
  const listMatchesStrip = strip != null && itemsSubId === strip.memberSubscriptionId;

  // Containers entry point (Member and Master — both portals have a containers
  // route). Gated by the feature flag and the server's Acknowledgement-Only /
  // containersBlocked flags. Using `=== false` keeps the button hidden while the
  // strip is still loading (strip null → undefined → false). The button's subId
  // is read from `strip.memberSubscriptionId`, so during a subscription switch
  // the previous strip can never enable the button for the new subscription's id.
  const containersEnabled =
    cusDecFeatures.containers &&
    strip?.onlyForAcknowledgement === false &&
    strip?.containersBlocked === false;

  return (
    <PageTransition className="cd-page-fit">
      <div className="cd-stack">
        {/* Strip — skeleton / error / loaded */}
        {stripLoading && (
          <div className="cd-strip cd-strip--skeleton" aria-busy="true">
            <div className="cd-skel cd-skel--title" />
            <div className="cd-skel cd-skel--line" />
          </div>
        )}
        {stripError && !gateBlocked && (
          <Card>
            <EmptyState
              icon={AlertCircle}
              title="Couldn't load subscription details"
              message="Something went wrong. Please try again."
              action={
                <Button variant="secondary" icon={RefreshCw} onClick={() => window.location.reload()}>
                  Retry
                </Button>
              }
            />
          </Card>
        )}
        {strip && !gateBlocked && (
          <SubscriptionStrip
            strip={strip}
            subscriptions={subscriptions}
            portal={portal}
          />
        )}

        {/* Gate blocked */}
        {gateBlocked && (
          <Card>
            <EmptyState
              icon={ShieldOff}
              title={gateBlocked.title}
              message={gateBlocked.message}
              action={
                <Button onClick={() => navigate(subsLink)}>
                  Back to subscriptions
                </Button>
              }
            />
          </Card>
        )}

        {!gateBlocked && strip && (
          <>
            {/* Tab bar — shared pill tabs */}
            <PillTabs
              className="cd-tabbar"
              idPrefix="cd"
              label="Declaration status"
              value={tab}
              onChange={handleTabChange}
              tabs={TABS.map(({ key, label }) => ({ key, label, count: tabCount(counts, key, onlyMine) }))}
            />

            {/* Tab panel */}
            <div
              role="tabpanel"
              id={`cd-tabpanel-${tab}`}
              aria-labelledby={`cd-tab-${tab}`}
              className="cd-tabpanel-wrapper cd-fit-list"
            >
              {/* Filter area */}
              <FilterBar
                tab={tab}
                subscriptionType={strip.subscriptionType}
                offices={offices}
                filters={filters}
                onChange={handleFilterChange}
                onClear={handleClearFilters}
                showMineToggle={showMineToggle}
                onlyMine={onlyMine}
                onMineChange={handleMineChange}
              />

              {/* Sub-bar */}
              <div className="cd-subbar">
                <div className="cd-subbar-left">
                  {tab === 'tracking' && (
                    <div className="cd-state-toggle" role="group" aria-label="Filter by state">
                      {[
                        { key: 'all',        label: 'All',         count: counts ? (onlyMine ? counts.trackingInProgress : counts.trackingNew + counts.trackingInProgress) : null },
                        { key: 'new',        label: 'New',         count: counts?.trackingNew ?? null },
                        { key: 'inprogress', label: 'In progress', count: counts?.trackingInProgress ?? null },
                      ].map(({ key, label, count }) => {
                        const isActive = trackingState === key;
                        return (
                          <button
                            key={key}
                            type="button"
                            className={`cd-state-btn${isActive ? ' cd-state-btn--active' : ''}`}
                            aria-pressed={isActive}
                            onClick={() => { setTrackingState(key); setPage(1); }}
                          >
                            {isActive && !shouldReduce && (
                              <motion.span
                                layoutId="cd-state-bg"
                                className="cd-state__bg"
                                aria-hidden="true"
                                transition={{ type: 'spring', stiffness: 500, damping: 50 }}
                              />
                            )}
                            <span className="cd-state__text">{label}</span>
                            {count !== null && (
                              <span className="cd-state-count" aria-hidden="true">{count}</span>
                            )}
                          </button>
                        );
                      })}
                    </div>
                  )}
                </div>
                <div className="cd-subbar-right">
                  <span className="cd-result-count" aria-live="polite" aria-atomic="true">
                    {!listLoading && listMatchesStrip && `${totalCount} declaration${totalCount !== 1 ? 's' : ''}`}
                  </span>
                  <div className="cd-sort-field">
                    <label htmlFor="cd-results-sort" className="cd-label">{sortLabel(tab)}</label>
                    <select
                      id="cd-results-sort"
                      className="cd-select cd-select--sm"
                      value={filters.sort}
                      onChange={(e) => handleFilterChange('sort', e.target.value)}
                    >
                      <option value="newest">Newest first</option>
                      <option value="oldest">Oldest first</option>
                    </select>
                  </div>
                </div>
              </div>

              {/* Declaration list — fixed-height area keeps pagination anchored */}
              <div
                ref={setListEl}
                className={`cd-list-area${listLoading && hasLoadedOnce ? ' cd-list-area--loading' : ''}`}
              >
                {/* Thin progress bar during subsequent (non-first) loads */}
                {listLoading && hasLoadedOnce && (
                  <div className="cd-list-progress" aria-hidden="true" />
                )}

                {listError && !isGateError(listError?.code) ? (
                  /* Error state — not animated */
                  <div className="cd-error-state">
                    <EmptyState
                      icon={AlertCircle}
                      title="Couldn't load declarations"
                      message="Something went wrong while fetching declarations."
                      action={
                        <Button variant="secondary" icon={RefreshCw} onClick={refetchList}>
                          Retry
                        </Button>
                      }
                    />
                  </div>
                ) : (listLoading && !hasLoadedOnce) || !listMatchesStrip || pageSize == null ? (
                  /* First load — or a subscription switch where the strip resolved
                     before the list (itemsSubId still points at the old sub) — show
                     the skeleton rather than rendering old cards under the new strip.
                     Before the size is measured, one skeleton card is shown so the
                     card height can be measured. */
                  <ul className="cd-list" aria-busy="true" aria-label="Loading declarations">
                    {Array.from({ length: pageSize ?? 1 }, (_, k) => (
                      <li key={k} className="cd-list-item"><SkeletonCard /></li>
                    ))}
                  </ul>
                ) : listLoading ? (
                  /* Subsequent loads: keep previous items mounted and dimmed */
                  <ul className="cd-list" role="list" aria-busy="true" aria-label="Declarations">
                    {items.map((item) => (
                      <li key={item.cusDecId} className="cd-list-item">
                        <CusDecCard
                          item={item}
                          subscriptionType={strip.subscriptionType}
                          containersEnabled={containersEnabled}
                          portal={portal}
                          subId={strip.memberSubscriptionId}
                          busyCardId={busyCardId}
                          highlighted={false}
                          onAcknowledge={handleAcknowledge}
                          onDisclaimRequest={setDisclaimTarget}
                          onReopen={handleReopen}
                          onOpenModal={handleOpenModal}
                        />
                      </li>
                    ))}
                  </ul>
                ) : (
                  /* Loaded — AnimatePresence keyed on commitKey drives the transition */
                  <AnimatePresence mode="wait">
                    {items.length === 0 ? (
                      <motion.div
                        key={`empty-${commitKey}`}
                        className="cd-empty-state"
                        initial={{ opacity: 0 }}
                        animate={{ opacity: 1 }}
                        exit={{ opacity: 0 }}
                        transition={{ duration: 0.18 }}
                      >
                        <EmptyState
                          icon={FileText}
                          title={hasFilters ? 'No declarations match these filters' : `No ${tab} declarations`}
                          message={hasFilters ? undefined : `There are no ${tab} declarations for this subscription.`}
                          action={hasFilters ? (
                            <Button variant="secondary" icon={RefreshCw} onClick={handleClearFilters}>
                              Clear filters
                            </Button>
                          ) : undefined}
                        />
                      </motion.div>
                    ) : (
                      <motion.ul
                        key={commitKey}
                        className="cd-list"
                        role="list"
                        aria-label="Declarations"
                        exit={{ opacity: 0, transition: { duration: 0.12 } }}
                      >
                        {items.map((item, index) => (
                          <motion.li
                            key={item.cusDecId}
                            className="cd-list-item"
                            initial={shouldReduce ? { opacity: 0 } : { opacity: 0, x: direction * 16 }}
                            animate={{ opacity: 1, x: 0 }}
                            transition={{
                              duration: shouldReduce ? 0.15 : 0.24,
                              ease: 'easeOut',
                              delay: shouldReduce ? 0 : index * 0.04,
                            }}
                          >
                            <CusDecCard
                              item={item}
                              subscriptionType={strip.subscriptionType}
                              containersEnabled={containersEnabled}
                              portal={portal}
                              subId={strip.memberSubscriptionId}
                              busyCardId={busyCardId}
                              highlighted={highlightedCardId === item.cusDecId}
                              onAcknowledge={handleAcknowledge}
                              onDisclaimRequest={setDisclaimTarget}
                              onReopen={handleReopen}
                              onOpenModal={handleOpenModal}
                            />
                          </motion.li>
                        ))}
                      </motion.ul>
                    )}
                  </AnimatePresence>
                )}
              </div>

              {/* Pagination — rendered outside cd-list-area; min-height above keeps it anchored */}
              {listMatchesStrip && pageSize != null && totalCount > 0 && (
                <div className="cd-pagination-block">
                  <DotPagination
                    page={page}
                    totalCount={totalCount}
                    pageSize={pageSize}
                    onPageChange={setPage}
                    alwaysShow
                  />
                </div>
              )}
            </div>
          </>
        )}
      </div>

      {/* DisclaimDialog — always rendered so exit animation plays */}
      <DisclaimDialog
        item={disclaimTarget}
        busy={disclaimBusy}
        onConfirm={handleDisclaimConfirm}
        onCancel={() => { if (!disclaimBusy) setDisclaimTarget(null); }}
      />

      {/* CusDec modal — always rendered so exit animation plays */}
      <CusDecModal
        item={modalItem}
        initialTab={modalTarget?.tab}
        subscriptionType={strip?.subscriptionType}
        subId={subId}
        busyId={busyCardId}
        onAcknowledge={handleAcknowledgeFromModal}
        onComplete={handleCompleteFromModal}
        onStatusLoaded={handleStatusLoaded}
        onClose={() => setModalTarget(null)}
      />
    </PageTransition>
  );
}

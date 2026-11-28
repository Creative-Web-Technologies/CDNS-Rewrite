import { useCallback, useEffect, useLayoutEffect, useRef, useState } from 'react';
import { useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { AlertCircle, Package, RefreshCw, ShieldOff } from 'lucide-react';
import { Button, Card, EmptyState, PageTransition } from '../../components/ui';
import DotPagination from '../../components/ui/DotPagination';
import { usePortalChrome } from '../../components/portal/portalChrome';
import { useToast } from '../../components/ui/Toast';
import { useDebounce } from '../../lib/useDebounce';
import { getStrip, getSubscriptions } from '../cusdec/cusdecApi';
import { isGateError, gateBlockedInfo } from '../cusdec/errorMessages';
import { formatDate } from '../cusdec/formatHelpers';
import SubscriptionStrip from '../cusdec/SubscriptionStrip';
import { getContainerList } from './containersApi';
import { getDestinationColor } from './destinationColors';
import '../cusdec/cusdec.css';
import './containers.css';

const PAGE_SIZE = 10;

function DestinationDot({ status }) {
  const color = getDestinationColor(status);
  return (
    <span
      className="ct-dest-dot"
      style={{ backgroundColor: color }}
      aria-hidden="true"
    />
  );
}

function StatusBadge({ status }) {
  return (
    <span className="ct-status-badge">
      <DestinationDot status={status} />
      <span className="ct-status-badge__text">{status || '—'}</span>
    </span>
  );
}

function ContainerRow({ item }) {
  return (
    <article className="ct-row">
      <div className="ct-row__identity">
        <span className="ct-row__number">{item.containerNumber || '—'}</span>
        {item.type && <span className="ct-row__type">{item.type}</span>}
      </div>

      <div className="ct-row__ref">
        <span className="ct-row__cusdec">{item.cusDecNumber || '—'}</span>
        {item.cusDecDate && (
          <span className="ct-row__cusdec-date">{formatDate(item.cusDecDate)}</span>
        )}
      </div>

      <div className="ct-row__info">
        {item.currentStatus && <StatusBadge status={item.currentStatus} />}
        <div className="ct-row__meta-line">
          {item.location && <span className="ct-row__location">{item.location}</span>}
          {item.location && item.arrivalDate && <span className="ct-meta-sep" aria-hidden="true" />}
          {item.arrivalDate && (
            <span className="ct-row__arrival">Arrived {formatDate(item.arrivalDate)}</span>
          )}
          {item.vessel && (
            <>
              {(item.location || item.arrivalDate) && <span className="ct-meta-sep" aria-hidden="true" />}
              <span className="ct-row__vessel">{item.vessel}</span>
            </>
          )}
        </div>
      </div>
    </article>
  );
}

function SkeletonRow() {
  return (
    <article className="ct-row ct-row--skeleton" aria-hidden="true">
      <div className="ct-row__identity">
        <div className="cd-skel cd-skel--title" />
        <div className="cd-skel cd-skel--row" style={{ marginTop: 6, width: 48 }} />
      </div>
      <div className="ct-row__ref">
        <div className="cd-skel cd-skel--line" />
        <div className="cd-skel cd-skel--line" style={{ marginTop: 6, width: '70%' }} />
      </div>
      <div className="ct-row__info">
        <div className="cd-skel cd-skel--line" style={{ width: 120 }} />
        <div className="cd-skel cd-skel--line" style={{ marginTop: 6, width: '80%' }} />
      </div>
    </article>
  );
}

export default function ContainersPage({ portal }) {
  const { subscriptionId } = useParams();
  const subId = parseInt(subscriptionId, 10) || null;
  const navigate = useNavigate();
  const { addToast } = useToast();

  const [searchParams, setSearchParams] = useSearchParams();

  // ── URL param reads ───────────────────────────────────────────────────────
  const rawPage = parseInt(searchParams.get('page') || '1', 10);
  const page = !rawPage || rawPage < 1 ? 1 : rawPage;

  const rawCusDec = searchParams.get('cusdec');
  const cusDecId = rawCusDec && parseInt(rawCusDec, 10) > 0
    ? parseInt(rawCusDec, 10)
    : null;

  const urlSearch   = searchParams.get('search')   || '';
  const urlLocation = searchParams.get('location') || '';
  const urlStatus   = searchParams.get('status')   || '';

  // ── Local input state (initialised from URL on mount) ─────────────────────
  const [searchInput,   setSearchInput]   = useState(() => searchParams.get('search')   || '');
  const [locationInput, setLocationInput] = useState(() => searchParams.get('location') || '');
  const [statusInput,   setStatusInput]   = useState(() => searchParams.get('status')   || '');

  const debouncedSearch   = useDebounce(searchInput,   300);
  const debouncedLocation = useDebounce(locationInput, 300);
  const debouncedStatus   = useDebounce(statusInput,   300);

  // ── Stable refs (avoid spurious effect deps) ──────────────────────────────
  const setSearchParamsRef = useRef(setSearchParams);
  useLayoutEffect(() => { setSearchParamsRef.current = setSearchParams; });
  const prevSubIdRef = useRef(undefined);

  // ── Strip state ───────────────────────────────────────────────────────────
  const [strip,        setStrip]        = useState(null);
  const [stripLoading, setStripLoading] = useState(false);
  const [stripError,   setStripError]   = useState(null);
  const [subscriptions, setSubscriptions] = useState([]);
  const [gateBlocked,  setGateBlocked]  = useState(null);

  // ── List state ────────────────────────────────────────────────────────────
  const [items,            setItems]            = useState([]);
  const [totalCount,       setTotalCount]       = useState(0);
  const [listFilter,       setListFilter]       = useState(null); // { cusDecId, cusDecNumber }
  const [listLoading,      setListLoading]      = useState(false);
  const [listError,        setListError]        = useState(null);
  const [cusDecFilterError, setCusDecFilterError] = useState(false);
  const [hasLoadedOnce,    setHasLoadedOnce]    = useState(false);
  const [listRetryKey,     setListRetryKey]     = useState(0);
  const reqIdRef = useRef(0);

  const pickerLink   = `/${portal}/containers`;
  const subsLink     = `/${portal}/subscriptions`;
  const workspaceBase = `/${portal}/containers`;

  usePortalChrome({ title: 'Containers' });

  // ── Gate handler (stable via ref) ─────────────────────────────────────────
  const handleGateError = useCallback((code) => {
    if (code === 'SubscriptionNotFound') {
      navigate(pickerLink, { replace: true });
      addToast({ type: 'error', message: "That subscription isn't available." });
    } else if (isGateError(code)) {
      setGateBlocked(gateBlockedInfo(code));
    }
  }, [navigate, pickerLink, addToast]);

  const handleGateErrorRef = useRef(handleGateError);
  useLayoutEffect(() => { handleGateErrorRef.current = handleGateError; });

  // ── Redirect if no valid subId ─────────────────────────────────────────────
  useEffect(() => {
    if (!subId) navigate(pickerLink, { replace: true });
  }, [subId, pickerLink, navigate]);

  // ── Clean up invalid cusdec param ─────────────────────────────────────────
  useEffect(() => {
    if (rawCusDec && !cusDecId) {
      setSearchParamsRef.current((prev) => {
        const next = new URLSearchParams(prev);
        next.delete('cusdec');
        return next;
      }, { replace: true });
    }
  }, [rawCusDec, cusDecId]);

  // ── Strip + subscriptions load (fires on subId change only) ───────────────
  // prevSubIdRef distinguishes first mount (preserve URL) from real subId
  // change (clear filters + URL). Refs for setSearchParams / handleGateError
  // avoid re-triggering this effect on identity churn.
  useEffect(() => {
    if (!subId) return;
    const isSubIdChange = prevSubIdRef.current !== undefined && prevSubIdRef.current !== subId;
    prevSubIdRef.current = subId;

    let alive = true;
    setStrip(null);
    setStripLoading(true);
    setStripError(null);
    setGateBlocked(null);

    if (isSubIdChange) {
      setSearchInput('');
      setLocationInput('');
      setStatusInput('');
      // Clear all filter URL params; list will reload with clean state
      setSearchParamsRef.current({ page: '1' }, { replace: true });
    }

    Promise.all([
      getStrip(subId),
      getSubscriptions().catch(() => []),
    ])
      .then(([stripData, subList]) => {
        if (!alive) return;
        setStrip(stripData);
        setSubscriptions(subList ?? []);
      })
      .catch((err) => {
        if (!alive) return;
        const code = err?.code;
        if (isGateError(code) || code === 'SubscriptionNotFound') {
          handleGateErrorRef.current(code);
        } else {
          setStripError(err);
        }
      })
      .finally(() => { if (alive) setStripLoading(false); });

    return () => { alive = false; };
  }, [subId]);

  // ── Sync debounced input changes to URL ───────────────────────────────────
  // Skips the first render (inputs just mirrored from URL — no write needed).
  const mountedRef = useRef(false);
  const prevDebouncedRef = useRef({ search: urlSearch, location: urlLocation, status: urlStatus });
  // lastDebouncedRef records the text-filter values most recently written to
  // the URL by this component.  The URL-sync effect below reads it to tell
  // "did we write this URL?" from "did Back/Forward change the URL?".
  const lastDebouncedRef = useRef({ search: urlSearch, location: urlLocation, status: urlStatus });
  useEffect(() => {
    if (!mountedRef.current) { mountedRef.current = true; return; }
    const prev = prevDebouncedRef.current;
    const curr = { search: debouncedSearch, location: debouncedLocation, status: debouncedStatus };
    if (prev.search === curr.search && prev.location === curr.location && prev.status === curr.status) return;
    prevDebouncedRef.current = curr;
    lastDebouncedRef.current = curr;
    setSearchParamsRef.current((p) => {
      const next = new URLSearchParams(p);
      if (curr.search)   next.set('search',   curr.search);   else next.delete('search');
      if (curr.location) next.set('location', curr.location); else next.delete('location');
      if (curr.status)   next.set('status',   curr.status);   else next.delete('status');
      next.set('page', '1');
      return next;
    }, { replace: true });
  }, [debouncedSearch, debouncedLocation, debouncedStatus]);

  // ── Sync inputs from URL on external navigation (back / forward) ──────────
  // When the route stays /containers/:subId, Back/Forward re-renders the same
  // component instance without reinitialising useState — inputs go stale.
  // Guard: if the URL now matches what we last wrote via the debounce effect,
  // skip (avoid snap-back while the user is mid-type).  Otherwise sync.
  useEffect(() => {
    const ld = lastDebouncedRef.current;
    if (urlSearch === ld.search && urlLocation === ld.location && urlStatus === ld.status) return;
    setSearchInput(urlSearch);
    setLocationInput(urlLocation);
    setStatusInput(urlStatus);
    lastDebouncedRef.current = { search: urlSearch, location: urlLocation, status: urlStatus };
  }, [urlSearch, urlLocation, urlStatus]);

  // ── Container list load ───────────────────────────────────────────────────
  // Reads filter values from URL (source of truth after debounce sync).
  // 404 decision is by-request (whether cusDecId was set), not by error code.
  useEffect(() => {
    if (!subId) return;
    const reqId = ++reqIdRef.current;
    let alive = true;

    const params = new URLSearchParams({ page: String(page), pageSize: String(PAGE_SIZE) });
    if (cusDecId)   params.set('cusDecId', String(cusDecId));
    if (urlSearch)   params.set('search',   urlSearch);
    if (urlLocation) params.set('location', urlLocation);
    if (urlStatus)   params.set('status',   urlStatus);

    setListLoading(true);
    setListError(null);
    setCusDecFilterError(false);

    getContainerList(subId, params)
      .then((result) => {
        if (reqId !== reqIdRef.current || !alive) return;
        const data = result ?? {};
        setItems(data.items ?? []);
        setTotalCount(data.totalCount ?? 0);
        setListFilter(data.filter ?? null);
        setHasLoadedOnce(true);
        // If page > 1 but no items and there IS data, snap back to page 1
        if ((data.items?.length ?? 0) === 0 && (data.totalCount ?? 0) > 0) {
          setSearchParamsRef.current((prev) => {
            const next = new URLSearchParams(prev);
            next.set('page', '1');
            return next;
          }, { replace: true });
        }
      })
      .catch((err) => {
        if (reqId !== reqIdRef.current || !alive) return;
        const code = err?.code;
        if (err.status === 404 && cusDecId) {
          // Hidden or unknown cusDecId — show filter warning, don't redirect
          setCusDecFilterError(true);
          setItems([]);
          setTotalCount(0);
          setListFilter(null);
          setHasLoadedOnce(true);
        } else if (code === 'SubscriptionNotFound') {
          handleGateErrorRef.current(code);
        } else if (isGateError(code)) {
          setGateBlocked(gateBlockedInfo(code));
        } else {
          setListError(err);
          setHasLoadedOnce(true);
        }
      })
      .finally(() => {
        if (reqId === reqIdRef.current && alive) setListLoading(false);
      });

    return () => { alive = false; };
  }, [subId, cusDecId, page, urlSearch, urlLocation, urlStatus, listRetryKey]);

  // ── Helpers ───────────────────────────────────────────────────────────────
  function removeCusDecFilter() {
    setSearchParamsRef.current((prev) => {
      const next = new URLSearchParams(prev);
      next.delete('cusdec');
      next.set('page', '1');
      return next;
    }, { replace: true });
  }

  function clearTextFilters() {
    setSearchInput('');
    setLocationInput('');
    setStatusInput('');
    setSearchParamsRef.current((prev) => {
      const next = new URLSearchParams(prev);
      next.delete('search');
      next.delete('location');
      next.delete('status');
      next.set('page', '1');
      return next;
    }, { replace: true });
  }

  function setPage(n) {
    setSearchParamsRef.current((prev) => {
      const next = new URLSearchParams(prev);
      next.set('page', String(n));
      return next;
    });
  }

  if (!subId) return null;

  const hasTextFilters = !!(urlSearch || urlLocation || urlStatus);
  const hasFilters = !!(cusDecId || hasTextFilters);
  // "With cusdec active, no other filters and 0 results" empty state
  const cusDecOnlyEmpty = !!(cusDecId && !hasTextFilters && !listLoading && items.length === 0 && totalCount === 0 && !cusDecFilterError && !listError);

  // ── Render ────────────────────────────────────────────────────────────────
  return (
    <PageTransition>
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
            workspaceBase={workspaceBase}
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
            {/* Filter bar */}
            <div className="ct-filterbar">
              <div className="ct-filter-block ct-filter-block--search">
                <label htmlFor="ct-search" className="cd-label">Search</label>
                <input
                  id="ct-search"
                  type="search"
                  className="cd-input"
                  placeholder="Container #, CusDec, location…"
                  value={searchInput}
                  onChange={(e) => setSearchInput(e.target.value)}
                />
              </div>
              <div className="ct-filter-block ct-filter-block--location">
                <label htmlFor="ct-location" className="cd-label">Location</label>
                <input
                  id="ct-location"
                  type="search"
                  className="cd-input"
                  placeholder="e.g. ECT"
                  value={locationInput}
                  onChange={(e) => setLocationInput(e.target.value)}
                />
              </div>
              <div className="ct-filter-block ct-filter-block--status">
                <label htmlFor="ct-status" className="cd-label">Status</label>
                <input
                  id="ct-status"
                  type="search"
                  className="cd-input"
                  placeholder="e.g. RELEASE"
                  value={statusInput}
                  onChange={(e) => setStatusInput(e.target.value)}
                />
              </div>
              {hasTextFilters && (
                <button type="button" className="cd-clear-btn" onClick={clearTextFilters}>
                  Clear
                </button>
              )}
            </div>

            {/* CusDec chip + filter warning */}
            {(cusDecId || cusDecFilterError) && (
              <div className="ct-chips">
                {cusDecId && !cusDecFilterError && (
                  <span className="ct-chip">
                    <span>
                      CusDec
                      {listFilter?.cusDecNumber ? `: ${listFilter.cusDecNumber}` : ''}
                    </span>
                    <button
                      type="button"
                      className="ct-chip__remove"
                      aria-label="Remove CusDec filter"
                      onClick={removeCusDecFilter}
                    >
                      ×
                    </button>
                  </span>
                )}
                {cusDecFilterError && (
                  <div className="ct-filter-warning">
                    <AlertCircle size={14} aria-hidden="true" />
                    <span className="ct-filter-warning__text">
                      CusDec not found or not accessible.
                    </span>
                    <button
                      type="button"
                      className="ct-filter-warning__btn"
                      onClick={removeCusDecFilter}
                    >
                      Remove filter
                    </button>
                  </div>
                )}
              </div>
            )}

            {/* Sub-bar */}
            {!cusDecFilterError && (
              <div className="cd-subbar">
                <div className="cd-subbar-left" />
                <div className="cd-subbar-right">
                  <span className="cd-result-count" aria-live="polite" aria-atomic="true">
                    {!listLoading && `${totalCount} container${totalCount !== 1 ? 's' : ''}`}
                  </span>
                </div>
              </div>
            )}

            {/* List area */}
            {!cusDecFilterError && (
            <div className={`ct-list-area${listLoading && hasLoadedOnce ? ' ct-list-area--loading' : ''}`}>
              {listLoading && hasLoadedOnce && (
                <div className="cd-list-progress" aria-hidden="true" />
              )}

              {listLoading && !hasLoadedOnce ? (
                <ul className="ct-list" aria-busy="true" aria-label="Loading containers">
                  {Array.from({ length: 5 }, (_, k) => (
                    <li key={k}><SkeletonRow /></li>
                  ))}
                </ul>
              ) : listError ? (
                <div className="cd-error-state">
                  <EmptyState
                    icon={AlertCircle}
                    title="Couldn't load containers"
                    message="Something went wrong while fetching containers."
                    action={
                      <Button
                        variant="secondary"
                        icon={RefreshCw}
                        onClick={() => setListRetryKey((k) => k + 1)}
                      >
                        Retry
                      </Button>
                    }
                  />
                </div>
              ) : items.length === 0 ? (
                <div className="cd-empty-state">
                  {cusDecOnlyEmpty ? (
                    <EmptyState
                      icon={Package}
                      title="No containers for this CusDec"
                      action={
                        <Button variant="secondary" onClick={removeCusDecFilter}>
                          Show all containers
                        </Button>
                      }
                    />
                  ) : hasFilters ? (
                    <EmptyState
                      icon={Package}
                      title="No containers match these filters"
                      action={
                        <Button
                          variant="secondary"
                          icon={RefreshCw}
                          onClick={clearTextFilters}
                        >
                          Clear filters
                        </Button>
                      }
                    />
                  ) : (
                    <EmptyState
                      icon={Package}
                      title="No containers for this subscription"
                    />
                  )}
                </div>
              ) : (
                <ul className="ct-list" role="list" aria-label="Containers">
                  {items.map((item) => (
                    <li key={item.cusDecContainerId}>
                      <ContainerRow item={item} />
                    </li>
                  ))}
                </ul>
              )}
            </div>
            )}
            {/* Pagination */}
            {!cusDecFilterError && totalCount > PAGE_SIZE && (
              <div className="ct-pagination-block">
                <DotPagination
                  page={page}
                  totalCount={totalCount}
                  pageSize={PAGE_SIZE}
                  onPageChange={setPage}
                />
              </div>
            )}
          </>
        )}
      </div>
    </PageTransition>
  );
}

import { useState, useEffect, useRef, useCallback } from 'react';
import { getCusDecs } from './cusdecApi';

// The "Claimed by me" / "Disclaimed by me" toggle is shown on tracking All and In progress,
// Completed and Disclaimed. It is hidden on tracking New.
export function isMineToggleVisible(tab, trackingState) {
  return (tab === 'tracking' && trackingState !== 'new') || tab === 'completed' || tab === 'disclaimed';
}

export function buildListParams(subId, tab, trackingState, filters, page, pageSize, subscriptionType, onlyMine = false) {
  const params = new URLSearchParams({ tab, page: String(page), pageSize: String(pageSize) });

  if (tab === 'tracking' && trackingState && trackingState !== 'all') {
    params.set('state', trackingState);
  }

  const search = filters.search?.trim();
  if (search) params.set('search', search);

  const cusDecNumber = filters.cusDecNumber?.trim();
  if (cusDecNumber) params.set('cusDecNumber', cusDecNumber);

  const tin = (filters.counterpartyTin ?? '').replace(/\s+/g, '');
  if (tin) {
    const tinKey = subscriptionType === 'Declarant' ? 'consigneeTin' : 'declarantTin';
    params.set(tinKey, tin);
  }

  if (filters.office) params.set('office', filters.office);
  if (filters.fromDate) params.set('from', filters.fromDate);
  if (filters.toDate) params.set('to', filters.toDate);

  if (onlyMine && isMineToggleVisible(tab, trackingState)) params.set('onlyMine', 'true');

  if (filters.sort) {
    params.set('sort', filters.sort);
  }

  return params;
}

// pageSize null means "not measured yet": no request is sent until it is known.
export function useCusDecList({ subId, tab, trackingState, filters, page, pageSize, subscriptionType, onlyMine = false }) {
  const [items, setItems] = useState([]);
  // Which subId the current items/totalCount belong to. Set in the same success
  // path as setItems, from the subId the request was made for (not the latest
  // prop), so callers can detect items that belong to a previous subscription.
  const [itemsSubId, setItemsSubId] = useState(null);
  const [totalCount, setTotalCount] = useState(0);
  const [containersBlocked, setContainersBlocked] = useState(false);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState(null);
  const reqIdRef = useRef(0);

  const load = useCallback(async () => {
    if (!subId || pageSize == null) return;
    const reqId = ++reqIdRef.current;
    const requestedSubId = subId;
    setLoading(true);
    setError(null);
    try {
      const params = buildListParams(subId, tab, trackingState, filters, page, pageSize, subscriptionType, onlyMine);
      const result = await getCusDecs(subId, params);
      if (reqId !== reqIdRef.current) return;
      setItems(result?.items ?? []);
      setItemsSubId(requestedSubId);
      setTotalCount(result?.totalCount ?? 0);
      setContainersBlocked(result?.containersBlocked ?? false);
    } catch (err) {
      if (reqId !== reqIdRef.current) return;
      setError(err);
    } finally {
      if (reqId === reqIdRef.current) setLoading(false);
    }
  }, [subId, tab, trackingState, filters, page, pageSize, subscriptionType, onlyMine]);

  useEffect(() => { load(); }, [load]);

  return { items, setItems, itemsSubId, totalCount, setTotalCount, containersBlocked, loading, error, refetch: load };
}

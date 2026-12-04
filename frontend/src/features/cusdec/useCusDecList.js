import { useState, useEffect, useRef, useCallback } from 'react';
import { getCusDecs } from './cusdecApi';

export function buildListParams(subId, tab, trackingState, filters, page, pageSize, subscriptionType, onlyMine) {
  const params = new URLSearchParams({ tab, page: String(page), pageSize: String(pageSize) });

  if (tab === 'tracking' && trackingState && trackingState !== 'all') {
    params.set('state', trackingState);
  }

  // Send onlyMine only when the toggle is visible (inprogress sub-tab or disclaimed tab).
  const mineVisible =
    (tab === 'tracking' && trackingState === 'inprogress') ||
    tab === 'disclaimed';
  if (onlyMine && mineVisible) params.set('onlyMine', 'true');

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

  if (filters.sort) {
    params.set('sort', filters.sort);
  }

  return params;
}

export function useCusDecList({ subId, tab, trackingState, filters, page, pageSize = 4, subscriptionType, onlyMine }) {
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
    if (!subId) return;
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

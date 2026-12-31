import { useCallback, useEffect, useRef, useState } from 'react';
import { AlertCircle, EyeOff, Inbox, RefreshCw } from 'lucide-react';
import { Button, EmptyState, Modal, Pill, useToast } from '../../../components/ui';
import { apiGet, apiPost } from '../../../lib/api';
import { colomboDateTime } from '../../../lib/colomboTime';
import { HIDDEN_REASON } from './memberFormat';

const rowKey = (row) => `${row.cusDecId}-${row.side}`;
const cusDecs = (n) => `${n} CusDec${n === 1 ? '' : 's'}`;

// The CusDecs this member acknowledged and did not complete. The Master can put them back to New.
export default function UnfinishedCusDecsTab({ memberId, memberName, activityVisible }) {
  const { addToast } = useToast();
  const [list, setList] = useState({ status: 'loading', data: null });
  const [selected, setSelected] = useState(() => new Set());
  const [confirming, setConfirming] = useState(false);
  const [saving, setSaving] = useState(false);
  const savingRef = useRef(false); // set at once, so a second click cannot send a second request
  const loadId = useRef(0);        // only the newest load may fill the list

  const load = useCallback(async () => {
    const thisLoad = ++loadId.current;
    let next;
    try {
      next = { status: 'ready', data: await apiGet(`/api/master/members/${memberId}/claims`) };
    } catch (err) {
      next = { status: err.status === 404 ? 'hidden' : 'error', data: null };
    }
    if (thisLoad !== loadId.current) return;
    setSelected(new Set());
    setList(next);
  }, [memberId]);

  useEffect(() => {
    if (!activityVisible) return undefined;
    load();
    return () => { loadId.current += 1; };
  }, [activityVisible, load]);

  const retry = () => { setList({ status: 'loading', data: null }); load(); };

  if (!activityVisible || list.status === 'hidden') {
    return <EmptyState icon={EyeOff} title="Unfinished CusDecs are hidden" message={HIDDEN_REASON} />;
  }
  if (list.status === 'loading') return <div className="mm-loading" aria-busy="true">Loading…</div>;
  if (list.status === 'error') {
    return (
      <EmptyState
        icon={AlertCircle}
        title="Couldn't load unfinished CusDecs"
        message="Something went wrong."
        action={<Button variant="secondary" icon={RefreshCw} onClick={retry}>Retry</Button>}
      />
    );
  }

  const { items: rows, totalCount } = list.data;
  if (rows.length === 0) {
    return (
      <EmptyState
        icon={Inbox}
        title="No unfinished CusDecs"
        message="CusDecs this member acknowledged for your companies and has not completed appear here."
      />
    );
  }

  const count = selected.size;
  const allSelected = count === rows.length;

  const toggle = (key) => setSelected((prev) => {
    const next = new Set(prev);
    if (!next.delete(key)) next.add(key);
    return next;
  });

  const closeDialog = () => { if (!savingRef.current) setConfirming(false); };

  const release = async () => {
    if (savingRef.current) return;
    savingRef.current = true;
    setSaving(true);
    try {
      const items = rows.filter((r) => selected.has(rowKey(r)))
        .map(({ cusDecId, side, claimedAt }) => ({ cusDecId, side, claimedAt }));
      const { released, notReleased } = await apiPost(`/api/master/members/${memberId}/claims/release`, { items });
      if (released > 0) {
        const next = released === 1 ? 'Another member can acknowledge it now.' : 'Other members can acknowledge them now.';
        addToast({ message: `${cusDecs(released)} released. ${next}` });
      }
      if (notReleased > 0) {
        addToast({ type: 'error', message: `${cusDecs(notReleased)} not released, because ${notReleased === 1 ? 'it' : 'they'} changed since this list was loaded.` });
      }
    } catch {
      addToast({ type: 'error', message: "Couldn't finish the release. The list shows what is still unfinished." });
    }
    setConfirming(false);
    // Always read the list again: the count changes, and the next ones move up when there are over 200.
    await load();
    savingRef.current = false;
    setSaving(false);
  };

  return (
    <>
      <div className="mm-claims__bar">
        <label className="mm-claims__all">
          <input
            type="checkbox"
            className="mm-check"
            checked={allSelected}
            ref={(el) => { if (el) el.indeterminate = count > 0 && !allSelected; }}
            onChange={() => setSelected(allSelected ? new Set() : new Set(rows.map(rowKey)))}
            disabled={saving}
          />
          Select all
        </label>
        <span className="mm-count" role="status">
          {totalCount > rows.length ? `Oldest ${rows.length} of ${totalCount}` : `${totalCount} unfinished`}
        </span>
        <Button size="sm" disabled={count === 0 || saving} onClick={() => setConfirming(true)}>
          {`Release selected (${count})`}
        </Button>
      </div>

      <ul className="mm-claims">
        {rows.map((r) => (
          <li key={rowKey(r)}>
            <label className="mm-claim">
              <input
                type="checkbox"
                className="mm-check"
                checked={selected.has(rowKey(r))}
                onChange={() => toggle(rowKey(r))}
                disabled={saving}
              />
              <span className="mm-claim__text">
                <span className="mm-claim__number">{r.cusDecNumber || `#${r.cusDecId}`}</span>
                <span className="mm-muted">
                  {r.companyName} · {r.side} side
                  {r.claimedAt && ` · Acknowledged ${colomboDateTime(r.claimedAt)}`}
                </span>
              </span>
              {r.outcome && <Pill tone={r.outcome === 'Exited' ? 'green' : 'grey'}>{r.outcome}</Pill>}
            </label>
          </li>
        ))}
      </ul>

      <Modal
        open={confirming}
        onClose={closeDialog}
        title={`Release ${cusDecs(count)}?`}
        size="sm"
        footer={(
          <div className="mm-claims__actions">
            <Button variant="secondary" onClick={closeDialog} disabled={saving}>Cancel</Button>
            <Button onClick={release} disabled={saving}>{saving ? 'Releasing…' : 'Release'}</Button>
          </div>
        )}
      >
        <p className="mm-claims__note">
          They go back to New, so any member with access can acknowledge them. {memberName} gets a notification.
        </p>
      </Modal>
    </>
  );
}

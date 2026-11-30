import { useEffect, useRef, useState } from 'react';
import {
  AlertCircle, ArrowRight, Box, Building2, Check, Copy, FileText, RefreshCw,
} from 'lucide-react';
import { motion, useReducedMotion } from 'motion/react';
import Modal from '../../components/ui/Modal';
import { Button } from '../../components/ui';
import { formatDate, formatDatetime } from '../cusdec/formatHelpers';
import { isGateError } from '../cusdec/errorMessages';
import { getContainerDetail, getContainerHistory } from './containersApi';
import { getDestinationColor } from './destinationColors';

const TABS = [
  { key: 'details',  label: 'Details' },
  { key: 'tracking', label: 'Tracking' },
];

// Invoice value — same 2-decimal formatter CusDec Details uses (CusDecModal.jsx
// _moneyFmt), copied here so CusDecModal is left untouched.
const _moneyFmt = new Intl.NumberFormat('en-US', {
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});

function formatInvoiceLkr(val) {
  if (val == null) return '—';
  const n = Number(val);
  return isNaN(n) ? '—' : `LKR ${_moneyFmt.format(n)}`;
}

// Country-name helper — same approach as CusDecModal (fmtCountry): a 2-letter
// region code becomes its English name, otherwise the raw value is shown.
const _countryNames = (() => {
  try { return new Intl.DisplayNames(['en'], { type: 'region' }); } catch { return null; }
})();

function fmtCountry(code) {
  if (!code) return '—';
  const upper = code.toUpperCase();
  if (upper.length !== 2 || !_countryNames) return code;
  try { return _countryNames.of(upper) ?? code; } catch { return code; }
}

// An export declaration — full declaration codes are IM* (import) / EX* (export),
// mirroring the Sad_Type prefix logic in AsycudaSyncService. Local data only
// carries "IM4", so the export branch is unverified against real data.
function isExportCusDec(cusDecType) {
  return !!cusDecType && cusDecType.trim().toUpperCase().startsWith('EX');
}

// Green / Red / Yellow get their tone; everything else is neutral (grey).
function channelTone(ch) {
  switch (ch?.trim().toLowerCase()) {
    case 'green':  return 'green';
    case 'red':    return 'red';
    case 'yellow': return 'amber';
    default:       return 'grey';
  }
}

// Split the shared formatDatetime output ("18 Nov 2026, 14:05") into its date
// and time parts, so grouping/labels stay consistent with that helper.
function splitDatetime(iso) {
  const full = formatDatetime(iso); // "—" when iso is null
  const i = full.indexOf(', ');
  if (i === -1) return { date: full, time: '' };
  return { date: full.slice(0, i), time: full.slice(i + 2) };
}

export default function ContainerModal({ popup, subId, onClose, onGate }) {
  // Keep the last payload so content stays rendered through the exit animation
  // (the Modal is always mounted so focus returns to the opener and the exit
  // animation plays). `open` is derived from the subId stamped at open time:
  // when the subscription switches, popup.subId no longer matches and it closes.
  const [lastPopup, setLastPopup] = useState(null);
  useEffect(() => { if (popup) setLastPopup(popup); }, [popup]);
  const displayed = popup ?? lastPopup;

  const open            = !!popup && popup.subId === subId;
  const containerId     = displayed?.containerId ?? null;
  const containerNumber = displayed?.containerNumber ?? null;
  const cusDecNumber    = displayed?.cusDecNumber ?? null;
  const cusDecDate      = displayed?.cusDecDate ?? null;

  const shouldReduce = useReducedMotion();

  const [activeTab, setActiveTab]     = useState('details');
  const [detailState, setDetailState] = useState({ status: 'idle', data: null });
  const [trackState, setTrackState]   = useState({ status: 'idle', data: null });
  const [copied, setCopied]           = useState(false);
  const ctrlsRef   = useRef({ detail: null, track: null });
  const copyTimerRef = useRef(null);

  // Each open sets a fresh popup object → adopt its initial tab.
  useEffect(() => {
    if (!popup) return;
    setActiveTab(popup.kind === 'track' ? 'tracking' : 'details');
  }, [popup]);

  // Reset per open, not per containerId. Each open creates a fresh popup object,
  // so keying on `popup` means reopening the same container — including after a
  // subscription switch — refetches both tabs. Abort both in-flight requests and
  // clear both tabs' data; a late response for the previous open fails the
  // signal.aborted check and is ignored. Skip the null (close) so the last
  // payload stays rendered through the modal's exit animation.
  useEffect(() => {
    if (!popup) return;
    ctrlsRef.current.detail?.abort();
    ctrlsRef.current.track?.abort();
    ctrlsRef.current = { detail: null, track: null };
    setDetailState({ status: 'idle', data: null });
    setTrackState({ status: 'idle', data: null });
    setCopied(false);
  }, [popup]);

  // Detail fetch — needed for the header chips on BOTH tabs, so it runs on open
  // regardless of the active tab. Keyed on containerId; a late response for a
  // previous container fails the signal.aborted check and is dropped.
  useEffect(() => {
    if (!open || !containerId || !subId) return;
    if (detailState.status !== 'idle') return;

    const ctrl = new AbortController();
    ctrlsRef.current.detail?.abort();
    ctrlsRef.current.detail = ctrl;
    setDetailState({ status: 'loading', data: null });

    getContainerDetail(subId, containerId)
      .then((data) => {
        if (ctrl.signal.aborted) return;
        setDetailState({ status: 'success', data });
      })
      .catch((err) => {
        if (ctrl.signal.aborted) return;
        if (err.status === 404) setDetailState({ status: 'notfound', data: null });
        else if (err.status === 403 && isGateError(err.code)) onGate(err.code);
        else setDetailState({ status: 'error', data: null });
      });
  }, [open, subId, containerId, detailState.status, onGate]);

  // Tracking fetch — only when the Tracking tab is active, once per open. Its
  // own controller + state mean a Track response can never land under Details,
  // and vice versa; a container switch aborts it via the reset effect above.
  useEffect(() => {
    if (!open || activeTab !== 'tracking' || !containerId || !subId) return;
    if (trackState.status !== 'idle') return;

    const ctrl = new AbortController();
    ctrlsRef.current.track?.abort();
    ctrlsRef.current.track = ctrl;
    setTrackState({ status: 'loading', data: null });

    getContainerHistory(subId, containerId)
      .then((data) => {
        if (ctrl.signal.aborted) return;
        setTrackState({ status: 'success', data });
      })
      .catch((err) => {
        if (ctrl.signal.aborted) return;
        if (err.status === 404) setTrackState({ status: 'notfound', data: null });
        else if (err.status === 403 && isGateError(err.code)) onGate(err.code);
        else setTrackState({ status: 'error', data: null });
      });
  }, [open, activeTab, subId, containerId, trackState.status, onGate]);

  useEffect(() => () => clearTimeout(copyTimerRef.current), []);

  async function copyNumber() {
    if (!containerNumber) return;
    try { await navigator.clipboard?.writeText(containerNumber); } catch { /* ignore */ }
    setCopied(true);
    clearTimeout(copyTimerRef.current);
    copyTimerRef.current = setTimeout(() => setCopied(false), 1500);
  }

  function handleTabKeyDown(e, currentKey) {
    const keys = TABS.map((t) => t.key);
    const idx = keys.indexOf(currentKey);
    let newIdx = -1;
    if (e.key === 'ArrowRight') newIdx = (idx + 1) % keys.length;
    else if (e.key === 'ArrowLeft') newIdx = (idx - 1 + keys.length) % keys.length;
    else if (e.key === 'Home') newIdx = 0;
    else if (e.key === 'End') newIdx = keys.length - 1;
    else if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); setActiveTab(currentKey); return; }
    else return;
    e.preventDefault();
    document.getElementById(`ctm-tab-${keys[newIdx]}`)?.focus();
  }

  const titleNode = (
    <span className="ctm-title">
      <span className="ctm-title__num" title={containerNumber || undefined}>{containerNumber || '—'}</span>
      {containerNumber && (
        <button
          type="button"
          className="ctm-copy"
          aria-label="Copy container number"
          onClick={copyNumber}
        >
          {copied ? <Check size={14} aria-hidden="true" /> : <Copy size={14} aria-hidden="true" />}
        </button>
      )}
      {copied && <span className="ctm-copied" role="status" aria-live="polite">Copied</span>}
    </span>
  );

  // Subtitle slot carries the CusDec reference AND the header chips, so the chips
  // render inside the Modal header block (under the subtitle, above the divider)
  // without touching the shared Modal. Everything here is phrasing content so it
  // stays valid inside the Modal's subtitle <p>. HeaderChips returns null on
  // error/notfound (no skeleton), leaving just the reference line.
  const subtitleText = cusDecNumber
    ? `CusDec ${cusDecNumber}${cusDecDate ? ` · ${formatDate(cusDecDate)}` : ''}`
    : null;
  const showChips = detailState.status === 'loading'
    || detailState.status === 'idle'
    || detailState.status === 'success';
  const subtitle = (subtitleText || showChips) ? (
    <>
      {subtitleText && <span className="ctm-sub__text">{subtitleText}</span>}
      <HeaderChips detailState={detailState} />
    </>
  ) : undefined;

  const headerTabs = (
    <div className="cdm-tabs" role="tablist" aria-label="Container sections">
      {TABS.map(({ key, label }) => {
        const isActive = activeTab === key;
        return (
          <button
            key={key}
            type="button"
            role="tab"
            id={`ctm-tab-${key}`}
            aria-selected={isActive}
            aria-controls={`ctm-panel-${key}`}
            tabIndex={isActive ? 0 : -1}
            className={`cdm-tab${isActive ? ' cdm-tab--active' : ''}`}
            onClick={() => setActiveTab(key)}
            onKeyDown={(e) => handleTabKeyDown(e, key)}
          >
            {isActive && !shouldReduce && (
              <motion.span
                layoutId="ctm-tab-bg"
                className="cdm-tab__bg"
                aria-hidden="true"
                transition={{ type: 'spring', stiffness: 500, damping: 50 }}
              />
            )}
            <span className="cdm-tab__text">{label}</span>
          </button>
        );
      })}
    </div>
  );

  return (
    <Modal
      open={open}
      onClose={onClose}
      title={titleNode}
      subtitle={subtitle}
      size="lg"
      fixedHeight
      tabs={headerTabs}
    >
      {displayed && (
        <div
          role="tabpanel"
          id={`ctm-panel-${activeTab}`}
          aria-labelledby={`ctm-tab-${activeTab}`}
        >
          {activeTab === 'details'
            ? <DetailsTab state={detailState} onRetry={() => setDetailState({ status: 'idle', data: null })} />
            : <TrackingTab state={trackState} onRetry={() => setTrackState({ status: 'idle', data: null })} />}
        </div>
      )}
    </Modal>
  );
}

// ── Header chips ───────────────────────────────────────────────────────────

function DestinationBadge({ status }) {
  return (
    <span className="ct-status-badge">
      <span
        className="ct-dest-dot"
        style={{ backgroundColor: getDestinationColor(status) }}
        aria-hidden="true"
      />
      <span className="ct-status-badge__text">{status || '—'}</span>
    </span>
  );
}

function HeaderChips({ detailState }) {
  if (detailState.status === 'loading' || detailState.status === 'idle') {
    return (
      <span className="ctm-chips" aria-hidden="true">
        <span className="cdm-skel cdm-skel--pill" />
        <span className="cdm-skel cdm-skel--pill" />
      </span>
    );
  }
  if (detailState.status !== 'success') return null;

  const d = detailState.data;
  return (
    <span className="ctm-chips">
      <DestinationBadge status={d.currentStatus} />
      {d.channel && (
        <span className={`cdm-channel-chip cdm-channel-chip--${channelTone(d.channel)}`}>
          {d.channel} channel
        </span>
      )}
    </span>
  );
}

// ── Shared state blocks ──────────────────────────────────────────────────────

function NotFoundBlock() {
  return (
    <div className="cdm-state-block">
      <p className="cdm-state-block__text">Container not found or unavailable.</p>
    </div>
  );
}

function ErrorBlock({ onRetry }) {
  return (
    <div className="cdm-state-block cdm-state-block--error">
      <AlertCircle size={20} aria-hidden="true" className="cdm-state-block__icon" />
      <p className="cdm-state-block__text">Something went wrong.</p>
      <Button variant="secondary" icon={RefreshCw} onClick={onRetry}>Retry</Button>
    </div>
  );
}

// ── Details tab ───────────────────────────────────────────────────────────────

function CardShell({ icon, title, children }) {
  return (
    <section className="cdm-card">
      <div className="cdm-card__head">
        <span className="cdm-card__icon" aria-hidden="true">{icon}</span>
        <h3 className="cdm-card__title">{title}</h3>
      </div>
      <div className="cdm-card__body">{children}</div>
    </section>
  );
}

// A field cell — label stacked above its value. The grid lays the cells out in
// columns (ctm-field-grid), so a 4-field card is one row wide / two rows narrow,
// never a lone field on its own row.
function Field({ label, children }) {
  return (
    <div className="ctm-field">
      <dt className="ctm-field__label">{label}</dt>
      <dd className="ctm-field__value">{children}</dd>
    </div>
  );
}

function Tile({ label, value }) {
  return (
    <div className="cdm-stat-tile">
      <span className="cdm-stat-tile__label">{label}</span>
      <div className="cdm-stat-tile__value">{value}</div>
    </div>
  );
}

function PartyBlock({ label, name, tin }) {
  return (
    <div className="cdm-party-block">
      <span className="cdm-party-block__label">{label}</span>
      <span className="cdm-party-block__name">{name || '—'}</span>
      {tin && <span className="cdm-party-block__tin">TIN {tin}</span>}
    </div>
  );
}

function DetailsTab({ state, onRetry }) {
  if (state.status === 'loading' || state.status === 'idle') return <DetailsSkeleton />;
  if (state.status === 'notfound') return <NotFoundBlock />;
  if (state.status === 'error') return <ErrorBlock onRetry={onRetry} />;

  const d = state.data;
  const exporter = isExportCusDec(d.cusDecType);

  return (
    <div className="cdm-detail ctm-detail">
      <div className="cdm-stat-tiles">
        <Tile label="Container pass date" value={formatDate(d.arrivalDate)} />
        <Tile label="Terminal" value={d.location || '—'} />
        {d.containerPassNumber > 0 && (
          <Tile label="Container pass number" value={d.containerPassNumber} />
        )}
      </div>

      <CardShell icon={<Box size={15} />} title="Container">
        <dl className="ctm-field-grid">
          <Field label="Type">{d.type || '—'}</Field>
          {d.size && <Field label="Size">{d.size}</Field>}
          <Field label="Vessel">{d.vessel || '—'}</Field>
          {d.voyage && <Field label="Voyage">{d.voyage}</Field>}
        </dl>
      </CardShell>

      <CardShell icon={<Building2 size={15} />} title="Parties">
        <div className="cdm-parties-row">
          <PartyBlock label="Declarant" name={d.declarantName} tin={d.declarantTin} />
          <ArrowRight size={16} className="cdm-parties-arrow" aria-hidden="true" />
          <PartyBlock
            label={exporter ? 'Exporter' : 'Consignee'}
            name={d.consigneeName}
            tin={d.consigneeTin}
          />
        </div>
      </CardShell>

      <CardShell icon={<FileText size={15} />} title="CusDec">
        <dl className="ctm-field-grid">
          <Field label="Type">{d.cusDecType || '—'}</Field>
          <Field label="B/L number"><span className="ctm-mono">{d.blNumber || '—'}</span></Field>
          <Field label="Origin">{fmtCountry(d.origin)}</Field>
          <Field label="Invoice value">{formatInvoiceLkr(d.invoiceValue)}</Field>
        </dl>
      </CardShell>
    </div>
  );
}

function DetailsSkeleton() {
  return (
    <div className="cdm-detail ctm-detail" aria-busy="true" aria-label="Loading container">
      <div className="cdm-stat-tiles">
        {Array.from({ length: 3 }, (_, i) => (
          <div key={i} className="cdm-stat-tile">
            <div className="cdm-skel cdm-skel--label" />
            <div className="cdm-skel cdm-skel--card-title" style={{ marginTop: 6 }} />
          </div>
        ))}
      </div>
      {Array.from({ length: 2 }, (_, i) => (
        <div key={i} className="cdm-card">
          <div className="cdm-card__head">
            <div className="cdm-skel cdm-skel--icon-sq" />
            <div className="cdm-skel cdm-skel--card-title" style={{ width: 120 }} />
          </div>
          <div className="cdm-card__body">
            <div className="cdm-skel cdm-skel--card-body" />
          </div>
        </div>
      ))}
    </div>
  );
}

// ── Tracking tab ──────────────────────────────────────────────────────────────

// Group rows into ordered day buckets. Rows arrive newest-first with nulls last
// (API order), so the "No date" bucket naturally ends up last.
function groupByDay(rows) {
  const groups = [];
  const byKey = new Map();
  for (const r of rows) {
    const hasDate = !!r.statusDateTime;
    const key = hasDate ? splitDatetime(r.statusDateTime).date : '__nodate__';
    const label = hasDate ? key : 'No date';
    let g = byKey.get(key);
    if (!g) { g = { key, label, rows: [] }; byKey.set(key, g); groups.push(g); }
    g.rows.push(r);
  }
  return groups;
}

function TrackingTab({ state, onRetry }) {
  if (state.status === 'loading' || state.status === 'idle') return <TrackSkeleton />;
  if (state.status === 'notfound') return <NotFoundBlock />;
  if (state.status === 'error') return <ErrorBlock onRetry={onRetry} />;

  // API returns newest first, nulls last — keep the order, don't re-sort.
  const rows = state.data?.rows ?? [];

  if (rows.length === 0) {
    return (
      <div className="cdm-state-block">
        <p className="cdm-state-block__text">No status history yet</p>
      </div>
    );
  }

  const latest = rows[0];
  const latestText = latest.description || latest.status || '—';
  const groups = groupByDay(rows);

  return (
    <div className="cdm-detail ctm-track-detail">
      <section className="cdm-card">
        <div className="cdm-card__body ctm-track">
          <div className="ctm-track-summary">
            <span className="ctm-track-summary__latest">Latest: {latestText}</span>
            <span className="ctm-track-summary__count">
              {rows.length} event{rows.length !== 1 ? 's' : ''}
            </span>
          </div>

          {groups.map((g, gi) => (
            <div className="ctm-track-group" key={g.key}>
              <div className="ctm-track-group__day">{g.label}</div>
              <ol className="ctm-track-list">
                {g.rows.map((r, ri) => (
                  <EventRow key={`${gi}-${ri}`} row={r} isLatest={gi === 0 && ri === 0} />
                ))}
              </ol>
            </div>
          ))}
        </div>
      </section>
    </div>
  );
}

function EventRow({ row, isLatest }) {
  const hasDesc = !!row.description;
  const main = hasDesc ? row.description : (row.status || '—');
  const time = row.statusDateTime ? splitDatetime(row.statusDateTime).time : '';
  return (
    <li className={`ctm-event${isLatest ? ' ctm-event--latest' : ''}`}>
      <span className={`ctm-event__dot${isLatest ? ' ctm-event__dot--latest' : ''}`} aria-hidden="true" />
      <div className="ctm-event__body">
        <div className="ctm-event__main-row">
          <span className="ctm-event__main">
            {main}
            {isLatest && <span className="ctm-event__tag">Latest</span>}
          </span>
          {time && <span className="ctm-event__time">{time}</span>}
        </div>
        {hasDesc && row.status && <span className="ctm-event__code">{row.status}</span>}
      </div>
    </li>
  );
}

function TrackSkeleton() {
  return (
    <div className="cdm-detail ctm-track-detail" aria-busy="true" aria-label="Loading status history">
      <section className="cdm-card">
        <div className="cdm-card__body ctm-track">
          <div className="ctm-track-summary">
            <div className="cdm-skel cdm-skel--label" style={{ width: 160 }} />
          </div>
          <div className="ctm-track-group">
            <div className="cdm-skel cdm-skel--label" style={{ width: 90, marginBottom: 10 }} />
            <ol className="ctm-track-list">
              {Array.from({ length: 4 }, (_, i) => (
                <li key={i} className="ctm-event">
                  <span className="ctm-event__dot ctm-event__dot--skel" aria-hidden="true" />
                  <div className="ctm-event__body">
                    <div className="cdm-skel cdm-skel--timeline-label" />
                    <div className="cdm-skel cdm-skel--timeline-date" />
                  </div>
                </li>
              ))}
            </ol>
          </div>
        </div>
      </section>
    </div>
  );
}

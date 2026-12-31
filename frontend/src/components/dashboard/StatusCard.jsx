import { Card } from '../ui';
import Skeleton from './Skeleton';
import { countOf, formatNumber, sharesOf } from './format';

const DEFAULT_ROWS = (c) => [
  { label: 'Processing', value: c.processing ?? 0, tone: 'blue' },
  { label: 'Exited',     value: c.exited     ?? 0, tone: 'green' },
  { label: 'Cancelled',  value: c.cancelled  ?? 0, tone: 'grey' },
];

// StatusCard — the total, one bar split by status, then a row per status: a dot in the
// status colour and its name on the left, the number and its share on the right. The API counts each
// CusDec under one status only, so the rows add up to the total.
// Rows are Processing / Exited / Cancelled unless the caller supplies its own.
// Pass `rows` (array of {label, value, tone}) to override the default
// Master layout. `counts` is used only when `rows` is omitted.
export default function StatusCard({ counts, rows: rowsProp, loading }) {
  const c = counts ?? {};
  const rows = rowsProp ?? DEFAULT_ROWS(c);
  const total = rows.reduce((sum, r) => sum + r.value, 0);
  const shares = sharesOf(rows.map((r) => r.value));

  return (
    <Card title="Declaration status">
      {loading ? (
        <>
          <Skeleton h={20} w={100} />
          <Skeleton h={14} radius={999} style={{ margin: '10px 0 6px' }} />
          <div className="dash-status">
            {rows.map((r) => (
              <div className="dash-status__row" key={r.label}>
                <Skeleton h={14} w={110} />
                <Skeleton h={20} w={36} />
              </div>
            ))}
          </div>
        </>
      ) : (
        <>
          <p className="dash-status__total">{countOf(total, 'CusDec')}</p>
          {total > 0 && (
            <div className="dash-status__bar" aria-hidden="true">
              {rows.filter((r) => r.value > 0).map((r) => (
                <span key={r.label} className={`dash-tone--${r.tone}`} style={{ flexGrow: r.value }} />
              ))}
            </div>
          )}
          <dl className="dash-status">
            {rows.map((r, i) => (
              <div className="dash-status__row" key={r.label}>
                <dt className="dash-status__label">
                  <span className={`dash-status__dot dash-tone--${r.tone}`} aria-hidden="true" />
                  {r.label}
                </dt>
                <dd className="dash-status__value">
                  <span className="dash-status__num">{formatNumber(r.value)}</span>
                  {total > 0 && <span className="dash-status__share">{shares[i]}%</span>}
                </dd>
              </div>
            ))}
          </dl>
        </>
      )}
    </Card>
  );
}

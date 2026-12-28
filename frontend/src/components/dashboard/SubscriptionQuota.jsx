import { useNavigate } from 'react-router-dom';
import { AlertCircle, BadgeCheck, RefreshCw } from 'lucide-react';
import { Card, EmptyState, Button, Pill } from '../ui';
import CardLink from './CardLink';
import Skeleton from './Skeleton';
import { countOf, daysUntil, formatNumber } from './format';
import { colomboDateTime } from '../../lib/colomboTime';

const MAX_ITEMS = 2;
const EXPIRES_SOON_DAYS = 30;

function MiniTiles({ counts }) {
  const tiles = [
    { label: 'Pending', value: counts?.pending ?? 0 },
    { label: 'Active', value: counts?.active ?? 0 },
    { label: 'Expired', value: counts?.expired ?? 0 },
  ];
  return (
    <div className="dash-quota__tiles">
      {tiles.map((t) => (
        <div className="dash-quota__tile" key={t.label}>
          <div className="dash-quota__tile-num">{formatNumber(t.value)}</div>
          <div className="dash-quota__tile-label">{t.label}</div>
        </div>
      ))}
    </div>
  );
}

function daysLeftText(days) {
  return days === 0 ? 'Last day' : `${countOf(days, 'day')} left`;
}

// Up to two active subscriptions, the one that expires first at the top.
function ActiveList({ subscriptions }) {
  const sorted = [...subscriptions].sort((a, b) => new Date(a.expiryDate) - new Date(b.expiryDate));
  const more = sorted.length - MAX_ITEMS;

  return (
    <>
      <ul className="dash-quota__sub-list">
        {sorted.slice(0, MAX_ITEMS).map((s) => {
          const days = daysUntil(s.expiryDate);
          return (
            <li className="dash-quota__sub-item" key={s.memberSubscriptionId}>
              <div className="dash-quota__sub-text">
                <span className="dash-quota__sub-company" title={s.companyName}>{s.companyName}</span>
                <span className="dash-quota__sub-meta">{s.subscriptionType}</span>
              </div>
              <div className="dash-quota__sub-end">
                <span className="dash-quota__sub-meta">Expires {colomboDateTime(s.expiryDate, false)}</span>
                {days <= EXPIRES_SOON_DAYS && <Pill tone="amber">{daysLeftText(days)}</Pill>}
              </div>
            </li>
          );
        })}
      </ul>
      {more > 0 && <p className="dash-quota__more">+{formatNumber(more)} more</p>}
    </>
  );
}

// SubscriptionQuota (member only) — "Subscriptions": Pending/Active/Expired tiles, then the
// active subscriptions. `counts` comes from the dashboard summary. `list` is the result of
// useDashboardSummary for /api/member/subscriptions: the summary itself names only the
// subscription that expires first, and both use the same rule for "active".
export default function SubscriptionQuota({ counts, list, loading }) {
  const navigate = useNavigate();

  if (loading) {
    return (
      <Card title="Subscriptions">
        <div className="dash-quota__tiles">
          {[0, 1, 2].map((i) => <Skeleton key={i} h={41} radius={8} />)}
        </div>
        <Skeleton h={48} radius={8} />
      </Card>
    );
  }

  const active = counts?.active ?? 0;
  const pending = counts?.pending ?? 0;

  return (
    <Card title="Subscriptions">
      <MiniTiles counts={counts} />

      {active > 0 && (
        <>
          {list.status === 'loading' && (
            <div className="dash-skel-list">
              {Array.from({ length: Math.min(active, MAX_ITEMS) }, (_, i) => <Skeleton key={i} h={48} radius={8} />)}
            </div>
          )}
          {list.status === 'error' && (
            <div className="dash-quota__error" role="alert">
              <AlertCircle size={16} aria-hidden="true" />
              <span>Couldn’t load the list.</span>
              <Button variant="secondary" size="sm" icon={RefreshCw} onClick={list.reload}>Retry</Button>
            </div>
          )}
          {list.status === 'ready' && <ActiveList subscriptions={list.summary ?? []} />}
          <CardLink to="/member/subscriptions">View all subscriptions</CardLink>
        </>
      )}

      {active === 0 && (
        <>
          <div className="dash-card-empty">
            <EmptyState
              icon={BadgeCheck}
              title="No active subscriptions"
              message={pending > 0
                ? `${countOf(pending, 'request')} awaiting approval.`
                : 'Request a subscription to a company to start tracking CusDecs.'}
              className="dash-empty--compact"
              action={pending > 0 ? undefined : (
                <Button onClick={() => navigate('/member/requests/new')}>
                  Request a subscription
                </Button>
              )}
            />
          </div>
          {pending > 0 && <CardLink to="/member/requests">View requests</CardLink>}
        </>
      )}
    </Card>
  );
}

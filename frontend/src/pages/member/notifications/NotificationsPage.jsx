import { useState, useEffect, useCallback } from 'react';
import {
  Bell, CheckCheck, AlertCircle, RefreshCw, Info, CheckCircle2, AlertTriangle,
} from 'lucide-react';
import { Button, Card, EmptyState, PageTransition, DotPagination } from '../../../components/ui';
import { useToast } from '../../../components/ui/Toast';
import { usePortalData } from '../../../components/portal/portalChrome';
import { apiGet, apiPost } from '../../../lib/api';
import { relativeTime, colomboDateTime, groupLabel } from '../../../lib/colomboTime';
import './notifications.css';

// NotificationType enum (0 Info, 1 Success, 2 Warning, 3 Danger) → the icon and
// tone shown at the left of a row. The type is carried by this icon's colour, so
// the only dot on a row is the unread indicator (rendered solely when !isSeen).
const TYPES = [
  { tone: 'info', Icon: Info, label: 'Information' },
  { tone: 'success', Icon: CheckCircle2, label: 'Success' },
  { tone: 'warning', Icon: AlertTriangle, label: 'Warning' },
  { tone: 'danger', Icon: AlertCircle, label: 'Alert' },
];

const PAGE_SIZE = 20;

export default function NotificationsPage({ portal = 'member' }) {
  const { addToast } = useToast();
  const { refreshUnread } = usePortalData();
  const base = `/api/${portal}/notifications`;

  const [page, setPage] = useState(1);
  const [data, setData] = useState(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState(false);
  const [marking, setMarking] = useState(false);

  const load = useCallback(async (p) => {
    setLoading(true);
    setError(false);
    try {
      const result = await apiGet(`${base}?page=${p}&pageSize=${PAGE_SIZE}`);
      setData(result);
    } catch {
      setError(true);
    } finally {
      setLoading(false);
    }
  }, [base]);

  useEffect(() => { load(page); }, [page, load]);

  const unread = data?.unreadCount ?? 0;

  async function handleMarkAll() {
    setMarking(true);
    try {
      await apiPost(`${base}/mark-all-read`, {});
      await load(page);
      refreshUnread(); // clear the header bell dot on this same route
      addToast({ type: 'success', message: 'All notifications marked as read.' });
    } catch {
      addToast({ type: 'error', message: 'Could not mark notifications as read. Please try again.' });
    } finally {
      setMarking(false);
    }
  }

  const items = data?.items ?? [];

  // Group the current page by Colombo day (Today / Yesterday / Earlier).
  const groups = [];
  for (const n of items) {
    const label = groupLabel(n.notificationDateTime);
    let group = groups.find((g) => g.label === label);
    if (!group) { group = { label, items: [] }; groups.push(group); }
    group.items.push(n);
  }

  return (
    <PageTransition>
      <div className="notif-stack">
        <div className="notif-toolbar">
          <p className="notif-toolbar__count">
            {unread > 0 ? `${unread} unread` : 'You’re all caught up'}
          </p>
          <Button
            variant="secondary"
            size="sm"
            icon={CheckCheck}
            disabled={unread === 0 || marking || loading}
            onClick={handleMarkAll}
          >
            Mark all as read
          </Button>
        </div>

        <Card padding={false}>
          {loading ? (
            <div className="notif-skeletons">
              {[0, 1, 2, 3, 4].map((i) => <div key={i} className="notif-skeleton" />)}
            </div>
          ) : error ? (
            <div className="notif-state">
              <EmptyState
                icon={AlertCircle}
                title="Couldn’t load notifications"
                message="Something went wrong while loading your notifications."
                action={<Button variant="secondary" size="sm" icon={RefreshCw} onClick={() => load(page)}>Retry</Button>}
              />
            </div>
          ) : items.length === 0 ? (
            <div className="notif-state">
              <EmptyState
                icon={Bell}
                title="No notifications yet"
                message="Updates about your declarations and subscriptions will appear here."
              />
            </div>
          ) : (
            <div className="notif-list">
              {groups.map((group) => (
                <div key={group.label} className="notif-group">
                  <div className="notif-group__label">{group.label}</div>
                  {group.items.map((n) => {
                    const type = TYPES[n.notificationType] ?? TYPES[0];
                    const { Icon } = type;
                    return (
                      <div
                        key={n.id}
                        className={`notif-row${n.isSeen ? '' : ' notif-row--unread'}`}
                      >
                        <Icon className={`notif-row__icon notif-row__icon--${type.tone}`} size={18} aria-label={type.label} />
                        <div className="notif-row__body">
                          <div className="notif-row__title">{n.title || 'Notification'}</div>
                          {n.message && <div className="notif-row__msg">{n.message}</div>}
                          <time className="notif-row__time" dateTime={n.notificationDateTime} title={colomboDateTime(n.notificationDateTime)}>
                            {relativeTime(n.notificationDateTime)}
                          </time>
                        </div>
                        {!n.isSeen && <span className="notif-row__unread" aria-label="Unread" />}
                      </div>
                    );
                  })}
                </div>
              ))}
            </div>
          )}
        </Card>

        {!loading && !error && (
          <DotPagination
            page={page}
            totalCount={data?.totalCount ?? 0}
            pageSize={PAGE_SIZE}
            onPageChange={setPage}
          />
        )}
      </div>
    </PageTransition>
  );
}

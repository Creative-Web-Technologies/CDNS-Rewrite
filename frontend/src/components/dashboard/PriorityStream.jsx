import { Bell } from 'lucide-react';
import { Card, EmptyState } from '../ui';
import CardLink from './CardLink';
import Skeleton from './Skeleton';
import { formatTimeAgo } from './format';
import { colomboDateTime } from '../../lib/colomboTime';

const MAX_ITEMS = 3;

// PriorityStream — "Recent notifications": the member/master's three most recent ones.
// Unread shows as a dot, a bold title and the word "Unread" for screen readers. Long text
// is cut by CSS only, so screen readers get all of it and it shows on hover.
export default function PriorityStream({ notifications, portal, loading }) {
  const items = (notifications ?? []).slice(0, MAX_ITEMS);

  return (
    <Card title="Recent notifications">
      {loading ? (
        <div className="dash-skel-list">
          {[0, 1, 2].map((i) => <Skeleton key={i} h={40} radius={8} />)}
        </div>
      ) : items.length === 0 ? (
        <div className="dash-card-empty">
          <EmptyState
            icon={Bell}
            title="No notifications yet"
            message="Updates about your CusDecs and subscriptions will appear here."
            className="dash-empty--compact"
          />
        </div>
      ) : (
        <>
          <ul className="dash-notes">
            {items.map((n) => {
              const fullDate = colomboDateTime(n.createdAt);
              return (
                <li key={n.id} className={`dash-notes__item${n.isSeen ? '' : ' dash-notes__item--unread'}`}>
                  <div className="dash-notes__head">
                    {!n.isSeen && (
                      <>
                        <span className="dash-notes__dot" aria-hidden="true" />
                        <span className="sr-only">Unread:</span>
                      </>
                    )}
                    <span className="dash-notes__title" title={n.title || undefined}>{n.title || 'Notification'}</span>
                    <time className="dash-notes__time" dateTime={n.createdAt} title={fullDate}>
                      <span aria-hidden="true">{formatTimeAgo(n.createdAt)}</span>
                      <span className="sr-only">{fullDate}</span>
                    </time>
                  </div>
                  {n.message && <p className="dash-notes__msg" title={n.message}>{n.message}</p>}
                </li>
              );
            })}
          </ul>
          <CardLink to={`/${portal}/notifications`}>View all notifications</CardLink>
        </>
      )}
    </Card>
  );
}

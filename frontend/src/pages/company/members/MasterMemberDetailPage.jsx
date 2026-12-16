import { useState, useEffect, useContext } from 'react';
import { useNavigate, Navigate } from 'react-router-dom';
import { AnimatePresence, motion, useReducedMotion } from 'motion/react';
import { ArrowLeft, AlertCircle, RefreshCw, BadgeCheck, LogIn, Activity as ActivityIcon, ShieldAlert, EyeOff, Inbox } from 'lucide-react';
import { Button, Card, EmptyState, PageTransition, Pill } from '../../../components/ui';
import { PortalChromeContext } from '../../../components/portal/portalChrome';
import { apiGet } from '../../../lib/api';
import { colomboDateTime } from '../../../lib/colomboTime';
import { useNumericIdParam } from '../../../lib/useNumericIdParam';
import { statusTone, flaggedRules, describeRule, FLAG_RULES, HIDDEN_REASON } from './memberFormat';
import './members.css';

const TABS = [
  { key: 'subscriptions', label: 'Subscriptions', icon: BadgeCheck },
  { key: 'logins', label: 'Logins', icon: LogIn },
  { key: 'activity', label: 'Activity', icon: ActivityIcon },
];

const LOGIN_SIZES = [10, 25, 50];
const ACTIVITY_SIZE = 20;
const SUBSCRIPTION_SIZE = 20;

// Loads one page of a list. A 404 means the activity is hidden for this member; anything else is an error.
function usePagedList(url, enabled) {
  const [state, setState] = useState({ status: 'idle', data: null });
  const [retryKey, setRetryKey] = useState(0);

  useEffect(() => {
    if (!enabled || !url) return undefined;
    let alive = true;
    setState({ status: 'loading', data: null });
    apiGet(url)
      .then((data) => { if (alive) setState({ status: 'ready', data }); })
      .catch((err) => { if (alive) setState({ status: err.status === 404 ? 'hidden' : 'error', data: null }); });
    return () => { alive = false; };
  }, [url, enabled, retryKey]);

  return { ...state, retry: () => setRetryKey((k) => k + 1) };
}

function Pager({ page, pageSize, total, onChange }) {
  if (total <= pageSize) return null;
  const end = Math.min(page * pageSize, total);
  return (
    <div className="mm-pagination">
      <Button variant="secondary" size="sm" disabled={page <= 1} onClick={() => onChange(page - 1)}>Previous</Button>
      <span className="mm-page-info">Showing {(page - 1) * pageSize + 1}–{end} of {total}</span>
      <Button variant="secondary" size="sm" disabled={end >= total} onClick={() => onChange(page + 1)}>Next</Button>
    </div>
  );
}

function TabMessage({ icon, title, message, onRetry }) {
  return (
    <EmptyState
      icon={icon}
      title={title}
      message={message}
      action={onRetry ? <Button variant="secondary" icon={RefreshCw} onClick={onRetry}>Retry</Button> : undefined}
    />
  );
}

function SubscriptionsTab({ memberId }) {
  const [page, setPage] = useState(1);
  const list = usePagedList(`/api/master/members/${memberId}/subscriptions?page=${page}&pageSize=${SUBSCRIPTION_SIZE}`, true);

  if (list.status === 'loading' || list.status === 'idle') return <div className="mm-loading" aria-busy="true">Loading…</div>;
  if (list.status === 'error') return <TabMessage icon={AlertCircle} title="Couldn't load subscriptions" message="Something went wrong." onRetry={list.retry} />;

  const rows = list.data.items;
  return (
    <>
      <div className="mm-table-wrap">
        {rows.length === 0 ? (
          <TabMessage icon={Inbox} title="No subscriptions yet" message="This member has a pending or rejected request with your companies, but no subscription." />
        ) : (
          <table className="ui-table">
            <thead>
              <tr>
                <th scope="col">Sub. no.</th>
                <th scope="col">Plan</th>
                <th scope="col">Type</th>
                <th scope="col">Start</th>
                <th scope="col">Expiry</th>
                <th scope="col">Status</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((s) => (
                <tr key={s.memberSubscriptionId}>
                  <td>{s.subscriptionNumber ?? '—'}</td>
                  <td>{s.subscriptionName}</td>
                  <td>{s.subscriptionType}</td>
                  <td>{colomboDateTime(s.startDate, false)}</td>
                  <td>{s.expiryDate ? colomboDateTime(s.expiryDate, false) : '—'}</td>
                  <td><Pill tone={statusTone(s.statusLabel)}>{s.statusLabel}</Pill></td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
      <Pager page={page} pageSize={SUBSCRIPTION_SIZE} total={list.data?.totalCount ?? 0} onChange={setPage} />
    </>
  );
}

function LoginsTab({ memberId, activityVisible }) {
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(10);
  const list = usePagedList(
    `/api/master/members/${memberId}/logins?page=${page}&pageSize=${pageSize}`,
    activityVisible,
  );

  if (!activityVisible || list.status === 'hidden') {
    return <TabMessage icon={EyeOff} title="Logins are hidden" message={HIDDEN_REASON} />;
  }
  if (list.status === 'loading' || list.status === 'idle') return <div className="mm-loading" aria-busy="true">Loading…</div>;
  if (list.status === 'error') return <TabMessage icon={AlertCircle} title="Couldn't load logins" message="Something went wrong." onRetry={list.retry} />;

  const rows = list.data.items;
  return (
    <>
      <div className="mm-tab-tools">
        <label className="mm-label" htmlFor="mm-login-size">Per page</label>
        <select
          id="mm-login-size"
          className="mm-select mm-select--small"
          value={pageSize}
          onChange={(e) => { setPageSize(Number(e.target.value)); setPage(1); }}
        >
          {LOGIN_SIZES.map((n) => <option key={n} value={n}>{n}</option>)}
        </select>
      </div>
      <div className="mm-table-wrap">
        {rows.length === 0 ? (
          <TabMessage icon={Inbox} title="No logins recorded" message="This member has not logged in yet." />
        ) : (
          <table className="ui-table">
            <thead>
              <tr>
                <th scope="col">When (Colombo)</th>
                <th scope="col">Device</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((l) => (
                <tr key={l.memberUserLoginDetailId}>
                  <td>{colomboDateTime(l.loginDateTime)}</td>
                  <td>{l.device}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
      <Pager page={page} pageSize={pageSize} total={list.data?.totalCount ?? 0} onChange={setPage} />
    </>
  );
}

function ActivityTab({ memberId, activityVisible }) {
  const [page, setPage] = useState(1);
  const list = usePagedList(
    `/api/master/members/${memberId}/activity?page=${page}&pageSize=${ACTIVITY_SIZE}`,
    activityVisible,
  );

  if (!activityVisible || list.status === 'hidden') {
    return <TabMessage icon={EyeOff} title="Activity is hidden" message={HIDDEN_REASON} />;
  }
  if (list.status === 'loading' || list.status === 'idle') return <div className="mm-loading" aria-busy="true">Loading…</div>;
  if (list.status === 'error') return <TabMessage icon={AlertCircle} title="Couldn't load activity" message="Something went wrong." onRetry={list.retry} />;

  const rows = list.data.items;
  return (
    <>
      <div className="mm-table-wrap">
        {rows.length === 0 ? (
          <TabMessage icon={Inbox} title="No activity yet" message="Account, CusDec and subscription events appear here." />
        ) : (
          <table className="ui-table">
            <thead>
              <tr>
                <th scope="col">When (Colombo)</th>
                <th scope="col">Area</th>
                <th scope="col">Action</th>
                <th scope="col">By</th>
                <th scope="col">Detail</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((a) => (
                <tr key={a.key}>
                  <td>{colomboDateTime(a.occurredAt)}</td>
                  <td><Pill tone={a.category === 'Account' ? 'grey' : a.category === 'CusDec' ? 'blue' : 'amber'}>{a.category}</Pill></td>
                  <td>{a.action}</td>
                  <td>{a.actor}</td>
                  <td>{a.detail ?? '—'}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
      <Pager page={page} pageSize={ACTIVITY_SIZE} total={list.data?.totalCount ?? 0} onChange={setPage} />
    </>
  );
}

function FlagsCard({ flags }) {
  return (
    <Card title="Unusual activity" subtitle="Last 7 days. Thresholds are set by the platform.">
      <ul className="mm-flags">
        {FLAG_RULES.map(({ key, label }) => {
          const rule = flags[key];
          return (
            <li key={key} className="mm-flag">
              <div className="mm-flag__head">
                <span className="mm-flag__label">{label}</span>
                {rule.flagged ? <Pill tone="red">Flagged</Pill> : <Pill tone="grey">Not flagged</Pill>}
              </div>
              <p className="mm-flag__rule">{describeRule(key, rule)}</p>
              <p className="mm-flag__meta">
                {rule.countLast7Days} in the last 7 days
                {' · '}
                {rule.lastTriggeredAt ? `last ${colomboDateTime(rule.lastTriggeredAt)}` : 'never triggered'}
              </p>
            </li>
          );
        })}
      </ul>
    </Card>
  );
}

export default function MasterMemberDetailPage() {
  const id = useNumericIdParam();
  const navigate = useNavigate();
  const reduce = useReducedMotion();
  const { setChrome } = useContext(PortalChromeContext);

  const [member, setMember] = useState(null);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState(null);
  const [tab, setTab] = useState('subscriptions');

  useEffect(() => {
    if (id === null) return undefined;
    let alive = true;
    setLoading(true);
    setLoadError(null);
    apiGet(`/api/master/members/${id}`)
      .then((data) => { if (alive) { setMember(data); setLoading(false); } })
      .catch((err) => {
        if (alive) {
          setMember(null);
          setLoadError(err.status === 404 ? 'not_found' : 'error');
          setLoading(false);
        }
      });
    return () => { alive = false; };
  }, [id]);

  const headerTitle = member && member.memberId === id ? member.name : 'Member';
  useEffect(() => {
    setChrome({ title: headerTitle, subtitle: 'Member details, subscriptions and activity.' });
  }, [setChrome, headerTitle]);
  useEffect(() => () => setChrome({}), [setChrome]);

  if (id === null) return <Navigate to="/company/members" replace />;

  const back = (
    <button type="button" className="mm-back" onClick={() => navigate('/company/members')}>
      <ArrowLeft size={16} aria-hidden="true" /> Back to members
    </button>
  );

  if (loading) {
    return <PageTransition><div className="mm-loading" aria-busy="true">Loading…</div></PageTransition>;
  }

  if (loadError === 'not_found') {
    return (
      <PageTransition>
        <div className="mm-stack">
          {back}
          <Card>
            <EmptyState
              icon={ShieldAlert}
              title="Member not found"
              message="This member is not connected to your companies, or you do not have permission to view them."
              action={<Button variant="secondary" onClick={() => navigate('/company/members')}>Back to members</Button>}
            />
          </Card>
        </div>
      </PageTransition>
    );
  }

  if (loadError === 'error' || !member) {
    return (
      <PageTransition>
        <div className="mm-stack">
          {back}
          <Card>
            <EmptyState
              icon={AlertCircle}
              title="Couldn't load this member"
              message="Something went wrong while fetching the member."
              action={<Button variant="secondary" icon={RefreshCw} onClick={() => window.location.reload()}>Retry</Button>}
            />
          </Card>
        </div>
      </PageTransition>
    );
  }

  const flagged = flaggedRules(member.flags);
  const panelMotion = reduce
    ? { initial: false, animate: { opacity: 1 }, exit: { opacity: 1 }, transition: { duration: 0 } }
    : { initial: { opacity: 0, y: 6 }, animate: { opacity: 1, y: 0 }, exit: { opacity: 0 }, transition: { duration: 0.2 } };

  return (
    <PageTransition>
      <div className="mm-stack">
        {back}

        <div className="mm-detail-layout">
          <div className="mm-detail-main">
            <Card
              title={member.name}
              subtitle={member.email}
              actions={<Pill tone={statusTone(member.statusLabel)}>{member.statusLabel}</Pill>}
            >
              <dl className="mm-facts">
                <div><dt>Subscriptions with your companies</dt><dd>{member.subscriptionCount}</dd></div>
                <div><dt>Requests to your companies</dt><dd>{member.requestCount}</dd></div>
                <div>
                  <dt>Last login</dt>
                  <dd>
                    {member.activityVisible
                      ? (member.lastLoginDateTime ? colomboDateTime(member.lastLoginDateTime) : 'Never')
                      : <span className="mm-hidden"><EyeOff size={14} aria-hidden="true" /> Hidden</span>}
                  </dd>
                </div>
                <div>
                  <dt>Recorded logins</dt>
                  <dd>{member.activityVisible ? member.loginCount ?? 0 : '—'}</dd>
                </div>
              </dl>
              {!member.activityVisible && (
                <p className="mm-hidden-note" role="note">
                  <EyeOff size={14} aria-hidden="true" /> {member.activityHiddenReason ?? HIDDEN_REASON}
                </p>
              )}
            </Card>

            <div className="mm-tabs" role="tablist" aria-label="Member details">
              {TABS.map(({ key, label, icon: Icon }) => (
                <button
                  key={key}
                  type="button"
                  role="tab"
                  id={`mm-tab-${key}`}
                  aria-selected={tab === key}
                  aria-controls="mm-tabpanel"
                  className={`mm-tab${tab === key ? ' mm-tab--active' : ''}`}
                  onClick={() => setTab(key)}
                >
                  <Icon size={16} aria-hidden="true" /> {label}
                </button>
              ))}
            </div>

            <div id="mm-tabpanel" role="tabpanel" aria-labelledby={`mm-tab-${tab}`} className="mm-tabpanel">
              <AnimatePresence mode="wait" initial={false}>
                <motion.div key={tab} {...panelMotion}>
                  <Card padding={false}>
                    <div className="mm-tabpanel__body">
                      {tab === 'subscriptions' && <SubscriptionsTab memberId={member.memberId} />}
                      {tab === 'logins' && <LoginsTab memberId={member.memberId} activityVisible={member.activityVisible} />}
                      {tab === 'activity' && <ActivityTab memberId={member.memberId} activityVisible={member.activityVisible} />}
                    </div>
                  </Card>
                </motion.div>
              </AnimatePresence>
            </div>
          </div>

          <aside className="mm-detail-side">
            {member.flags ? (
              <>
                <FlagsCard flags={member.flags} />
                {flagged.length === 0 && <p className="mm-muted mm-side-note">No unusual activity in the last 7 days.</p>}
              </>
            ) : (
              <Card title="Unusual activity">
                <p className="mm-hidden-note"><EyeOff size={14} aria-hidden="true" /> {HIDDEN_REASON}</p>
              </Card>
            )}
          </aside>
        </div>
      </div>
    </PageTransition>
  );
}

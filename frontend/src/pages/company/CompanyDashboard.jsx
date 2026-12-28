import { useState } from 'react';
import { useNavigate, Link } from 'react-router-dom';
import { ClipboardCheck, Clock, BadgeCheck, AlertCircle, PlusCircle } from 'lucide-react';
import { Button, Card, PageTransition, StatTile } from '../../components/ui';
import {
  Banner, WorkspaceActivity, TotalClearances, PriorityStream,
  PaymentSummaryCard, DashboardError, useDashboardSummary, Skeleton,
} from '../../components/dashboard';
import { usePortalChrome } from '../../components/portal/portalChrome';
import { apiPost } from '../../lib/api';
import '../../components/dashboard/dashboard.css';

function SubscriptionStatusWidget({ subscriptions, loading }) {
  const pending = subscriptions?.pending ?? 0;
  const active  = subscriptions?.active  ?? 0;
  const expired = subscriptions?.expired ?? 0;

  if (loading) {
    return (
      <Card title="Subscription overview">
        <div className="dash-substats">
          <Skeleton h={82} radius={12} />
          <Skeleton h={82} radius={12} />
          <Skeleton h={82} radius={12} />
        </div>
      </Card>
    );
  }

  return (
    <Card title="Subscription overview">
      <div className="dash-substats">
        <Link to="/company/requests?status=0">
          <StatTile icon={Clock}       value={pending} label="Pending requests" tone="amber" />
        </Link>
        <Link to="/company/subscriptions?status=1">
          <StatTile icon={BadgeCheck}  value={active}  label="Active"           tone="success" />
        </Link>
        <Link to="/company/subscriptions?status=4">
          <StatTile icon={AlertCircle} value={expired} label="Expired"          tone="danger" />
        </Link>
      </div>
    </Card>
  );
}

function masterStatusRows(ds) {
  const s = ds ?? {};
  return [
    { label: 'Not yet claimed', value: s.notYetClaimed ?? 0, tone: 'amber' },
    { label: 'In progress',     value: s.inProgress    ?? 0, tone: 'blue' },
    { label: 'Completed',       value: s.completed     ?? 0, tone: 'green' },
    { label: 'Cancelled',       value: s.cancelled     ?? 0, tone: 'grey' },
  ];
}

export default function CompanyDashboard() {
  const navigate = useNavigate();
  const { summary, status, reload } = useDashboardSummary('/api/company/dashboard-summary');
  const loading = status === 'loading';
  const [creating, setCreating] = useState(false);
  const [createError, setCreateError] = useState(null);

  async function handleNewSubscription() {
    setCreating(true);
    setCreateError(null);
    try {
      const result = await apiPost('/api/master/subscription-requests', {});
      navigate(`/company/requests/${result.requestId}/plans`, { state: { type: 'Consignee' } });
    } catch (err) {
      setCreating(false);
      if (err.code === 'NoCompanyMapped') {
        setCreateError('Your account is not linked to a company yet. Please contact support.');
      } else {
        setCreateError('Could not create subscription request. Please try again.');
      }
    }
  }

  usePortalChrome({
    showDate: true,
    compactHeader: false,
    actions: (
      <div style={{ display: 'flex', flexWrap: 'wrap', gap: 8 }}>
        <Button icon={PlusCircle} disabled={creating} onClick={handleNewSubscription}>
          {creating ? 'Creating…' : 'New subscription'}
        </Button>
        <Button icon={ClipboardCheck} onClick={() => navigate('/company/requests')}>
          Review requests
        </Button>
      </div>
    ),
  });

  return (
    <PageTransition>
      <div className="dash-stack">
        <Banner text="Monitor declarations, subscriptions and payments across every company you administer." />

        {createError && (
          <div role="alert" style={{
            display: 'flex', alignItems: 'center', gap: 8,
            padding: '12px 16px', borderRadius: 'var(--radius-sm)',
            background: 'var(--pill-red-bg)', color: 'var(--pill-red-fg)',
            fontSize: 14,
          }}>
            <AlertCircle size={16} aria-hidden="true" />
            {createError}
          </div>
        )}

        {status === 'error' ? (
          <DashboardError onRetry={reload} />
        ) : (
          <>
            <SubscriptionStatusWidget subscriptions={summary?.subscriptions} loading={loading} />
            <WorkspaceActivity
              summary={summary}
              loading={loading}
              statusRows={masterStatusRows(summary?.declarationStatus)}
              annualMetric="company"
              weeklyMetric="completed"
            />
            <div className="dash-row">
              <PaymentSummaryCard payment={summary?.paymentSummary} loading={loading} />
              <TotalClearances clearances={summary?.clearances} loading={loading} />
              <PriorityStream notifications={summary?.recentNotifications} portal="company" loading={loading} />
            </div>
          </>
        )}
      </div>
    </PageTransition>
  );
}

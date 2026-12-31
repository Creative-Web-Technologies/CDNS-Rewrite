import { useNavigate } from 'react-router-dom';
import { Plus } from 'lucide-react';
import { Button, PageTransition } from '../../components/ui';
import {
  Banner, WorkspaceActivity, MemberTotalClearances, PriorityStream,
  SubscriptionQuota, DashboardError, useDashboardSummary,
} from '../../components/dashboard';
import { usePortalChrome } from '../../components/portal/portalChrome';
import '../../components/dashboard/dashboard.css';

function memberStatusRows(ds) {
  const s = ds ?? {};
  return [
    { label: 'In progress', value: s.inProgress ?? 0, tone: 'blue' },
    { label: 'Completed',   value: s.completed  ?? 0, tone: 'green' },
    { label: 'Cancelled',   value: s.cancelled  ?? 0, tone: 'grey' },
  ];
}

export default function MemberDashboard() {
  const navigate = useNavigate();
  const { summary, status, reload } = useDashboardSummary('/api/member/dashboard-summary');
  const subscriptions = useDashboardSummary('/api/member/subscriptions');
  const loading = status === 'loading';

  function retryAll() {
    reload();
    subscriptions.reload();
  }

  usePortalChrome({
    showDate: true,
    compactHeader: false,
    actions: (
      <Button icon={Plus} onClick={() => navigate('/member/requests/new')}>
        New declaration subscription
      </Button>
    ),
  });

  return (
    <PageTransition>
      <div className="dash-stack">
        <Banner text="Track your declarations, subscriptions and clearances across every company you work with." />

        {status === 'error' ? (
          <DashboardError onRetry={retryAll} />
        ) : (
          <>
            <WorkspaceActivity
              summary={summary}
              loading={loading}
              statusRows={memberStatusRows(summary?.declarationStatus)}
              weeklyMetric="completed"
            />
            <div className="dash-row">
              <MemberTotalClearances clearances={summary?.clearances} loading={loading} />
              <PriorityStream notifications={summary?.recentNotifications} portal="member" loading={loading} />
              <SubscriptionQuota counts={summary?.subscriptions} list={subscriptions} loading={loading} />
            </div>
          </>
        )}
      </div>
    </PageTransition>
  );
}

import { useEffect, useState, useMemo, useCallback } from 'react';
import { useNavigate } from 'react-router-dom';
import { ResponsiveContainer, PieChart, Pie, Cell, Tooltip } from 'recharts';
import { apiGet, apiPost } from '../../lib/api';
import { PageTransition } from '../../components/ui';
import BannerScene from '../../components/dashboard/BannerScene';
import customsLogo from '../../assets/Sri_Lanka_Customs_logo.svg';
import './AdminDashboardPage.css';

// Thousands formatter
const formatNumber = (val) => new Intl.NumberFormat('en-US').format(val ?? 0);

// DD/MM/YYYY HH:mm formatter
function formatSyncTime(dateStr) {
  if (!dateStr) return '';
  const d = new Date(dateStr);
  if (isNaN(d.getTime())) return dateStr;
  const pad = (n) => String(n).padStart(2, '0');
  const day = pad(d.getUTCDate());
  const month = pad(d.getUTCMonth() + 1);
  const year = d.getUTCFullYear();
  const hours = pad(d.getUTCHours());
  const mins = pad(d.getUTCMinutes());
  return `${day}/${month}/${year} ${hours}:${mins}`;
}

// Dynamic Date string matching screenshot style: e.g. "THURSDAY, 17 SEPTEMBER 2026"
function getFormattedDate() {
  const today = new Date();
  return today
    .toLocaleDateString('en-GB', {
      weekday: 'long',
      day: 'numeric',
      month: 'long',
      year: 'numeric'
    })
    .toUpperCase();
}

export default function AdminDashboardPage() {
  const navigate = useNavigate();
  const [account, setAccount] = useState(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState(null);

  const [subscriptions, setSubscriptions] = useState(null);
  const [selectedSubscription, setSelectedSubscription] = useState(null);
  const [members, setMembers] = useState(null);
  const [cusdecs, setCusdecs] = useState(null);
  const [syncStatus, setSyncStatus] = useState(null);
  const [formattedDate] = useState(getFormattedDate);
  const [reloadKey, setReloadKey] = useState(0);

  async function handleLogout() {
    try {
      await apiPost('/api/admin/auth/logout', {});
      navigate('/AdminLogin', { replace: true });
    } catch (err) {
      setError(err.message || 'Failed to end the admin session. Please try again.');
    }
  }

  const handleRefresh = useCallback(() => {
    setLoading(true);
    setError(null);
    setReloadKey((prev) => prev + 1);
  }, []);

  useEffect(() => {
    let ignore = false;

    Promise.all([
      apiGet('/api/auth/me'),
      apiGet('/api/admin/dashboard/subscription-status'),
      apiGet('/api/admin/dashboard/member-details'),
      apiGet('/api/admin/dashboard/cusdec-acknowledgement'),
      apiGet('/api/admin/dashboard/sync-status')
    ])
      .then(([meRes, subRes, memRes, cusRes, syncRes]) => {
        if (!ignore) {
          setAccount(meRes);
          setSubscriptions(subRes);
          setMembers(memRes);
          setCusdecs(cusRes);
          setSyncStatus(syncRes);
          setLoading(false);
        }
      })
      .catch((err) => {
        if (!ignore) {
          if (err.status === 401) {
            navigate('/AdminLogin', { replace: true });
            return;
          }
          setError(err.message || 'Failed to load dashboard metrics. Please check network connection.');
          setLoading(false);
        }
      });

    return () => {
      ignore = true;
    };
  }, [navigate, reloadKey]);

  // Admin first name
  const adminName = useMemo(() => {
    if (!account?.email) return 'Alex';
    const raw = account.email.split('@')[0];
    const first = raw.split('.')[0];
    return first.charAt(0).toUpperCase() + first.slice(1);
  }, [account]);

  // Donut chart data
  const chartData = useMemo(() => {
    if (!subscriptions) return [];
    return [
      { name: 'Pending', value: subscriptions.pending, color: '#FBBF24', pct: subscriptions.pendingPercentage },
      { name: 'Active', value: subscriptions.active, color: '#00B4D8', pct: subscriptions.activePercentage },
      { name: 'Expired', value: subscriptions.expired, color: '#F87171', pct: subscriptions.expiredPercentage }
    ];
  }, [subscriptions]);
  const selectedSubscriptionData = chartData.find(item => item.name === selectedSubscription);

  return (
    <PageTransition>
    <div className="cdns-admin-layout">
      <input
        className="cdns-sidebar-toggle"
        id="cdns-sidebar-toggle"
        type="checkbox"
        aria-label="Toggle navigation"
        aria-controls="cdns-sidebar"
      />
      <label className="cdns-sidebar-toggle-button" htmlFor="cdns-sidebar-toggle">
        <span className="cdns-menu-icon" aria-hidden="true"><span /></span>
        <span>Menu</span>
      </label>

      {/* Pill-shaped Sidebar */}
      <aside className="cdns-sidebar-pill" id="cdns-sidebar" aria-label="Navigation Sidebar">
        <div className="cdns-sidebar-top">
          <div className="cdns-logo-circle" title="Sri Lanka Customs / CDNS">
            <img src={customsLogo} alt="CDNS Seal" className="cdns-logo-img" />
          </div>

          <nav className="cdns-nav-icons">
            {/* 1. Dashboard (Active) */}
            <button className="cdns-nav-btn active" title="Dashboard" type="button">
              <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
                <rect x="3" y="3" width="7" height="7" rx="2" />
                <rect x="14" y="3" width="7" height="7" rx="2" />
                <rect x="14" y="14" width="7" height="7" rx="2" />
                <rect x="3" y="14" width="7" height="7" rx="2" />
              </svg>
            </button>

            {/* 2. Declarations */}
            <button className="cdns-nav-btn" title="Declarations" type="button">
              <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
                <path d="M16 4h2a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2h2" />
                <rect x="8" y="2" width="8" height="4" rx="1" />
                <path d="M9 12h6M9 16h4" />
              </svg>
            </button>

            {/* 3. Settings / Sliders */}
            <button className="cdns-nav-btn" title="Configuration" type="button">
              <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
                <line x1="4" y1="21" x2="4" y2="14" />
                <line x1="4" y1="10" x2="4" y2="3" />
                <line x1="12" y1="21" x2="12" y2="12" />
                <line x1="12" y1="8" x2="12" y2="3" />
                <line x1="20" y1="21" x2="20" y2="16" />
                <line x1="20" y1="12" x2="20" y2="3" />
                <line x1="1" y1="14" x2="7" y2="14" />
                <line x1="9" y1="8" x2="15" y2="8" />
                <line x1="17" y1="16" x2="23" y2="16" />
              </svg>
            </button>

            {/* 4. Bank / Institutions */}
            <button className="cdns-nav-btn" title="Institutions" type="button">
              <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
                <path d="M3 21h18M3 10h18M5 10v11M19 10v11M9 10v11M15 10v11M12 2 2 7h20L12 2z" />
              </svg>
            </button>

            {/* 5. Members / Directory */}
            <button className="cdns-nav-btn" title="Members Directory" type="button">
              <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
                <path d="M19 21v-2a4 4 0 0 0-4-4H9a4 4 0 0 0-4 4v2" />
                <circle cx="12" cy="7" r="4" />
              </svg>
            </button>

            {/* 6. Documents */}
            <button className="cdns-nav-btn" title="Documents" type="button">
              <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
                <path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z" />
                <polyline points="14 2 14 8 20 8" />
                <line x1="16" y1="13" x2="8" y2="13" />
                <line x1="16" y1="17" x2="8" y2="17" />
              </svg>
            </button>

            {/* 7. Tags / Tariffs */}
            <button className="cdns-nav-btn" title="Tariffs" type="button">
              <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
                <path d="M20.59 13.41l-7.17 7.17a2 2 0 0 1-2.83 0L2 12V2h10l8.59 8.59a2 2 0 0 1 0 2.82z" />
                <line x1="7" y1="7" x2="7.01" y2="7" />
              </svg>
            </button>

            {/* 8. Verification / Shield */}
            <button className="cdns-nav-btn" title="Verification" type="button">
              <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
                <path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z" />
                <polyline points="9 12 11 14 15 10" />
              </svg>
            </button>

            {/* 9. Network */}
            <button className="cdns-nav-btn" title="Network" type="button">
              <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
                <circle cx="12" cy="18" r="3" />
                <circle cx="6" cy="6" r="3" />
                <circle cx="18" cy="6" r="3" />
                <line x1="8.59" y1="7.41" x2="10.41" y2="15.59" />
                <line x1="15.41" y1="7.41" x2="13.59" y2="15.59" />
              </svg>
            </button>

            {/* 10. Security Lock */}
            <button className="cdns-nav-btn" title="Security" type="button">
              <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
                <rect x="3" y="11" width="18" height="11" rx="2" ry="2" />
                <path d="M7 11V7a5 5 0 0 1 10 0v4" />
              </svg>
            </button>

            {/* 11. Credentials Key */}
            <button className="cdns-nav-btn" title="Access Keys" type="button">
              <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
                <circle cx="7.5" cy="15.5" r="5.5" />
                <path d="M21 2l-9.6 9.6M15.5 7.5L18 10M17.5 5.5L20 8" />
              </svg>
            </button>

            {/* 12. Systems Laptop */}
            <button className="cdns-nav-btn" title="Terminal" type="button">
              <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
                <rect x="2" y="3" width="20" height="14" rx="2" ry="2" />
                <line x1="2" y1="20" x2="22" y2="20" />
              </svg>
            </button>

            {/* 13. Analytics */}
            <button className="cdns-nav-btn" title="Analytics" type="button">
              <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
                <line x1="18" y1="20" x2="18" y2="10" />
                <line x1="12" y1="20" x2="12" y2="4" />
                <line x1="6" y1="20" x2="6" y2="14" />
              </svg>
            </button>

            {/* 14. Cargo Containers */}
            <button className="cdns-nav-btn" title="Cargo Management" type="button">
              <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
                <path d="M21 16V8a2 2 0 0 0-1-1.73l-7-4a2 2 0 0 0-2 0l-7 4A2 2 0 0 0 3 8v8a2 2 0 0 0 1 1.73l7 4a2 2 0 0 0 2 0l7-4A2 2 0 0 0 21 16z" />
                <polyline points="3.27 6.96 12 12.01 20.73 6.96" />
                <line x1="12" y1="22.08" x2="12" y2="12" />
              </svg>
            </button>

            {/* 15. Companies */}
            <button className="cdns-nav-btn" title="Companies" type="button">
              <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
                <rect x="4" y="2" width="16" height="20" rx="2" ry="2" />
                <line x1="9" y1="6" x2="9" y2="6.01" />
                <line x1="15" y1="6" x2="15" y2="6.01" />
                <line x1="9" y1="10" x2="9" y2="10.01" />
                <line x1="15" y1="10" x2="15" y2="10.01" />
                <line x1="9" y1="14" x2="9" y2="14.01" />
                <line x1="15" y1="14" x2="15" y2="14.01" />
                <path d="M10 22v-4h4v4" />
              </svg>
            </button>
          </nav>
        </div>

        {/* Sidebar Bottom */}
        <div className="cdns-sidebar-bottom">
          <button className="cdns-nav-btn" title="Help & Support" type="button">
            <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
              <circle cx="12" cy="12" r="10" />
              <path d="M9.09 9a3 3 0 0 1 5.83 1c0 2-3 3-3 3" />
              <line x1="12" y1="17" x2="12.01" y2="17" />
            </svg>
          </button>

          <button className="cdns-nav-btn" title="Settings" type="button">
            <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
              <circle cx="12" cy="12" r="3" />
              <path d="M19.4 15a1.65 1.65 0 0 0 .33 1.82l.06.06a2 2 0 0 1 0 2.83 2 2 0 0 1-2.83 0l-.06-.06a1.65 1.65 0 0 0-1.82-.33 1.65 1.65 0 0 0-1 1.51V21a2 2 0 0 1-2 2 2 2 0 0 1-2-2v-.09A1.65 1.65 0 0 0 9 19.4a1.65 1.65 0 0 0-1.82.33l-.06.06a2 2 0 0 1-2.83 0 2 2 0 0 1 0-2.83l.06-.06a1.65 1.65 0 0 0 .33-1.82 1.65 1.65 0 0 0-1.51-1H3a2 2 0 0 1-2-2 2 2 0 0 1 2-2h.09A1.65 1.65 0 0 0 4.6 9a1.65 1.65 0 0 0-.33-1.82l-.06-.06a2 2 0 0 1 0-2.83 2 2 0 0 1 2.83 0l.06.06a1.65 1.65 0 0 0 1.82.33H9a1.65 1.65 0 0 0 1-1.51V3a2 2 0 0 1 2-2 2 2 0 0 1 2 2v.09a1.65 1.65 0 0 0 1 1.51 1.65 1.65 0 0 0 1.82-.33l.06-.06a2 2 0 0 1 2.83 0 2 2 0 0 1 0 2.83l-.06.06a1.65 1.65 0 0 0-.33 1.82V9a1.65 1.65 0 0 0 1.51 1H21a2 2 0 0 1 2 2 2 2 0 0 1-2 2h-.09a1.65 1.65 0 0 0-1.51 1z" />
            </svg>
          </button>

          <div className="cdns-avatar-circle" title={`Signed in as ${account?.email || 'Admin'}`}>
            <span>{adminName.slice(0, 2).toUpperCase()}</span>
          </div>
        </div>
      </aside>

      {/* Main Content Area */}
      <main className="cdns-dashboard-main">
        {/* Top Header Strip */}
        <header className="cdns-header-strip">
          <div className="cdns-header-left">
            <span className="cdns-header-date">{formattedDate}</span>
            <h1 className="cdns-header-title">CDNS Admin workspace</h1>
            <p className="cdns-header-subtitle">Here's what's happening with your workspace today.</p>
          </div>

          <div className="cdns-header-actions">
            <button className="cdns-btn-secondary" type="button" onClick={handleRefresh} title="Refresh Live Data">
              <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
                <polyline points="23 4 23 10 17 10" />
                <path d="M20.49 15a9 9 0 1 1-2.12-9.36L23 10" />
              </svg>
              Refresh
            </button>
            <button className="cdns-btn-logout" type="button" onClick={handleLogout}>
              Log out
            </button>
          </div>
        </header>

        {/* Error banner with retry */}
        {error && (
          <div className="cdns-error-banner" role="alert">
            <div className="cdns-error-content">
              <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="#DC2626" strokeWidth="2">
                <circle cx="12" cy="12" r="10" />
                <line x1="12" y1="8" x2="12" y2="12" />
                <line x1="12" y1="16" x2="12.01" y2="16" />
              </svg>
              <span>{error}</span>
            </div>
            <button className="cdns-btn-retry" type="button" onClick={handleRefresh}>
              Retry
            </button>
          </div>
        )}

        {/* Hero Banner Card */}
        <section className="cdns-hero-card">
          <BannerScene />
          <div className="cdns-hero-content">
            <span className="cdns-hero-eyebrow">WORKSPACE COMMAND CENTER</span>
            <h2 className="cdns-hero-headline">
              Everything important,<br />
              in one clear view.
            </h2>
            <p className="cdns-hero-subtext">
              Track declarations, subscriptions, and actions that<br />
              need your attention.
            </p>
          </div>
        </section>

        {/* SECTION 1: LIVE PERFORMANCE */}
        <section className="cdns-section">
          <div className="cdns-section-header">
            <span className="cdns-section-eyebrow">LIVE PERFORMANCE</span>
            <h3 className="cdns-section-title">Workspace activity</h3>
          </div>

          <div className="cdns-cards-grid">
            {/* LEFT CARD: Subscription Donut */}
            <article className="cdns-card cdns-subscription-card">
              <h4 className="cdns-card-title">Subscription</h4>

              {loading ? (
                <div className="cdns-skeleton-donut">
                  <div className="cdns-skeleton-circle"></div>
                </div>
              ) : subscriptions ? (
                <div className="cdns-donut-layout">
                  {/* Chart Container */}
                  <div
                    className="cdns-chart-wrapper"
                    onClick={event => {
                      const sector = event.target instanceof Element
                        ? event.target.closest('.recharts-sector')
                        : null;
                      const selected = chartData.find(item => item.name === sector?.getAttribute('name'))?.name;
                      if (selected) {
                        setSelectedSubscription(current => current === selected ? null : selected);
                      }
                    }}
                  >
                    <ResponsiveContainer width="100%" height={230}>
                      <PieChart>
                        <Pie
                          data={chartData}
                          dataKey="value"
                          nameKey="name"
                          cx="50%"
                          cy="50%"
                          innerRadius={68}
                          outerRadius={92}
                          stroke="#FFFFFF"
                          strokeWidth={3}
                          startAngle={90}
                          endAngle={-270}
                          paddingAngle={2}
                          cornerRadius={5}
                          isAnimationActive={false}
                          style={{ cursor: 'pointer' }}
                        >
                          {chartData.map((entry, index) => (
                            <Cell
                              key={`cell-${index}`}
                              fill={entry.color}
                            />
                          ))}
                        </Pie>
                        <Tooltip
                          cursor={false}
                          content={({ active, payload }) => {
                            const item = payload?.[0]?.payload;
                            if (!active || !item) return null;
                            return (
                              <div className="cdns-chart-tooltip" role="status">
                                <strong>{item.name}</strong>
                                <span>{formatNumber(item.value)} subscriptions</span>
                                <span>{item.pct}% of total</span>
                              </div>
                            );
                          }}
                        />
                      </PieChart>
                    </ResponsiveContainer>

                    {/* Donut Center Label */}
                    <div className="cdns-donut-center-label">
                      <span className="cdns-donut-center-title">
                        {selectedSubscriptionData?.name || 'All Subscription'}
                      </span>
                      <span className="cdns-donut-center-val">
                        {formatNumber(selectedSubscriptionData?.value ?? subscriptions.all)}
                      </span>
                      {selectedSubscriptionData && (
                        <span className="cdns-donut-center-pct">{selectedSubscriptionData.pct}%</span>
                      )}
                    </div>
                  </div>

                  {/* Right-hand side legend */}
                  <div className="cdns-legend-col">
                    <button
                      type="button"
                      className="cdns-legend-item"
                      aria-pressed={selectedSubscription === 'Pending'}
                      onClick={() => setSelectedSubscription(current => current === 'Pending' ? null : 'Pending')}
                    >
                      <div className="cdns-legend-dot-label">
                        <span className="cdns-legend-dot dot-pending"></span>
                        <span className="cdns-legend-name">Pending</span>
                      </div>
                      <div className="cdns-legend-value">
                        <strong>{formatNumber(subscriptions.pending)}</strong>
                        <span className="cdns-legend-pct pct-pending">({subscriptions.pendingPercentage}%)</span>
                      </div>
                    </button>

                    <button
                      type="button"
                      className="cdns-legend-item"
                      aria-pressed={selectedSubscription === 'Active'}
                      onClick={() => setSelectedSubscription(current => current === 'Active' ? null : 'Active')}
                    >
                      <div className="cdns-legend-dot-label">
                        <span className="cdns-legend-dot dot-active"></span>
                        <span className="cdns-legend-name">Active</span>
                      </div>
                      <div className="cdns-legend-value">
                        <strong>{formatNumber(subscriptions.active)}</strong>
                        <span className="cdns-legend-pct pct-active">({subscriptions.activePercentage}%)</span>
                      </div>
                    </button>

                    <button
                      type="button"
                      className="cdns-legend-item"
                      aria-pressed={selectedSubscription === 'Expired'}
                      onClick={() => setSelectedSubscription(current => current === 'Expired' ? null : 'Expired')}
                    >
                      <div className="cdns-legend-dot-label">
                        <span className="cdns-legend-dot dot-expired"></span>
                        <span className="cdns-legend-name">Expired</span>
                      </div>
                      <div className="cdns-legend-value">
                        <strong>{formatNumber(subscriptions.expired)}</strong>
                        <span className="cdns-legend-pct pct-expired">({subscriptions.expiredPercentage}%)</span>
                      </div>
                    </button>
                  </div>
                </div>
              ) : (
                <div className="cdns-empty-card">No subscription data yet</div>
              )}
            </article>

            {/* RIGHT CARD: Priority Customs Stream */}
            <article className="cdns-card cdns-customs-stream-card">
              <div className="cdns-card-header-row">
                <h4 className="cdns-card-title">Priority Customs Stream</h4>
                <span className="cdns-badge-alerts">Live alerts</span>
              </div>

              {loading ? (
                <div className="cdns-skeleton-list">
                  <div className="cdns-skeleton-row"></div>
                  <div className="cdns-skeleton-row"></div>
                </div>
              ) : syncStatus && syncStatus.length > 0 ? (
                <div className="cdns-sync-list">
                  {syncStatus.map((app, idx) => {
                    const isSuccess = app.successStatus;
                    const dateFormatted = formatSyncTime(app.lastRunTime);

                    return (
                      <div key={app.appName || idx} className={`cdns-sync-item ${isSuccess ? 'sync-success' : 'sync-error'}`}>
                        <div className="cdns-sync-heading">
                          <span className={`cdns-status-dot ${isSuccess ? 'dot-success' : 'dot-failure'}`}></span>
                          <span className="cdns-app-name">{app.appName}</span>
                        </div>
                        <p className="cdns-sync-desc">
                          {isSuccess ? (
                            <>
                              {app.appName.includes('EREG') ? 'EReg Data' : 'Asycuda Data'} was last synchronized successfully on{' '}
                              <strong>{dateFormatted}</strong>
                            </>
                          ) : (
                            <span className="cdns-error-text">
                              {app.errorText || 'Synchronization failure'} {dateFormatted && `(Last run: ${dateFormatted})`}
                            </span>
                          )}
                        </p>
                      </div>
                    );
                  })}
                </div>
              ) : (
                <div className="cdns-empty-card">No customs sync streams reported</div>
              )}
            </article>
          </div>
        </section>

        {/* SECTION 2: AT A GLANCE */}
        <section className="cdns-section">
          <div className="cdns-section-header">
            <span className="cdns-section-eyebrow">AT A GLANCE</span>
            <h3 className="cdns-section-title">Key numbers</h3>
          </div>

          <div className="cdns-cards-grid">
            {/* LEFT CARD: CusDecs */}
            <article className="cdns-card cdns-kpi-card">
              <h4 className="cdns-card-title">CusDecs</h4>

              {loading ? (
                <div className="cdns-skeleton-kpi">
                  <div className="cdns-skeleton-line"></div>
                  <div className="cdns-skeleton-line"></div>
                  <div className="cdns-skeleton-line"></div>
                </div>
              ) : cusdecs ? (
                <div className="cdns-kpi-table">
                  <div className="cdns-kpi-row">
                    <span className="cdns-kpi-label">Total CusDecs</span>
                    <span className="cdns-kpi-value">{formatNumber(cusdecs.totalCusDecs)}</span>
                  </div>
                  <div className="cdns-kpi-row">
                    <span className="cdns-kpi-label">Acknowledged CusDecs</span>
                    <span className="cdns-kpi-value">{formatNumber(cusdecs.acknowledgedCusDecs)}</span>
                  </div>
                  <div className="cdns-kpi-row">
                    <span className="cdns-kpi-label">Disclaimed CusDecs</span>
                    <span className="cdns-kpi-value">{formatNumber(cusdecs.disclaimedCusDecs)}</span>
                  </div>
                </div>
              ) : (
                <div className="cdns-empty-card">No CusDec data yet</div>
              )}
            </article>

            {/* RIGHT CARD: Members */}
            <article className="cdns-card cdns-kpi-card">
              <h4 className="cdns-card-title">Members</h4>

              {loading ? (
                <div className="cdns-skeleton-kpi">
                  <div className="cdns-skeleton-line"></div>
                  <div className="cdns-skeleton-line"></div>
                  <div className="cdns-skeleton-line"></div>
                </div>
              ) : members ? (
                <div className="cdns-kpi-table">
                  <div className="cdns-kpi-row">
                    <span className="cdns-kpi-label">Total Members</span>
                    <span className="cdns-kpi-value">{formatNumber(members.totalMembers)}</span>
                  </div>
                  <div className="cdns-kpi-row">
                    <span className="cdns-kpi-label">Company Members</span>
                    <span className="cdns-kpi-value">{formatNumber(members.companyMembers)}</span>
                  </div>
                  <div className="cdns-kpi-row">
                    <span className="cdns-kpi-label">Other Members</span>
                    <span className="cdns-kpi-value">{formatNumber(members.otherMembers)}</span>
                  </div>
                </div>
              ) : (
                <div className="cdns-empty-card">No member data yet</div>
              )}
            </article>
          </div>
        </section>
      </main>
    </div>
    </PageTransition>
  );
}

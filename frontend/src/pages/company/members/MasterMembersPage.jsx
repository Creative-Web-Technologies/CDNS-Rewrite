import { useState, useEffect, useCallback } from 'react';
import { Link } from 'react-router-dom';
import { Search, X, Users, AlertCircle, RefreshCw, EyeOff } from 'lucide-react';
import { Button, Card, DataTable, EmptyState, PageTransition, PhoneFilters, Pill } from '../../../components/ui';
import { usePortalChrome } from '../../../components/portal/portalChrome';
import { apiGet } from '../../../lib/api';
import { colomboDateTime } from '../../../lib/colomboTime';
import { STATUS_OPTIONS, statusTone, flaggedRules, HIDDEN_REASON } from './memberFormat';
import './members.css';

const PAGE_SIZE = 20;

function FlagPills({ flags }) {
  if (!flags) return <span className="mm-muted">—</span>;
  const flagged = flaggedRules(flags);
  if (flagged.length === 0) return <span className="mm-muted">None</span>;
  return (
    <span className="mm-pill-group">
      {flagged.map((r) => <Pill key={r.key} tone="red">{r.label}</Pill>)}
    </span>
  );
}

function ActivityCell({ row }) {
  if (!row.activityVisible) {
    return (
      <span className="mm-hidden" title={HIDDEN_REASON}>
        <EyeOff size={14} aria-hidden="true" /> Hidden
      </span>
    );
  }
  return row.lastLoginDateTime ? colomboDateTime(row.lastLoginDateTime) : <span className="mm-muted">Never</span>;
}

export default function MasterMembersPage() {
  const [status, setStatus] = useState('');
  const [search, setSearch] = useState('');
  const [applied, setApplied] = useState({ status: '', search: '' });
  const [page, setPage] = useState(1);
  const [data, setData] = useState(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState(false);

  usePortalChrome({});

  const load = useCallback(async (filters, p) => {
    setLoading(true);
    setError(false);
    try {
      const params = new URLSearchParams({ page: String(p), pageSize: String(PAGE_SIZE) });
      if (filters.status) params.set('status', filters.status);
      if (filters.search) params.set('search', filters.search);
      setData(await apiGet(`/api/master/members?${params}`));
    } catch {
      setError(true);
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => { load(applied, page); }, [applied, page, load]);

  function handleSearch() {
    setApplied({ status, search: search.trim() });
    setPage(1);
  }

  function handleReset() {
    setStatus('');
    setSearch('');
    setApplied({ status: '', search: '' });
    setPage(1);
  }

  const rows = data?.items ?? [];
  const total = data?.totalCount ?? 0;
  const start = total === 0 ? 0 : (page - 1) * PAGE_SIZE + 1;
  const end = Math.min(page * PAGE_SIZE, total);
  const filtersActive = applied.status !== '' || applied.search !== '';

  const columns = [
    {
      key: 'name', header: 'Member',
      render: (r) => (
        <span className="mm-member">
          <span className="mm-member__name">{r.name}</span>
          <span className="mm-member__email">{r.email}</span>
        </span>
      ),
    },
    {
      key: 'status', header: 'Status',
      render: (r) => <Pill tone={statusTone(r.statusLabel)}>{r.statusLabel}</Pill>,
    },
    { key: 'lastLogin', header: 'Last login', render: (r) => <ActivityCell row={r} /> },
    {
      key: 'logins', header: 'Logins', align: 'right',
      render: (r) => (r.activityVisible ? r.loginCount ?? 0 : <span className="mm-muted">—</span>),
    },
    { key: 'flags', header: 'Unusual activity', render: (r) => (r.activityVisible ? <FlagPills flags={r.flags} /> : <span className="mm-muted">Hidden</span>) },
    {
      key: 'view', header: '', align: 'right',
      render: (r) => <Link to={`/company/members/${r.memberId}`} className="mm-link">View</Link>,
    },
  ];

  return (
    <PageTransition>
      <div className="mm-stack">
        <Card title="Find a member" className="ui-filters-card">
          <PhoneFilters activeCount={[applied.status, applied.search].filter(Boolean).length}>
            <div className="mm-filters">
              <div className="mm-filter-field">
                <label htmlFor="mm-status" className="mm-label">Status</label>
                <select id="mm-status" className="mm-select" value={status} onChange={(e) => setStatus(e.target.value)}>
                  {STATUS_OPTIONS.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
                </select>
              </div>
              <div className="mm-filter-field mm-filter-field--wide">
                <label htmlFor="mm-search" className="mm-label">Name or email</label>
                <input
                  id="mm-search"
                  type="text"
                  className="mm-input"
                  placeholder="Search members…"
                  value={search}
                  onChange={(e) => setSearch(e.target.value)}
                  onKeyDown={(e) => { if (e.key === 'Enter') handleSearch(); }}
                />
              </div>
              <div className="mm-filter-actions">
                <Button icon={Search} onClick={handleSearch}>Search</Button>
                <Button variant="secondary" icon={X} onClick={handleReset}>Reset</Button>
              </div>
            </div>
          </PhoneFilters>
        </Card>

        <Card
          title="Members"
          subtitle="Members with a request or subscription under your companies"
          actions={!loading && total > 0 ? <span className="mm-count">Showing {start}–{end} of {total}</span> : undefined}
        >
          <div className="mm-table-wrap">
            {loading ? (
              <div className="mm-loading" aria-busy="true">Loading…</div>
            ) : error ? (
              <EmptyState
                icon={AlertCircle}
                title="Couldn't load members"
                message="Something went wrong while fetching members."
                action={<Button variant="secondary" icon={RefreshCw} onClick={() => load(applied, page)}>Retry</Button>}
              />
            ) : (
              <DataTable
                columns={columns}
                rows={rows}
                rowKey={(r) => r.memberId}
                empty={
                  <EmptyState
                    icon={Users}
                    title={filtersActive ? 'No members match these filters' : 'No members yet'}
                    message={filtersActive
                      ? 'Try another status or search term.'
                      : 'Members appear here once they request or subscribe under your companies.'}
                  />
                }
              />
            )}
          </div>

          {!loading && !error && rows.some((r) => !r.activityVisible) && (
            <p className="mm-hidden-note" role="note">
              <EyeOff size={14} aria-hidden="true" />
              <span><strong>Hidden:</strong> {HIDDEN_REASON}</span>
            </p>
          )}

          {total > PAGE_SIZE && (
            <div className="mm-pagination">
              <Button variant="secondary" size="sm" disabled={page <= 1} onClick={() => setPage((p) => p - 1)}>Previous</Button>
              <span className="mm-page-info">Page {page}</span>
              <Button variant="secondary" size="sm" disabled={end >= total} onClick={() => setPage((p) => p + 1)}>Next</Button>
            </div>
          )}
        </Card>
      </div>
    </PageTransition>
  );
}

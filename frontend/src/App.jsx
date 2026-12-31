import { lazy, Suspense, useLayoutEffect } from 'react';
import { BrowserRouter, Navigate, Route, Routes, useLocation } from 'react-router-dom';
import { AuthProvider } from './contexts/AuthContext.jsx';
import { useAuth } from './contexts/useAuth';
import { PageTransition } from './components/ui';

// Portal layout
import PortalLayout from './components/portal/PortalLayout';

// Route pages are loaded on demand (React.lazy) so each portal ships in its
// own chunk. Guards, PortalLayout and redirects stay statically imported.

// Admin portal
const AdminPortal = lazy(() => import('./pages/admin/AdminPortal'));

// Auth pages
const AdminLoginPage = lazy(() => import('./pages/auth/Login/AdminLoginPage'));
const LoginPage = lazy(() => import('./pages/auth/Login/LoginPage'));
const SignupPage = lazy(() => import('./pages/auth/Signup/SignupPage'));
const MasterActivationPage = lazy(() => import('./pages/auth/MasterActivation/MasterActivationPage'));
const EmployeeActivationPage = lazy(() => import('./pages/auth/EmployeeActivation/EmployeeActivationPage'));
const OtpVerificationPage = lazy(() => import('./pages/auth/OtpVerification/OtpVerificationPage'));
const ForgotPasswordPage = lazy(() => import('./pages/auth/ForgotPassword/ForgotPasswordPage'));

// Portal pages
const MemberDashboard = lazy(() => import('./pages/member/MemberDashboard'));
const CompanyDashboard = lazy(() => import('./pages/company/CompanyDashboard'));
const ComingSoon = lazy(() => import('./pages/portal/ComingSoon'));
const SubscriptionsPage = lazy(() => import('./pages/member/subscriptions/SubscriptionsPage'));
const RequestsPage = lazy(() => import('./pages/member/requests/RequestsPage'));
const NewRequestPage = lazy(() => import('./pages/member/requests/NewRequestPage'));
const RequestDetailPage = lazy(() => import('./pages/member/requests/RequestDetailPage'));
const MasterRequestsPage = lazy(() => import('./pages/company/requests/MasterRequestsPage'));
const MasterRequestDetailPage = lazy(() => import('./pages/company/requests/MasterRequestDetailPage'));
const MasterPlanPickerPage = lazy(() => import('./pages/company/requests/MasterPlanPickerPage'));
const MasterSubscriptionsPage = lazy(() => import('./pages/company/subscriptions/MasterSubscriptionsPage'));
const MasterMembersPage = lazy(() => import('./pages/company/members/MasterMembersPage'));
const MasterMemberDetailPage = lazy(() => import('./pages/company/members/MasterMemberDetailPage'));
const MasterSubscriptionDetailPage = lazy(() => import('./pages/company/subscriptions/MasterSubscriptionDetailPage'));
const SubscriptionPickerPage = lazy(() => import('./features/cusdec/SubscriptionPickerPage'));
const CusDecWorkspacePage = lazy(() => import('./features/cusdec/CusDecWorkspacePage'));
const ContainersPage = lazy(() => import('./features/containers/ContainersPage'));
const NotificationsPage = lazy(() => import('./pages/member/notifications/NotificationsPage'));
const SupportPage = lazy(() => import('./pages/member/support/SupportPage'));
const ProfilePage = lazy(() => import('./pages/member/profile/ProfilePage'));

const screenRoutes = {
  163: '/admin',
  164: '/admin/processing/pending',
  165: '/admin/processing/in-progress',
  166: '/admin/processing/rejected',
  167: '/admin/rules',
  168: '/admin/rules/new',
  169: '/admin/directorates',
  170: '/admin/directorates/new',
  171: '/admin/directorates/edit/d1',
  172: '/admin/employees',
  173: '/admin/employees/new',
  174: '/admin/employees/edit/e1',
  175: '/admin/subscriptions',
  176: '/admin/companies',
  179: '/admin/security-groups',
  180: '/admin/user-group-mappings',
  181: '/admin/group-access',
};

const legacyAdminRoutes = [
  ['/processing', '/admin/processing'],
  ['/processing-settings', '/admin/rules'],
  ['/directorates', '/admin/directorates'],
  ['/employees', '/admin/employees'],
  ['/office-codes', '/admin/office-codes'],
  ['/subscriptions', '/admin/subscriptions'],
  ['/security-groups', '/admin/security-groups'],
  ['/user-group-mapping', '/admin/user-group-mappings'],
  ['/admin/processing-settings', '/admin/rules'],
  ['/admin/departments', '/admin/directorates'],
  ['/admin/groups', '/admin/security-groups'],
  ['/group-access', '/admin/group-access'],
  ['/admin/master-data', '/admin/group-access'],
  ['/member-login', '/admin/member-login'],
  ['/reports/member-login', '/admin/reports/member-login'],
  ['/reports/subscriptions', '/admin/reports/subscriptions'],
  ['/reports/disclaimed', '/admin/reports/disclaimed'],
  ['/reports/members', '/admin/reports/members'],
  ['/companies', '/admin/companies'],
  ['/company-details', '/admin/companies'],
];

function canonicalAdminPath(pathname) {
  if (pathname === '/admin/reports') return '/admin/subscriptions';

  const legacyRoute = legacyAdminRoutes.find(([prefix]) =>
    pathname === prefix || pathname.startsWith(`${prefix}/`),
  );
  if (!legacyRoute) return pathname;

  const [legacyPrefix, canonicalPrefix] = legacyRoute;
  return `${canonicalPrefix}${pathname.slice(legacyPrefix.length)}`;
}

// ── Loading screen ──────────────────────────────────────────────────────────
function LoadingScreen() {
  return (
    <div style={{
      display: 'flex', flexDirection: 'column', alignItems: 'center',
      justifyContent: 'center', minHeight: '100vh', gap: 16,
      background: '#f8fafc', fontFamily: 'system-ui, sans-serif',
    }}>
      <div style={{
        width: 36, height: 36,
        border: '3px solid #e2e8f0',
        borderTopColor: '#1e40af',
        borderRadius: '50%',
        animation: 'spin 0.8s linear infinite',
      }} />
      <style>{`@keyframes spin { to { transform: rotate(360deg); } }`}</style>
      <span style={{ fontSize: 14, color: '#64748b' }}>Loading…</span>
    </div>
  );
}

// ── Route guards ────────────────────────────────────────────────────────────

// Redirects unauthenticated users to /login; authenticated users see their portal
function RedirectIfLoggedIn({ children }) {
  const { user, loading } = useAuth();
  if (loading) return <LoadingScreen />;
  if (user) return <Navigate to={`/${user.portal.toLowerCase()}/dashboard`} replace />;
  return children;
}

// Guards a portal route: unauthenticated → /login, wrong portal → own portal
function PortalGuard({ portal }) {
  const { user, loading } = useAuth();
  if (loading) return <LoadingScreen />;
  if (!user) return <Navigate to="/login" replace />;
  if (user.portal !== portal) {
    return <Navigate to={`/${user.portal.toLowerCase()}/dashboard`} replace />;
  }
  return <PortalLayout portal={portal} />;
}

// Catch-all: logged in → own portal dashboard, otherwise → /login
function SmartRedirect() {
  const { user, loading } = useAuth();
  if (loading) return <LoadingScreen />;
  if (user) return <Navigate to={`/${user.portal.toLowerCase()}/dashboard`} replace />;
  return <Navigate to="/login" replace />;
}

function AdminPortalGuard() {
  const { user, loading } = useAuth();
  const { pathname } = useLocation();

  if (loading) return <LoadingScreen />;
  if (!user) return <Navigate to="/AdminLogin" replace />;
  if (user.portal !== 'Admin') {
    return <Navigate to={`/${user.portal.toLowerCase()}/dashboard`} replace />;
  }

  const canonicalPath = canonicalAdminPath(pathname);
  if (canonicalPath !== pathname) {
    return <Navigate to={canonicalPath} replace />;
  }
  if (pathname === '/admin/dashboard') {
    return <Navigate to="/admin" replace />;
  }

  return pathname === '/admin'
    ? <PageTransition><AdminPortal /></PageTransition>
    : <AdminPortal />;
}

function LegacyAdminRedirect() {
  const { pathname } = useLocation();

  if (pathname.startsWith('/screens/')) {
    const route = screenRoutes[pathname.slice('/screens/'.length)];
    if (route) return <Navigate to={route} replace />;
  }

  const canonicalPath = canonicalAdminPath(pathname);
  if (canonicalPath !== pathname) {
    return <Navigate to={canonicalPath} replace />;
  }

  return <SmartRedirect />;
}

// ── App ─────────────────────────────────────────────────────────────────────
function AppRoutes() {
  return (
    <Suspense fallback={<LoadingScreen />}>
    <Routes>
      {/* Auth routes — redirect to portal if already logged in */}
      <Route path="/login" element={
        <RedirectIfLoggedIn><LoginPage /></RedirectIfLoggedIn>
      } />
      <Route path="/AdminLogin" element={
        <RedirectIfLoggedIn><AdminLoginPage /></RedirectIfLoggedIn>
      } />
      <Route path="/signup" element={
        <RedirectIfLoggedIn><SignupPage /></RedirectIfLoggedIn>
      } />
      {/* Activation/OTP are transient; don't redirect mid-flow */}
      <Route path="/AdminPortalLogin/ActivateLogin/:activationKey" element={<EmployeeActivationPage />} />
      <Route path="/AdminPortalLogin/PasswordSetup/:activationKey" element={<EmployeeActivationPage />} />
      <Route path="/master-activation" element={<MasterActivationPage />} />
      <Route path="/otp-verification"  element={<OtpVerificationPage />} />
      <Route path="/forgot-password"   element={<ForgotPasswordPage />} />

      {/* Admin Panel */}
      <Route path="/admin/*" element={<AdminPortalGuard />} />

      {/* Member Portal */}
      <Route path="/member" element={<PortalGuard portal="Member" />}>
        <Route index element={<Navigate to="dashboard" replace />} />
        <Route path="dashboard"     element={<MemberDashboard />} />
        <Route path="cusdecs"       element={<SubscriptionPickerPage portal="member" />} />
        <Route path="containers"    element={<SubscriptionPickerPage portal="member" feature="containers" />} />
        <Route path="subscriptions" element={<SubscriptionsPage />} />
        <Route path="requests"      element={<RequestsPage />} />
        <Route path="requests/new"  element={<NewRequestPage />} />
        <Route path="requests/:id"  element={<RequestDetailPage />} />
        <Route path="cusdec/:subscriptionId"     element={<CusDecWorkspacePage portal="member" />} />
        <Route path="containers/:subscriptionId" element={<ContainersPage portal="member" />} />
        <Route path="notifications" element={<NotificationsPage portal="member" />} />
        <Route path="support"       element={<SupportPage portal="member" />} />
        <Route path="profile"       element={<ProfilePage portal="member" />} />
      </Route>

      {/* Company Portal */}
      <Route path="/company" element={<PortalGuard portal="Company" />}>
        <Route index element={<Navigate to="dashboard" replace />} />
        <Route path="dashboard"           element={<CompanyDashboard />} />
        <Route path="cusdecs"             element={<SubscriptionPickerPage portal="company" />} />
        <Route path="containers"          element={<SubscriptionPickerPage portal="company" feature="containers" />} />
        <Route path="cusdec/:subscriptionId"     element={<CusDecWorkspacePage portal="company" />} />
        <Route path="containers/:subscriptionId" element={<ContainersPage portal="company" />} />
        <Route path="members"             element={<MasterMembersPage />} />
        <Route path="members/:id"         element={<MasterMemberDetailPage />} />
        <Route path="requests"            element={<MasterRequestsPage />} />
        <Route path="requests/:id/plans"  element={<MasterPlanPickerPage />} />
        <Route path="requests/:id"        element={<MasterRequestDetailPage />} />
        <Route path="subscriptions"       element={<MasterSubscriptionsPage />} />
        <Route path="subscriptions/:id"   element={<MasterSubscriptionDetailPage />} />
        <Route path="payments"            element={<ComingSoon title="Payments" />} />
        <Route path="notifications"       element={<NotificationsPage portal="company" />} />
        <Route path="support"             element={<SupportPage portal="company" />} />
        <Route path="profile"             element={<ProfilePage portal="company" />} />
      </Route>

      {/* Catch-all */}
      <Route path="*" element={<LegacyAdminRedirect />} />
    </Routes>
    </Suspense>
  );
}

// Marks the Admin area on <html data-area="admin"> so the shared select style
// (components/ui/select.css) skips it. Nothing else reads this attribute.
function AreaFlag() {
  const { pathname } = useLocation();
  const isAdmin = pathname.startsWith('/admin') || pathname.startsWith('/AdminLogin');
  useLayoutEffect(() => {
    document.documentElement.dataset.area = isAdmin ? 'admin' : 'portal';
  }, [isAdmin]);

  // Tab title for Member, Master and their sign-in pages. Leaving them puts the old title
  // back, so Admin pages keep theirs. Any letter case, because /adminlogin also opens Admin.
  const ownTitle = !/^\/admin/i.test(pathname);
  useLayoutEffect(() => {
    if (!ownTitle) return undefined;
    const previous = document.title;
    document.title = 'CDNS';
    return () => { document.title = previous; };
  }, [ownTitle]);
  return null;
}

export default function App() {
  return (
    <BrowserRouter>
      <AuthProvider>
        <AreaFlag />
        <AppRoutes />
      </AuthProvider>
    </BrowserRouter>
  );
}

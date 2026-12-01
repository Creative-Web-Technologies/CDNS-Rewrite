import { useEffect } from 'react';
import {
  BrowserRouter,
  Link,
  Navigate,
  Route,
  Routes,
  useLocation,
  useNavigate,
} from 'react-router-dom';
import { useAuth } from './contexts/useAuth';
import { PageTransition } from './components/ui';
import AdminPortal from './pages/admin/AdminPortal';
import ForgotPasswordPage from './pages/auth/ForgotPassword/ForgotPasswordPage';
import LoginPage from './pages/auth/Login/LoginPage';
import MasterActivationPage from './pages/auth/MasterActivation/MasterActivationPage';
import OtpVerificationPage from './pages/auth/OtpVerification/OtpVerificationPage';
import PasswordSetupPage from './pages/auth/PasswordSetup/PasswordSetupPage';
import SignupPage from './pages/auth/Signup/SignupPage';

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
  ['/subscriptions', '/admin/subscriptions'],
];

function isPathOrChild(pathname, prefix) {
  return pathname === prefix || pathname.startsWith(`${prefix}/`);
}

function canonicalAdminPath(pathname) {
  if (pathname === '/admin/reports') {
    return '/admin/subscriptions';
  }

  const legacyRoute = legacyAdminRoutes.find(([prefix]) =>
    isPathOrChild(pathname, prefix),
  );
  if (!legacyRoute) return pathname;

  const [legacyPrefix, canonicalPrefix] = legacyRoute;
  return `${canonicalPrefix}${pathname.slice(legacyPrefix.length)}`;
}

function LegacyHashRedirect() {
  const location = useLocation();
  const navigate = useNavigate();

  useEffect(() => {
    if (
      (location.pathname === '/' || location.pathname === '/login') &&
      location.hash.startsWith('#/')
    ) {
      navigate(location.hash.slice(1), { replace: true });
    }
  }, [location.hash, location.pathname, navigate]);

  return null;
}

function ProtectedRoute({ children }) {
  const { user, loading } = useAuth();
  const token = localStorage.getItem('cdns_admin_token');
  if (loading) return <LoadingScreen />;
  if (!token || !user) {
    return <Navigate to="/login" replace />;
  }
  return children;
}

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

function RedirectIfLoggedIn({ children }) {
  const { user, loading } = useAuth();
  if (loading) return <LoadingScreen />;
  if (user) return <Navigate to="/admin" replace />;
  return children;
}

function PageNotFound({ children }) {
  return (
    <main className="page-not-found">
      <h1>Page not found</h1>
      {children ?? <p><Link to="/admin">Open Admin workspace</Link></p>}
    </main>
  );
}

function WorkspaceRouter() {
  const { pathname, hash } = useLocation();

  if (pathname === '/' && hash.startsWith('#/')) {
    return <Navigate to={hash.slice(1)} replace />;
  }

  if (pathname.startsWith('/screens/')) {
    const screenId = pathname.slice('/screens/'.length);
    const route = screenRoutes[screenId];
    return route ? <Navigate to={route} replace /> : <PageNotFound />;
  }

  const canonicalPath = canonicalAdminPath(pathname);
  if (canonicalPath !== pathname) {
    return <Navigate to={canonicalPath} replace />;
  }

  if (pathname === '/') return <Navigate to="/admin" replace />;
  if (pathname === '/dashboard' || pathname === '/dashboard/') {
    return (
      <PageNotFound>
        <p><Link to="/admin">Open Admin workspace</Link></p>
      </PageNotFound>
    );
  }
  if (pathname === '/admin/dashboard') return <Navigate to="/admin" replace />;

  if (pathname === '/member' || pathname.startsWith('/member/')) {
    return (
      <PageNotFound>
        <>
          <p>This workspace is not available in the admin portal.</p>
          <p><Link to="/admin">Open Admin workspace</Link></p>
        </>
      </PageNotFound>
    );
  }
  if (pathname === '/master' || pathname.startsWith('/master/')) {
    return (
      <PageNotFound>
        <>
          <p>This workspace is not available in the admin portal.</p>
          <p><Link to="/admin">Open Admin workspace</Link></p>
        </>
      </PageNotFound>
    );
  }

  if (pathname === '/admin' || pathname.startsWith('/admin/')) {
    return (
      <ProtectedRoute>
        {pathname === '/admin' ? (
          <PageTransition><AdminPortal /></PageTransition>
        ) : (
          <AdminPortal />
        )}
      </ProtectedRoute>
    );
  }

  return <PageNotFound />;
}

export default function App() {
  return (
    <BrowserRouter>
      <LegacyHashRedirect />
      <Routes>
        <Route
          path="/login"
          element={<RedirectIfLoggedIn><LoginPage /></RedirectIfLoggedIn>}
        />
        <Route path="/signup" element={<SignupPage />} />
        <Route path="/otp-verification" element={<OtpVerificationPage />} />
        <Route path="/password-setup" element={<PasswordSetupPage />} />
        <Route path="/master-activation" element={<MasterActivationPage />} />
        <Route path="/forgot-password" element={<ForgotPasswordPage />} />
        <Route path="*" element={<WorkspaceRouter />} />
      </Routes>
    </BrowserRouter>
  );
}

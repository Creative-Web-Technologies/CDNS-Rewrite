import { useCallback, useEffect, useRef, useState } from 'react';
import { Link, NavLink, Outlet, useLocation, useNavigate } from 'react-router-dom';
import {
  LayoutGrid, FileText, Container, BadgeCheck, ClipboardList, Bell,
  LifeBuoy, CreditCard, Users, LogOut, Search, Settings, ClipboardCheck,
  EllipsisVertical,
} from 'lucide-react';
import { apiGet } from '../../lib/api';
import { useAuth } from '../../contexts/useAuth';
import { useMediaQuery } from '../../lib/useMediaQuery';
import { PortalChromeContext } from './portalChrome';
import { ToastProvider } from '../ui/Toast';
import './PortalLayout.css';

// Sri Lanka Customs crest shipped in /public (the official emblem PNG).
const crest = '/Customslogo.png';

// ── Nav configuration per portal ───────────────────────────────────────────
// `primary` fills the rail; `bottom` sits above the avatar. Each item carries
// the subtitle shown under the dashboard greeting / page title.
// `exact`: highlight only on the item's own path (the dashboard is a prefix of
// every page). `match`: extra path prefixes that light this item up, for child
// routes that do not sit under `to` (CusDec workspace is /cusdec/:id).
const MEMBER_NAV = {
  primary: [
    { to: '/member/dashboard',     label: 'Dashboard',     Icon: LayoutGrid,    subtitle: 'Your CDNS activity at a glance.', exact: true },
    { to: '/member/cusdecs',       label: 'CusDecs',       Icon: FileText,      subtitle: 'Declarations matching your TINs.', match: ['/member/cusdec'] },
    { to: '/member/containers',    label: 'Containers',    Icon: Container,     subtitle: 'Containers across your declarations.' },
    { to: '/member/subscriptions', label: 'Subscriptions', Icon: BadgeCheck,    subtitle: 'Your active and past subscriptions.' },
    { to: '/member/requests',      label: 'Requests',      Icon: ClipboardList, subtitle: 'Your subscription requests.' },
    { to: '/member/notifications', label: 'Notifications', Icon: Bell,          subtitle: 'Updates about your account.' },
  ],
  bottom: [
    { to: '/member/support', label: 'Support',  Icon: LifeBuoy,  subtitle: 'Get help with CDNS.' },
    { to: '/member/profile', label: 'Settings', Icon: Settings,  subtitle: 'Your account details.' },
  ],
};

const COMPANY_NAV = {
  primary: [
    { to: '/company/dashboard',     label: 'Dashboard',       Icon: LayoutGrid,     subtitle: 'Company administrator overview.', exact: true },
    { to: '/company/cusdecs',       label: 'Company CusDecs', Icon: FileText,       subtitle: 'Declarations for your company.', match: ['/company/cusdec'] },
    { to: '/company/containers',    label: 'Containers',      Icon: Container,      subtitle: "Containers across your company's declarations." },
    { to: '/company/members',       label: 'Members',         Icon: Users,          subtitle: 'Members and subscriptions.' },
    { to: '/company/requests',      label: 'Requests',        Icon: ClipboardList,  subtitle: 'Subscription requests from members.' },
    { to: '/company/subscriptions', label: 'Subscriptions',   Icon: ClipboardCheck, subtitle: 'Subscriptions you have issued.' },
    { to: '/company/payments',      label: 'Payments',        Icon: CreditCard,     subtitle: 'Subscription payments.' },
    { to: '/company/notifications', label: 'Notifications',   Icon: Bell,           subtitle: 'Updates about your company.' },
  ],
  bottom: [
    { to: '/company/support', label: 'Support',  Icon: LifeBuoy, subtitle: 'Get help with CDNS.' },
    { to: '/company/profile', label: 'Settings', Icon: Settings, subtitle: 'Your account details.' },
  ],
};

// Target key for the account row in the rail (nav rows use their path).
const ACCOUNT_ROW = 'account';

function isNavActive(item, pathname) {
  if (item.exact) return pathname === item.to;
  return [item.to, ...(item.match ?? [])].some((p) => pathname === p || pathname.startsWith(`${p}/`));
}

function initialsOf(user) {
  const a = user?.firstName?.[0] ?? '';
  const b = user?.lastName?.[0] ?? '';
  return (a + b).toUpperCase() || (user?.userName?.[0]?.toUpperCase() ?? '?');
}

function greetingFor(date) {
  const h = date.getHours();
  if (h < 12) return 'Good morning';
  if (h < 18) return 'Good afternoon';
  return 'Good evening';
}

function formatDate(date) {
  return date.toLocaleDateString('en-GB', {
    weekday: 'long', day: 'numeric', month: 'long', year: 'numeric',
  }).toUpperCase();
}

// ── Component ───────────────────────────────────────────────────────────────
export default function PortalLayout({ portal }) {
  const { user, logout, refreshUser } = useAuth();
  const navigate = useNavigate();
  const location = useLocation();

  const isCompany = portal === 'Company';
  const nav = isCompany ? COMPANY_NAV : MEMBER_NAV;
  const allItems = [...nav.primary, ...nav.bottom];
  const active = allItems.find((item) => isNavActive(item, location.pathname));
  const portalKey = portal.toLowerCase();
  const isDashboard = location.pathname === `/${portalKey}/dashboard`;

  // Page-injected header chrome (actions / optional title override).
  const [chrome, setChrome] = useState({});
  const setChromeStable = useCallback((next) => setChrome(next ?? {}), []);

  // Unread notifications drive the header bell dot. Refetched on navigation so
  // reading them on the notifications page clears the dot — and on demand via
  // refreshUnread() for same-route actions (mark-all-read).
  const [unread, setUnread] = useState(0);
  const refreshUnread = useCallback(() => {
    apiGet(`/api/${portalKey}/notifications/unread-count`)
      .then((d) => setUnread(d?.unread ?? 0))
      .catch(() => setUnread(0));
  }, [portalKey]);
  useEffect(() => { refreshUnread(); }, [refreshUnread, location.pathname]);

  // Cache-buster for the avatar image; bumped after a photo upload/delete so the
  // header avatar reloads without a full navigation. We remember which version
  // failed to load so a later version is retried (derived, no effect needed).
  const [photoVersion, setPhotoVersion] = useState(0);
  // Bump the cache-buster and re-fetch the user so the header avatar's
  // hasProfileImage gate reflects an upload/delete without a full navigation.
  const bumpPhotoVersion = useCallback(() => {
    setPhotoVersion((v) => v + 1);
    refreshUser();
  }, [refreshUser]);
  const [failedPhotoVersion, setFailedPhotoVersion] = useState(null);
  const avatarOk = failedPhotoVersion !== photoVersion;

  // Avatar menu (account name and Log out).
  const [menuOpen, setMenuOpen] = useState(false);
  const menuRef = useRef(null);
  const avatarRef = useRef(null);
  useEffect(() => {
    if (!menuOpen) return undefined;
    function onDocClick(e) {
      if (menuRef.current && !menuRef.current.contains(e.target)) setMenuOpen(false);
    }
    // Esc closes the menu and returns focus to the avatar that opened it.
    function onEsc(e) {
      if (e.key !== 'Escape') return;
      setMenuOpen(false);
      avatarRef.current?.focus();
    }
    document.addEventListener('mousedown', onDocClick);
    document.addEventListener('keydown', onEsc);
    return () => {
      document.removeEventListener('mousedown', onDocClick);
      document.removeEventListener('keydown', onEsc);
    };
  }, [menuOpen]);

  // Mobile nav menu.
  const isMobile = useMediaQuery('(max-width: 768px)');
  const [mobileMenuOpen, setMobileMenuOpen] = useState(false);
  const mobileMenuTriggerRef = useRef(null);
  const mobileNavRef = useRef(null);
  const mobileMenuWasOpen = useRef(false);

  useEffect(() => {
    if (mobileMenuWasOpen.current && !mobileMenuOpen) {
      mobileMenuTriggerRef.current?.focus();
    }
    mobileMenuWasOpen.current = mobileMenuOpen;
  }, [mobileMenuOpen]);

  useEffect(() => {
    if (!mobileMenuOpen) return undefined;
    function onDocClick(e) {
      if (
        mobileNavRef.current && !mobileNavRef.current.contains(e.target) &&
        mobileMenuTriggerRef.current && !mobileMenuTriggerRef.current.contains(e.target)
      ) {
        setMobileMenuOpen(false);
      }
    }
    function onEsc(e) { if (e.key === 'Escape') setMobileMenuOpen(false); }
    document.addEventListener('mousedown', onDocClick);
    document.addEventListener('keydown', onEsc);
    return () => {
      document.removeEventListener('mousedown', onDocClick);
      document.removeEventListener('keydown', onEsc);
    };
  }, [mobileMenuOpen]);

  useEffect(() => { setMobileMenuOpen(false); }, [location.pathname]);

  // ── Expandable rail (desktop) ─────────────────────────────────────────────
  // The rail is a 56px icon column that widens to 220px with the names shown.
  //  • ≥1280px: the content shrinks beside it.
  //  • 769–1279px: it opens over the content.
  //  • Opens on mouse hover (100ms) or keyboard focus (:focus-visible).
  const isWide = useMediaQuery('(min-width: 1280px)');
  const [hoverOpen, setHoverOpen] = useState(false);
  const [focusOpen, setFocusOpen] = useState(false);
  const railOpen = hoverOpen || focusOpen;
  const openTimer = useRef(null);
  const closeTimer = useRef(null);

  // Selection target: the mouse-hovered row, else the keyboard-focused row, else
  // the account row while its menu is open, else the current page's item. Only
  // that row gets .is-target, and CSS draws the teal pill on it. Nav rows are
  // keyed by their path; the account row uses ACCOUNT_ROW, which is not a path.
  const [hoverTo, setHoverTo] = useState(null);
  const [focusTo, setFocusTo] = useState(null);
  const targetTo = hoverTo ?? focusTo ?? (menuOpen ? ACCOUNT_ROW : null) ?? active?.to ?? null;
  const accountIsTarget = targetTo === ACCOUNT_ROW;

  // Hover uses a short delay so a passing pointer does not flicker the rail.
  // Touch fires pointer events on tap, so only mouse pointers are used.
  function onRailPointerEnter(e) {
    if (e.pointerType !== 'mouse') return;
    clearTimeout(closeTimer.current);
    openTimer.current = setTimeout(() => setHoverOpen(true), 100);
  }
  function onRailPointerLeave(e) {
    if (e.pointerType !== 'mouse') return;
    setHoverTo(null);
    clearTimeout(openTimer.current);
    closeTimer.current = setTimeout(() => setHoverOpen(false), 200);
  }
  // Keyboard focus only: a mouse click on a link must not latch the rail open.
  function onRailFocus(e) {
    if (e.target.matches(':focus-visible')) setFocusOpen(true);
  }
  function onRailBlur(e) {
    if (!e.currentTarget.contains(e.relatedTarget)) {
      setFocusOpen(false);
      setFocusTo(null);
    }
  }
  useEffect(() => () => {
    clearTimeout(openTimer.current);
    clearTimeout(closeTimer.current);
  }, []);

  // Esc closes the rail when it is open from hover or focus.
  useEffect(() => {
    if (!railOpen) return undefined;
    function onKey(e) {
      if (e.key !== 'Escape') return;
      setHoverOpen(false);
      setFocusOpen(false);
    }
    document.addEventListener('keydown', onKey);
    return () => document.removeEventListener('keydown', onKey);
  }, [railOpen]);

  async function handleLogout() {
    setMenuOpen(false);
    await logout();
    navigate('/login');
  }

  // Default compact (tighter margins) on all pages; dashboards opt out via compactHeader: false.
  const isCompactHeader = chrome.compactHeader !== false;

  // Captured once when the shell mounts — stable across re-renders.
  const [now] = useState(() => new Date());
  const title = isDashboard
    ? `${greetingFor(now)}, ${user?.firstName || 'there'}`
    : (chrome.title ?? active?.label ?? portal);
  const subtitle = chrome.subtitle ?? active?.subtitle;
  const accountName = `${user?.firstName ?? ''} ${user?.lastName ?? ''}`.trim() || 'Account';

  // A plain Link does not get NavLink's active class, so set it (and aria-current) here.
  const renderItem = (item) => {
    const isActive = isNavActive(item, location.pathname);
    const isTarget = item.to === targetTo;
    const { Icon } = item;
    return (
      <Link
        key={item.to}
        to={item.to}
        aria-label={item.label}
        aria-current={isActive ? 'page' : undefined}
        className={`pl-rail__item${isActive ? ' is-active' : ''}${isTarget ? ' is-target' : ''}`}
        onPointerEnter={(e) => { if (e.pointerType === 'mouse') setHoverTo(item.to); }}
        onFocus={(e) => { if (e.target.matches(':focus-visible')) setFocusTo(item.to); }}
      >
        <span className="pl-rail__icon" aria-hidden="true"><Icon size={20} /></span>
        <span className="pl-rail__label">{item.label}</span>
      </Link>
    );
  };

  const renderMobileItem = ({ to, label, Icon }) => (
    <NavLink
      key={to}
      to={to}
      className={({ isActive }) => `pl-mobile-nav__item${isActive ? ' is-active' : ''}`}
      onClick={() => setMobileMenuOpen(false)}
    >
      <Icon size={18} aria-hidden="true" />
      <span>{label}</span>
    </NavLink>
  );

  return (
    <ToastProvider>
    <PortalChromeContext.Provider value={{ setChrome: setChromeStable, refreshUnread, photoVersion, bumpPhotoVersion }}>
      <a className="pl-skip" href="#main-content">Skip to content</a>
      <div className="pl-shell">
        {/* ── Icon rail (desktop) OR mobile top bar ── */}
        {isMobile ? (
          <header className="pl-mobile-bar">
            <div className="pl-mobile-bar__left">
              <NavLink to={`/${portalKey}/dashboard`} className="pl-mobile-bar__logo" aria-label="Sri Lanka Customs — home">
                <img src={crest} alt="" width={28} height={28} />
              </NavLink>
              <span className="pl-mobile-bar__title">{title}</span>
            </div>
            <div className="pl-mobile-bar__right">
              <button type="button" className="pl-iconbtn" aria-label="Search">
                <Search size={18} aria-hidden="true" />
              </button>
              <button
                type="button"
                className="pl-iconbtn"
                aria-label={unread > 0 ? `Notifications, ${unread} unread` : 'Notifications'}
                onClick={() => navigate(`/${portalKey}/notifications`)}
              >
                <Bell size={18} aria-hidden="true" />
                {unread > 0 && <span className="pl-iconbtn__dot" aria-hidden="true" />}
              </button>
              <div className="pl-mobile-nav-wrap">
                <button
                  ref={mobileMenuTriggerRef}
                  type="button"
                  className="pl-iconbtn"
                  aria-label="Menu"
                  aria-haspopup="true"
                  aria-expanded={mobileMenuOpen}
                  aria-controls={mobileMenuOpen ? 'pl-mobile-nav' : undefined}
                  onClick={() => setMobileMenuOpen((o) => !o)}
                >
                  <EllipsisVertical size={18} aria-hidden="true" />
                </button>
                {mobileMenuOpen && (
                  <nav
                    id="pl-mobile-nav"
                    className="pl-mobile-nav"
                    ref={mobileNavRef}
                    aria-label="Navigation"
                  >
                    <div className="pl-mobile-nav__section">
                      {nav.primary.map(renderMobileItem)}
                    </div>
                    <div className="pl-mobile-nav__divider" />
                    <div className="pl-mobile-nav__section">
                      {nav.bottom.map(renderMobileItem)}
                    </div>
                    <div className="pl-mobile-nav__divider" />
                    <div className="pl-mobile-nav__account">
                      <span className="pl-mobile-nav__account-name">{user?.firstName} {user?.lastName}</span>
                      <span className="pl-mobile-nav__account-sub">{user?.userName}</span>
                    </div>
                    <div className="pl-mobile-nav__section">
                      <button
                        type="button"
                        className="pl-mobile-nav__item pl-mobile-nav__item--danger"
                        onClick={handleLogout}
                      >
                        <LogOut size={18} aria-hidden="true" />
                        <span>Log out</span>
                      </button>
                    </div>
                  </nav>
                )}
              </div>
            </div>
          </header>
        ) : (
        <div className={`pl-rail-slot${isWide && railOpen ? ' is-push' : ''}`}>
        <aside
          className={`pl-rail pl-rail--portal${railOpen ? ' is-open' : ''}`}
          aria-label="Primary"
          onPointerEnter={onRailPointerEnter}
          onPointerLeave={onRailPointerLeave}
          onFocus={onRailFocus}
          onBlur={onRailBlur}
        >
          <NavLink to={`/${portalKey}/dashboard`} className="pl-rail__crest" aria-label="Sri Lanka Customs — home">
            <img src={crest} alt="" width={32} height={32} />
          </NavLink>

          <nav className="pl-rail__nav" aria-label="Sections">
            {nav.primary.map(renderItem)}
          </nav>

          <div className="pl-rail__bottom">
            {nav.bottom.map(renderItem)}

            <div className="pl-rail__avatar-wrap" ref={menuRef}>
              <button
                type="button"
                ref={avatarRef}
                className={`pl-rail__avatar${accountIsTarget ? ' is-target' : ''}`}
                aria-haspopup="menu"
                aria-expanded={menuOpen}
                aria-label={`Account menu, ${accountName}`}
                onClick={() => setMenuOpen((o) => !o)}
                onPointerEnter={(e) => { if (e.pointerType === 'mouse') setHoverTo(ACCOUNT_ROW); }}
                onFocus={(e) => { if (e.target.matches(':focus-visible')) setFocusTo(ACCOUNT_ROW); }}
              >
                <span className="pl-rail__avatar-circle">
                  {user?.hasProfileImage && avatarOk ? (
                    <img
                      src={`/api/${portalKey}/profile/photo?v=${photoVersion}`}
                      alt=""
                      className="pl-rail__avatar-img"
                      onError={() => setFailedPhotoVersion(photoVersion)}
                    />
                  ) : initialsOf(user)}
                </span>
                <span className="pl-rail__account-text" aria-hidden="true">
                  <span className="pl-rail__account-name">{accountName}</span>
                  <span className="pl-rail__account-sub">{user?.userName}</span>
                </span>
              </button>
              {menuOpen && (
                <div className="pl-rail__menu" role="menu">
                  <div className="pl-rail__menu-head">
                    <span className="pl-rail__menu-name">{user?.firstName} {user?.lastName}</span>
                    <span className="pl-rail__menu-sub">{user?.userName}</span>
                  </div>
                  <button
                    type="button" role="menuitem" className="pl-rail__menu-item pl-rail__menu-item--danger"
                    onClick={handleLogout}
                  >
                    <LogOut size={16} aria-hidden="true" /> Log out
                  </button>
                </div>
              )}
            </div>
          </div>
        </aside>
        </div>
        )}

        {/* ── Main column ── */}
        <div className="pl-main">
          <header className={`pl-header${isCompactHeader ? ' pl-header--compact' : ''}`}>
            <div className="pl-header__titles">
              {chrome.showDate && <span className="pl-header__date">{formatDate(now)}</span>}
              <h1 className="pl-header__title">{title}</h1>
              {subtitle && <p className="pl-header__subtitle">{subtitle}</p>}
            </div>

            <div className="pl-header__right">
              {chrome.actions && <div className="pl-header__actions">{chrome.actions}</div>}
              <button type="button" className="pl-iconbtn" aria-label="Search">
                <Search size={18} aria-hidden="true" />
              </button>
              <button
                type="button"
                className="pl-iconbtn"
                aria-label={unread > 0 ? `Notifications, ${unread} unread` : 'Notifications'}
                onClick={() => navigate(`/${portalKey}/notifications`)}
              >
                <Bell size={18} aria-hidden="true" />
                {unread > 0 && <span className="pl-iconbtn__dot" aria-hidden="true" />}
              </button>
            </div>
          </header>

          <main className="pl-content" id="main-content">
            <Outlet />
          </main>
        </div>
      </div>

    </PortalChromeContext.Provider>
    </ToastProvider>
  );
}

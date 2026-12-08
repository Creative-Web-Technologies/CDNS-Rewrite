import { useCallback, useEffect, useState } from 'react';
import {
  apiGet,
  apiPost,
  setUnauthorizedHandler,
} from '../lib/api';
import { AuthContext } from './AuthContext.js';

export function AuthProvider({ children }) {
  // user = { userName, firstName, lastName, memberType, portal, hasProfileImage } | null
  const [user, setUser] = useState(null);
  const [loading, setLoading] = useState(true);

  // Let the api client clear the user when any call (other than the auth
  // probe/login) comes back 401; the client then redirects to the matching login.
  useEffect(() => {
    setUnauthorizedHandler(() => setUser(null));
    return () => setUnauthorizedHandler(null);
  }, []);

  const refreshUser = useCallback(async () => {
    try {
      const pathname = window.location.pathname.toLowerCase();
      const isAdminRoute =
        pathname === '/admin' ||
        pathname.startsWith('/admin/') ||
        pathname === '/adminlogin';
      const endpoint = isAdminRoute ? '/api/admin/auth/me' : '/api/auth/me';
      const data = await apiGet(endpoint);
      setUser(data);
      return data;
    } catch {
      setUser(null);
      return null;
    }
  }, []);

  useEffect(() => {
    refreshUser().finally(() => setLoading(false));
  }, [refreshUser]);

  const logout = useCallback(async () => {
    const pathname = window.location.pathname.toLowerCase();
    const isAdminRoute =
      pathname === '/admin' ||
      pathname.startsWith('/admin/') ||
      pathname === '/adminlogin';
    const endpoint = isAdminRoute
      ? '/api/admin/auth/logout'
      : '/api/auth/logout';
    await apiPost(endpoint, {});
    setUser(null);
  }, []);

  return (
    <AuthContext.Provider value={{ user, loading, logout, refreshUser }}>
      {children}
    </AuthContext.Provider>
  );
}

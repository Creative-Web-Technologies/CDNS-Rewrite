import { useCallback, useEffect, useState } from 'react';
import {
  apiGet,
  apiPost,
  clearAuthToken,
  getAuthToken,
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
      const endpoint = getAuthToken() ? '/api/admin/auth/me' : '/api/auth/me';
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

  // Applies a change the server has already saved (e.g. a new name). No request, so a
  // network failure cannot sign the user out the way a failed refreshUser() does.
  const updateUser = useCallback((patch) => {
    setUser((u) => (u ? { ...u, ...patch } : u));
  }, []);

  const logout = useCallback(async () => {
    try { await apiPost('/api/auth/logout', {}); } catch { /* best-effort */ }
    clearAuthToken();
    setUser(null);
  }, []);

  return (
    <AuthContext.Provider value={{ user, loading, logout, refreshUser, updateUser }}>
      {children}
    </AuthContext.Provider>
  );
}

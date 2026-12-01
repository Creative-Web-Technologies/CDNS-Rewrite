// Shared fetch client for the portals. Authenticated calls carry the admin JWT
// and throw an Error carrying { status, code, field } on a non-2xx response.

// Calls that must NOT trigger the global 401 redirect: the auth probe (/me is
// expected to 401 when logged out and is handled by AuthContext) and login
// (a 401 there means bad credentials, surfaced on the login form itself).
const UNAUTHORIZED_EXEMPT = ['/api/auth/me', '/api/auth/login'];
const AUTH_TOKEN_KEY = 'cdns_admin_token';

// AuthContext registers a handler here so a 401 can clear the in-memory user
// before we hard-navigate to /login.
let onUnauthorized = null;
export function setUnauthorizedHandler(handler) {
  onUnauthorized = handler;
}

function handleUnauthorized(url) {
  if (UNAUTHORIZED_EXEMPT.some((path) => url.startsWith(path))) return;

  // Clear the current user, then return to the login route.
  if (onUnauthorized) onUnauthorized();
  if (window.location.pathname !== '/login') {
    window.location.assign('/login');
  }
}

export function getAuthToken() {
  return localStorage.getItem(AUTH_TOKEN_KEY);
}

export function setAuthToken(token) {
  if (typeof token !== 'string' || token.length === 0) {
    throw new TypeError('A non-empty access token is required.');
  }
  localStorage.setItem(AUTH_TOKEN_KEY, token);
}

export function clearAuthToken() {
  localStorage.removeItem(AUTH_TOKEN_KEY);
}

async function request(url, options, responseType = 'json') {
  const headers = new Headers(options.headers);
  const token = getAuthToken();
  if (token && !url.startsWith('/api/auth/login')) {
    headers.set('Authorization', `Bearer ${token}`);
  }

  const res = await fetch(url, { credentials: 'include', ...options, headers });

  if (res.status === 401) {
    clearAuthToken();
    handleUnauthorized(url);
  }

  if (!res.ok) {
    const payload = await res.json().catch(() => ({}));
    const data = payload && typeof payload === 'object' ? payload : {};
    const validationMessages =
      data.errors && typeof data.errors === 'object'
        ? Object.values(data.errors).flat().filter((message) => typeof message === 'string')
        : [];
    const error = new Error(
      data.message || validationMessages[0] || data.title || `HTTP ${res.status}`,
    );
    error.status = res.status;
    error.code = data.code;
    error.field = data.field;
    throw error;
  }

  if (responseType === 'blob') return res.blob();
  return res.json().catch(() => null);
}

export function apiGet(url) {
  return request(url, { method: 'GET' });
}

export function apiGetBlob(url) {
  return request(url, { method: 'GET' }, 'blob');
}

export function apiPost(url, body) {
  return request(url, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
  });
}

export function apiPut(url, body) {
  return request(url, {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
  });
}

export function apiDelete(url, body) {
  return request(url, {
    method: 'DELETE',
    ...(body === undefined
      ? {}
      : { headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) }),
  });
}

export function apiMutation(url, method, body) {
  return apiGet('/api/admin/security/antiforgery').then(({ token }) => {
    if (typeof token !== 'string' || token.length === 0) {
      throw new Error('The server did not provide an anti-forgery token.');
    }

    return request(url, {
      method,
      headers: {
        'X-CSRF-TOKEN': token,
        ...(body === undefined ? {} : { 'Content-Type': 'application/json' }),
      },
      ...(body === undefined ? {} : { body: JSON.stringify(body) }),
    });
  });
}

export function apiUpload(url, formData) {
  return apiGet('/api/admin/security/antiforgery').then(({ token }) => {
    if (typeof token !== 'string' || token.length === 0) {
      throw new Error('The server did not provide an anti-forgery token.');
    }

    return request(url, {
      method: 'POST',
      headers: { 'X-CSRF-TOKEN': token },
      body: formData,
    });
  });
}

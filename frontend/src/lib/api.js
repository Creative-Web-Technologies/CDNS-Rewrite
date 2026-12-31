// Shared fetch client for the portals. Every call sends the session cookie
// (credentials: 'include') and throws an Error carrying { status, code, field }
// on a non-2xx response, so callers can branch on the server's error shape.

// Calls that must NOT trigger the global 401 redirect: the auth probe (/me is
// expected to 401 when logged out and is handled by AuthContext) and login
// (a 401 there means bad credentials, surfaced on the login form itself).
const UNAUTHORIZED_EXEMPT = [
  '/api/auth/me',
  '/api/auth/login',
  '/api/admin/auth/login',
];
const LOGIN_ENDPOINTS = ['/api/auth/login', '/api/admin/auth/login'];
const AUTH_TOKEN_KEY = 'cdns_admin_token';

// AuthContext registers a handler here so a 401 can clear the in-memory user
// before we hard-navigate to /login.
let onUnauthorized = null;
export function setUnauthorizedHandler(handler) {
  onUnauthorized = handler;
}

function handleUnauthorized(url) {
  if (UNAUTHORIZED_EXEMPT.some((path) => url.startsWith(path))) return;

  // Clear the current user, then return to the login page for the current portal.
  clearAuthToken();
  if (onUnauthorized) onUnauthorized();
  const pathname = window.location.pathname.toLowerCase();
  const isAdminPath =
    pathname === '/admin' ||
    pathname.startsWith('/admin/') ||
    pathname === '/adminlogin';
  const loginPath = isAdminPath ? '/AdminLogin' : '/login';
  if (pathname !== loginPath.toLowerCase()) {
    window.location.assign(loginPath);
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
  if (token && !LOGIN_ENDPOINTS.some((path) => url.startsWith(path))) {
    headers.set('Authorization', `Bearer ${token}`);
  }

  const res = await fetch(url, { credentials: 'include', ...options, headers });

  if (res.status === 401) {
    clearAuthToken();
    handleUnauthorized(url);
  }

  if (!res.ok) {
    const data = await res.json().catch(() => ({}));
    const validationMessages =
      data.errors && typeof data.errors === 'object'
        ? Object.values(data.errors).flat().filter((message) => typeof message === 'string')
        : [];
    const error = new Error(
      data.message || validationMessages[0] || data.title || `HTTP ${res.status}`,
    );
    error.status = res.status;
    // Surface code from both plain { code } bodies and ProblemDetails { extensions: { code } }
    error.code = data.code ?? data.extensions?.code;
    error.field = data.field;
    // The whole error body, for callers that need more than the code (e.g. a conflict's current row).
    error.data = data;
    // Set by rate-limited responses (429), e.g. signup resend.
    error.retryAfterSeconds = data.retryAfterSeconds;
    throw error;
  }

  if (responseType === 'blob') return res.blob();
  return res.json().catch((error) => {
    // Timed out while the body was arriving: a failure, not an empty answer.
    if (options.signal?.aborted) throw error;
    return null;
  });
}

// `signal` is optional: an AbortSignal that gives up on the request (e.g. a timeout).
export function apiGet(url, { signal } = {}) {
  return request(url, { method: 'GET', signal });
}

export function apiGetBlob(url) {
  return request(url, { method: 'GET' }, 'blob');
}

// `headers` is optional and only adds to the defaults (e.g. X-Turnstile-Token on login).
export function apiPost(url, body, headers = {}) {
  return request(url, {
    method: 'POST',
    headers: { ...headers, 'Content-Type': 'application/json' },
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

// Multipart upload (e.g. a profile photo). No Content-Type header: the browser
// sets the multipart boundary. Include the Admin API antiforgery token.
export function apiUpload(url, formData) {
  if (!url.startsWith('/api/admin/')) {
    return request(url, { method: 'POST', body: formData });
  }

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

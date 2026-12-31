# Security headers: what the API sends, and what the SPA host must send

This document is for whoever hosts the React build (the SPA). The API sends its own headers on
every response it produces, but it does **not** serve the SPA's HTML, JavaScript or CSS. Those files
come from a separate host (static hosting, a CDN or a reverse proxy), and that host must set the
headers below. Nothing in this repository configures that host.

## 1. Already sent by the API

These are set in `backend/src/Cdns.Api/Security/SecurityHeadersExtensions.cs` on every API response,
including 400 and 429 responses:

| Header | Value |
|---|---|
| `X-Content-Type-Options` | `nosniff` |
| `Referrer-Policy` | `strict-origin-when-cross-origin` |
| `X-Frame-Options` | `DENY` |
| `Permissions-Policy` | `accelerometer=(), camera=(), geolocation=(), gyroscope=(), magnetometer=(), microphone=(), payment=(), usb=()` |
| `Content-Security-Policy` | `default-src 'none'; frame-ancestors 'none'` (enforced) |
| `Strict-Transport-Security` | `max-age=2592000` (30 days), sent only outside Development, over HTTPS, not for `localhost` |

The Kestrel `Server` header is turned off in `Program.cs`.

## 2. Required on the SPA host

Set these on the HTML document, and ideally on every response from the SPA host.

### Enforced

```
Content-Security-Policy: frame-ancestors 'none'
X-Frame-Options: DENY
X-Content-Type-Options: nosniff
Referrer-Policy: strict-origin-when-cross-origin
Permissions-Policy: accelerometer=(), camera=(), geolocation=(), gyroscope=(), magnetometer=(), microphone=(), payment=(), usb=()
Strict-Transport-Security: max-age=2592000
```

`Strict-Transport-Security` has no `includeSubDomains` and no `preload`. Add them only after every
subdomain is confirmed to serve HTTPS. A browser that has seen this header keeps it for the full
`max-age`, so test over HTTPS before turning it on.

### Report-only Content-Security-Policy

Send this as `Content-Security-Policy-Report-Only` first. Collect the violation reports for a week or
more, then turn it into an enforced `Content-Security-Policy`.

```
Content-Security-Policy-Report-Only:
  default-src 'self';
  script-src 'self' https://challenges.cloudflare.com;
  style-src 'self' 'unsafe-inline' https://cdnjs.cloudflare.com https://fonts.googleapis.com;
  font-src 'self' https://cdnjs.cloudflare.com https://fonts.gstatic.com;
  img-src 'self' data: blob:;
  frame-src https://challenges.cloudflare.com;
  connect-src 'self' https://challenges.cloudflare.com;
  object-src 'none';
  base-uri 'self';
  form-action 'self'
```

If the API is served from a different origin than the SPA, add that origin to `connect-src` and
`img-src`. Profile photos are served by the API (`/api/member/profile/photo`), so `img-src` needs it too.

## 3. Origins the frontend loads, and why

| Origin | Loaded by | Directive |
|---|---|---|
| `'self'` | The Vite build: scripts, the SVG and PNG assets, and any self-hosted fonts in `frontend/public/fonts` that are referenced by CSS | `script-src`, `font-src`, `img-src`, `connect-src` |
| `https://challenges.cloudflare.com` | Turnstile script (`frontend/src/pages/auth/TurnstileWidget.jsx:3`), its iframe, and its API calls | `script-src`, `frame-src`, `connect-src` |
| `https://cdnjs.cloudflare.com` | Font Awesome stylesheet and its web fonts (`frontend/index.html:8`) | `style-src`, `font-src` |
| `https://fonts.googleapis.com` | Inter font `@import` (`frontend/src/styles/tokens.css:2` and `frontend/src/tokens.css:2`) | `style-src` |
| `https://fonts.gstatic.com` | Font files that the Google Fonts stylesheet points to. Not loaded directly in the code. | `font-src` |
| `data:` and `blob:` | Inline images and generated images | `img-src` |

### Why `'unsafe-inline'` is in `style-src`

React sets many element styles as inline `style` attributes, and the motion library may inject styles
at runtime. Removing `'unsafe-inline'` may break the layout. The report-only run will show whether the
violations come from these inline styles. Confirm this before enforcing. Do not assume it is needed.

### Not included, on purpose

- `'unsafe-eval'` and `'unsafe-inline'` for scripts. The Vite production build loads only external
  module files. If a violation report shows otherwise, investigate it. Do not add the directive.
- Any third-party analytics or error reporting. None is present in the repository.

## 4. Checklist for the host

1. Serve the SPA over HTTPS only, and redirect HTTP to HTTPS.
2. Send the enforced headers in section 2 on the HTML document.
3. Send the report-only CSP in section 2 and collect violation reports.
4. Remove `'unsafe-inline'` from `style-src` only if the reports show it is not needed.
5. Turn the report-only CSP into an enforced `Content-Security-Policy` once the reports are clean.
6. Turn on `includeSubDomains` or `preload` only after a separate review.

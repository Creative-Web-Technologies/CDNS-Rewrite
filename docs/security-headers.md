# Security headers

The API sends security headers on every response. It can also serve the React build: when
`wwwroot/index.html` exists next to the API, as in the IIS package (see `INSTALL.md`), the same
application serves the pages and `/api`. In local development there is no `wwwroot`, and Vite serves
the pages without these headers.

If the pages are ever hosted somewhere else (static hosting, a CDN), that host must send the headers in
sections 1 and 2 itself.

## 1. Sent on every response

Set in `backend/src/Cdns.Api/Security/SecurityHeadersExtensions.cs`, including on 400, 404 and 429
responses:

| Header | Value |
|---|---|
| `X-Content-Type-Options` | `nosniff` |
| `Referrer-Policy` | `strict-origin-when-cross-origin` |
| `X-Frame-Options` | `DENY` |
| `Permissions-Policy` | `accelerometer=(), camera=(), geolocation=(), gyroscope=(), magnetometer=(), microphone=(), payment=(), usb=()` |
| `Content-Security-Policy` | One of the two policies below (enforced) |
| `Strict-Transport-Security` | `max-age=2592000` (30 days), sent only outside Development, over HTTPS, not for `localhost` |

The Kestrel `Server` header is turned off in `Program.cs`. IIS adds its own `Server` header.

`index.html` is also sent with `Cache-Control: no-cache`, so browsers pick up a new version at once.

## 2. The two Content-Security-Policy values

The response's content type decides which one is sent.

**Strict policy**, for everything that is not HTML (JSON, errors, scripts, images):

```
default-src 'none'; frame-ancestors 'none'
```

**Page policy**, for `text/html` responses only. It is one line; it is split here to make it readable:

```
default-src 'none';
script-src 'self' https://challenges.cloudflare.com;
style-src 'self' 'unsafe-inline' https://cdnjs.cloudflare.com https://fonts.googleapis.com;
font-src 'self' https://cdnjs.cloudflare.com https://fonts.gstatic.com;
img-src 'self' data: blob:;
connect-src 'self';
frame-src https://challenges.cloudflare.com;
base-uri 'none'; form-action 'none'; frame-ancestors 'none'
```

## 3. What the frontend uses, and the rule that covers it

| Used | Where | Rule |
|---|---|---|
| Built scripts | Vite build, loaded by `index.html` | `script-src 'self'` |
| Turnstile script | `frontend/src/pages/auth/TurnstileWidget.jsx:3` | `script-src https://challenges.cloudflare.com` |
| Turnstile frame | Created by the Turnstile script | `frame-src https://challenges.cloudflare.com` |
| Built stylesheets | Vite build | `style-src 'self'` |
| Font Awesome stylesheet | `frontend/index.html:8` | `style-src https://cdnjs.cloudflare.com` |
| Inter stylesheet from Google Fonts | `frontend/src/styles/tokens.css:2` | `style-src https://fonts.googleapis.com` |
| Inline `<style>` elements | `frontend/src/App.jsx:117`, and the print window in `frontend/src/pages/admin/SubscriptionPage.jsx:168` | `style-src 'unsafe-inline'` |
| Own fonts | `frontend/src/styles.css:3` and `:9` | `font-src 'self'` |
| Font Awesome font files | Named by its stylesheet | `font-src https://cdnjs.cloudflare.com` |
| Google font files | Named by its stylesheet | `font-src https://fonts.gstatic.com` |
| Logos, icons, member photos | `frontend/public`, `/api/.../profile/photo` | `img-src 'self'` |
| `data:` images | `frontend/src/components/ui/select.css:35`, and small SVGs that Vite puts inline | `img-src data:` |
| `blob:` images | Admin photo: `frontend/src/pages/admin/AdminPortal.jsx:918`, `AdminProfilePage.jsx:138` and `:176` | `img-src blob:` |
| API calls | `frontend/src/lib/api.js:39`, relative addresses only | `connect-src 'self'` |

CSV and Excel exports are `blob:` downloads (`frontend/src/model.ts:113`,
`SubscriptionPage.jsx:149`). They are saved, not loaded into the page, so they need no rule.

The frontend has no inline scripts, `eval`, workers, sockets, media, plug-ins or `<base>` element, and
its forms are submitted by script. Those stay blocked by `default-src`, `base-uri` and `form-action`.

### Rules for changes

- Never add `'unsafe-inline'` or `'unsafe-eval'` to `script-src`.
- A new outside address in the frontend needs a rule in `PageContentSecurityPolicy` and a row above.
  Vite does not send the policy, so the problem only shows when the API serves the page.
- React sets `style={...}` through the browser's style API, which the policy does not block. So
  `'unsafe-inline'` for styles is only there for the `<style>` elements in the table, and for any that
  the libraries add.

## 4. Checklist for a real server

1. Serve over HTTPS only, and redirect HTTP to HTTPS.
2. Set `Proxy:KnownProxies` or `Proxy:KnownNetworks` to the real proxy. Outside Development, empty lists
   mean that forwarded headers from anyone are trusted.
3. Turn on `includeSubDomains` or `preload` for HSTS only after every subdomain is confirmed to serve
   HTTPS. A browser keeps that header for the full `max-age`.

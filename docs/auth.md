# Authentication

## Overview

CDNS uses ASP.NET Core cookie authentication. The Member portal uses the existing `session_id` cookie backed by `member_login_sessions`. The Admin portal uses the `cdns_admin` cookie and ASP.NET Core cookie authentication.

There is no access token in the API response or browser storage.

## Admin sequence

```mermaid
sequenceDiagram
    actor User
    participant Browser
    participant API
    participant DB

    User->>Browser: Submit Admin credentials
    Browser->>API: POST /api/admin/auth/login
    API->>DB: Validate employee, password, status, and roles
    API->>API: Create encrypted cookie with employee, session id, login_at, fingerprint
    API-->>Browser: Set cdns_admin; 200 with portal
    Browser->>API: GET /api/admin/auth/me (credentials included)
    API->>DB: Re-check employee status
    API-->>Browser: 200 with Admin identity
```

The Admin cookie is HTTP-only, `SameSite=Strict`, and `Secure` outside Development. It is scoped to `/` and has a 60-minute sliding lifetime. The `login_at` claim enforces an eight-hour absolute cap.

## Validation

Every Admin request is validated against the database. The handler rejects the cookie when:

- the employee is missing, inactive, suspended, or deleted;
- the cookie is older than eight hours;
- the password hash fingerprint changed;
- the session id is in the logout block list.

Roles and permissions are read from the database for every authorization decision. They are not trusted from cookie claims.

## Logout

`POST /api/admin/auth/logout` adds the session id to the in-memory block list until the eight-hour absolute expiry, then signs out and expires the cookie. The subsequent request with the copied cookie receives `401`.

## API behavior

- unauthenticated Admin API requests return `401`;
- authenticated users without permission return `403`;
- API routes do not redirect to a login page;
- frontend requests use `credentials: 'include'`;
- state-changing Admin requests use the existing antiforgery header `X-CSRF-TOKEN`.

## Data Protection keys

Cookie decryption keys are persisted at `DataProtection:KeyRingPath`. Configure it per environment with `DataProtection__KeyRingPath`. Docker Compose persists the key ring in a named volume.

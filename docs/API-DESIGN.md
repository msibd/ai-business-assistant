# API Design

Version 0.1 (draft for approval)

## Conventions
- REST over HTTPS, JSON, base path `/api/v1`. Tenant routes: `/api/v1/orgs/{orgId}/...`.
- Auth: Identity cookie (D8 option A). State-changing requests require the antiforgery header `X-XSRF-TOKEN`.
- Errors: RFC 9457 ProblemDetails `{ type, title, status, detail, traceId, errors? }`; no internal details.
- Pagination: cursor-based `?cursor=...&limit=50` (max 100) → `{ items, nextCursor }`. Cursor = opaque
  base64 of (sort key, id). Better than offset for a constantly growing inbox.
- Filtering/sorting via explicit query params only (no generic query language).
- Idempotency: `Idempotency-Key` header supported on POSTs that send messages or create orders.
- Concurrency: `ETag` / `If-Match` on edits of config, knowledge and products (maps to `xmin`).
- Status codes: 200, 201 (+Location), 204, 400, 401, 403, 404 (also used for other tenants' resources —
  do not reveal existence), 409, 412, 422, 429.
- OpenAPI document at `/openapi/v1.json` (non-production only, or protected).

## Endpoints (MVP)

Role column = minimum role (Owner > Admin > Agent > Viewer). SA = super admin.

### Auth & account
| Method | Path | Role | Purpose |
|---|---|---|---|
| POST | /auth/register | public | create account, send verification email |
| POST | /auth/verify-email | public | confirm token |
| POST | /auth/login | public | cookie sign-in (rate limited); 204, then call GET /me and GET /auth/antiforgery again (token is bound to the user) |
| POST | /auth/resend-verification | public | always 202 |
| POST | /auth/logout | user | |
| POST | /auth/forgot-password, /auth/reset-password | public | |
| POST | /auth/2fa/setup, /auth/2fa/enable, /auth/2fa/disable | user | TOTP (enable/disable need a current code; enable returns recovery codes) |
| POST | /auth/login/2fa | pending 2FA cookie | `{ code, useRecoveryCode }` completes a sign-in when login returned `requiresTwoFactor` |
| GET | /auth/antiforgery | public | issue XSRF token |
| GET | /me | user | profile + memberships |

### Organizations & team
| Method | Path | Role |
|---|---|---|
| POST | /orgs | verified user |
| GET / PATCH | /orgs/{orgId} | Viewer / Admin |
| GET | /orgs/{orgId}/members | Admin |
| PATCH / DELETE | /orgs/{orgId}/members/{memberId} | Owner (role change), Admin (remove agent/viewer), anyone (leave self) |
| POST | /orgs/{orgId}/transfer-ownership | Owner — `{ memberId }`; old owner becomes Admin |
| POST / GET | /orgs/{orgId}/invitations | Admin |
| DELETE | /orgs/{orgId}/invitations/{id} | Admin |
| POST | /invitations/{token}/accept | user |

### Billing & usage
| GET | /orgs/{orgId}/subscription | Owner |
| GET | /orgs/{orgId}/usage?period=2026-11 | Admin |

### Channels
| Method | Path | Role | Purpose |
|---|---|---|---|
| POST | /orgs/{orgId}/channels/facebook/connect | Owner/Admin | exchange Facebook Login code server-side, list Pages |
| POST | /orgs/{orgId}/channels/facebook/pages | Owner/Admin | connect selected Pages (store encrypted token, subscribe webhook) |
| GET | /orgs/{orgId}/channels | Admin | list connections + health (never tokens) |
| DELETE | /orgs/{orgId}/channels/{channelId} | Owner/Admin | disconnect |

### Webhooks (public, signature-verified, not cookie-authenticated)
| GET | /webhooks/meta | Meta verification challenge (`hub.verify_token`) |
| POST | /webhooks/meta | events; verify `X-Hub-Signature-256`, persist, 200 |
| POST | /webhooks/meta/data-deletion | Meta data deletion callback (signed request) |
| POST | /webhooks/meta/deauthorize | app removed by user |

### Inbox & customers
| Method | Path | Role |
|---|---|---|
| GET | /orgs/{orgId}/conversations?status=&mode=&assigned=me&cursor= | Agent (Viewer read-only) |
| GET | /orgs/{orgId}/conversations/{id} | Viewer |
| GET | /orgs/{orgId}/conversations/{id}/messages?cursor= | Viewer |
| POST | /orgs/{orgId}/conversations/{id}/messages | Agent (Idempotency-Key) |
| POST | /orgs/{orgId}/conversations/{id}/takeover | Agent |
| POST | /orgs/{orgId}/conversations/{id}/return-to-ai | Agent |
| POST | /orgs/{orgId}/conversations/{id}/assign | Agent (self) / Admin (anyone) |
| POST | /orgs/{orgId}/conversations/{id}/close , /reopen | Agent |
| POST | /orgs/{orgId}/conversations/{id}/read | Agent |
| GET | /orgs/{orgId}/customers?search=&cursor= | Viewer |
| GET / PATCH | /orgs/{orgId}/customers/{id} | Viewer / Agent |

### AI agent & knowledge
| GET / PUT | /orgs/{orgId}/ai-agent | Viewer / Admin |
| POST | /orgs/{orgId}/ai-agent/test | Admin — playground reply, not sent to Messenger, counts usage |
| GET / POST | /orgs/{orgId}/knowledge | Viewer / Admin |
| GET / PUT / DELETE | /orgs/{orgId}/knowledge/{id} | Viewer / Admin |
| GET | /orgs/{orgId}/knowledge/gaps [PROPOSED] | Admin |

### Healthcare pack (MVP)

> **As implemented (slice 3.1):** setup rows are never deleted — `POST …/{id}/deactivate` and `/activate`
> replace DELETE for locations, doctors and services. Leave/changed hours live under **`/clinic/overrides`**
> (create returns `{ override, affectedBookings }`). `GET /clinic/sessions?from=&to=&doctorId=` creates missing
> sessions on demand (max 31 days). Booking: `POST /appointments` with `{ sessionId, patientName, patientPhone,
> patientAge?, visitType: new|follow_up|report, serviceId?, walkIn }` → 201; errors `session_full`,
> `session_closed`, `session_in_past`, `walk_in_today_only`. Status: `POST /appointments/{id}/arrived|seen|no-show|cancel|reschedule`.

| Method | Path | Role |
|---|---|---|
| GET / POST | /orgs/{orgId}/clinic/locations | Viewer / Admin |
| PUT / DELETE | /orgs/{orgId}/clinic/locations/{id} | Admin |
| GET / POST | /orgs/{orgId}/clinic/doctors | Viewer / Admin |
| PUT / DELETE | /orgs/{orgId}/clinic/doctors/{id} | Admin |
| GET / POST / PUT / DELETE | /orgs/{orgId}/clinic/services[/{id}] | Viewer / Admin |
| GET / POST / PUT / DELETE | /orgs/{orgId}/clinic/doctors/{id}/schedules[/{scheduleId}] | Viewer / Admin |
| GET / POST / DELETE | /orgs/{orgId}/clinic/exceptions[/{id}] | Viewer / Admin |
| GET | /orgs/{orgId}/clinic/sessions?date=&doctorId= | Viewer — queue view |
| POST | /orgs/{orgId}/clinic/sessions/{id}/close | Agent — stop new bookings |
| GET | /orgs/{orgId}/appointments?date=&doctorId=&status=&cursor= | Viewer |
| POST | /orgs/{orgId}/appointments | Agent — walk-in / phone booking (Idempotency-Key) |
| POST | /orgs/{orgId}/appointments/{id}/arrived , /seen , /no-show , /cancel | Agent |
| POST | /orgs/{orgId}/appointments/{id}/reschedule | Agent |

### Commerce pack (2nd pack, after MVP)
| GET / POST | /orgs/{orgId}/products | Viewer / Admin |
| GET / PUT / DELETE | /orgs/{orgId}/products/{id} | Viewer / Admin |
| GET / POST / PUT / DELETE | /orgs/{orgId}/delivery-zones[/{id}] | Viewer / Admin |
| GET | /orgs/{orgId}/order-drafts?status= | Agent |
| POST | /orgs/{orgId}/order-drafts/{id}/confirm , /reject | Agent |
| PATCH | /orgs/{orgId}/order-drafts/{id} | Agent |

### Analytics
| GET | /orgs/{orgId}/analytics/summary?from=&to= | Admin |

### Super admin (`/api/v1/admin`, SA + 2FA, every call audited)
| GET | /admin/organizations?search=&cursor= |
| GET | /admin/organizations/{orgId} (read-only summary, usage, cost) |
| POST | /admin/organizations/{orgId}/suspend , /reactivate |
| PUT | /admin/organizations/{orgId}/subscription |
| GET / POST / PUT | /admin/plans |
| GET | /admin/jobs?status=failed , POST /admin/jobs/{id}/retry |
| GET | /admin/webhook-events?status=failed |
| GET | /admin/audit-logs?orgId=&actor=&from= |

### Health
| GET | /health/live , /health/ready (DB check) — not exposed publicly with details |

## SignalR
- Hub: `/hubs/inbox`, cookie-authenticated.
- Client calls `JoinOrganization(orgId)`; server verifies membership before adding to group `org:{orgId}`.
- Server → client events: `ConversationUpdated`, `MessageCreated`, `HandoffRequested`, `UsageLimitReached`.
  Payloads contain ids and display data only; the client refetches details through REST when needed.
- Clients never send messages through the hub (all writes go through REST, so validation and
  authorization live in one place).

## Internal AI tool contracts
Tool arguments come from the model and are validated like any external input. Org/conversation/customer
ids are injected from the server context.

### Healthcare pack (MVP)
| Tool | Arguments | Returns | Side effect |
|---|---|---|---|
| `list_doctors` | service_or_specialty (optional text) | doctors with locations, services | none |
| `get_available_sessions` | doctor_id, location_id (opt), from_date, days ≤ 14 | sessions with date, time, free serials, fees | none |
| `book_serial` | session_id, patient_name, patient_phone (BD format validated), visit_type, service_id (opt), patient_age (opt) | serial_no, booking_code, date, time, address, fee | creates appointment (atomic capacity check); D20 decides instant vs pending |
| `find_my_appointments` | — | upcoming appointments created by this Messenger identity | none |
| `cancel_appointment` | appointment_id or booking_code | ok / not found | only own appointments of this identity |
| `reschedule_appointment` | appointment_id, new_session_id | new serial details | cancel + book in one transaction |
| `handoff_to_human` | reason (enum incl. `medical_question`, `emergency`), summary | ok | handling_mode=human, notify staff |

### Commerce pack (2nd pack, after MVP)

| Tool | Arguments | Returns | Side effect |
|---|---|---|---|
| `search_products` | query (string), limit ≤ 5 | id, name, price range, in_stock | none |
| `get_product_details` | product_id | variants with price, stock, attributes | none |
| `get_delivery_charge` | area_text | matched zone, charge, days, or "unknown" | none |
| `create_order_draft` | items[{variant_id, qty}], name, phone, address, zone_id | draft id, server-computed total | creates draft (needs human confirm) |
| `handoff_to_human` | reason (enum), summary | ok | sets handling_mode=human, notifies agents |

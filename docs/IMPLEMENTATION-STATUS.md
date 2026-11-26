# Implementation Status

## Current phase: 5 — AI reply engine (branch `feature/ai-engine`, plan `docs/PHASE-5-AI-ENGINE-PLAN.md`, approved 2026-11-26)
Roadmap reorganised 2026-11-26 around packages P1 (chatbot), P2 (automation), P3 (owner assistant); see `ROADMAP.md`.

### Messenger delivery/read receipts (owner request 2026-11-26)
- Pages are subscribed to `messages, message_echoes, message_deliveries, message_reads` (already-connected Pages must
  be connected again once to add the two new fields). Webhook ingest stores receipts with key
  `delivery|read:{page}:{psid}:{watermark}` (dedupe), the processor moves per-conversation watermarks
  (`customer_delivered_up_to`, `customer_read_up_to`, never backwards). Inbox shows ✓ sent, ✓✓ delivered, highlighted
  ✓✓ read. Migration `MessengerReceipts`. Also: Facebook Login for Business Page lookup fallback (`8b3df32`), and the
  architecture test finds the repo root from its source path (works with `--artifacts-path`).
- Meta fact found: while the Meta app is **unpublished**, Meta delivers only dashboard test webhooks — not even admins'
  real messages. Real end-to-end Messenger testing needs the app published (privacy policy + data deletion URLs first).
- Tests: backend 181 (180 + the fixed architecture test), frontend 20/20.

### Super Admin login (Phase 10 part 1, pulled forward by the owner) — committed `4b8bff3`
- `platform_admin` flag (existing `users.is_platform_admin`) granted/revoked **only** by a server command:
  `dotnet run --project src/backend/MSI.AI.BusinessAssistant.Api -- grant-platform-admin <email>` (requires a verified
  email; audited; resets the security stamp so the user signs in again).
- `/api/v1/admin/*` (stats, organizations with owner + verification status + search/filter, organization detail,
  clients → their businesses): platform admin **and** 2FA required, checked from the database on every request;
  others get 404. Summaries only — no patient data or message text. Viewing a business is audited.
- `organizations.verification_status` (unverified/submitted/verified/rejected) + `verified_at`; migration
  `OrganizationVerification` applied to dev DB. Submit/approve/reject flow and enforcement come next (ROADMAP).
- Frontend `/admin` (stats, businesses tab, clients tab, detail page), "Platform admin" link in the sidebar,
  platform admins without a clinic land on `/admin`.
- Test infra: test connection strings allow 60 s (4-core machine shared with Docker timed out at 15 s).
- Tests: backend 177/177, frontend 20/20, typecheck, lint.

### Slice 5.3 result (AI settings UI + test console) — committed `1aa96b2`
- Backend: pipeline split into `AiReplyEngine` (shared) and `AiReplyJob` (Messenger); `POST /ai/test` (Admin) runs the
  same engine for the owner with `AiRunContext.ForTest`: tools that change data dry-run (`TEST01` booking preview, no
  customer edits, nothing sent), separate monthly test limit, runs marked `is_test`.
- Guard fixed while adding test mode: "own bookings" lookups now require a customer identity (a null identity could
  otherwise have matched every staff booking).
- Frontend: `/o/{slug}/ai` (admin) — on/off, name, tone, language, model tier, greeting, clinic info, instructions,
  booking mode, handoff keywords, opening hours, outside-hours behaviour, usage card, "Try the AI" console.
  Inbox thread shows AI/team badge, handoff reason, and "stop the AI" / "give back to the AI".
- Local HTTPS dev setup for Facebook Login (see CLAUDE.md), minimum Page permissions.
- Verified: backend 173/174 in an alternate artifacts folder (the 1 failure is the architecture test that cannot find
  the repo root from that folder — re-run normally once the owner's API process is stopped); frontend 19/19,
  typecheck, lint, build. Not verified: browser check (the in-app browser does not trust the local dev certificate),
  real model (no API key yet).

### Slice 5.2 result (AI reply pipeline, backend) — committed `be6d7b2`
- `AiReplyScheduler` (debounced `ai_reply` job per conversation) triggered from the Messenger processor; new
  conversations start in AI mode only when the business has the AI on (D24).
- `AiReplyJob`: guard (AI on, AI mode, open, 24 h window, not yet answered) → deterministic checks without the model
  (emergency → fixed 999 message; media-only, "talk to a person", owner keywords, closed hours → handoff) →
  monthly limit → model with tools (`IChatClient` + function invocation, max 5 rounds, sequential) → output checks
  (every 2+ digit number must come from tool results / clinic info / customer text; medicine & dosage wording
  blocked) → send via `OutboundMessenger` or hand off with a polite message. Every attempt recorded in `ai_runs`.
- Healthcare tools reuse the staff handlers (`BookForCustomerAsync` shares the atomic booking code); AI bookings are
  linked to the customer's Messenger identity, so cancel/reschedule only work on the customer's own bookings.
  Request-mode clinics (D20) get a handoff instead of a booking.
- API: `POST /conversations/{id}/takeover`, `/return-to-ai`; conversation DTO has `handoffReason`.
- Migration `AiReplyEngine` (appointments → identity/conversation links, conversations.handoff_reason), applied to dev DB.
- Bug found by tests and fixed: optional tool parameters without defaults were treated as required by
  Microsoft.Extensions.AI, so a model omitting e.g. `serviceId` made the tool fail.
- Tests: backend 172/172 (new: 6 unit safety, 10 integration with a scripted fake model). No real model call yet.

### Slice 5.1 result (AI foundation, backend) — committed `f986fae`
- Packages pinned: `Anthropic` 13.14.0, `Microsoft.Extensions.AI` / `.Abstractions` 10.11.1 (no 11.x).
- Domain `AiAgents`: `AiAgent` (settings, business hours, validation, safe default = off), `AiRun` (tokens, cost,
  outcome; no message text), `AiUsageMonthly`, `AiModelPrice.Estimate`.
- Infrastructure: `AiOptions` (section `AI`; key only via user-secrets/env), `AiConfiguration`,
  `AnthropicChatClientFactory` (`AsIChatClient` per tier), `AiUsageCounter` (atomic upsert with limit).
- API: `GET/PUT /api/v1/orgs/{orgId}/ai/agent`, `GET /ai/usage` (Admin). Audit `ai_agent.enabled|disabled|updated`
  without free text. Migration `AiAgentsAndUsage` applied to dev DB.
- Test infra fix: each test factory clears its Npgsql pool on dispose (suite hit PostgreSQL `max_connections`).
- Tests: backend 150/150 (new: 8 unit, 6 integration incl. concurrent limit). No model call yet (no API key needed).
- Also: `docs/CUSTOMER-INTERVIEW-SCRIPT.md` for the owner's 5 clinic interviews.

## Phase 4 — Facebook Page + inbox · complete (branch `feature/facebook-inbox`; 4.1 `5fadca3`, 4.2 `95cdd69`, not merged)

### Slice 4.2 result (frontend inbox + Page connection)
- `/o/{slug}/inbox`: conversation list (open / unread / closed / only mine, load more), thread with reply box
  (Enter sends, Idempotency-Key per typed message, 2000-char limit, 24 h window notice), take over / release,
  close / reopen, patient details panel (xl screens). Phones: one column switched by `?c=`.
- Realtime: `@microsoft/signalr` 10.0.11 (matches ASP.NET Core 10; 11.x not used). Hub events only carry a
  conversation id; data is reloaded over REST. "Live updates on/off" indicator; rejoin + refresh after reconnect.
- `/o/{slug}/channels` (admin): Facebook Login via Meta JS SDK (`NEXT_PUBLIC_META_APP_ID`), choose Pages,
  connect, reconnect when the token is invalid, disconnect with confirmation. Without an App ID it shows a notice.
- `/me` memberships now include `memberId` (used for "assign to me").
- Fixes found by the browser check: CORS now allows `Idempotency-Key` and the SignalR headers; the Messenger name
  lookup no longer blocks an incoming message on timeout or an unreadable token; a reply never stays stuck as
  `queued` when Graph is unreachable or the token cannot be decrypted (marked failed / channel needs reconnect).
- Verified: backend 136/136, frontend Vitest 18/18, typecheck, lint, build. Browser (E2E Test Clinic, local fake
  Page + signed local webhook): message arrives live, opens, reply failure shown, channel shows "needs reconnect",
  disconnect works. Not verified: real Facebook Login and real sending (needs the owner's Meta app).

### Slice 4.1 result (backend: channels, Meta webhooks, jobs, inbox API, SignalR)
- Domain: `ChannelConnection`, `Customer`, `CustomerChannelIdentity`, `Conversation` (24 h reply window),
  `Message`; platform `InboundWebhookEvent`, `Job` (backoff 10 s × 2^n, dead after 5 attempts).
- Connect Page (`/channels/facebook/available-pages`, `/connect`, `DELETE /channels/{id}`): Page token stored
  AES-256-GCM encrypted (versioned key `Security:TokenEncryption`); one Page = one business (409 `page_connected_elsewhere`).
- `GET/POST /webhooks/meta`: verify challenge; HMAC-SHA256 signature on the raw body (401 otherwise); one stored
  event per `mid`; processed by the PostgreSQL job worker (`FOR UPDATE SKIP LOCKED`).
- Inbox API: list/filter/cursor, messages, read, assign (agents only themselves), close/reopen, reply with
  `Idempotency-Key`, customer view/edit. Expired token (Graph 190) marks the channel `token_invalid`.
- SignalR hub `/hubs/inbox` (`conversationChanged` per organization group).
- Migration `ChannelsAndInbox` applied to the dev DB.
- Tests: backend 135/135 (new: 7 unit, 11 integration with a fake Meta client — signature, retry dedupe, echo,
  idempotent reply, 24 h window, token expiry, cross-tenant isolation, roles, disconnected Page).
- Not done yet: frontend inbox + connect UI (slice 4.2), real Meta app test (owner must create the Meta app),
  data-deletion/deauthorize callbacks, webhook payload retention job, webhook rate limit.

## Current phase: 3 — Healthcare dashboard (reordered before Facebook/inbox, owner decision 2026-11-25)

Git: Phases 0–2 committed on `main` (`0c2afac`). Phase 3 slices 3.1 (`9f09dba`) and 3.2 (`381ff33`) merged into
`main` (`cec9a1e`, 2026-11-25). Nothing pushed (no remote yet).

### Slice 3.2 result (healthcare frontend)
**Built**
- **Patient queue** (`/o/[slug]/queue`, all roles; actions for Agent+): day picker (previous/next/today, clinic time
  zone), doctor filter, one card per session with time, free seats and closed badge; serials in order with name,
  age, tap-to-call phone, visit type, service, fee, booking code, walk-in label and status; one-tap actions
  arrived → seen, did not come, change time (reschedule dialog, any future session), cancel (dialog with reason);
  stop/open booking per session; empty state links to setup.
- **New serial dialog**: open sessions with free seats only, patient name/phone/age, reason for visit, optional
  service, walk-in checkbox (today only), live fee, submit disabled while sending (no double booking); toast shows
  serial and booking code.
- **Clinic setup** (`/o/[slug]/clinic`, Admin edits, others read): three-step checklist (chamber → doctor → weekly
  schedule), doctors list with schedule page per doctor (day, chamber, hours, maximum serials, three fees,
  validity), chambers, services & fee ranges with other names patients use, leave & changed hours (all/one chamber;
  shows how many booked patients to call). Deactivate/activate instead of delete.
- Nav: patient queue for everyone, clinic setup for admins; overview links to both. All text bn/en with Bangla
  digits, Bangla dates and ৳ amounts.

**Verified (real results)**
- Frontend: typecheck and lint clean, Vitest **16/16** (new: clinic error codes, date arithmetic, clinic-time-zone
  "today", Bangla digits/money, input parsing), production build OK (new routes listed).
- Browser end-to-end on the real stack, Bangla UI, new test clinic "E2E Test Clinic": checklist → add chamber →
  add doctor → weekly Wednesday schedule (3 serials, ৳800/৳500) → today's queue shows the session "৩টি খালি" →
  serial 1 given (toast with code) → arrived → seen (no further actions) → walk-in serial 2 starts as arrived →
  cancel with reason (row faded, seat freed) → leave on 2 Dec → queue for 2 Dec shows "বুকিং বন্ধ", 0 free.
- Fixed during browser testing: queue date field label; setup tab bar scroll arrows.

**Not done / limitations (slice 3.2)**
- Time shows "PM" in Latin letters inside Bangla text (browser's bn-BD formatting).
- No automated browser (Playwright) tests; component tests not added.
- Queue does not refresh by itself (no realtime until SignalR in the inbox phase); staff reload or act.
- No print/export of the day's list.
- Your own clinic "Hashi Dental Clinic" was not touched; tests used a new "E2E Test Clinic" in the dev database.

### Slice 3.1 (healthcare backend) — committed `9f09dba`

### Slice 3.1 result (healthcare backend)
**Built**
- Domain: `ClinicLocation`, `Doctor`, `ClinicService` (deactivate instead of delete), `DoctorSchedule` (weekly
  template, overlap rule, validity range), `ScheduleOverride` (leave or changed hours for one date),
  `AppointmentSession` (one dated session with capacity, booked count, serial counter, fee snapshot),
  `Appointment` (patient may differ from booker; status flow booked → arrived → seen, no-show, cancel,
  reschedule keeps booking code; walk-ins start as arrived; no clinical data).
- Application: setup handlers (Admin), `SessionPlanner` (creates sessions on demand from schedules + overrides,
  race-safe via unique index), schedule changes remove only empty future sessions (booked ones are kept and
  counted), overrides close sessions or replace hours (affected bookings counted for staff to call),
  appointment handlers with **atomic serial reservation in one transaction** (`ISerialAllocator`), clinic-local
  "today" from the organization time zone, Bangladeshi mobile normalization (`01…` → `+8801…`), 6-character
  unambiguous booking codes, audit records for every change.
- Infrastructure: EF configurations with composite tenant FKs and CHECK constraints, `SerialAllocator`
  (parameterized raw SQL `UPDATE … RETURNING`), migration `HealthcarePack` (reviewed SQL).
- API: `/api/v1/orgs/{orgId}/clinic/{locations|doctors|services|doctors/{id}/schedules|overrides|sessions}` and
  `/api/v1/orgs/{orgId}/appointments` (see API-DESIGN.md "As implemented").

**Verified (real results)**
- `dotnet build`: 0 warnings, 0 errors. `dotnet test`: **117/117** (57 unit, 60 integration).
- New integration tests: setup → session generated with template time/capacity → booking (serial 1, follow-up fee,
  phone normalized, booking code) → free seats drop → arrived → seen → cancel after seen rejected → day queue;
  **10 concurrent bookings on 3 seats → exactly 3 created with serials 1–3, 7 × `session_full`**; cancel frees the
  seat but the next serial is 2 (not reused); reschedule moves to the other session and frees the old seat;
  closed-day override blocks booking and deleting it reopens; changed-hours override replaces time/capacity;
  overlapping schedule 409; invalid phone 400, walk-in only today, past sessions rejected; role matrix
  (viewer reads, agent books but cannot add doctors); another clinic gets 404 for sessions/appointments/cancel and
  cannot use a foreign chamber in its schedule.
- New unit tests: schedule validity/overlap/invalid input, session from template and overrides, fee by visit type,
  walk-in status, status transitions, reschedule, phone normalization (7 cases), booking code format.
- Migration applied incrementally to the dev database (existing users kept).

**Not done / limitations (slice 3.1)**
- Frontend for all of this → slice 3.2.
- No SMS/Messenger confirmation to patients yet (Messenger comes with the Facebook phase; SMS is D21).
- Booking has no Idempotency-Key yet (a double-click could create two serials; the UI will disable the button).
- Patient phone accepts Bangladeshi mobiles only.
- Sessions are created when a date is viewed or booked (no nightly job until the job queue exists).
- A session whose schedule changed after serials were given keeps its old time; staff see it in the queue.
- Nothing committed for Phase 3 yet.

## Phase 2 — Identity & tenancy · complete (2026-11-25), approved

Phase 2 slices: **2.1** backend identity + tenancy core (approved) · **2.2** members, invitations, role changes,
ownership transfer, TOTP 2FA (approved) · **2.3** frontend (done). Owner said "phase 2" on 2026-11-25; taken as
approval of Phase 1 and DATABASE.md v0.2.

### Slice 2.3 result (frontend)
**Built**
- Design: palette paper #F6F8F6 / ink #18222D / bottle green #0E5A4B / marigold #E3A33A (attention only),
  Hind Siliguri for Bangla + Latin, one memorable element (large bn/en line on the green auth panel).
- Screens: sign in, 2FA step (TOTP or recovery code), register, verify email, forgot/reset password, invitation
  accept (signed-out → sign in/register with `next` → back to accept), onboarding (create clinic), org shell
  (clinic switcher, role-aware nav, language toggle, sign out, mobile menu), overview, team (members, role change,
  remove/leave, transfer ownership dialog, invite dialog, pending invitations + revoke), clinic settings
  (read-only for agents/viewers), account security (2FA setup with locally drawn QR, recovery codes, disable).
- `lib/api.ts` typed client (cookie + CSRF header, one automatic retry on stale CSRF token, ProblemDetails →
  `ApiError`); `lib/i18n` bn/en dictionary (no library); open-redirect-safe `next` handling.
- Dependencies added: shadcn/ui v4 (Base UI, `cn`, lucide, sonner), `qrcode`, `vitest` (dev);
  `@types/node` aligned to Node 26; `next-themes` removed (no dark mode yet).
- Backend change found by browser testing: in Development (plain http://localhost) cookies use
  `SameAsRequest`; elsewhere they stay `Always` Secure. ASP.NET antiforgery refuses Secure-only cookies on http.
- Next.js: `experimental.instantInsights.validationLevel = "manual-warning"` because the app is browser-rendered
  by design (dev-only validation noise otherwise).
- Frontend Docker image takes `NEXT_PUBLIC_API_BASE_URL` as a build arg; CI runs `npm test`.

**Verified (real results)**
- Frontend: lint clean, typecheck clean, Vitest **11/11**, production build OK (16 routes).
- Backend after the cookie change: build 0 warnings, `dotnet test` **85/85**.
- Browser end-to-end on the real stack (API + PostgreSQL + Mailpit + Next dev), Bangla UI:
  register → Bangla verification email in Mailpit → verify → sign in → onboarding → clinic "হাসি ডেন্টাল কেয়ার"
  created → settings page labels correctly linked to inputs → team: invite agent → pending invitation with Bangla
  date → sign out → open invite link signed out → register via link → verify → sign in returns to invite →
  accept → lands in clinic as Agent with Team hidden → account security: QR shown, 2FA enabled with a real TOTP,
  10 recovery codes shown → mobile (375 px) layout and menu checked.
- Found and fixed during browser testing: antiforgery 500 on http dev; dev instant-validation errors; overview
  text told agents they could invite (now admin-only).

**Not done / limitations (slice 2.3)**
- No automated browser (Playwright) tests yet; the end-to-end run above was manual via the in-app browser.
- No component tests (only pure logic is unit-tested).
- API types are hand-written (OpenAPI client generation not set up).
- Route protection is client-side (UX only; the API enforces access). No `proxy.ts` redirects yet.
- Verify-email page's "back to sign in" does not carry the invitation `next`; the invite email link still works.
- Dark mode, server-rendered pages and SEO are out of scope.
- Dev database now has test users owner.e2e@example.test and agent.e2e@example.test (2FA on) and a test clinic.
- Nothing committed to git.

### Slice 2.2 result
**Built**
- Domain: `Invitation` (7-day lifetime, token hash only, pending/accept/revoke rules, owners never invited);
  `OrganizationMember.ChangeRole` and `TransferOwnership` (Owner role only moves by transfer; old owner → Admin).
- Members: list (Admin+), change role (Owner only; cannot assign or change Owner), remove (Owner removes anyone
  but the owner; Admin removes Agents/Viewers; anyone can leave; owner must transfer first), transfer ownership.
- Invitations: create (Admin invites Agent/Viewer, only Owner invites Admin; conflicts for existing member or
  pending invite; expired leftovers revoked), list pending, revoke, accept (`POST /api/v1/invitations/accept`,
  token hash lookup across tenants, **signed-in email must equal invited email**, single use). Bilingual email.
- TOTP 2FA: setup (shared key + otpauth URI), enable with a code (returns 10 recovery codes), disable with a code,
  login returns `{ requiresTwoFactor }` and `POST /auth/login/2fa` completes with TOTP or recovery code
  (pending step uses a 5-minute HttpOnly Secure SameSite=Strict cookie). `/me` shows `twoFactorEnabled`.
- `ProtectedUserStore`: authenticator key and recovery codes are encrypted (Data Protection) in `user_tokens`.
- Migration `AddInvitations` (unique token hash, one open invitation per email per org, 32-byte hash CHECK).
- Architecture rule: `AcceptInvitationHandler` added to the `IgnoreQueryFilters` allowlist (lookup by secret hash).

**Verified (real results)**
- `dotnet build`: 0 warnings, 0 errors. `dotnet test`: **85/85 passed** (35 unit, 50 integration).
- New integration tests: invite → accept joins with role; token bound to email (other account 403) and single use;
  revoked invitation unusable; duplicate pending / existing member 409; Admin cannot invite Admin; Agent cannot
  manage members/invitations; only Owner changes roles, Owner role fixed, new role effective immediately;
  removal rules incl. leave and immediate loss of access; ownership transfer swaps roles; member ids of another
  tenant → 404 on change/remove/transfer; 2FA enable → login needs code (password alone gives no session);
  recovery code single use; 2FA step without password step rejected; enable/disable need a valid code;
  **token values in the database start with `dp1:` and do not contain the key or codes**.
- `AddInvitations` applied incrementally to the existing dev database (existing user kept).
- Fixed during testing: recovery codes keep their hyphen; `UserSummary` changed to init properties so EF Core
  translates member joins; test databases are now migrated before the app starts (no startup DB errors).

**Not done / limitations (slice 2.2)**
- Frontend for all of this → slice 2.3.
- 2FA is optional for everyone; mandatory 2FA for platform admins is enforced when the admin panel exists (Phase 5).
- Token encryption only protects against a database leak once the Data Protection key ring is itself encrypted
  (`ProtectKeysWith…` certificate/KMS) — today both live in the same database.
- Invitation emails are sent inside the request (same as other emails until the Phase 3 job queue).
- Disabled members (`status = disabled`) have no endpoint yet; removal is the only way to revoke access.
- Nothing committed to git.

### Slice 2.1 result
**Built**
- Domain: `Organization` (slug rules, profile update), `OrganizationMember` (role hierarchy Viewer < Agent <
  Admin < Owner), `AuditLog` (append-only, no FKs), `Entity` base (UUIDv7), `ITenantOwned`.
- Application: `Result`/`Error` pattern; `IAppDbContext`, `ITenantContext`, `ICurrentUser`, `IIdentityService`,
  `IEmailSender`, `IAppLinks`; `AuditTrail`; handlers for register, verify email, resend verification, login,
  logout, forgot/reset password, `/me`, create/get/update organization; `TenantAccess` (membership + role
  check → 404 for non-members, 403 for low role); FluentValidation validators; bilingual (bn/en) emails.
- Infrastructure: ASP.NET Core Identity (`IdentityUserContext`, no role tables), password policy (min 10, no
  composition rules), lockout 5 tries / 15 min, Identity tokens 3 h, security stamp re-check every 5 min;
  EF Core named tenant filter on every `ITenantOwned`; `TenantWriteGuardInterceptor`; Data Protection keys
  persisted in PostgreSQL; SMTP email sender; first migration `InitialIdentityAndTenancy`
  (users + Identity tables, data_protection_keys, organizations, organization_members, audit_logs,
  extensions vector + pg_trgm; unique normalized email added after SQL review).
- Api: endpoints `/api/v1/auth/*`, `/api/v1/me`, `/api/v1/orgs`, `/api/v1/orgs/{orgId}`; Identity cookie
  (`msi.auth`: HttpOnly, Secure, SameSite=Lax, 12 h sliding, configurable domain); 401/403 instead of redirects;
  CSRF protection on every state-changing request (antiforgery header `X-XSRF-TOKEN`); CORS allowlist with
  credentials; per-IP rate limit on auth endpoints (10/min default); ProblemDetails with stable `code`.

**Verified (real results)**
- `dotnet build`: 0 warnings, 0 errors. `dotnet test`: **64/64 passed** (29 unit, 35 integration).
- Integration tests cover: full register → verify → login → /me → logout; cookie flags; duplicate registration
  indistinguishable and no second user; "email not confirmed" only after a correct password; unknown email =
  wrong password answer; lockout after 5 failures; password reset works and token is single-use; forgot-password
  for unknown email sends nothing; missing CSRF token rejected; field validation errors; rate limit 429;
  audit records; organization creation (owner membership, slug, Bangla name → generated slug, slug conflict 409);
  **cross-tenant read/update → 404 (same as non-existent)**; role matrix Viewer/Agent/Admin on read/update;
  unauthenticated 401; tenant write guard throws on another tenant's row; query filter shows only current tenant.
- Dev smoke test: migration applied to the dev database; real API over HTTPS registered a user; the Bangla
  verification email arrived in Mailpit over SMTP; user and audit row written.

**Not done / limitations (slice 2.1)**
- Member list/invite/remove/role change, ownership transfer, invitations table, TOTP 2FA → done in slice 2.2.
- Frontend screens → slice 2.3.
- Emails are sent inside the request (no background queue until Phase 3); a slow SMTP server slows the request.
  Response timing may differ slightly between existing and new emails on register/forgot-password.
- Data Protection keys are stored unencrypted in the database (needs a certificate/KMS key via `ProtectKeysWith…`
  before production). Identity authenticator tokens are not yet encrypted (relevant when 2FA lands in 2.2).
- Two simultaneous organization creations with the same explicit slug: the second gets a 500 from the unique
  index instead of a clean 409 (rare; to handle when it matters).
- Production SMTP provider not chosen; `compose.prod.yaml` now requires SMTP_*, COOKIE_DOMAIN env vars.
- Dev database contains one smoke-test user (smoke@example.test).
- Nothing committed to git.

### Phase 1 result
**Built**
- Solution `MSI.AI.BusinessAssistant.slnx` (net10.0, SDK 10.0.404 pinned, central package versions,
  warnings as errors, latest-recommended analyzers): Domain, Application, Infrastructure, Api.
- Api: ProblemDetails for all errors (with `traceId`), global exception handler (no internals leak, client
  aborts handled quietly), JSON console logging in production, `/health/live` and `/health/ready` (DB check),
  forwarded headers trusted only from configured proxy networks, OpenAPI in Development.
- Infrastructure: `AppDbContext` (no entities yet; `vector` + `pg_trgm` extensions declared), options validated
  on start (missing connection string = startup failure), snake_case naming.
- Frontend: Next.js 16.4.6 + React 19.3 + Tailwind 4.3 + TypeScript, `output: "standalone"`, placeholder page.
- Docker: API image (non-root, aspnet:10.0), frontend image (non-root, node:26-alpine standalone),
  `docker/compose.yaml` (dev PostgreSQL 18 + pgvector on 127.0.0.1:55432, Mailpit),
  `docker/compose.prod.yaml` (Nginx, API, frontend, PostgreSQL on an internal network; only Nginx publishes ports),
  Nginx template (TLS via certbot certs, HSTS, auth rate limit, SignalR WebSocket upgrade, readiness not public).
- CI: `.github/workflows/ci.yml` (backend build + tests, vulnerable package check, frontend lint/typecheck/build/audit,
  Docker image builds).

**Verified (real results on the dev machine)**
- `dotnet build`: 0 warnings, 0 errors.
- `dotnet test`: 18/18 passed (6 unit, 12 integration).
- DATABASE.md §11 proofs passed on PostgreSQL 18 + pgvector 0.8.7 + EF Core 10.0.15 + Npgsql 10.0.4 +
  Pgvector.EF 0.3.0: composite tenant FKs (required and optional) reject cross-tenant references; EF Core 10
  named tenant query filter + `IgnoreQueryFilters(["Tenant"])`; `xmin` concurrency; HNSW cosine search with
  `hnsw.iterative_scan`; trigram GIN index; 20 concurrent bookings on 5 seats → serials 1–5 exactly, CHECK
  constraint blocks overbooking.
- Frontend: lint, typecheck, build pass. Both Docker images build. Compose files validate. `nginx -t` passes
  (with throwaway self-signed certs). Smoke test: API against dev DB → live 200, ready 200, unknown route →
  `application/problem+json` 404; frontend container serves `/` with 200.

**Not done / limitations**
- No production migrations (waiting for DATABASE.md v0.2 approval; D9 embedding dimension still open).
- No deployment: there is no VPS yet, so CI has no registry push or SSH deploy job, and the "deploys to staging"
  exit criterion of ROADMAP Phase 1 is not met. TLS issuance with certbot is not scripted yet.
- CI workflow written but never run (no GitHub remote yet).
- Meta developer account / Business Verification not started (owner task, long lead time).
- API container runs `read_only`; Data Protection keys are not persisted yet (planned for Phase 2 with Identity).
- Frontend: no shadcn/ui, i18n (bn/en) or Bangla font yet — added with the first real screens in Phase 2.
- `eslint@9` from create-next-app prints a deprecation notice; kept because `eslint-config-next 16.4.6` ships with it.
- Nothing committed to git yet.

### Done
- 2026-11-24: Planning documents drafted: PRD (with competitor comparison and feature matrix),
  ARCHITECTURE (module structure, frontend routes, testing, deployment), DATABASE (ERD), API-DESIGN,
  SECURITY, ROADMAP. Project folder and git repository created. No application code yet.

- 2026-11-24: Owner decided: solution name `MSI.AI.BusinessAssistant`; .NET 10 LTS (`net10.0`), EF Core 10,
  no .NET 11 without approval; hosting on Linux VPS + Docker + Nginx. Package versions verified and pinned
  (ARCHITECTURE §12). CLAUDE.md and ARCHITECTURE updated.

- 2026-11-24: DATABASE.md v0.2 — full design (entities, keys, constraints, indexes, tenant isolation,
  EF Core configuration design, migration plan, ERD). PostgreSQL 18 + pgvector 0.8.7 pinned. Renamed vs v0.1:
  `ai_agent_configs` → `ai_agents`, `knowledge_items` → `knowledge_documents`, `usage_counters` →
  `billable_ai_conversations`. Orders and workflow automation designed but excluded from initial migrations.

### Decided
| ID | Decision | Outcome |
|---|---|---|
| D1 | First industry (2026-11-24) | **Healthcare pack first (dental clinics + doctor chambers)**, then E-commerce → Hotel + bKash → Salon. PRD (M16), DATABASE, API-DESIGN, ARCHITECTURE §8, ROADMAP updated. Validate with 5–10 clinic interviews before Phase 4 |
| D7 (part) | Solution/code name | `MSI.AI.BusinessAssistant` (public brand name + domain still open) |
| D10 | Hosting | Linux VPS + Docker Compose + Nginx (TLS, reverse proxy); PostgreSQL self-hosted in Docker with off-site backups |
| — | Framework version | .NET 10 LTS, EF Core 10, stable 10.x packages only |

### Open decisions (need owner approval)
| ID | Decision | Recommendation |
|---|---|---|
| D2 | Google login in MVP | No |
| D3 | Payment collection | Manual activation first; gateway in Phase 7 |
| D4 | Billable unit | AI conversation per customer per month; track tokens internally |
| D5 | Super admin impersonation | No; read-only views |
| D6 | Pricing / trial | Owner proposal recorded (PRD §9): Free trial, Starter ৳799, Growth ৳1,499, Business ৳2,999, Enterprise custom. Not market-validated; plan limits still undefined; confirm after interviews + pilot cost data |
| D7 | Public brand name + domain | Owner to choose |
| D8 | Frontend ↔ API auth | Identity cookie on same-site subdomains + antiforgery |
| D9 | AI provider + embedding model | Choose via Bangla/Banglish evaluation set |
| D10-region | VPS provider + region | Singapore or Mumbai; compare latency from BD and price |
| D11 | Background jobs | PostgreSQL job table + hosted workers |
| D12 | Retention defaults | As in DATABASE.md |
| D13 | Internal notes in MVP | Yes (cheap) — owner to confirm |
| D14 | Legal entity, privacy policy, terms, BD data law check | Required before Meta App Review |
| D15 | Validation library | FluentValidation |
| D16 | PostgreSQL RLS | Later (Phase 6+) |
| D17 | Frontend i18n library | Decided in 2.3: no library (typed bn/en dictionary) |
| D18 | Token encryption method | AES-256-GCM with versioned key |
| D20 | AI books serial instantly vs clinic confirms | Configurable per clinic, default instant |
| D21 | SMS provider for reminders | Later; choose a BD SMS gateway when reminders are built |
| D22 | Cancelled serial handling | Seat freed, serial numbers keep increasing (not reused) |
| D23 | Customer-defined workflow automation | Not in MVP; decide when a concrete use case exists (sketch in DATABASE §9.2) |
| D24 | Custom roles / permissions table | Not in MVP; fixed roles with permission map in code |
| DB-v0.2 | Approve DATABASE.md v0.2 before any migration is generated | Pending owner review |
| D19 | Staging environment | Same VPS, separate compose project + DB at first; separate VPS once paying customers exist |

### Known technical risks from version check
- Pgvector.EntityFrameworkCore 0.3.0 targets net8.0 / EF 9 baseline; prove with an EF Core 10 integration
  test in Phase 1, fallback to raw SQL for vector queries.

### Blockers
- Meta developer account / Business Manager (needed before Phase 3; start now because verification is slow).
- VPS + domain (needed for staging deploy).

### Next
Demo the healthcare dashboard to clinics. Next build phase: Facebook Page + webhooks + inbox (needs the owner's Meta developer account), then the AI reply
engine that books serials with the healthcare tools.

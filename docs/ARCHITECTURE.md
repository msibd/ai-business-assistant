# System Architecture

Version 0.1 (draft for approval) · 2026-11-24

## 1. Principles
- **Modular monolith**: one deployable backend, clear module boundaries. No microservices in the MVP.
  Why: one developer, one database, one deploy; modules can be extracted later if a real need appears.
- **Business logic in one place**: Domain + Application. Endpoints and React components only translate.
- **Tenant isolation by construction**: every tenant-owned row carries `organization_id`, enforced by
  EF Core global query filters and tested.
- **Boring infrastructure**: PostgreSQL does storage, vector search, job queue and idempotency.
  No Redis, RabbitMQ or Kafka until measurements require them.

## 2. System context

```mermaid
flowchart LR
  Customer((Messenger user)) -- messages --> Meta[Meta Graph API / Messenger]
  Meta -- webhook POST (signed) --> API
  API -- Send API --> Meta
  Owner((Owner / Agent)) -- HTTPS --> Web[Next.js 16 frontend]
  Web -- REST + cookie --> API[ASP.NET Core 10 API + Workers]
  Web <-- SignalR --> API
  API --> PG[(PostgreSQL + pgvector)]
  API -- IChatClient / IEmbeddingGenerator --> LLM[AI provider(s)]
  API -- SMTP/API --> Mail[Email provider]
  Admin((Super admin)) --> Web
```

## 3. Backend structure

Clean Architecture layers × vertical slices. Layers are projects; modules are folders inside them.
This gives the layer separation the brief asks for without creating ~45 projects (15 modules × 3 layers),
which would be overengineering for one developer.

```
src/backend/
  MSI.AI.BusinessAssistant.sln
  global.json                     pins .NET 10 SDK
  Directory.Build.props           net10.0, nullable, warnings as errors, analyzers
  Directory.Packages.props        central package versions (see §12)
  MSI.AI.BusinessAssistant.Domain/          entities, value objects, domain rules, no dependencies
    Organizations/ Identity/ Billing/ Channels/ Conversations/ Customers/
    AiAgents/ Knowledge/ Commerce/ Usage/ Auditing/ Common/
  MSI.AI.BusinessAssistant.Application/     use cases as vertical slices
    Features/
      Conversations/
        ListConversations/        Query + Handler + Validator + Response
        TakeOverConversation/     Command + Handler + Validator
      Knowledge/AddFaq/ ...
    Abstractions/                 ITenantContext, IClock, IChannelSender, IAiReplyService ...
    Common/                       Result type, pagination, validation behaviour
  MSI.AI.BusinessAssistant.Infrastructure/  EF Core DbContext + configurations + migrations,
                                            Meta Graph client, AI providers, encryption, email, job queue
  MSI.AI.BusinessAssistant.Api/             host: minimal API endpoint groups, auth, SignalR hub,
                                            webhook endpoints, hosted workers, composition root
tests/backend/
  MSI.AI.BusinessAssistant.UnitTests/          unit tests + Architecture/ (layer rules via reflection, no extra package)
  MSI.AI.BusinessAssistant.IntegrationTests/   real PostgreSQL + pgvector via Testcontainers, DB capability proofs
```
(Implemented in Phase 1: the solution file `MSI.AI.BusinessAssistant.slnx` and `global.json`/`Directory.*.props`
live at the repository root so test projects share them. Architecture tests live inside UnitTests instead of a
third project.)

Dependency rule: `Api → Application → Domain`, `Infrastructure → Application/Domain`, `Api → Infrastructure`
only for DI registration. Enforced by architecture tests.

### CQRS and handlers
- Commands and queries are separate handler classes registered in DI. **No MediatR**
  (it became commercially licensed in 2025, and plain handlers are enough).
- Queries may project directly with EF Core (`AsNoTracking`, `Select`) to DTOs; commands go through
  domain entities. No separate read database. That is "CQRS where justified" without extra infrastructure.
- Therefore Application references `Microsoft.EntityFrameworkCore` (abstractions: `DbSet`, LINQ) through
  `IAppDbContext`, but never the Npgsql provider or ASP.NET Core (architecture tests enforce this). Identity
  operations go through `IIdentityService`, implemented in Infrastructure. (Decided in Phase 2.)
- Validation: FluentValidation for request validators (complex rules, localized messages).
  [DECISION] D15 alternative is .NET 10 built-in minimal-API validation (DataAnnotations); simpler but weaker.

### Endpoints
- Minimal APIs grouped per feature (`MapGroup("/api/v1/orgs/{orgId}/conversations")`), with
  `RequireAuthorization(policy)`. Minimal APIs fit vertical slices; controllers would also work.
- Errors: `IExceptionHandler` + `ProblemDetails`; validation errors as `400` with field errors.
- OpenAPI document generated (built-in `Microsoft.AspNetCore.OpenApi`); the frontend generates a typed
  client from it so request/response types are never written twice.

### Cross-cutting
| Concern | Approach |
|---|---|
| Logging | built-in `ILogger`, JSON console output, correlation id per request/job; OpenTelemetry traces later |
| Audit | `audit_logs` table written by Application for security-relevant actions |
| Time | built-in .NET `TimeProvider` (testable, no custom `IClock`), store UTC, display in tenant timezone |
| Cancellation | `CancellationToken` passed from endpoint/worker down to EF and HTTP calls |
| Config/secrets | options pattern + validation on start; secrets from environment / secret store only |
| Rate limiting | built-in ASP.NET Core rate limiter (per IP for auth, per tenant for API, per Page for webhooks) |
| Resilience | `Microsoft.Extensions.Http.Resilience` for Meta and AI HTTP calls (retry, timeout, circuit breaker) |

## 4. Authentication between Next.js and the API — [DECISION] D8

| Option | How | Pros | Cons |
|---|---|---|---|
| **A. Identity cookie, same-site subdomains** (recommended) | `app.example.com` (Next.js) and `api.example.com` (API). API issues an HttpOnly, Secure, SameSite=Lax cookie. Browser calls API directly with `credentials: include`; Next.js server components forward the cookie | Simplest; SignalR works with the cookie; no tokens in JS | Needs CSRF protection (antiforgery header) and strict CORS |
| B. Next.js as BFF proxy | Browser only talks to Next.js; Next.js proxies to API | API hidden from browser | Extra hop for every call and for SignalR; more code |
| C. JWT in browser storage | Bearer tokens | Common in tutorials | Tokens readable by XSS; refresh-token complexity |

Recommendation **A**. Why: least code, no token in JavaScript, Identity's cookie handling is mature.

## 5. Multi-tenancy
- Model: **shared database, shared schema, `organization_id` column**. Separate DB per tenant is
  costly to operate and not needed for SMB tenants.
- Tenant resolution:
  - Dashboard API: route parameter `orgId` → middleware verifies the user's membership and role →
    sets scoped `ITenantContext`. No header or body value is trusted.
  - Webhooks: Meta Page id → `channel_connections` → organization.
  - Workers: job payload carries `organization_id`; the worker sets `ITenantContext` before running.
- Enforcement: EF Core global query filter `e => e.OrganizationId == tenant.OrganizationId` on every
  `ITenantOwned` entity; a `SaveChanges` interceptor stamps and checks `OrganizationId` on insert/update.
  Super admin queries use an explicit, audited `IgnoreQueryFilters` path.
- Defense in depth: [DECISION] D16 PostgreSQL Row-Level Security later (Phase 6) — real protection,
  but it complicates connection handling and migrations; tests + filters first.
- pgvector queries always include `organization_id = @org` in the SQL itself.

## 6. Messaging and AI pipeline

```mermaid
sequenceDiagram
  participant M as Meta
  participant W as Webhook endpoint
  participant DB as PostgreSQL
  participant J as Worker
  participant AI as AI provider
  participant H as SignalR hub
  M->>W: POST event + X-Hub-Signature-256
  W->>W: verify HMAC (constant time) with app secret
  W->>DB: INSERT inbound_webhook_events ON CONFLICT DO NOTHING
  W-->>M: 200 OK (fast)
  J->>DB: claim event (FOR UPDATE SKIP LOCKED)
  J->>DB: upsert customer, conversation, message (unique on external id)
  J->>H: push new message to org group
  alt AI enabled, AI mode, quota left
    J->>DB: enqueue ai_reply job (debounced per conversation)
    J->>DB: load config, recent history, retrieve knowledge (org-filtered)
    J->>AI: chat with tools
    AI-->>J: tool calls (search_products, create_order_draft, handoff...)
    J->>DB: execute tools with server-side org id
    J->>J: output checks (prices vs tool results, policy, length)
    J->>M: Send API (with idempotency record)
    J->>DB: store outbound message, ai_run usage
    J->>H: push AI reply / handoff alert
  end
```

Key rules:
- **One AI reply job per conversation at a time** (row lock on the conversation) so replies stay in order.
- **Debounce**: wait a few seconds after the last customer message before replying, because Bangladeshi
  customers often send several short messages ("vai", "price koto", "XL ache?").
- Outbound sends record an idempotency key so a retried job does not send twice.

### AI design
- `Microsoft.Extensions.AI` `IChatClient` and `IEmbeddingGenerator` with provider adapters configured by
  options. Middleware pipeline: logging → usage/cost recording → function invocation.
- Prompt layers (highest priority first): platform safety rules → industry pack rules → tenant
  instructions (length-limited, sanitized) → retrieved knowledge **wrapped as untrusted data** →
  conversation history.
- **Facts come from tools, not memory**: prices, stock, delivery charges, availability are only answered
  from tool results. Output check: any price/number in the reply must appear in this run's tool results
  or approved knowledge; otherwise the reply is blocked and the conversation is handed off.
- Tools receive arguments from the model but **tenant id, conversation id and customer id come from the
  server context**. Tools are read-only or create drafts; no tool confirms orders, gives discounts,
  refunds or changes prices.
- Retrieval: hybrid — pgvector cosine similarity + `pg_trgm` trigram similarity (helps Banglish spelling
  variants), merged and capped. PostgreSQL full-text search has no Bangla stemmer, so trigram is the
  practical keyword side.
- Model choice [DECISION] D9: pick by an evaluation set of ~200 real Bangla/Banglish/English queries
  per industry, measuring correctness, refusal behaviour, latency and cost. Default to a fast, cheap
  model; escalate to a stronger model only for retries or complex turns. Provider is swappable by config.

## 7. Background jobs — [DECISION] D11
| Option | Pros | Cons |
|---|---|---|
| **A. PostgreSQL job table + `BackgroundService` workers, `FOR UPDATE SKIP LOCKED`** (recommended) | No new dependency/infra; transactional with our data (outbox); we need the inbox table anyway for idempotency | We write retry/backoff/dashboard ourselves (~a few hundred lines) |
| B. Hangfire + PostgreSQL storage | Mature retries + dashboard | PostgreSQL storage is a community package; another schema and dashboard to secure |
| C. Broker (RabbitMQ, Azure Service Bus) | Scales far | Extra infrastructure, not needed at MVP volume |

Workers run in the same process as the API in the MVP (config flag `Workers:Enabled`); the same Docker
image can later run as a separate worker container without code changes.

## 8. Industry packs (extensibility)
An industry pack = domain entities + AI tool set + prompt rules + frontend screens, registered behind
an `IIndustryPack` interface selected by `organization.industry`. The core (channels, inbox, customers,
knowledge, AI engine, usage, billing) never references a specific industry.
Order (D1): **MVP `Healthcare` pack** (dental clinics + doctor chambers: doctors, sessions, serials, fees)
→ `Commerce` pack → `Hotel` pack (+ bKash advance payment) → `Salon` pack.
Adding a pack = new folders in each layer (`Domain/Healthcare`, `Application/Features/Healthcare`, ...),
its own tables via a new migration, its tool set and frontend routes. Core modules do not change.
The session/capacity logic built for Healthcare is reused by Salon; Hotel needs date-range inventory.

## 9. Frontend structure (Next.js 16 App Router)

```
src/frontend/
  app/
    (marketing)/page.tsx                 landing (optional in MVP, could be separate site)
    (auth)/login, register, verify-email, forgot-password, reset-password, invite/[token]
    onboarding/                          create org → connect Page → add data → test AI
    o/[orgSlug]/
      layout.tsx                         org shell, org switcher, permission-aware nav
      inbox/page.tsx                     conversation list
      inbox/[conversationId]/page.tsx    thread, customer panel, takeover controls
      customers/page.tsx, customers/[customerId]/page.tsx
      clinic/queue/page.tsx              today's serials per doctor/session (Healthcare pack)
      clinic/appointments/page.tsx       bookings by date, walk-in entry
      clinic/doctors/, clinic/schedules/, clinic/services/, clinic/locations/
      (Commerce pack later: catalog/, orders/)
      knowledge/page.tsx, knowledge/faqs, knowledge/documents, knowledge/gaps
      ai-agent/page.tsx                  configuration + test playground
      channels/page.tsx                  Facebook Page connections
      analytics/page.tsx
      team/page.tsx                      members, invitations, roles
      billing/page.tsx                   plan, usage vs limits
      settings/page.tsx                  org profile, timezone, retention
    admin/                               super admin (separate layout, 2FA required)
      tenants/, tenants/[orgId]/, plans/, jobs/, audit/
  proxy.ts                               Next.js 16 request proxy (formerly middleware): redirect unauthenticated users
  lib/api/                               generated typed client from OpenAPI
  components/ui/                         shadcn/ui
  messages/bn.json, en.json              i18n strings
```
Rules: server components fetch data; client components only for interactivity (inbox realtime, forms).
No business rules in the frontend; it calls the API and shows results. Authorization checks happen in
the API; the UI hides actions only for usability.
D17 (decided in slice 2.3): **no i18n library** — a typed bn/en dictionary (`lib/i18n`) is enough because the
app renders in the browser; revisit (`next-intl`) if server-rendered, SEO-relevant pages appear.

**Implemented in slice 2.3 (differs from the sketch above):** the dashboard is browser-rendered — client pages under
one root `<Suspense>` with `use(browser())`, data fetched from the API with the cookie, no Next.js server data
fetching and no `proxy.ts` yet (the API is the security boundary; route guards are UX only). Routes built:
`/login`, `/login/2fa`, `/register`, `/verify-email`, `/forgot-password`, `/reset-password`, `/invite`,
`/onboarding`, `/o/[orgSlug]` (overview), `/o/[orgSlug]/team`, `/o/[orgSlug]/settings`, `/account/security`.
UI kit: shadcn/ui v4 (Base UI primitives). The generated OpenAPI TypeScript client is not used yet; types are
hand-written in `lib/api.ts` (to replace when the API surface grows).

## 10. Testing strategy
| Level | What | Tools |
|---|---|---|
| Unit | domain rules, handlers, prompt building, output checker, signature verification, plan limits | xUnit, (NSubstitute only where needed) |
| Integration | endpoints + EF + real PostgreSQL/pgvector, tenant isolation, idempotent webhooks, job claiming | `WebApplicationFactory`, Testcontainers |
| Architecture | layer dependencies; every `ITenantOwned` entity has a query filter | NetArchTest or reflection tests |
| AI evaluation | fixed query set per industry in Bangla/Banglish/English; checks: no invented prices, correct handoff, correct tool calls | custom eval runner, run before model/prompt changes |
| Frontend | components with logic, forms | Vitest + Testing Library |
| E2E | sign-up → connect (mocked Meta) → inbound message → AI reply → takeover | Playwright |
| Security | authz matrix tests per endpoint/role, cross-tenant access attempts | integration tests |

Must-have tests before MVP launch: tenant isolation for every module, webhook idempotency, role matrix,
AI never states a price absent from tool results.

## 11. Deployment strategy
- **Environments**: local (Docker Compose: PostgreSQL+pgvector, API, frontend, Mailpit), preview/staging
  (separate DB, Meta app in development mode, test Pages), production.
- **Artifacts**: two Docker images — API (API + workers, `mcr.microsoft.com/dotnet/aspnet:10.0`, non-root)
  and frontend (Next.js `output: "standalone"`, Node LTS, non-root).
- **Hosting (decided, D10)**: Linux VPS + Docker Compose + Nginx. Region close to Bangladesh
  (e.g., Singapore or Mumbai) — verify latency and price before buying.

```mermaid
flowchart LR
  Internet --> NGX[Nginx :443<br/>TLS, gzip, rate limits]
  NGX -- app.domain --> FE[frontend container :3000]
  NGX -- api.domain --> API[api container :8080<br/>REST, /hubs, /webhooks]
  API --> PG[(postgres container<br/>pgvector, internal network only)]
  BK[nightly backup job] --> PG
  BK -- encrypted pg_dump --> OFF[(off-site object storage)]
```

- **Nginx responsibilities**: TLS termination (Let's Encrypt via certbot, auto-renew), HTTP→HTTPS
  redirect, HSTS, WebSocket upgrade headers for `/hubs/` (`Upgrade`, `Connection`, long `proxy_read_timeout`),
  `X-Forwarded-For/Proto` (API uses `ForwardedHeaders` middleware with Nginx as the only known proxy),
  request size limits, basic per-IP rate limit on `/api/v1/auth/*`.
- **VPS hardening**: SSH keys only, no root login, firewall open only 22/80/443, fail2ban, unattended
  security updates, PostgreSQL and API ports never published to the internet (Docker internal network),
  Docker log rotation.
- **Secrets on VPS**: `.env` file readable only by the deploy user (or Docker secrets), never in git;
  separate values per environment.
- **Trade-off accepted**: one VPS = single point of failure and we operate PostgreSQL ourselves.
  Mitigation: daily encrypted off-site backups + WAL archiving later, monthly restore test, uptime monitor.
  Move the database to a managed service when tenants/revenue justify it — no code change needed.
- **Staging**: a second small VPS, or the same VPS with a separate compose project and database,
  [DECISION] D19 (recommend separate VPS once paying customers exist).
- **CI/CD (GitHub Actions)**: build, test (Testcontainers), lint, typecheck, build images, push to a
  registry (GHCR), then deploy over SSH: `docker compose pull && up -d`, with migrations run first as a
  one-off container. Production deploy only on manual approval.
- **Migrations**: EF Core migration bundles applied as a separate step before the new version starts;
  backward-compatible (expand → migrate → contract). Backup before production migrations.
- **Ops**: health endpoints (`/health/live`, `/health/ready`), daily automated backups with tested
  restore, error tracking (e.g., Sentry), uptime check, alerts on webhook backlog and job failures.

## 12. Pinned versions (checked on nuget.org and dotnet release metadata, 2026-11-24)

.NET 11 and 11.x packages are already published. The table pins the **latest stable 10.x line**.
Re-check patch versions at the start of Phase 1; patch updates within 10.0.x are allowed, major/minor
jumps to 11 are not without approval.

| Item | Version | Notes |
|---|---|---|
| .NET SDK | 10.0.404 (runtime 10.0.15) | LTS, support ends 2028-11-14; `global.json` rollForward `latestPatch` |
| C# | 14 (default for net10.0) | |
| Microsoft.EntityFrameworkCore / .Design | 10.0.15 | 11.0.0 exists — do NOT use |
| Npgsql.EntityFrameworkCore.PostgreSQL | 10.0.4 | 11.0.0 exists — do NOT use |
| EFCore.NamingConventions | 10.0.1 | snake_case names |
| Microsoft.AspNetCore.Identity.EntityFrameworkCore | 10.0.15 | |
| Microsoft.AspNetCore.OpenApi | 10.0.15 | |
| Microsoft.AspNetCore.Mvc.Testing | 10.0.15 | integration tests |
| Microsoft.Extensions.AI (+ provider package) | 10.11.1 | 11.0.1 also targets net10.0 with 10.x deps, but we stay on 10.x for a single version line |
| Microsoft.Extensions.AI.Abstractions | 10.11.1 | Application layer (IChatClient only) — added 2026-11-26 |
| Anthropic (official SDK, provides `AsIChatClient`) | 13.14.0 | Checked 2026-11-26: targets net8.0/net9.0/netstandard2.0, deps Microsoft.Extensions.AI.Abstractions ≥10.5.1, System.Text.Json 10.0.x — no 11.x |
| Microsoft.Extensions.Http.Resilience | 10.11.1 | same reasoning |
| Pgvector.EntityFrameworkCore | 0.3.0 | **Risk**: targets net8.0, declares Npgsql.EFCore ≥ 9.0.1. Should work with EF 10 but must be proven by an integration test in Phase 1 (vector column, HNSW index, cosine query). Fallback: raw parameterized SQL for vector queries |
| FluentValidation (+ DependencyInjectionExtensions) | 12.2.0 | targets net8.0, no dependencies — compatible |
| xunit.v3 | 4.0.3 | runs on Microsoft Testing Platform (`global.json` → `test.runner`) |
| Testcontainers.PostgreSql | 4.17.0 | image `pgvector/pgvector:0.8.7-pg18-trixie` (same as production) |
| Microsoft.Extensions.Diagnostics.HealthChecks.EntityFrameworkCore | 10.0.15 | `/health/ready` database check |
| ~~NetArchTest.Rules~~ | — | not used; reflection-based architecture tests need no package |

Frontend and containers (checked 2026-11-24, installed in Phase 1):

| Item | Version |
|---|---|
| Node.js | 26 LTS (local 26.13.0; Docker `node:26-alpine`) |
| Next.js / eslint-config-next | 16.4.6 |
| React / React DOM | 19.3.0 |
| Tailwind CSS / @tailwindcss/turbopack | 4.3.3 |
| TypeScript | ^5 (from create-next-app) |
| shadcn/ui | not installed yet — added with the first real UI (Phase 2) |
| PostgreSQL + pgvector image | `pgvector/pgvector:0.8.7-pg18-trixie` |
| Nginx | `nginx:1.30-alpine` (stable branch) |
| Mailpit (dev only) | `axllent/mailpit:v1.34.0` |

# MSI.AI.BusinessAssistant

Multi-tenant AI business assistant SaaS for Bangladesh SMBs. It answers customers on Facebook Messenger
in Bangla, Banglish and English, using only business-approved data, and hands off to humans when unsure.

**First industry (decided):** dental clinics (appointment/serial booking, admin only, no medical advice).

**Status:** Phases 0–3 on `main`. Phase 4 (Facebook Page + inbox) done on `feature/facebook-inbox`, not merged.
Next: Phase 5 AI reply engine — plan in `docs/PHASE-5-AI-ENGINE-PLAN.md`, waiting for owner approval.
**Strategy (2026-11-26):** one reusable platform sold as three industry-named packages — P1 AI chatbot,
P2 automation, P3 owner assistant (`docs/ROADMAP.md`). Configuration, not custom code per client.
Work on a feature branch per phase; commit/merge only when the owner asks.
See `docs/IMPLEMENTATION-STATUS.md`.

## Stack (agreed in the brief)
- Frontend: Next.js 16 (App Router), React, TypeScript (strict), Tailwind CSS, shadcn/ui
- Backend: .NET 10 LTS (`net10.0`), ASP.NET Core 10 Web API, C# 14, EF Core 10, Clean Architecture +
  vertical slices, modular monolith, CQRS only where it pays
- Database: PostgreSQL + pgvector
- Auth: ASP.NET Core Identity, RBAC, organization-based multi-tenancy
- Realtime: SignalR. AI: Microsoft.Extensions.AI behind a provider abstraction
- Background jobs: PostgreSQL-backed job table + hosted workers (no extra infrastructure in the MVP)
- Infrastructure: Docker, Linux VPS, Nginx reverse proxy (TLS, WebSocket upgrade for SignalR)

## Version policy (strict)
- Target framework is `net10.0` (.NET 10 LTS, supported until 2028-11-14). **Do not upgrade to .NET 11
  or any 11.x Microsoft/EF/Npgsql package without the owner's explicit approval.**
- .NET 11 is already released, so `dotnet add package X` without a version can pull 11.x packages that
  do not run on net10.0. Always add packages with an explicit version from the pinned table in
  `docs/ARCHITECTURE.md` §12.
- Pin versions centrally in `Directory.Packages.props` (Central Package Management) and the SDK in
  `global.json` (`rollForward: latestPatch`).
- Before adding or updating any dependency: check it on nuget.org, confirm it targets net10.0 (or a
  compatible lower TFM), check its transitive dependencies stay on 10.x, and record it in §12.
- Stable versions only; no previews/RCs.

## Planned layout
```
CLAUDE.md, MSI.AI.BusinessAssistant.slnx, global.json, Directory.Build.props, Directory.Packages.props
docs/                 PRD, ARCHITECTURE, DATABASE, API-DESIGN, SECURITY, ROADMAP, IMPLEMENTATION-STATUS
src/backend/          .Domain, .Application, .Infrastructure, .Api (+ Dockerfile)
src/frontend/         Next.js 16 app (+ Dockerfile, standalone output)
tests/backend/        UnitTests (incl. architecture tests), IntegrationTests (Testcontainers PostgreSQL + pgvector)
docker/               compose.yaml (local dev deps), compose.prod.yaml (VPS), nginx/templates
.github/workflows/    ci.yml
```

## Rules for every change
1. Read the relevant doc in `docs/` and inspect existing files before changing anything.
2. One phase / one feature at a time. Never generate the whole app at once.
3. Business logic lives in Application/Domain, never in endpoints or React components.
4. Every tenant-owned table has `organization_id`; every query goes through the tenant filter.
   Never take `organization_id` from the request body or from AI tool arguments.
5. Validate every input. Return ProblemDetails, never stack traces.
6. Secrets and channel tokens never reach the frontend or logs.
7. Async all the way with `CancellationToken`.
8. Write tests for business logic and tenant isolation; run build + tests before calling work done.
9. Do not add dependencies or abstractions without a stated reason.
10. Update `docs/IMPLEMENTATION-STATUS.md` at the end of each phase.

## Commands (run from the repository root)
```powershell
docker compose -f docker/compose.yaml up -d          # local PostgreSQL (127.0.0.1:55432) + Mailpit (:8025)
dotnet build MSI.AI.BusinessAssistant.slnx           # warnings are errors
dotnet test --solution MSI.AI.BusinessAssistant.slnx # needs Docker running (Testcontainers)
dotnet tool restore                                  # dotnet-ef 10.0.15 (local tool)
dotnet ef database update --project src/backend/MSI.AI.BusinessAssistant.Infrastructure --startup-project src/backend/MSI.AI.BusinessAssistant.Infrastructure
dotnet ef migrations add <Name> --project src/backend/MSI.AI.BusinessAssistant.Infrastructure --startup-project src/backend/MSI.AI.BusinessAssistant.Infrastructure --output-dir Persistence/Migrations
dotnet run --project src/backend/MSI.AI.BusinessAssistant.Api   # http://localhost:5131, /health/live, /health/ready
cd src/frontend; npm run dev | npm run lint | npm run typecheck | npm run build
```
Next.js 16.4 differs from older versions: read `src/frontend/node_modules/next/dist/docs/` before frontend work
(see `src/frontend/AGENTS.md`).

## Prerequisites on the dev machine
- .NET 10 SDK 10.0.404 or a later 10.0.x patch, Node.js 26 LTS, Docker Desktop (running), Git
- A local PostgreSQL service already uses port 5432 on the dev machine; the dev container uses 55432.
  Use `127.0.0.1`, not `localhost`: `localhost` resolves to IPv6 first and Docker Desktop drops that connection.

## Code conventions established in Phase 2
- Use cases are plain handler classes in `Application/Features/<Module>/` returning `Result`/`Result<T>`;
  endpoints only map HTTP ↔ handler (`Api/Endpoints`). Validators: FluentValidation, applied with `.Validate<T>()`.
- Application may use EF Core abstractions (`IAppDbContext`, LINQ); never Npgsql or ASP.NET Core.
- Every `/api/v1/orgs/{orgId}/...` endpoint uses `.RequireOrganizationRole(role)` (sets the tenant context).
- `IgnoreQueryFilters` only in `TenantAccess`, `GetMeHandler`, `AcceptInvitationHandler` (architecture test).
- Security-relevant actions write an audit record via `AuditTrail` in the same `SaveChanges`.

## Frontend conventions (slice 2.3)
- The app is browser-rendered by design (`components/providers.tsx` uses `use(browser())` under the root
  `<Suspense>`); pages are client components that call the API directly via `lib/api.ts` (cookie + CSRF header).
- All UI text lives in `lib/i18n/messages.ts` (bn default, en); show API errors with `errorMessage(err)` (maps the
  stable `code`), never raw server text. A unit test checks bn/en have the same keys.
- Role checks in the UI (`hasRole`) only hide actions; the API is the authority.
- shadcn/ui v4 uses Base UI: links inside buttons use `render={<Link/>}` + `nativeButton={false}`.
  Use `components/native-select.tsx` for selects (mobile-friendly).
- Design tokens: `app/globals.css` (paper #F6F8F6, ink #18222D, bottle green #0E5A4B, marigold #E3A33A for
  attention only); font Hind Siliguri for Bangla + Latin.
- Frontend checks: `npm run lint`, `npm run typecheck`, `npm test` (Vitest), `npm run build`.
- Local dev: API `http://localhost:5131` (Development, cookies SameAsRequest), frontend `http://localhost:3000`.
- Facebook Login needs HTTPS: run the API with `--launch-profile https` (`https://localhost:7101`) and the frontend with
  `npm run dev:https` (`https://localhost:3000`, uses the exported .NET dev certificate in `src/frontend/certificates/`,
  git-ignored; trust it once with `dotnet dev-certs https --trust`). `.env.local` then points `NEXT_PUBLIC_API_BASE_URL`
  to `https://localhost:7101`. Meta settings live in user-secrets (`Meta:AppId`, `Meta:AppSecret`, `Meta:VerifyToken`).

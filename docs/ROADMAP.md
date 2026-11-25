# Development Roadmap

Each phase ends with: build green, tests green, docs updated, demo to the owner, approval to continue.
Durations are rough estimates for one developer working with Claude; they are not commitments.

| Phase | Scope | Exit criteria |
|---|---|---|
| **0. Planning** (now) | PRD, architecture, DB, API, security, roadmap; decisions D1–D18 | Owner approves docs and key decisions |
| **1. Foundation** (~1–2 wk) | Install .NET 10 SDK; solution skeleton (Domain/Application/Infrastructure/Api), Next.js 16 app, Docker Compose (PostgreSQL+pgvector, Mailpit), CI pipeline, EF Core + first migration, ProblemDetails, logging, health checks, architecture tests. **Start Meta Business Verification + create Meta app.** | `docker compose up` runs everything; CI green; empty app deploys to staging |
| **2. Identity & tenancy** (~2 wk) | M1 auth, M2 organizations, M3 members/roles/invitations, tenant context + query filters, audit log base, frontend auth pages + org shell, i18n bn/en | Cross-tenant and role matrix tests pass; sign-up → org → invite works end to end |
| **3. Channels & inbox** (~2–3 wk) | M5 Facebook Page connect, M6 webhooks + job queue + idempotency, M7 realtime inbox, M8 customers, manual replies, 24-hour window handling | Real message from a test Page appears in inbox and agent reply arrives in Messenger; duplicate webhooks produce one message |
| **4. AI core** (~3 wk) | M9 config, M10 knowledge (FAQ, docs, embeddings, hybrid retrieval), M16 Healthcare pack (locations, doctors, schedules, sessions, atomic serial booking, queue UI), M11 reply engine with tools + output checks + medical-safety rules, M12 takeover/handoff, AI evaluation set (Bangla/Banglish dental queries) and runner | Eval passes thresholds; zero invented fees/availability; concurrent booking test never overbooks; medical questions always refused + handed off |
| **5. Business layer & admin** (~2 wk) | M4 plans/limits/trial, M13 usage + cost, M14 analytics, M15 super admin panel | Limits enforced; super admin can manage tenants; costs visible per tenant |
| **6. Hardening & pilot** (~2 wk) | Security review, load test of webhook path, backups + restore test, monitoring/alerts, privacy policy + terms, Meta App Review submission, 3–5 pilot businesses | App Review approved; pilot running; issues triaged |
| **7. E-commerce pack** (~2–3 wk) | products, variants, stock, delivery zones, order drafts with owner confirmation | pilot shops live |
| **8. Hotel pack + bKash** (~4–6 wk incl. merchant approval) | room types, date-range inventory with no double-booking, bKash advance payment confirmation | pilot hotels live |
| **9. Salon pack + more** | salon booking (reuses session engine), SMS reminders, dental treatment courses, WhatsApp Cloud API, Instagram, advanced analytics, custom roles | prioritized by customer feedback |

Pilot customers for Phase 6 are dental clinics / doctor chambers. Before Phase 4, interview 5–10 clinics.

**Reorder (owner decision, 2026-11-25):** after Phase 2 the healthcare dashboard (sessions, serial booking,
queue — the M16 parts that need no Facebook) is built first, while Meta Business Verification runs in parallel.
Then Facebook Page + webhooks + inbox (old Phase 3), then the AI reply engine using the healthcare tools.

Critical path: **Meta Business Verification and App Review**. Start in Phase 1; development continues
with our own test Pages in development mode while waiting.

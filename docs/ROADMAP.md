# Development Roadmap

Version 2 · 2026-11-26 · reorganised around the three product packages (owner decision, 2026-11-26)

Each phase ends with: build green, tests green, docs updated, demo to the owner, approval to continue.
Durations are rough estimates for one developer working with Claude; they are not commitments.

## Strategy in one paragraph
We build **one reusable platform** (MSI AI Business Automation Platform) and sell it as **three packages**, always
packaged for a named industry ("AI Appointment & Follow-up Assistant for Dental Clinics", not "a chatbot").
Industry packs add data, tools and templates; they never fork the core. A client request that two clients make
becomes a platform feature; a one-client request is paid extra or declined. Every package shows a measurable
outcome on the dashboard (response time, leads captured, no-shows reduced, owner time saved).
Desk research behind the niche choice: `docs/NICHE-OPPORTUNITIES.md`.

| Package | What the client buys | Platform parts it needs |
|---|---|---|
| **P1 AI Customer Support Chatbot** | Answers FAQ/service/product questions, collects leads, books, hands off to a human | AI engine, knowledge base, channels (Messenger ✅, WhatsApp, website widget), inbox + handoff ✅, leads |
| **P2 AI Business Automation** | Follow-ups, reminders, notifications, CRM entry, payment reminders | Job queue ✅, automation templates, notification channels (SMS/WhatsApp), leads/CRM |
| **P3 AI Business Assistant** | Owner asks questions about the business, daily summary, insights | Read-only business tools over our own data, scheduled summaries, dashboard |

## Done
| Phase | Scope | Status |
|---|---|---|
| 0. Planning | PRD, architecture, DB, API, security, roadmap | ✅ |
| 1. Foundation | Solution skeleton, Next.js app, Docker, CI, EF Core, health checks, architecture tests | ✅ |
| 2. Identity & tenancy | Auth, 2FA, organizations, members/roles/invitations, tenant isolation, audit, bn/en UI | ✅ |
| 3. Healthcare dashboard | Doctors, chambers, schedules, sessions, atomic serial booking, queue UI | ✅ |
| 4. Facebook Page + inbox | Page connect, signed webhooks, job queue, inbox API + UI, realtime (SignalR), handoff basics | ✅ (real Meta app test pending owner's Meta app) |

## Next (in order)
| Phase | Package | Scope | Exit criteria |
|---|---|---|---|
| **5. AI reply engine** (~3 wk) | P1 | AI provider abstraction (`IChatClient`), agent settings per business, reply pipeline (debounce → guard → tools → output checks → send/handoff), healthcare tools (doctors, sessions, book/cancel serial), lead capture, medical-safety rules, AI on/off + takeover, usage & cost recording + monthly limit, evaluation set + runner. Plan: `docs/PHASE-5-AI-ENGINE-PLAN.md` | Eval thresholds met; zero invented fees/serials; medical questions always refused + handed off; cost per reply measured |
| **6. Knowledge base (RAG)** (~2 wk) | P1 | FAQ entries, text and PDF upload (text PDFs; OCR later), chunking, embeddings in pgvector + trigram hybrid search, citations shown to staff, delete = chunks removed | Answers cite the source; one tenant's chunks never retrieved for another; eval on PDF questions passes |
| **7. Channels: WhatsApp + website widget** (~2–3 wk) | P1 | WhatsApp Cloud API (webhook, send, templates for outside 24 h), embeddable website chat widget, same inbox and AI | Real WhatsApp test number works end to end; widget on a test site |
| **8. Automation templates** (~2–3 wk) | P2 | Trigger → condition → action engine on the job queue; fixed templates: appointment reminder, no-show follow-up, lead follow-up, payment reminder; SMS provider; opt-out handling; per-template on/off | Reminders sent on time with audit; opt-out respected; no duplicate sends |
| **9. Owner assistant + dashboard** (~2 wk) | P3 | Outcome dashboard (response time, AI-resolved %, leads, bookings, no-shows), daily summary (WhatsApp/email), owner Q&A through read-only tools (no AI-written SQL) | Numbers match the database; owner can only see their own business |
| **10. Super admin, client verification, plans** (~3 wk) | all | **First:** Super Admin login (same login page, `platform_admin` flag set only by a server command, 2FA required, audited, no access to clinic inbox/patient data) and **client verification** (see below). Then plans/limits/trial per package, usage vs limit, cost per tenant, failure views | Unverified businesses cannot connect a Page or get live AI replies; every decision audited; limits enforced |
| **11. Hardening & pilot** (~2 wk) | all | Security review, load test of webhook path, backups + restore test, monitoring, privacy policy/terms, Meta App Review, 3–5 paying pilots | App Review approved; pilots running |
| **12. Next industry packs** | all | Chosen after interviews from `INDUSTRY-PACKS.md`: Salon (booking pack), Laundry (service-order pack), Commerce pack (Facebook Retailer + Wholesaler), diagnostic centre | Pilot customers live |

## Client verification (owner decision 2026-11-26, built in Phase 10 before any pilot)
Why: all clients share one Meta app, so one fake or abusive business can get the whole app restricted; patients
must be able to trust that a clinic is real.
- Status: `unverified → submitted → verified | rejected (reason, can resubmit)`; `verified → suspended`.
- The client submits: legal name, address, phone, trade licence number + photo, main doctor's BMDC registration
  number (checked by hand on the BMDC website), Facebook Page link.
- Before verification: setup, team, queue and the "Try the AI" console all work. Blocked until verified:
  connecting a Facebook Page and AI replies to real customers.
- Super Admin review queue: view documents, approve/reject with reason, audited, owner notified by email.
- Documents: private, encrypted at rest, visible only to Super Admin, deleted after a retention period (number and
  decision kept). Later a "Platform reviewer" role may do reviews without other Super Admin powers.

## Runs in parallel with development (owner)
- **Customer discovery:** 5 dental/chamber owners + 5 owners of the second candidate niche. Find the one most costly,
  repetitive problem each; show a small demo; ask for a paid pilot commitment. Script: to be prepared in Phase 5.
- **Meta:** developer app, Business Verification, App Review (critical path for real customers).
- **AI provider account + API key** (Phase 5), **WhatsApp Business number** (Phase 7), **SMS provider** (Phase 8).

## What we deliberately do not build
- A visual "build any workflow" builder (Zapier-style) — fixed templates first.
- AI that writes SQL against a database — the owner assistant uses fixed read-only tools.
- Custom code per client — configuration only.
- Integrations with a client's own ERP/database — only after paying demand from several clients.
- Pharmacy and restaurant packs (see `NICHE-OPPORTUNITIES.md`).

## History
- 2026-11-25: healthcare dashboard built before Facebook/inbox (owner decision).
- 2026-11-26: roadmap reorganised around packages P1–P3; old "AI core" phase split into AI engine (5) and
  knowledge base (6); e-commerce/hotel/salon packs replaced by "second industry pack after interviews".

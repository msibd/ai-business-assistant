# Product Requirements Document (PRD)

Version 0.1 (draft for approval) · 2026-11-24

Items marked **[DECISION]** need the owner's approval. Items marked **[PROPOSED]** are suggestions that were
not in the brief; they are not requirements until approved.

---

## 1. Problem

Bangladeshi small businesses (F-commerce sellers, clinics, hotels, salons) get most customer contact
through their Facebook Page inbox. The same questions (price, stock, delivery charge, room free?,
serial available?) arrive all day and late at night. Owners answer by hand, reply slowly, lose sales,
and mistype orders. Hiring staff for the inbox is expensive for a small business.

## 2. Product vision

An AI business assistant that answers customers on the business's own channels in Bangla, Banglish and
English, using only information the business approved, collects structured requests (orders, bookings),
and hands the conversation to a human whenever it is unsure or the request is sensitive.
The core platform is industry-neutral. Industries plug in as "industry packs" (data model + AI tools +
UI screens) without rewriting the core.

## 3. Target users

| Persona | Who | Main need |
|---|---|---|
| Owner | Small business owner, often mobile-only, moderate tech skill | Fewer missed customers, trust that AI will not lie about price |
| Agent | Staff member answering the inbox | One inbox, clear handoff, customer history |
| Platform super admin | Us | Manage tenants, plans, usage, abuse, support |
| End customer | Messenger user | Fast, correct answer in their language |

Initial market: Bangladesh. Later: international (needs i18n, currency, timezone from day one).

## 4. Industries

1. E-commerce / F-commerce
2. Dental clinics / healthcare administration (administration only, never medical advice)
3. Hotels and resorts
4. Beauty salons

**D1 (decided 2026-11-24): Healthcare pack first — dental clinics and doctor chambers.**
Why: low direct competition found for dental-specific Messenger booking in Bangladesh, higher willingness
to pay than F-commerce, and dental + doctor chamber share one data model (doctor, session, serial, fee),
so one pack serves both. Validate with 5–10 clinic interviews before Phase 4.

**Pack order after the MVP (updated 2026-11-26):** the second pack is chosen after customer interviews —
diagnostic centre recommended, F-commerce order assistant as the alternative (`NICHE-OPPORTUNITIES.md`).
Hotel and salon follow by demand. Each pack plugs into the same core (ARCHITECTURE §8); the core is not
rewritten when a pack is added.

### 4.1 Product packages (decided 2026-11-26)
One platform, sold as three packages, always named for an industry (e.g. "AI Appointment & Follow-up
Assistant for Dental Clinics"). Details and phase mapping: `ROADMAP.md`.

| Package | Outcome the client pays for | Main modules |
|---|---|---|
| P1 AI Customer Support Chatbot | Faster replies, fewer missed leads/bookings, night-time coverage | M9–M12, M16, leads (new), WhatsApp + website widget (new) |
| P2 AI Business Automation | Fewer no-shows, no forgotten follow-ups or payment reminders | Automation templates + notifications (new, Phase 8) |
| P3 AI Business Assistant | Owner knows the numbers without asking staff | Outcome dashboard, daily summary, owner Q&A via read-only tools (new, Phase 9) |

Rules: configuration, not custom code per client; a feature two clients ask for joins the platform;
every package reports its outcome metric on the dashboard.

## 5. Goals and non-goals

**MVP goals**
- A business can sign up, connect a Facebook Page, add its information, and get correct AI replies
  in Messenger within 30 minutes.
- AI never states a price, stock level or policy that is not in the business's data.
- Humans can take over any conversation instantly and give it back.
- Usage and AI cost are tracked per tenant; plan limits are enforced.

**Non-goals for MVP** (see feature matrix): WhatsApp, Instagram, website widget, online payments,
broadcast/marketing campaigns, comment auto-reply, mobile apps, custom roles, multi-language UI beyond
Bangla + English, public API, white-label.

## 6. MVP functional requirements

Each module lists acceptance criteria (AC). These become test cases.

### M1 Authentication
- Email + password sign-up, email verification, login, logout, password reset.
- Account lockout after repeated failures; optional TOTP 2FA (mandatory for super admins).
- AC: unverified users cannot create an organization; reset tokens are single-use and expire.
- **[DECISION] D2:** Google sign-in in MVP? Recommendation: not in MVP (adds OAuth config; email works).

### M2 Organization and tenant management
- A user creates an organization (business name, industry, timezone default Asia/Dhaka, currency BDT).
- A user can belong to several organizations and switch between them.
- AC: no API call can read or change another organization's data (verified by automated tests).

### M3 User and role management
- Invite by email; fixed roles: **Owner, Admin, Agent, Viewer**. Platform role: **SuperAdmin**.
- Permission matrix in `SECURITY.md`. Owner cannot be removed while they are the only owner.
- AC: role checks happen on the server for every endpoint; UI hiding is cosmetic only.

### M4 Subscription foundation
- Plans with limits (pages, AI conversations/month, knowledge items, seats). Trial period.
- Super admin can assign/extend plans manually. No payment gateway in MVP.
- **[DECISION] D3:** Payment collection in MVP. Recommendation: manual (bKash/bank transfer verified by
  super admin) for first customers; integrate SSLCommerz or bKash Payment Gateway in Phase 2.
  Why: gateway merchant onboarding takes time and business documents; manual is fine for <50 customers.
- **[DECISION] D4:** Definition of a billable "AI conversation". Recommendation: one customer thread in
  which the AI replied at least once in a calendar month (simple for owners to understand), while we
  separately track tokens and cost internally to protect margin.

### M5 Facebook Page integration
- Owner connects via Facebook Login for Business, selects Pages, we store the Page access token
  encrypted and subscribe the Page to our webhook.
- Disconnect removes token and unsubscribes. Token health check and re-connect prompt.
- AC: tokens never sent to the browser; disconnect is effective within one minute.

### M6 Messenger webhooks
- Verify `X-Hub-Signature-256`; store raw event; respond 200 fast; process asynchronously.
- Idempotent on Meta message id; tolerate retries, out-of-order delivery, echoes, read/delivery events.
- AC: the same event delivered 3 times creates exactly one message.

### M7 Conversation inbox
- List conversations (filter: open / AI handling / needs human / closed, assigned to me),
  realtime updates via SignalR, message thread, reply box, attachments display (image, audio as links).
- Respect Meta's 24-hour messaging window; show remaining time; allow Human Agent tag replies
  (7 days) only by humans, if our app is approved for that feature.
- AC: new inbound message appears in the inbox within 2 seconds of processing.

### M8 Customer management
- Customer record auto-created from Messenger identity (PSID per Page); name, phone, address, notes, tags.
- Conversation history per customer.
- AC: the same person on two Pages of one tenant = two identities; merge is manual (advanced).

### M9 AI agent configuration
- Per organization (per Page optional later): on/off, persona name, tone, reply language preference,
  business hours behaviour, custom instructions (length-limited), handoff rules (keywords, topics),
  greeting message.
- Instructions are validated and cannot override platform safety rules.

### M10 Knowledge base
- FAQ entries (question/answer), free-text documents (chamber address, directions, policies), and
  **structured business data** for the industry pack (Healthcare: doctors, chamber locations, weekly
  sessions with serial capacity, fees, services, closures/leave).
- Text knowledge is chunked and embedded (pgvector). **Fees, free serials and session times are never
  answered from embeddings; the AI must fetch them through tools from structured tables.** This is the
  core of "no hallucinated prices or availability".
- AC: deleting a knowledge item removes its chunks; one tenant's chunks are never retrieved for another.

### M11 AI reply engine
- Triggered per inbound message; batches rapid consecutive messages (short debounce window).
- Pipeline: guard checks → retrieve knowledge → LLM with tools → output checks → send or hand off.
- Tools in MVP (Healthcare pack): `list_doctors`, `get_available_sessions`, `book_serial`,
  `find_my_appointments`, `cancel_appointment`, `reschedule_appointment`, `handoff_to_human`
  (contracts in API-DESIGN.md).
- AC: if the answer needs a fact not in data, the AI says it will check and hands off.

### M16 Healthcare pack (MVP industry: dental clinics + doctor chambers)
- Clinic setup: chamber locations, doctors, weekly sessions (day, start/end time, serial capacity),
  fees (new patient / follow-up / report showing), services (e.g., scaling, root canal, extraction),
  closures and doctor leave dates.
- Serial booking: patient asks → AI shows free sessions → collects patient name, phone, visit type
  (new/follow-up), optional service → books a serial atomically → replies with serial number, booking
  code, date, session time, chamber address, fee.
- **The patient may differ from the Messenger user** ("আম্মুর জন্য সিরিয়াল"): the appointment stores
  patient name/phone separately from the customer.
- Cancel/reschedule by message, only for appointments created from the same Messenger identity.
- Clinic dashboard: today's queue per doctor/session, mark arrived / seen / no-show, add walk-in
  patients, booking list by date.
- **[DECISION] D20:** AI books instantly (capacity-checked) vs request-then-clinic-confirms.
  Recommendation: configurable per clinic, default instant — serial capacity is enforced by the database.
- **Medical safety (non-negotiable):** no diagnosis, no medicine or dosage, no treatment advice, no
  interpretation of reports or photos. Emergency words (bleeding, severe pain, swelling with fever,
  accident) → fixed emergency message (call 999 / nearest hospital) + handoff.
- **Data minimization:** store only booking/admin data (name, phone, age optional, visit type, service).
  No clinical notes, diagnoses or prescriptions in the MVP.
- **[PROPOSED] dental differentiators** (after MVP core works): multi-visit treatment courses
  (e.g., root canal = 3 visits) with next-visit booking, follow-up due list for the clinic.
- Limitation: Messenger's 24-hour window means the platform cannot send reminder messages days later;
  reminders need SMS (later, [DECISION] D21 SMS provider).
- AC: two customers booking the last serial at the same moment → exactly one succeeds; the AI never
  states a fee or free serial absent from tool results; emergency messages always trigger handoff.

### M12 Human takeover
- Any agent can "take over" (AI paused for that conversation) and "return to AI".
- Automatic handoff on: customer asks for a human, complaint/refund/discount, payment questions,
  images/voice the AI cannot read, low confidence, repeated misunderstanding, AI/provider error.
- Notify assigned/available agents in realtime.
- AC: while in human mode the AI sends nothing.

### M13 Usage tracking
- Per AI run: provider, model, input/output tokens, estimated cost, latency, outcome.
- Per tenant monthly counters for plan limits. When the AI limit is reached, AI stops replying;
  inbox and manual replies keep working; owner is notified.

### M14 Basic analytics
- Per period: conversations, messages in/out, AI-resolved vs handed-off, median first response time,
  order drafts created/confirmed, AI usage vs plan limit.

### M15 Super admin panel
- Tenants list/search, plan assignment, suspend/reactivate, usage and AI cost per tenant,
  webhook/job failure view, audit log viewer. Super admin access is itself audited.
- **[DECISION] D5:** Impersonation ("log in as tenant") for support? Recommendation: not in MVP;
  read-only tenant view instead. Impersonation is a common source of abuse and audit gaps.

## 7. AI requirements (summary, detail in ARCHITECTURE.md §6)
- Languages: Bangla (script), Banglish (romanized), English; reply in the customer's style by default.
- Ground answers only in tenant-approved data; refuse to invent prices, availability, policies.
- Ask clarifying questions (e.g., which size/colour) before tool actions.
- Escalate on uncertainty. Configurable instructions within safe limits.
- Record usage and cost. Tenant knowledge isolation enforced in queries, not in prompts.
- Tool calling for controlled actions; sensitive actions only create drafts for human approval.
- Healthcare pack (later): no diagnosis, medication or dosage advice; emergencies → 999 / hospital.

## 8. Non-functional requirements
| Area | Target (MVP) |
|---|---|
| AI reply latency | p50 < 6 s, p95 < 15 s from webhook receipt (to measure in Phase 4) |
| Webhook ack | < 1 s p95 |
| Availability | 99.5% monthly (single region) |
| Data isolation | zero cross-tenant reads, enforced by tests |
| Localization | UI in Bangla and English; dates in tenant timezone; BDT formatting |
| Mobile | Inbox usable on a 360 px wide phone browser |
| Retention | configurable; defaults in SECURITY.md |

## 9. Competitor comparison

Sources are public websites and search results read on 2026-11-24; vendor claims are self-reported.

| Capability | Expanidor (BD) | Local BD tools (Jadubot, BotSailor, engaze.ai, FBecha) | Global (ManyChat, Respond.io) | **Our MVP** | **Our later** |
|---|---|---|---|---|---|
| Messenger | Yes | Yes | Yes | Yes | |
| WhatsApp / Instagram | WhatsApp "coming" | Varies (some IG/WA) | Yes | No | Phase 3+ |
| Bangla + Banglish AI | Yes | Claimed by several | Generic multilingual, English-centric UX | Yes | |
| Answers only from owner data | Claimed | Varies | Varies | Yes, enforced by tools for prices | |
| Order drafts | Yes (owner confirms) | Some (FBecha: orders, COD) | Via integrations | Yes (owner confirms) | Courier integration |
| Hotel booking / doctor serial | Yes | Rare | Via integrations | No (F-commerce first) | Booking pack, Phase 3 |
| Salon booking | Not seen | Rare | Via integrations | No | Booking pack |
| Online payment | bKash advance (hotel) | Some bKash/Nagad | Stripe etc. | No | Phase 2+ |
| Human handoff | Yes (rule list) | Yes | Yes | Yes | |
| Team roles / multi-agent inbox | Seats only described | Varies | Strong | Fixed 4 roles, assignment | Custom roles |
| Customer CRM | Not described | Varies | Strong | Basic (profile, notes, tags) | Pipelines, segments |
| Analytics | Plan-gated, contents unknown | Varies | Strong | Basic | Advanced |
| Pricing (BDT/month) | 999 / 1,999 / 3,999 | Not compared | USD-priced | [DECISION] D6 | |
| Free trial | 7 days, 50 AI convs | Varies | Free tiers | [DECISION] D6 | |

**[PROPOSED] differentiation** (needs approval, not built until approved):
1. **Transparent AI**: every AI reply in the inbox shows which data it used and why it handed off,
   so owners trust it and fix gaps quickly.
2. **Knowledge-gap list**: questions the AI could not answer are collected, so the owner adds the
   missing info in one click.
3. **Multi-industry core**: one product covering shop + clinic + hotel + salon via industry packs.
4. **Proper team inbox**: assignment, roles, internal notes, which Expanidor does not describe.

### Competitive strategy (owner, 2026-11-24)
Do not compete on low price. Build the best solution for one specific problem.

| Competition area | Our strategy |
|---|---|
| Language | Native Bangla + Banglish + English |
| AI accuracy | Verified business knowledge (facts from tools/structured data, never invented) |
| User experience | Simple dashboard |
| Automation | AI + real business actions (booking, orders) |
| Human control | Approval + takeover |
| Industry | Specialized business modules (industry packs) |
| Integration | Local payment + courier (bKash etc.; courier with the e-commerce pack) |
| Customer support | Bangla technical support |

### Proposed pricing (owner's initial proposal — NOT market-validated)

| Plan | Monthly price | Target |
|---|---|---|
| Free Trial | Free | Testing |
| Starter | ৳799 | Small business |
| Growth | ৳1,499 | Growing business |
| Business | ৳2,999 | Established business |
| Enterprise | Custom | Large business |

**D6 status:** proposal recorded. Before launch: (1) set plan limits (pages, AI conversations, seats, doctors)
per plan, (2) validate willingness to pay in clinic interviews, (3) check margin against real AI cost per
conversation measured in the pilot (Phase 5). Note: Starter ৳799 is below Expanidor's ৳999 entry plan — keep
the pitch on quality and specialization, not on being cheaper.

## 10. MVP vs advanced feature matrix

| Feature | MVP | Advanced (after MVP stable) |
|---|---|---|
| Email auth, verification, reset, lockout | ✔ | |
| TOTP 2FA | ✔ (super admin mandatory, others optional) | SSO / Google login |
| Organizations, multi-membership | ✔ | |
| Fixed roles (Owner/Admin/Agent/Viewer) | ✔ | Custom roles/permissions |
| Plans, limits, trial, manual activation | ✔ | Payment gateway, invoices, auto-renew |
| Facebook Page connect + Messenger | ✔ | WhatsApp Cloud API, Instagram DM, web widget |
| Idempotent webhooks + job queue | ✔ | Dedicated broker if load needs it |
| Realtime inbox, assignment, takeover | ✔ | SLA timers, canned replies, internal notes* |
| Customer profiles, notes, tags | ✔ | Merge identities, segments, export, import |
| AI config, FAQ/doc knowledge, RAG | ✔ | Per-page agents, website crawl, file upload (PDF) |
| Healthcare pack (dental + doctor chamber serials) | ✔ | Treatment courses, follow-up lists, SMS reminders |
| E-commerce pack (catalog, delivery, order drafts) | | ✔ (2nd pack) |
| Hotel pack (room inventory, no double-booking) + bKash advance | | ✔ (3rd pack) |
| Salon pack (reuses booking engine) | | ✔ (4th pack) |
| Image/voice understanding | | ✔ (handoff in MVP) |
| Usage + cost tracking, limits | ✔ | Cost alerts, per-model routing |
| Basic analytics | ✔ | Advanced analytics, CSV export |
| Super admin panel (no impersonation) | ✔ | Audited impersonation |
| Broadcasts, comment-to-inbox | | ✔ (policy-sensitive) |
| Mobile app, push notifications | | ✔ (PWA first) |
| Public API, webhooks out, white-label | | ✔ |

*Internal notes are cheap; [DECISION] whether to include in MVP.

## 11. Success metrics (pilot)
- ≥ 60% of conversations handled by AI without handoff (target to validate).
- Zero confirmed cases of AI stating a wrong fee/availability, zero overbooked sessions,
  zero medical-advice replies.
- Onboarding to first AI reply < 30 minutes for a pilot customer.
- AI cost per billable conversation known and below the plan margin.

## 12. Missing decisions (summary)
D1 first industry · D2 Google login · D3 payment collection · D4 billable unit · D5 impersonation ·
D6 pricing/trial · D7 product name and domain · D8 auth model between Next.js and API
(ARCHITECTURE §4) · D9 AI provider(s) and embedding model (needs Bangla evaluation) ·
D10 hosting provider and region · D11 background job approach · D12 data retention defaults ·
D13 internal notes in MVP · D14 legal entity, privacy policy, terms (required for Meta App Review).

## 13. Key risks
| Risk | Impact | Mitigation |
|---|---|---|
| **Meta App Review / Business Verification** for `pages_messaging` etc. is required before serving other businesses' Pages | Can block launch for weeks | Start verification in Phase 1; prepare privacy policy, data deletion callback, screencast; test with own Pages in dev mode meanwhile |
| Meta policy changes (24h window, message tags) | Features break | Isolate Meta logic in one channel adapter; follow changelog |
| Bangla/Banglish quality of LLM and embeddings | Wrong answers, poor retrieval | Build an evaluation set of real BD queries before choosing models; hybrid search (vector + trigram) |
| AI hallucinating prices | Trust loss, legal issues | Structured data via tools only; output check against tool results; handoff by default |
| Prompt injection from customers | Data leak, wrong actions | Tenant id from server context; tools are read-only or draft-only; untrusted-content framing |
| AI cost exceeding plan price | Negative margin | Per-run cost tracking, cheap model by default, limits, caching |
| Two stacks (C# + TypeScript) for a solo developer | Slower delivery | Keep frontend thin (no business logic), generate TS API client from OpenAPI |
| Scope (15 modules + 4 industries) | Never ships | One industry, strict phase gates |
| Healthcare data sensitivity | Regulatory/legal | Healthcare pack later; legal review of BD data protection rules before handling patient data |

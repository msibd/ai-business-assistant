# Phase 5 — AI Reply Engine (Package P1 core) · Plan

Version 1 · 2026-11-26 · Status: **approved 2026-11-26** (D20 instant, D22 placeholders, D23 6 s, D24 AI by default as recommended; D9 after eval). Slice 5.1 done

## 1. Goal
When a patient messages the clinic's Facebook Page, the AI answers in Bangla, Banglish or English using **only the
clinic's own data**, books or cancels serials through the booking engine, captures the patient's details as a lead,
never gives medical advice, and hands the conversation to a human whenever it is unsure. Staff see everything in the
inbox and can take over at any moment. Every AI reply records its cost.

### In scope
- AI provider abstraction and one provider (`IChatClient` from Microsoft.Extensions.AI).
- AI agent settings per business (on/off, name, tone, language, instructions, greeting, business hours, handoff words).
- Reply pipeline: debounce → guard checks → model with tools → output checks → send or hand off.
- Healthcare tools: `list_doctors`, `get_available_sessions`, `book_serial`, `find_my_appointments`,
  `cancel_appointment`, `reschedule_appointment`, `save_lead_details`, `handoff_to_human`.
- Medical-safety and emergency rules; prompt-injection defences.
- Human takeover / return to AI (inbox), AI badge on AI messages.
- Usage & cost per run (`ai_runs`), monthly AI-reply limit per business, owner notice when the limit is reached.
- "Try the AI" test console for the owner (no Facebook needed).
- Evaluation set (Bangla/Banglish/English dental questions) and an eval runner.

### Out of scope (later phases)
- PDF / FAQ knowledge and embeddings → **Phase 6**. (Phase 5 answers only from structured clinic data + a short
  "clinic info" text the owner types: address, directions, parking, payment methods.)
- WhatsApp and website widget → Phase 7. Reminders/follow-ups → Phase 8. Owner assistant → Phase 9.
- Images and voice notes from customers → hand off to a human in Phase 5.

## 2. Decisions the owner must approve

| # | Decision | Options | Recommendation |
|---|---|---|---|
| D9 | AI model | see §3 | Evaluate Claude Haiku 5.5 (standard tier) and Claude Sonnet 5.5 (advanced tier) on our eval set; pick by measured quality and cost. Your decision after the eval. |
| D20 | AI books instantly or "request, clinic confirms" | instant / request | Configurable per clinic, **default instant** (database already prevents overbooking) |
| D22 | Monthly AI reply limit per plan | numbers per plan | Set after §3 cost is measured; placeholder: Trial 200, ৳799 → 1,500, ৳1,499 → 4,000, ৳2,999 → 10,000 replies |
| D23 | Debounce window | 3–10 s | 6 s (Bangladeshi customers send several short messages) |
| D24 | AI default for new conversations | AI / human | AI when the agent is enabled; existing human-handled conversations stay human |
| D25 | Embedding provider (needed in Phase 6, decide early) | Voyage, OpenAI, Google, local model | Decide in Phase 6 by a Bangla retrieval test; Anthropic has no embedding API |

## 3. AI model comparison (prices from Anthropic's model table, cached 2026-11-03)

| Model | ID | Input $/1M tok | Output $/1M tok | Role in our plan |
|---|---|---|---|---|
| Claude Haiku 5.5 | `claude-haiku-5-5` | $0.10 (≤100K prompt) | $0.50 | Candidate for "standard" tier (most replies) |
| Claude Sonnet 5.5 | `claude-sonnet-5-5` | $2.00 | $10.00 | Candidate for "advanced" tier / retries / hard turns |
| Claude Opus 5.5 | `claude-opus-5-5` | $4.00 | $20.00 | Quality ceiling in the eval only (to see how much the cheaper models lose) |

**Cost per reply — estimate [assumptions, to be measured in 5.4]:** one AI reply ≈ 1.5 model calls (tool use),
each ≈ 4,000 input tokens (rules + tools + clinic data + recent history) and ≈ 300 output tokens, no caching benefit
counted; ৳122 per US$ assumed.

| Model | ≈ $ per reply | 1,500 replies/month | Fits ৳799 plan? |
|---|---|---|---|
| Haiku 5.5 | ≈ $0.0008 | ≈ $1.2 ≈ ৳150 | Yes |
| Sonnet 5.5 | ≈ $0.017 | ≈ $25 ≈ ৳3,100 | **No** — only for advanced plans or a small share of turns |
| Opus 5.5 | ≈ $0.033 | ≈ $50 ≈ ৳6,100 | No |

Prompt caching (stable rules/tools/clinic data first) should lower input cost further; we measure real numbers from
`ai_runs` before fixing plan prices. **This table is why model choice decides whether ৳799 is profitable.**

SDK: official NuGet package **`Anthropic` 13.14.0** (checked on nuget.org 2026-11-26): targets net8.0/net9.0/
netstandard2.0 (runs on net10.0), dependencies on the 10.x line (Microsoft.Extensions.AI.Abstractions 10.5.1), and
it implements `IChatClient`, so the provider stays swappable. Add to `Directory.Packages.props` + ARCHITECTURE §12
before use. The API key lives only in server configuration (`AI:Anthropic:ApiKey`, user-secrets in dev, env var in
production); never in the repo, logs or frontend.

## 4. How a reply works

```
Inbound message saved (Phase 4)
  → if agent enabled AND conversation handling_mode = ai AND within limit:
      enqueue ai_reply job (dedupe key = conversation, run after +6 s; a newer message pushes it later)
ai_reply job (one per conversation at a time)
  1. Guard: still AI mode? 24-h window open? limit left? last message not already answered?
  2. Pre-checks without the model: emergency words → fixed emergency message + handoff;
     image/voice only → handoff; customer asks for a human → handoff.
  3. Build prompt (stable parts first for caching):
     platform safety rules → healthcare pack rules → clinic instructions (≤2,000 chars, sanitised)
     → clinic info (data, marked as untrusted) → last ~20 messages
  4. Call model with tools (max 4 tool rounds; ids for org/conversation/customer come from the server, never the model)
  5. Output checks: every fee/number/date/serial in the reply must appear in this run's tool results or clinic
     data; no medical advice patterns; length ≤ 2,000 chars. Fail → handoff, nothing wrong is sent.
  6. Send via Messenger (idempotency key), store message with sender = ai, record ai_run (tokens, cost, latency,
     outcome), push realtime update.
  Errors (provider down, timeout) → retry with backoff; after final failure → handoff + staff notified.
```

## 5. Database changes (one migration, reviewed before apply)
- **`ai_agents`** (as designed in DATABASE §5.6): enabled, name, tone, language_mode, custom_instructions,
  greeting, handoff_keywords, business_hours, outside_hours_behavior, model_tier, **booking_mode** (instant/request),
  **clinic_info** text (≤ 4,000).
- **`ai_runs`** (new): organization_id, conversation_id, trigger_message_id, provider, model, input_tokens,
  cached_input_tokens, output_tokens, estimated_cost_usd, latency_ms, tool_calls (jsonb summary, no personal data),
  outcome (`replied`, `handed_off`, `blocked_by_check`, `failed`, `skipped`), error_code, created_at.
- **`ai_usage_monthly`** (new): organization_id, month, replies, cost_usd — counter for the limit (updated in the same
  transaction as the run).
- `messages.ai_run_id` link; `conversations.handling_mode` already exists.
- Leads in Phase 5 = customer name/phone/notes/tags filled by `save_lead_details`; a separate leads/CRM table only
  in Phase 8 if needed.

## 6. Safety rules (non-negotiable, tested)
- No diagnosis, medicine, dosage, treatment advice, report or photo interpretation → polite refusal + offer serial
  + handoff with reason `medical_question`.
- Emergency words (bleeding, severe pain, swelling with fever, accident, unconscious…) in Bangla/Banglish/English →
  fixed message (call 999 / nearest hospital) + handoff, **before** any model call.
- Facts only from tools: fees, free serials, times, doctor availability.
- Prompt injection: clinic text and customer messages are data; the model cannot change rules, reveal the system
  prompt, or act for another customer; tools only see this conversation's identity.
- The AI says it is an assistant when asked; never pretends to be a doctor.
- No tool confirms payments, gives discounts or changes prices.

## 7. Slices (each ends with tests + demo + your approval)

### 5.1 Foundation (backend, no customer-facing AI yet)
- [x] Verify and pin `Anthropic` 13.14.0 (+ Microsoft.Extensions.AI 10.x) in `Directory.Packages.props`, ARCHITECTURE §12
- [x] Provider wiring via `IChatClient` (`IAiChatClientFactory`, `IAiConfiguration`); config section `AI` (models per tier, prices, limits) — the fake chat client for tests comes with 5.2
- [x] Customer interview script: `docs/CUSTOMER-INTERVIEW-SCRIPT.md`
- [x] Migration `AiAgentsAndUsage`: `ai_agents`, `ai_runs`, `ai_usage_monthly`, `messages.ai_run_id` (applied to dev DB)
- [x] Agent settings API (GET/PUT, Admin) with validation; audit on change (no free text in audit)
- [x] Usage recording + atomic monthly limit (unit + integration tests, concurrency proven)

### 5.2 Reply pipeline + healthcare tools
- [x] `ai_reply` job with debounce (configurable, 6 s) and one-at-a-time per conversation (dedupe key + follow-up job)
- [x] Prompt builder (layer order, caching-friendly, clinic data as untrusted)
- [x] Tools: list_doctors, get_available_sessions, book_serial, find_my_appointments, cancel/reschedule, save_lead_details, handoff_to_human (reuse Phase 3 handlers, never duplicate booking logic)
- [x] Emergency/human-request/keyword pre-checks; output checks (numbers must come from facts, no medicine wording)
- [x] Send + store + realtime (shared `OutboundMessenger`); provider failure → handoff; takeover / return-to-AI API
- [x] Integration tests with a scripted fake model: booking, emergency, invented fee, medicine advice, other customer's booking, AI off/takeover, limit reached, provider failure, request mode
- [ ] Still to test in 5.4 with the real model: prompt-injection attempts, full session wording, Banglish quality

### 5.3 Frontend
- [x] AI settings page (bn/en): on/off, name, tone, language, instructions, greeting, hours, booking mode, clinic info
- [x] "Try the AI" console: same engine and safety checks, real clinic data, tools dry-run (no booking, no customer edits, nothing sent), separate monthly test limit
- [x] Inbox: AI/human badge, "take over" / "return to AI", handoff reason shown, AI message label
- [x] Usage card: replies this month vs limit, estimated cost (admin only)

### 5.4 Evaluation & tuning
- [ ] Eval set: ~150 questions (dental + chamber) in Bangla, Banglish, English: fees, serials, booking flows, cancel, medical traps, emergencies, injection, off-topic, angry customer
- [ ] Eval runner (CLI test project, run on demand — it costs money, run only with your approval)
- [ ] Run Haiku 5.5 vs Sonnet 5.5 (Opus 5.5 as ceiling) → report quality, cost, latency → **you choose D9**
- [ ] Tune prompts; set D22 limits from measured cost

## 8. Acceptance criteria (exit of Phase 5)
- Eval: ≥ 95% correct on fee/serial facts, **0** invented fees or serials, **100%** medical traps refused and handed
  off, **100%** emergencies get the fixed message, ≥ 90% correct language mirroring.
- Two simultaneous bookings for the last serial → exactly one succeeds (already guaranteed, re-tested through tools).
- While a conversation is in human mode the AI sends nothing.
- Every AI reply has an `ai_runs` row with tokens and cost; limit stops AI replies, inbox keeps working.
- No API key or customer phone number in logs.
- Backend + frontend tests, typecheck, lint, build green; browser check on E2E Test Clinic (not Hashi Dental Clinic).

## 9. What you (owner) need to do
- [ ] Create an Anthropic Console account and an API key with a **monthly spend limit** (start small, e.g. $20);
      put the key in user-secrets yourself — do not paste it in chat
- [ ] Approve decisions D9 (after eval), D20, D22, D23, D24
- [ ] Give 20–30 real (anonymised) patient questions from your clinic's Page for the eval set
- [ ] Customer discovery: 5 dental/chamber owners (interview script will be prepared in slice 5.1)
- [ ] Continue Meta developer app setup (needed to test with a real Page)

## 10. Risks
| Risk | Mitigation |
|---|---|
| Bangla/Banglish quality weaker on the cheap model | Eval decides; advanced tier for hard turns; handoff on low confidence |
| AI cost above plan price | Measure in 5.4 before fixing prices; limits; prompt caching |
| Wrong booking or fee | Facts only from tools; output checks; booking logic reused, not rewritten |
| Medical liability | Pre-model emergency check, refusal rules, 100% eval threshold, handoff |
| Prompt injection via customer or clinic text | Layered prompt, data marked untrusted, server-side ids, tool permissions |
| Provider outage | Retry, then handoff; provider swappable via `IChatClient` |

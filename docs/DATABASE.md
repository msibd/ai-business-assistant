# Database Design

Version 0.2 (draft for approval) · 2026-11-24 · Replaces v0.1.
**Status: design only. No migrations are generated until the owner approves this document.**

Engine: **PostgreSQL 18** (Docker image pinned `pgvector/pgvector:0.8.7-pg18-trixie`). PostgreSQL 19 images
exist, but Npgsql 10 support for 19 is not verified, so 18 is the safe choice.
Extensions: `vector` (pgvector 0.8.7), `pg_trgm`. ORM: EF Core 10.0.15 + Npgsql 10.0.4 + Pgvector.EntityFrameworkCore 0.3.0.

---

## 1. Scope check against the approved PRD

| Requested area | In initial design? | Reason |
|---|---|---|
| Organizations, membership, RBAC | ✔ | M2, M3 |
| Subscription and usage | ✔ | M4, M13 |
| Social channels | ✔ | M5 (Facebook Page now; the table is provider-neutral) |
| Conversations, messages | ✔ | M6–M8 |
| AI agents, configuration | ✔ | M9, M11 |
| Knowledge documents, chunks, embeddings | ✔ | M10 |
| Webhook events, idempotency | ✔ | M6 |
| Audit logs | ✔ | Security requirement |
| **Appointments** | ✔ (migration 2) | M16 Healthcare pack = the MVP industry |
| **Orders** | ✘ Designed in §9, not migrated | E-commerce is the 2nd pack (D1). A table nobody uses is a table to secure and migrate |
| **Workflow automation** | ✘ Designed in §9, not migrated | Not in the approved MVP module list. Internal automation (AI replies, retention, session generation) runs on the `jobs` table. Customer-defined workflows are a new feature → **[DECISION] D23** |
| **Permissions table** | ✘ | Fixed roles (approved). Permission → role mapping lives in code (§4). A `permissions`/`role_permissions` table only pays off with custom roles → **[DECISION] D24** (later) |

Tables removed or merged compared with v0.1, to avoid unnecessary tables:
- `usage_counters` → replaced by `billable_ai_conversations`. Other counts (members, channels, messages) are
  counted directly from their own tables with indexed queries. A second copy of a number can drift.
- `knowledge_gaps` (proposed only) → not created. Handoff reason on `conversations` covers MVP analytics.
- ASP.NET Identity role tables (`roles`, `user_roles`, `role_claims`) → not created. We use
  `IdentityUserContext` because tenant roles live on memberships, not on users.

---

## 2. Conventions

| Topic | Rule | Why |
|---|---|---|
| Names | `snake_case` tables/columns (EFCore.NamingConventions) | Native PostgreSQL style, no quoting in SQL |
| Primary keys | `uuid`, **UUIDv7** generated in .NET (`Guid.CreateVersion7()`) | Time-ordered → good B-tree locality; not guessable like serial ids; safe in URLs |
| Tenant column | `organization_id uuid NOT NULL` on every tenant-owned table | Basis of isolation (§3) |
| Timestamps | `created_at`, `updated_at` as `timestamptz` (UTC) | No timezone bugs; display converts to tenant timezone |
| Local clinic times | `date` + `time` (no tz) + `organizations.timezone` | A 5 PM session stays 5 PM local, whatever UTC offset |
| Money | `numeric(12,2)` + currency from organization | Exact decimal; never `float` |
| AI cost | `numeric(14,6)` USD | Fractions of a cent per call |
| Status/enum fields | `text` + `CHECK (col IN (...))` | Readable in SQL; adding a value is a simple migration; PostgreSQL enums are harder to alter |
| Flexible settings | `jsonb` only for data never filtered or joined on (e.g., business hours) | Typed columns for anything queried or constrained |
| Concurrency | PostgreSQL `xmin` as row version on user-edited rows | Optimistic locking without an extra column |
| Deletes | Hard delete by default. `is_active` for reference data used in history (doctors, services) | Soft delete everywhere leaks "deleted" rows into queries and complicates uniqueness |
| Strings | `text` with app-side length validation; DB `CHECK (char_length(x) <= n)` on security-relevant fields | PostgreSQL `varchar(n)` has no performance benefit; checks give the same guarantee |
| Phone numbers | `text`, normalized E.164 (`+8801XXXXXXXXX`), `CHECK (phone ~ '^\+[0-9]{8,15}$')` | One format → reliable matching |

---

## 3. Tenant isolation strategy (defense in depth)

| Layer | Mechanism | What it stops |
|---|---|---|
| 1. Data model | `organization_id NOT NULL` on every tenant-owned row | Orphan rows with no owner |
| 2. **Composite tenant FKs** | Child → parent FKs include `organization_id`: e.g., `messages (organization_id, conversation_id) → conversations (organization_id, id)` | **The database itself rejects** a message that points at another tenant's conversation, even if application code has a bug |
| 3. EF Core named query filter | `HasQueryFilter("Tenant", e => e.OrganizationId == _tenant.OrganizationId)` on every `ITenantOwned` entity (EF Core 10 named filters) | Forgotten `WHERE organization_id = ...` in LINQ |
| 4. SaveChanges interceptor | Stamps `OrganizationId` on insert; throws if a modified/added entity's `OrganizationId` ≠ current tenant | Writes into another tenant |
| 5. Raw SQL rule | Every raw SQL (vector search, booking UPDATE) takes `@organization_id` as a parameter; reviewed in code review | Filter bypass through `FromSql` |
| 6. Tests | Integration test per module: tenant B cannot read/update/delete tenant A rows (expects 404); architecture test: every `ITenantOwned` entity has the filter | Regressions |
| 7. DB roles | App connects as `app_user` (DML only, no DDL, no superuser). `audit_logs`: no UPDATE/DELETE for `app_user` | SQL-injection blast radius, audit tampering |
| 8. Row-Level Security | **Deferred (D16)**. Policies on `current_setting('app.organization_id')` | Last line of defence; added in hardening once connection pooling behaviour is tested |

Platform (non-tenant) tables: `users` and Identity tables, `plans`, `data_protection_keys`, `jobs` (nullable org),
`inbound_webhook_events` (tenant resolved during processing), `audit_logs` (nullable org for platform events).
Super-admin queries call `.IgnoreQueryFilters(["Tenant"])` only inside the Admin feature folder, enforced by an
architecture test, and every such call writes an audit log.

**Composite FK risk:** EF Core supports composite FKs with a shared `OrganizationId` column, but overlapping
FK columns need care with optional relationships (never null the navigation; set the FK id property).
Phase 1 includes an integration test proving it. Fallback: single-column FKs + layers 3–6.

---

## 4. RBAC design

- `organization_members.role` ∈ `owner | admin | agent | viewer`.
- `users.is_platform_admin` (bool) for super admins; independent of tenant roles; requires 2FA (enforced in app).
- Permission map lives in **code** (Application layer), for example:
  ```csharp
  public static class Permissions
  {
      public const string InboxReply = "inbox.reply";
      public const string KnowledgeManage = "knowledge.manage";
      // ...
  }
  // Role → permissions table in code; authorization handler checks membership role from DB per request.
  ```
- **Why not a table now:** fixed roles never change at runtime; a table adds joins, seed data and admin UI
  with no user benefit. Custom roles (D24) would add `roles` and `role_permissions` tables later without
  changing other tables (membership would reference `role_id`).
- Security note: the role is read from the database on each request (cached for seconds at most), never
  from a cookie claim alone, so removing a member takes effect immediately.

---

## 5. Entity definitions

`PK` primary key · `FK` foreign key · `T` = tenant-owned (has `organization_id` + query filter).
All tables have `created_at timestamptz NOT NULL DEFAULT now()`; mutable ones also `updated_at`.

### 5.1 Identity (platform)
**`users`** (ASP.NET Identity `IdentityUser<Guid>` + extras)
| Column | Type | Notes |
|---|---|---|
| id | uuid PK | |
| user_name, normalized_user_name | text | unique normalized (Identity default) |
| email, normalized_email | text | **unique normalized_email** (Identity `RequireUniqueEmail`) |
| email_confirmed | boolean | |
| password_hash | text | Identity PBKDF2 hash; never selected in queries returning DTOs |
| security_stamp, concurrency_stamp | text | stamp changes invalidate sessions |
| phone_number, phone_number_confirmed | text, boolean | |
| two_factor_enabled | boolean | |
| lockout_end, lockout_enabled, access_failed_count | timestamptz, boolean, int | |
| full_name | text | CHECK length ≤ 200 |
| locale | text | `bn` / `en` |
| is_platform_admin | boolean NOT NULL DEFAULT false | super admin flag |
| last_login_at | timestamptz | |

**`user_claims`, `user_logins`, `user_tokens`** — Identity defaults. `user_tokens` holds the TOTP authenticator
key and recovery codes. By default Identity stores these values unencrypted; we encrypt `user_tokens.value`
with the Data Protection API through a custom user store (to verify against Identity 10 behaviour in Phase 2).

**`data_protection_keys`** (`id int PK, friendly_name text, xml text`) — ASP.NET Data Protection key ring.
Needed because cookies, Identity tokens and our token encryption keys must survive container restarts on the VPS.
Keys at rest are encrypted with a certificate/key supplied from secrets (`ProtectKeysWith...`).

### 5.2 Tenancy
**`organizations`** (tenant root; its own `id` is the tenant id)
| Column | Type | Notes |
|---|---|---|
| id | uuid PK | |
| name | text NOT NULL | ≤ 200 |
| slug | text NOT NULL | **unique**; CHECK `^[a-z0-9-]{3,50}$`; used in URLs |
| industry | text NOT NULL | CHECK IN (`healthcare`, `commerce`, `hotel`, `salon`) |
| timezone | text NOT NULL DEFAULT 'Asia/Dhaka' | IANA name, validated in app |
| currency | char(3) NOT NULL DEFAULT 'BDT' | |
| locale | text NOT NULL DEFAULT 'bn' | |
| status | text NOT NULL | `active`, `suspended`, `pending_deletion` |
| message_retention_days | int NOT NULL DEFAULT 365 | CHECK BETWEEN 30 AND 3650 |
| deletion_requested_at | timestamptz NULL | |
| xmin | row version | |

**`organization_members`** (T)
| Column | Type | Notes |
|---|---|---|
| id | uuid PK | |
| organization_id | uuid FK → organizations ON DELETE CASCADE | |
| user_id | uuid FK → users ON DELETE CASCADE | |
| role | text NOT NULL | CHECK IN (owner, admin, agent, viewer) |
| status | text NOT NULL | `active`, `disabled` |
| xmin | row version | prevents two admins changing the same member at once |
Unique `(organization_id, user_id)`. Index `(user_id)` for "my organizations".
"At least one owner" is a **business rule in Application** (checked in the command, inside a transaction with
`SELECT ... FOR UPDATE` on the org's owner rows), not a trigger.

**`invitations`** (T)
| Column | Type | Notes |
|---|---|---|
| id | uuid PK | |
| organization_id | uuid FK | |
| normalized_email | text NOT NULL | |
| role | text NOT NULL | CHECK IN (admin, agent, viewer) — owners are not invited, ownership is transferred |
| token_hash | bytea NOT NULL | **SHA-256 of the token; the raw token exists only in the email** |
| invited_by_user_id | uuid FK → users ON DELETE SET NULL | |
| expires_at | timestamptz NOT NULL | |
| accepted_at, revoked_at | timestamptz NULL | |
Unique `(token_hash)`. Unique `(organization_id, normalized_email) WHERE accepted_at IS NULL AND revoked_at IS NULL`.

### 5.3 Subscription and usage
**`plans`** (platform)
| Column | Type | Notes |
|---|---|---|
| id | uuid PK | |
| code | text NOT NULL | **unique**, e.g. `trial`, `starter` |
| name | text NOT NULL | |
| monthly_price | numeric(12,2) NOT NULL | CHECK ≥ 0 |
| currency | char(3) NOT NULL | |
| max_channels, max_members, max_ai_conversations_per_month, max_knowledge_documents | int NOT NULL | CHECK ≥ 0; typed columns because the app compares them |
| is_public, is_active | boolean | |

**`subscriptions`** (T, one per organization)
| Column | Type | Notes |
|---|---|---|
| id | uuid PK | |
| organization_id | uuid FK | **unique** |
| plan_id | uuid FK → plans ON DELETE RESTRICT | |
| status | text | `trialing`, `active`, `past_due`, `canceled` |
| current_period_start, current_period_end | timestamptz NOT NULL | CHECK end > start |
| trial_ends_at | timestamptz NULL | |
| activated_by_user_id | uuid FK → users NULL | super admin for manual activation (D3) |
| xmin | row version | |
Payment history is not stored in MVP (manual activation, recorded in `audit_logs`).

**`billable_ai_conversations`** (T) — the D4 billing unit, counted once per customer per month.
| Column | Type | Notes |
|---|---|---|
| organization_id | uuid | |
| period | date | first day of month in org timezone |
| customer_id | uuid | composite FK (organization_id, customer_id) → customers |
| first_counted_at | timestamptz | |
PK `(organization_id, period, customer_id)`. Counting: `INSERT ... ON CONFLICT DO NOTHING`; limit check
`SELECT count(*) WHERE organization_id = @o AND period = @p` uses an index-only scan on the PK.

**`ai_runs`** (T) — one row per AI execution; the source of tokens/cost truth.
| Column | Type | Notes |
|---|---|---|
| id | uuid PK | |
| organization_id | uuid | |
| conversation_id | uuid NULL | composite FK; NULL for playground tests |
| trigger_message_id | uuid NULL | |
| ai_agent_id | uuid NULL | |
| provider, model | text NOT NULL | |
| input_tokens, output_tokens | int NOT NULL | CHECK ≥ 0 |
| embedding_tokens | int NOT NULL DEFAULT 0 | |
| cost_usd | numeric(14,6) NOT NULL | computed in app from a price table in config |
| latency_ms | int | |
| outcome | text | `replied`, `handoff`, `blocked`, `error`, `skipped_limit` |
| tool_calls | jsonb | tool names + validated args + result status; **no secrets, no tokens** |
| source_chunk_ids | uuid[] | knowledge chunks used (for "transparent AI") |
| error_code | text NULL | sanitized code, not raw provider error |
Index `(organization_id, created_at DESC)`. Prompt and full response text are **not stored** (privacy, size);
debugging uses structured logs with short retention.

### 5.4 Channels and webhooks
**`channel_connections`** (T)
| Column | Type | Notes |
|---|---|---|
| id | uuid PK | |
| organization_id | uuid | |
| provider | text NOT NULL | CHECK IN (`facebook_page`) — extended later (`whatsapp`, `instagram`) |
| external_id | text NOT NULL | Facebook Page id |
| display_name | text | |
| ai_agent_id | uuid NULL | composite FK → ai_agents; NULL = organization's default agent |
| access_token_ciphertext | bytea NOT NULL | AES-256-GCM: `nonce(12) ‖ ciphertext ‖ tag(16)` |
| token_key_version | smallint NOT NULL | which key encrypted it → rotation without downtime |
| token_expires_at | timestamptz NULL | |
| status | text NOT NULL | `active`, `token_invalid`, `disconnected` |
| connected_by_user_id | uuid FK → users NULL | |
| last_verified_at | timestamptz | |
**Unique `(provider, external_id) WHERE status <> 'disconnected'`** — one Page can be active in only one tenant,
otherwise webhook events could be routed to the wrong tenant. Index `(organization_id)`.

**`inbound_webhook_events`** (platform; idempotency + raw inbox)
| Column | Type | Notes |
|---|---|---|
| id | uuid PK | |
| provider | text NOT NULL | |
| event_key | text NOT NULL | Meta message `mid`, or hash of (page id, sender, timestamp, type) for events without mid |
| external_account_id | text NOT NULL | Page id from the payload |
| organization_id | uuid NULL | filled when routed; NULL if no active connection (event → `ignored`) |
| payload | jsonb NOT NULL | the single event (not the whole batch) |
| signature_valid | boolean NOT NULL | always true for stored rows (invalid ones are rejected, only logged) |
| status | text NOT NULL | `pending`, `processing`, `done`, `failed`, `ignored` |
| attempts | smallint NOT NULL DEFAULT 0 | |
| next_attempt_at | timestamptz | |
| last_error | text NULL | sanitized |
| received_at, processed_at | timestamptz | |
**Unique `(provider, event_key)`** = idempotency: Meta retries become `ON CONFLICT DO NOTHING`.
Partial index `(next_attempt_at) WHERE status IN ('pending','failed')` for the worker. Payload contains personal
data → deleted after 30 days by the retention job (D12).

### 5.5 Customers and messaging
**`customers`** (T)
| Column | Type | Notes |
|---|---|---|
| id | uuid PK | |
| organization_id | uuid | |
| display_name | text | |
| phone | text NULL | E.164 CHECK |
| notes | text NULL | ≤ 2000; staff notes about the customer (not clinical) |
| tags | text[] NOT NULL DEFAULT '{}' | |
| first_seen_at, last_seen_at | timestamptz | |
| xmin | row version | |
Indexes: `(organization_id, last_seen_at DESC)`; GIN trigram on `display_name`; `(organization_id, phone)`.

**`customer_channel_identities`** (T)
| Column | Type | Notes |
|---|---|---|
| id | uuid PK | |
| organization_id | uuid | |
| customer_id | uuid | composite FK → customers ON DELETE CASCADE |
| channel_connection_id | uuid | composite FK → channel_connections ON DELETE CASCADE |
| external_user_id | text NOT NULL | Messenger PSID (page-scoped id) |
| profile_name | text NULL | |
**Unique `(channel_connection_id, external_user_id)`**. This is how "my appointments" is scoped to one Messenger user.

**`conversations`** (T)
| Column | Type | Notes |
|---|---|---|
| id | uuid PK | |
| organization_id | uuid | |
| channel_connection_id | uuid | composite FK |
| customer_id | uuid | composite FK |
| customer_identity_id | uuid | composite FK → customer_channel_identities |
| status | text | `open`, `closed` |
| handling_mode | text | `ai`, `human` |
| assigned_member_id | uuid NULL | composite FK → organization_members ON DELETE SET NULL (FK id column only) |
| handoff_reason | text NULL | CHECK IN (customer_request, medical_question, emergency, missing_info, complaint, payment, unsupported_media, low_confidence, ai_error, limit_reached, manual) |
| first_handoff_at | timestamptz NULL | analytics: AI-resolved vs handed-off |
| last_message_at, last_customer_message_at | timestamptz | the second drives the 24-hour window |
| unread_count | int NOT NULL DEFAULT 0 | |
| xmin | row version | takeover vs AI reply race |
Indexes: `(organization_id, status, last_message_at DESC)` (inbox list); `(organization_id, assigned_member_id, status)`;
**unique `(customer_identity_id) WHERE status = 'open'`** — at most one open conversation per Messenger user per Page.

**`messages`** (T)
| Column | Type | Notes |
|---|---|---|
| id | uuid PK | |
| organization_id | uuid | |
| conversation_id | uuid | composite FK ON DELETE CASCADE |
| direction | text | `inbound`, `outbound` |
| sender_type | text | `customer`, `ai`, `agent`, `system` |
| sender_member_id | uuid NULL | which staff member replied |
| external_id | text NULL | Meta `mid` |
| text | text NULL | ≤ 20 000 |
| attachments | jsonb NULL | type + Meta URL; files are not downloaded in MVP |
| delivery_status | text | `queued`, `sent`, `delivered`, `read`, `failed` |
| idempotency_key | text NULL | for outbound sends |
| ai_run_id | uuid NULL | composite FK → ai_runs |
| sent_with_tag | text NULL | e.g. `HUMAN_AGENT` |
| error_code | text NULL | |
Indexes: `(conversation_id, created_at)` for thread view; **unique `(organization_id, external_id) WHERE external_id IS NOT NULL`**
(second idempotency guard); **unique `(organization_id, idempotency_key) WHERE idempotency_key IS NOT NULL`**
(prevents double send on job retry).

### 5.6 AI agents and knowledge
**`ai_agents`** (T)
| Column | Type | Notes |
|---|---|---|
| id | uuid PK | |
| organization_id | uuid | |
| name | text | persona name shown to customers |
| is_default | boolean NOT NULL | unique `(organization_id) WHERE is_default` |
| is_enabled | boolean NOT NULL | |
| tone | text | CHECK IN (formal, friendly) |
| language_mode | text | `auto` (mirror customer), `bn`, `en` |
| custom_instructions | text NULL | **CHECK ≤ 2000 chars**; placed below platform rules |
| greeting_message | text NULL | ≤ 500 |
| handoff_keywords | text[] NOT NULL DEFAULT '{}' | |
| business_hours | jsonb NULL | `{ "sat": [["10:00","20:00"]], ... }`; mapped to a typed complex type with EF `ToJson()` |
| outside_hours_behavior | text | `reply_normally`, `reply_and_inform_closed`, `handoff_only` |
| model_tier | text | `standard`, `advanced` (maps to provider/model in config, not stored model names) |
| xmin | row version | |
Why a table not columns on `organizations`: multiple Pages can later use different agents (`channel_connections.ai_agent_id`).
MVP UI shows only the default agent.

**`knowledge_documents`** (T)
| Column | Type | Notes |
|---|---|---|
| id | uuid PK | |
| organization_id | uuid | |
| kind | text | `faq`, `document` |
| title | text NOT NULL | ≤ 300 |
| question | text NULL | FAQ only; CHECK (kind <> 'faq' OR question IS NOT NULL) |
| content | text NOT NULL | ≤ 50 000 chars |
| content_hash | bytea NOT NULL | SHA-256 → skip re-embedding unchanged text |
| status | text | `active`, `archived` |
| embedding_status | text | `pending`, `ready`, `failed` |
| updated_by_member_id | uuid NULL | |
| xmin | row version | |
Index `(organization_id, status)`.

**`knowledge_chunks`** (T)
| Column | Type | Notes |
|---|---|---|
| id | uuid PK | |
| organization_id | uuid | **duplicated from the document on purpose** — vector search filters by it without a join |
| document_id | uuid | composite FK → knowledge_documents **ON DELETE CASCADE** (deleting a document removes its chunks) |
| chunk_index | int | unique `(document_id, chunk_index)` |
| content | text NOT NULL | |
| token_count | int | |
| embedding | **vector(D)** | D fixed by the embedding model chosen in D9 (e.g., 1536). `halfvec` if D > 2000 (HNSW limit for `vector` is 2000 dims) |
| embedding_model | text NOT NULL | changing model = re-embed + migration to new D |
Indexes:
- **HNSW** on `embedding vector_cosine_ops` (m = 16, ef_construction = 64).
- B-tree `(organization_id)`.
- GIN trigram on `content` (Banglish keyword side of hybrid search).

**Vector search and tenants (important):** HNSW finds the nearest vectors across all tenants first, then the
`organization_id` filter removes other tenants' rows — a small tenant could get too few results. pgvector 0.8+
**iterative index scans** fix this: the search session sets `SET LOCAL hnsw.iterative_scan = relaxed_order`.
For small tenants the planner may prefer the `organization_id` B-tree + exact distance, which is also fine.
Tested in Phase 4 with realistic multi-tenant data. Partitioning by tenant is not needed at MVP scale.

### 5.7 Healthcare pack (migration 2)

> **As implemented (migration `HealthcarePack`, 2026-11-25):** `schedule_exceptions` is named
> **`schedule_overrides`** (column `override_date`; "Exception" clashed with .NET naming). `appointments` has no
> `customer_id` / `customer_identity_id` / `conversation_id` yet — added with the Facebook/inbox phase, when those
> tables exist. `appointment_sessions.schedule_id` uses a single-column FK (ON DELETE SET NULL would also null
> `organization_id` in a composite FK); all other healthcare references are composite tenant FKs.
> `appointments` additionally has `created_by_member_id` (composite FK to organization_members) and `xmin`.
**`clinic_locations`** (T): id, organization_id, name, address (≤ 500), map_url, phone, is_active, xmin.
Unique `(organization_id, name)`.

**`doctors`** (T): id, organization_id, name, title, qualifications (≤ 500), specialty, is_active, xmin.
Index `(organization_id, is_active)`.

**`clinic_services`** (T): id, organization_id, name, name_aliases text[], fee_from numeric(12,2), fee_to numeric(12,2),
typical_visits smallint, is_active. CHECK `fee_to >= fee_from`. GIN trigram on name.

**`doctor_schedules`** (T) — the weekly template
| Column | Type | Notes |
|---|---|---|
| id | uuid PK | |
| organization_id | uuid | |
| doctor_id, location_id | uuid | composite FKs |
| weekday | smallint | CHECK 0–6 (0 = Sunday) |
| start_time, end_time | time | CHECK end_time > start_time |
| serial_capacity | int | CHECK 1–500 |
| fee_new, fee_follow_up, fee_report | numeric(12,2) NULL | CHECK ≥ 0 |
| valid_from | date NOT NULL | |
| valid_to | date NULL | CHECK valid_to ≥ valid_from |
Index `(organization_id, doctor_id, weekday)`. Overlap of a doctor's sessions is validated in Application
(an exclusion constraint with `btree_gist` is possible but adds an extension for a rare error).

**`schedule_exceptions`** (T): id, organization_id, doctor_id, location_id NULL, exception_date date, kind
(`closed`, `changed`), start_time, end_time, serial_capacity, note. Index `(organization_id, doctor_id, exception_date)`.

**`appointment_sessions`** (T) — one concrete session on one date (generated from schedules for the next 30 days
by a job; created lazily if needed)
| Column | Type | Notes |
|---|---|---|
| id | uuid PK | |
| organization_id | uuid | |
| doctor_id, location_id | uuid | composite FKs |
| schedule_id | uuid NULL | composite FK ON DELETE SET NULL (history survives template edits) |
| session_date | date | |
| start_time, end_time | time | copied from template/exception at generation |
| capacity | int | CHECK capacity ≥ 0 |
| booked_count | int NOT NULL DEFAULT 0 | **CHECK booked_count BETWEEN 0 AND capacity** |
| last_serial_no | int NOT NULL DEFAULT 0 | serial numbers only grow (D22) |
| fee_new, fee_follow_up, fee_report | numeric(12,2) NULL | snapshot: a fee change later does not change a booked fee |
| status | text | `open`, `closed`, `cancelled` |
**Unique `(doctor_id, location_id, session_date, start_time)`**. Index `(organization_id, session_date, doctor_id)`.

**`appointments`** (T)
| Column | Type | Notes |
|---|---|---|
| id | uuid PK | |
| organization_id | uuid | |
| session_id | uuid | composite FK ON DELETE RESTRICT |
| customer_id | uuid NULL | composite FK; NULL for walk-ins without Messenger |
| customer_identity_id | uuid NULL | composite FK; **scopes cancel/reschedule to the same Messenger user** |
| conversation_id | uuid NULL | composite FK ON DELETE SET NULL |
| patient_name | text NOT NULL | ≤ 200 |
| patient_phone | text NOT NULL | E.164 CHECK |
| patient_age | smallint NULL | CHECK 0–130 |
| visit_type | text | `new`, `follow_up`, `report` |
| service_id | uuid NULL | composite FK |
| serial_no | int NOT NULL | |
| booking_code | text NOT NULL | 6–8 chars, random (Crockford base32), unique per org |
| fee | numeric(12,2) NULL | snapshot from session |
| status | text | `booked`, `arrived`, `seen`, `no_show`, `cancelled` |
| source | text | `ai`, `agent`, `walk_in` |
| created_by_member_id | uuid NULL | |
| cancelled_at | timestamptz NULL | |
| cancel_reason | text NULL | ≤ 300 |
| xmin | row version | |
**Unique `(session_id, serial_no)`**; **unique `(organization_id, booking_code)`**;
index `(organization_id, session_id, status)`; index `(customer_identity_id) WHERE status = 'booked'` ("my appointments").
**No clinical fields** (no symptoms, diagnosis, prescription) — data minimization (SECURITY.md §10).

**Booking transaction** (raw SQL inside one EF transaction, in the Application handler — the DB only guarantees
the invariants):
```sql
UPDATE appointment_sessions
SET booked_count = booked_count + 1, last_serial_no = last_serial_no + 1
WHERE id = @session_id AND organization_id = @organization_id
  AND status = 'open' AND booked_count < capacity
RETURNING last_serial_no;           -- no row returned = session full/closed
-- then INSERT INTO appointments (..., serial_no = returned value)
```
Cancellation: `booked_count = booked_count - 1` (seat freed), `last_serial_no` unchanged (numbers not reused).
The row lock taken by UPDATE serializes concurrent bookings on the same session only.

### 5.8 Platform operations
**`jobs`** (background work queue, D11)
| Column | Type | Notes |
|---|---|---|
| id | uuid PK | |
| organization_id | uuid NULL | tenant context for the worker; NULL for platform jobs |
| type | text NOT NULL | e.g. `process_webhook_event`, `ai_reply`, `embed_document`, `generate_sessions`, `retention_cleanup` |
| payload | jsonb NOT NULL | ids only, **no personal data or secrets** |
| status | text | `pending`, `running`, `succeeded`, `failed`, `dead` |
| run_after | timestamptz NOT NULL | used for debounce and backoff |
| attempts, max_attempts | smallint | |
| dedupe_key | text NULL | e.g. `ai_reply:{conversation_id}` |
| locked_by | text NULL | worker instance id |
| locked_until | timestamptz NULL | lease; expired leases are reclaimed |
| last_error | text NULL | sanitized |
Partial index `(run_after) WHERE status = 'pending'`; **unique `(dedupe_key) WHERE status IN ('pending','running')`**
(a burst of 5 customer messages schedules one AI reply). Claim:
`SELECT ... WHERE status='pending' AND run_after <= now() ORDER BY run_after FOR UPDATE SKIP LOCKED LIMIT n`.
Succeeded jobs deleted after 7 days.

**`audit_logs`** (append-only)
| Column | Type | Notes |
|---|---|---|
| id | uuid PK | |
| organization_id | uuid NULL | NULL for platform events; **no FK**, so logs survive tenant deletion for the legal retention period |
| actor_type | text | `user`, `platform_admin`, `system`, `ai`, `webhook` |
| actor_user_id | uuid NULL | no FK (same reason) |
| action | text NOT NULL | e.g. `member.role_changed`, `channel.connected`, `conversation.takeover`, `admin.tenant_viewed` |
| entity_type, entity_id | text, uuid NULL | |
| ip_address | inet NULL | |
| user_agent | text NULL | ≤ 500 |
| data | jsonb NULL | before/after of changed fields; **never secrets, tokens, passwords** |
| correlation_id | text NULL | links to structured logs |
Indexes: `(organization_id, created_at DESC)`; **BRIN `(created_at)`** (append-only, time-ordered → tiny index).
`app_user` has INSERT + SELECT only. Retention: 2 years (deleted by a job using a separate privileged role).

---

## 6. Relationships and delete behaviour

| Parent → child | ON DELETE | Why |
|---|---|---|
| organizations → all tenant tables | CASCADE | Tenant deletion (after the 30-day request window) must remove everything |
| users → organization_members | CASCADE | Account deletion removes memberships |
| users → invitations.invited_by, subscriptions.activated_by, channel_connections.connected_by | SET NULL | Keep the record, lose the actor |
| conversations → messages | CASCADE | Retention deletes whole conversations |
| knowledge_documents → knowledge_chunks | CASCADE | No orphan embeddings |
| customers → customer_channel_identities | CASCADE | |
| channel_connections → conversations | RESTRICT | Disconnect is a status change, not a delete; history is kept until retention |
| appointment_sessions → appointments | RESTRICT | Bookings must never vanish silently |
| doctor_schedules → appointment_sessions | SET NULL | Editing a template keeps past sessions |
| organization_members → conversations.assigned_member_id | SET NULL | Removing a staff member unassigns |
| plans → subscriptions | RESTRICT | A plan in use cannot be deleted |

---

## 7. Indexing strategy (summary)
1. **Tenant first**: composite indexes start with `organization_id` because every tenant query filters by it.
2. **Match real screens**: inbox list, thread view, today's queue, appointment list, usage count — each has
   one index designed for its `WHERE ... ORDER BY`.
3. **Partial indexes** for hot subsets (`pending` jobs, `open` conversations, `booked` appointments) stay small.
4. **Uniqueness is enforced in the database** (idempotency, one active Page owner, serial numbers, booking codes)
   — application checks alone lose races.
5. **FK columns indexed** (EF creates them by convention; PostgreSQL does not) so cascades and joins stay fast.
6. **GIN trigram** only on fields searched by fuzzy text (customer name, service names, chunk content).
7. **HNSW** for embeddings; **BRIN** for append-only time series (`audit_logs`).
8. No speculative indexes: add more only from `EXPLAIN ANALYZE` on slow queries (`pg_stat_statements` enabled in production).

---

## 8. ERD (Mermaid)

```mermaid
erDiagram
  users ||--o{ organization_members : "member of"
  organizations ||--o{ organization_members : has
  organizations ||--o{ invitations : sends
  plans ||--o{ subscriptions : priced_by
  organizations ||--|| subscriptions : has
  organizations ||--o{ billable_ai_conversations : counts
  customers ||--o{ billable_ai_conversations : counted_as
  organizations ||--o{ ai_agents : configures
  ai_agents |o--o{ channel_connections : answers_on
  organizations ||--o{ channel_connections : connects
  channel_connections ||--o{ customer_channel_identities : scopes
  organizations ||--o{ customers : has
  customers ||--o{ customer_channel_identities : has
  customer_channel_identities ||--o{ conversations : in
  customers ||--o{ conversations : has
  channel_connections ||--o{ conversations : on
  organization_members |o--o{ conversations : assigned
  conversations ||--o{ messages : contains
  conversations ||--o{ ai_runs : records
  ai_runs |o--o{ messages : produced
  organizations ||--o{ knowledge_documents : owns
  knowledge_documents ||--o{ knowledge_chunks : "split into"
  organizations ||--o{ clinic_locations : has
  organizations ||--o{ doctors : employs
  organizations ||--o{ clinic_services : offers
  doctors ||--o{ doctor_schedules : works
  clinic_locations ||--o{ doctor_schedules : hosts
  doctors ||--o{ schedule_exceptions : has
  doctor_schedules |o--o{ appointment_sessions : generates
  doctors ||--o{ appointment_sessions : runs
  appointment_sessions ||--o{ appointments : holds
  customer_channel_identities |o--o{ appointments : booked_by
  clinic_services |o--o{ appointments : for
  conversations |o--o{ appointments : "booked in"
  organizations |o--o{ jobs : queues
  organizations |o--o{ audit_logs : "logged (no FK)"
  inbound_webhook_events }o--o| organizations : "routed to"

  organizations {
    uuid id PK
    text slug UK
    text industry
    text timezone
    text status
  }
  organization_members {
    uuid id PK
    uuid organization_id FK
    uuid user_id FK
    text role
  }
  channel_connections {
    uuid id PK
    uuid organization_id FK
    text provider
    text external_id
    bytea access_token_ciphertext
    smallint token_key_version
  }
  conversations {
    uuid id PK
    uuid organization_id FK
    text handling_mode
    timestamptz last_customer_message_at
  }
  messages {
    uuid id PK
    uuid organization_id FK
    uuid conversation_id FK
    text external_id
    text idempotency_key
  }
  knowledge_chunks {
    uuid id PK
    uuid organization_id FK
    uuid document_id FK
    vector embedding
  }
  appointment_sessions {
    uuid id PK
    uuid organization_id FK
    date session_date
    int capacity
    int booked_count
  }
  appointments {
    uuid id PK
    uuid organization_id FK
    uuid session_id FK
    int serial_no
    text booking_code
  }
  inbound_webhook_events {
    uuid id PK
    text provider
    text event_key
    text status
  }
```

---

## 9. Designed but NOT in the initial migrations

### 9.1 Orders (E-commerce pack, 2nd pack)
`products`, `product_variants`, `delivery_zones`, `orders`, `order_items` — as in DATABASE v0.1 §Commerce pack,
with composite tenant FKs, server-computed totals, price snapshots on items, `orders.status` (`draft`,
`confirmed`, `rejected`, `canceled`) and owner confirmation. Created by its own migration when Phase 7 starts.

### 9.2 Workflow automation (D23 — needs a product decision first)
If approved later, the minimal shape would be `automation_rules` (T: trigger type, conditions jsonb validated
against a schema, actions jsonb, is_enabled) and `automation_runs` (T: rule, trigger entity, status, error),
executed through the existing `jobs` table. Actions would reuse the same permission and tool rules as the AI
(no sensitive action without approval). Not designed further until there is a concrete use case
(e.g., "send a follow-up message 30 days after a dental visit" — which Messenger's 24-hour rule would block anyway).

---

## 10. EF Core configuration design

### 10.1 Base types (Domain — plain classes, no EF attributes, no business logic in setters)
```csharp
public interface ITenantOwned
{
    Guid OrganizationId { get; }
}

public abstract class Entity
{
    public Guid Id { get; protected init; } = Guid.CreateVersion7();
    public DateTimeOffset CreatedAt { get; protected init; }
}
```
Domain entities keep invariants that belong to the entity itself (e.g., `Appointment.Cancel(reason, clock)` sets
status and timestamp). Cross-entity rules (capacity, "last owner") live in Application handlers. EF mapping
lives only in Infrastructure.

### 10.2 DbContext
```csharp
public sealed class AppDbContext(
    DbContextOptions<AppDbContext> options,
    ITenantContext tenant)
    : IdentityUserContext<User, Guid>(options), IDataProtectionKeyContext
{
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();
    // DbSets for aggregates...

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        b.HasPostgresExtension("vector");
        b.HasPostgresExtension("pg_trgm");
        b.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        // Named tenant filter on every ITenantOwned entity (EF Core 10 named query filters).
        foreach (var et in b.Model.GetEntityTypes()
                     .Where(t => typeof(ITenantOwned).IsAssignableFrom(t.ClrType)))
        {
            var method = typeof(AppDbContext)
                .GetMethod(nameof(ApplyTenantFilter), BindingFlags.NonPublic | BindingFlags.Instance)!
                .MakeGenericMethod(et.ClrType);
            method.Invoke(this, [b]);
        }
    }

    private void ApplyTenantFilter<T>(ModelBuilder b) where T : class, ITenantOwned =>
        b.Entity<T>().HasQueryFilter(QueryFilters.Tenant,
            e => e.OrganizationId == tenant.OrganizationId);
}
```
Registration (Infrastructure):
```csharp
services.AddDbContext<AppDbContext>((sp, o) => o
    .UseNpgsql(connectionString, npgsql =>
    {
        npgsql.UseVector();
        npgsql.MigrationsHistoryTable("__ef_migrations_history");
    })
    .UseSnakeCaseNamingConvention()
    .AddInterceptors(sp.GetRequiredService<TenantWriteGuardInterceptor>(),
                     sp.GetRequiredService<TimestampInterceptor>()));
```
`TenantWriteGuardInterceptor` (SaveChanges): for `Added` `ITenantOwned` entities, sets `OrganizationId` if empty;
for `Added`/`Modified`/`Deleted`, throws if `OrganizationId != tenant.OrganizationId`. Platform-admin and
worker contexts set the tenant explicitly before writing.

### 10.3 Shared configuration helper
```csharp
internal static class TenantMapping
{
    // Alternate key (organization_id, id) so children can use composite tenant FKs.
    public static void HasTenantKey<T>(this EntityTypeBuilder<T> e) where T : Entity, ITenantOwned
    {
        e.HasKey(x => x.Id);
        e.HasAlternateKey(x => new { x.OrganizationId, x.Id });
        e.HasOne<Organization>().WithMany()
            .HasForeignKey(x => x.OrganizationId)
            .OnDelete(DeleteBehavior.Cascade);
    }

    public static void HasRowVersion<T>(this EntityTypeBuilder<T> e) where T : class =>
        e.Property<uint>("xmin").IsRowVersion();   // Npgsql maps uint row version to xmin

    public static PropertyBuilder<TEnum> StoredAsText<TEnum>(this PropertyBuilder<TEnum> p)
        where TEnum : struct, Enum => p.HasConversion<string>();
}
```
(Enums are converted to lowercase snake text by a value converter; CHECK constraints list the same values.)

### 10.4 Representative configurations (the security- and concurrency-critical ones)
```csharp
internal sealed class OrganizationMemberConfig : IEntityTypeConfiguration<OrganizationMember>
{
    public void Configure(EntityTypeBuilder<OrganizationMember> e)
    {
        e.ToTable("organization_members", t =>
            t.HasCheckConstraint("ck_members_role", "role IN ('owner','admin','agent','viewer')"));
        e.HasTenantKey();
        e.HasRowVersion();
        e.Property(x => x.Role).StoredAsText().IsRequired();
        e.HasIndex(x => new { x.OrganizationId, x.UserId }).IsUnique();
        e.HasIndex(x => x.UserId);
        e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ChannelConnectionConfig : IEntityTypeConfiguration<ChannelConnection>
{
    public void Configure(EntityTypeBuilder<ChannelConnection> e)
    {
        e.ToTable("channel_connections", t =>
        {
            t.HasCheckConstraint("ck_channel_provider", "provider IN ('facebook_page')");
            t.HasCheckConstraint("ck_channel_status", "status IN ('active','token_invalid','disconnected')");
        });
        e.HasTenantKey();
        e.Property(x => x.ExternalId).IsRequired();
        e.Property(x => x.AccessTokenCiphertext).IsRequired();      // bytea
        e.HasIndex(x => new { x.Provider, x.ExternalId })
            .IsUnique()
            .HasFilter("status <> 'disconnected'")
            .HasDatabaseName("ux_channel_active_external");
        e.HasOne<AiAgent>().WithMany()
            .HasForeignKey(x => new { x.OrganizationId, x.AiAgentId })
            .HasPrincipalKey(a => new { a.OrganizationId, a.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class InboundWebhookEventConfig : IEntityTypeConfiguration<InboundWebhookEvent>
{
    public void Configure(EntityTypeBuilder<InboundWebhookEvent> e)
    {
        e.ToTable("inbound_webhook_events");
        e.HasKey(x => x.Id);
        e.Property(x => x.Payload).HasColumnType("jsonb");
        e.HasIndex(x => new { x.Provider, x.EventKey }).IsUnique();       // idempotency
        e.HasIndex(x => x.NextAttemptAt).HasFilter("status IN ('pending','failed')");
    }
}

internal sealed class MessageConfig : IEntityTypeConfiguration<Message>
{
    public void Configure(EntityTypeBuilder<Message> e)
    {
        e.ToTable("messages", t =>
        {
            t.HasCheckConstraint("ck_messages_direction", "direction IN ('inbound','outbound')");
            t.HasCheckConstraint("ck_messages_text_len", "char_length(text) <= 20000");
        });
        e.HasTenantKey();
        e.Property(x => x.Attachments).HasColumnType("jsonb");
        e.HasOne<Conversation>().WithMany()
            .HasForeignKey(x => new { x.OrganizationId, x.ConversationId })
            .HasPrincipalKey(c => new { c.OrganizationId, c.Id })
            .OnDelete(DeleteBehavior.Cascade);
        e.HasIndex(x => new { x.ConversationId, x.CreatedAt });
        e.HasIndex(x => new { x.OrganizationId, x.ExternalId }).IsUnique()
            .HasFilter("external_id IS NOT NULL");
        e.HasIndex(x => new { x.OrganizationId, x.IdempotencyKey }).IsUnique()
            .HasFilter("idempotency_key IS NOT NULL");
    }
}

internal sealed class KnowledgeChunkConfig : IEntityTypeConfiguration<KnowledgeChunk>
{
    public void Configure(EntityTypeBuilder<KnowledgeChunk> e)
    {
        e.ToTable("knowledge_chunks");
        e.HasTenantKey();
        e.Property(x => x.Embedding).HasColumnType($"vector({EmbeddingOptions.Dimensions})");
        e.HasOne<KnowledgeDocument>().WithMany()
            .HasForeignKey(x => new { x.OrganizationId, x.DocumentId })
            .HasPrincipalKey(d => new { d.OrganizationId, d.Id })
            .OnDelete(DeleteBehavior.Cascade);
        e.HasIndex(x => new { x.DocumentId, x.ChunkIndex }).IsUnique();
        e.HasIndex(x => x.Embedding)
            .HasMethod("hnsw")
            .HasOperators("vector_cosine_ops")
            .HasStorageParameter("m", 16)
            .HasStorageParameter("ef_construction", 64);
        e.HasIndex(x => x.Content).HasMethod("gin").HasOperators("gin_trgm_ops");
    }
}

internal sealed class AppointmentSessionConfig : IEntityTypeConfiguration<AppointmentSession>
{
    public void Configure(EntityTypeBuilder<AppointmentSession> e)
    {
        e.ToTable("appointment_sessions", t =>
        {
            t.HasCheckConstraint("ck_sessions_capacity", "capacity >= 0");
            t.HasCheckConstraint("ck_sessions_booked", "booked_count >= 0 AND booked_count <= capacity");
            t.HasCheckConstraint("ck_sessions_time", "end_time > start_time");
        });
        e.HasTenantKey();
        e.HasRowVersion();
        e.Property(x => x.FeeNew).HasPrecision(12, 2);
        e.HasIndex(x => new { x.DoctorId, x.LocationId, x.SessionDate, x.StartTime }).IsUnique();
        e.HasIndex(x => new { x.OrganizationId, x.SessionDate, x.DoctorId });
    }
}

internal sealed class AppointmentConfig : IEntityTypeConfiguration<Appointment>
{
    public void Configure(EntityTypeBuilder<Appointment> e)
    {
        e.ToTable("appointments", t =>
        {
            t.HasCheckConstraint("ck_appt_phone", @"patient_phone ~ '^\+[0-9]{8,15}$'");
            t.HasCheckConstraint("ck_appt_status",
                "status IN ('booked','arrived','seen','no_show','cancelled')");
        });
        e.HasTenantKey();
        e.HasRowVersion();
        e.HasOne<AppointmentSession>().WithMany()
            .HasForeignKey(x => new { x.OrganizationId, x.SessionId })
            .HasPrincipalKey(s => new { s.OrganizationId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => new { x.SessionId, x.SerialNo }).IsUnique();
        e.HasIndex(x => new { x.OrganizationId, x.BookingCode }).IsUnique();
        e.HasIndex(x => new { x.OrganizationId, x.SessionId, x.Status });
        e.HasIndex(x => x.CustomerIdentityId).HasFilter("status = 'booked'");
    }
}
```
All other entities follow the same pattern: `HasTenantKey()`, composite tenant FKs to tenant parents,
CHECK constraints for text enums and lengths, the indexes listed in §5.

---

## 11. Initial migration plan (to be generated only after approval)

| # | Migration | Contents |
|---|---|---|
| 1 | `InitialCore` | extensions `vector`, `pg_trgm`; Identity (`IdentityUserContext`) tables; `data_protection_keys`; organizations, members, invitations; plans, subscriptions, billable_ai_conversations; ai_agents; channel_connections; inbound_webhook_events; customers, identities, conversations, messages, ai_runs; knowledge_documents, knowledge_chunks; jobs; audit_logs |
| 2 | `HealthcarePack` | clinic_locations, doctors, clinic_services, doctor_schedules, schedule_exceptions, appointment_sessions, appointments |
| 3 | `DbRolesAndGrants` (raw SQL, idempotent) | `app_user` DML grants; revoke UPDATE/DELETE on audit_logs; `retention_user` for cleanup |
| later | `CommercePack`, RLS (D16), D23/D24 if approved | |

Process:
1. Before generating: the embedding dimension (D9) must be chosen — changing `vector(D)` later means re-embedding.
   If D9 is still open in Phase 1, migration 1 omits `knowledge_chunks` and a later migration adds it.
2. Generate with `dotnet ef migrations add`, then **review the SQL** (`dotnet ef migrations script --idempotent`).
3. Apply locally (Docker) and in integration tests (Testcontainers, same image `pgvector/pgvector:0.8.7-pg18-trixie`).
4. Plans are seeded by an idempotent seed command, **not** `HasData` (prices change; HasData would create a migration for each price change).
5. Production: backup → apply migration bundle as a one-off container with the migration role → start new app version.
   Expand → migrate → contract for any breaking change.

Phase 1 proof tests (before building features on top): composite tenant FKs with EF Core 10; Pgvector EF 0.3.0
with EF Core 10 (vector column, HNSW index, cosine query, iterative scan); named query filters; xmin row version;
concurrent booking never overbooks.

---

## 12. Security-sensitive decisions (summary)

| Decision | Why |
|---|---|
| Composite tenant FKs | The database refuses cross-tenant references even if application code is wrong |
| One active Page per tenant (partial unique) | Prevents webhook events (customer messages) being routed into another business |
| Page tokens encrypted in app (AES-GCM, versioned key), never in jobs/logs/audit | A database dump or backup leak does not expose tokens; keys rotate without downtime |
| Invitation tokens stored as SHA-256 hashes | A DB leak cannot be used to join organizations |
| Identity authenticator/recovery tokens encrypted | Identity stores them in plain text by default |
| Data Protection keys persisted and encrypted at rest | Cookies survive restarts; key ring itself is protected |
| `app_user` without DDL; audit_logs append-only | Limits SQL injection damage; audit trail cannot be rewritten by the app |
| No clinical data columns | Data minimization for healthcare; nothing sensitive to leak |
| Prompts/responses not stored; webhook payloads 30 days | Less personal data at rest |
| Appointments scoped to `customer_identity_id` | A customer can only cancel their own booking via Messenger, even if they guess a booking code |
| UUIDv7 ids + 404 for foreign ids | No enumeration of other tenants' records |
| Audit logs without FK to org/user | Evidence survives deletion of the actor or tenant |

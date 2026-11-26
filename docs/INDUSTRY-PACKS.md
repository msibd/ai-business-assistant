# Industry Packs — what the platform will serve

Version 1 · 2026-11-26 · Owner decision: all of these are built on **one** platform (MSI AI Business Automation
Platform), never as separate products. Order of building is decided by customer interviews (see `ROADMAP.md`).

## Structure

```
MSI AI Business Automation Platform
  (login & roles, multi-tenant, inbox, AI chatbot engine, knowledge base/RAG, WhatsApp + Messenger,
   automation/reminders, customers, owner dashboard & owner AI assistant, usage & billing)
├── Healthcare pack      → Dental AI Assistant (+ doctor chambers)        — in progress (Phase 3–5)
├── Booking pack         → Salon AI Assistant                              — reuses the healthcare booking engine
├── Commerce pack        → Facebook Retailer AI Assistant (F-commerce)
│                         → Wholesale AI Assistant
└── Service-order pack   → Laundry AI Assistant
```

Every pack gets all three packages: **P1** AI customer chatbot, **P2** automation (reminders/follow-ups),
**P3** owner assistant + dashboard. A pack adds only its data, AI tools, screens and templates.

## Per pack

### Dental AI Assistant (Healthcare pack) — current
- Chatbot: fees, doctor times, book/cancel/reschedule serials, medical questions → human.
- Automation: appointment reminders, no-show follow-up, multi-visit treatment recall.
- Owner: daily bookings, no-shows, AI-handled share.

### Salon AI Assistant (Booking pack) — smallest effort (~1–2 weeks after core)
- Reuses session/slot/capacity engine. Adds: service price & duration, staff per service, bridal package
  inquiries, bKash advance.
- Channels: Facebook, Instagram, WhatsApp.

### Laundry AI Assistant (Service-order pack) — ~2–3 weeks
- Price list per item, pickup/delivery slot booking, order status ("when are my clothes ready?"),
  "ready" notification, pickup reminders.
- Channels: WhatsApp, Facebook.

### Commerce pack — Facebook Retailer + Wholesaler (one pack, ~4–6 weeks)
Shared by both:
- Product catalogue (price, variants, photos, stock).
- Orders: draft → confirmed → packed → shipped → delivered / returned; owner approval option.
- Customer management (CRM): order history, notes, tags, repeat-customer recognition.
- AI chatbot: price & stock questions, order capture, delivery charge; facts only from the catalogue.
- Owner AI assistant & dashboard: "today's sales?", "what is running out?".

| Facebook Retailer (F-commerce) | Wholesaler |
|---|---|
| Orders from Messenger, comments, Instagram | Orders mainly via WhatsApp from shop owners (retailers) |
| COD order confirmation, fewer fake orders / returns | Price per customer tier, quantity-based price |
| Courier booking (Steadfast, Pathao) | Due ledger (বাকির খাতা) + payment reminders |
| Flag customers who repeatedly refuse delivery | Sales rep / delivery route |
| bKash advance payment | Repeat a previous order ("আগের মতো দেন") |

## Boundaries (deliberately not built)
- No full ERP/accounting (VAT, payroll, general ledger) — stop at orders, stock, customers, dues.
- No custom code per client — configuration only; a feature two clients ask for joins the platform.

## Notes and risks
- F-commerce is crowded (Pathao Commerce, local chatbot startups — `NICHE-OPPORTUNITIES.md`). Differentiate with
  native Bangla AI + real order/courier actions. Wholesale competition is likely lower but **not yet researched**.
- Wholesale needs WhatsApp first (Phase 7). Commerce pack comes after AI engine (5), knowledge base (6), WhatsApp (7).
- Laundry and wholesale are not yet validated by interviews or desk research; validate before building.

# AI Chatbot & Automation Opportunities — 10 Bangladesh SMB Niches

Version 1 · 2026-11-26 · Prepared for MSI.AI.BusinessAssistant product strategy

## How to read this document

Every claim is tagged:

- **[F] Verified fact**: stated by a cited public source (news, government survey, peer-reviewed paper). The URL is given.
- **[A] Assumption**: my estimate, not yet checked with customers. Each one must be validated in interviews before it drives a decision.
- **[R] Recommendation**: my advice, based on [F] and [A].

**Confidence** levels: High = official data or several independent sources; Medium = one credible source or a dated one;
Low = vendor claim, anecdote, or inference.

### Limits of this research (read first)
- Desk research only (web, 2026-11-26). **No customer interviews yet.** Most workflow details below are [A] until
  interviewed. Pain points marked [F] are the ones a public source reports.
- Bangladesh SMB data is thin and often dated. Several figures conflict (shown with ranges).
- "Frequency" and "time saved" are always [A].

### Niches chosen (owner asked me to pick; 4 from the existing roadmap + 6 new)
1. Doctor chambers & dental clinics (current product) · 2. F-commerce sellers · 3. Diagnostic centres ·
4. Coaching centres · 5. Hotels & resorts · 6. Beauty salons & parlours · 7. Restaurants & cloud kitchens ·
8. Retail pharmacies · 9. Real-estate developers & agents · 10. Travel & Hajj/Umrah agencies

Chosen because each one (a) talks to customers mostly through Facebook / phone today, (b) exists in large numbers
in Bangladesh, and (c) fits a multi-tenant SaaS that the current stack (Messenger inbox, booking engine, RAG) can
reach without a new product.

---

## Summary ranking

Scores 1–5 (5 = best). Weighted total: pain ×1.5, AI suitability ×1.5, willingness to pay ×1.5, others ×1.
All scores are [A] judgements built on the evidence below.

| Rank | Niche | Pain | AI fit | Pays | Acquire | Build | Recurring | **Weighted** |
|---|---|---|---|---|---|---|---|---|
| 1 | Doctor chambers & dental | 4 | 5 | 3 | 4 | 5 | 5 | **32.0** |
| 2 | Diagnostic centres | 4 | 4 | 4 | 3 | 3 | 5 | **29.0** |
| 3 | F-commerce sellers | 5 | 5 | 3 | 4 | 3 | 4 | **30.5** (see note) |
| 4 | Hotels & resorts | 4 | 4 | 3 | 3 | 4 | 3 | **26.5** |
| 5 | Travel & Umrah agencies | 4 | 4 | 3 | 3 | 4 | 3 | **26.5** |
| 6 | Beauty salons | 3 | 4 | 2 | 4 | 5 | 4 | **26.5** |
| 7 | Coaching centres | 3 | 3 | 3 | 4 | 5 | 5 | **27.5** (see note) |
| 8 | Real estate | 3 | 4 | 4 | 2 | 4 | 3 | **25.5** |
| 9 | Retail pharmacies | 4 | 2 | 2 | 2 | 3 | 4 | **21.0** |
| 10 | Restaurants | 3 | 2 | 2 | 3 | 3 | 4 | **20.5** |

Notes on ordering (why it is not strictly by score):
- **F-commerce** scores high but is ranked 3rd because competition is now heavy: Pathao launched an all-in-one
  commerce suite with chat for social sellers, and several local chatbot startups target the same sellers [F, see §2].
  Winning there costs more marketing money than the score shows.
- **Coaching centres** score well on recurrence, but most of their pain is solved by ordinary software (fees, SMS,
  attendance), and several local vendors already sell that [F, §4]. AI adds little, so it is ranked lower.

**[R] Top 3 opportunities**
1. **Doctor chambers & dental clinics** — keep going; product exists, healthcare trust problem is documented.
2. **Diagnostic centres** — same buyer mindset, same "healthcare pack", higher ticket; adds report-ready
   notifications and test-price questions.
3. **F-commerce order assistant** — largest volume of buyers; enter with a narrow, clearly better feature
   (Bangla order capture + courier booking + COD confirmation) rather than a full commerce suite.

---

## Cross-niche facts used throughout
- [F?] Facebook Messenger had ~51.9 million users in Bangladesh (May 2022 estimate) — **Low**: the figure appeared in
  search results but its original source was not confirmed. Verify before quoting it to anyone.
- [F] MSME surveys show barriers to digital tools are lack of knowledge, perceived lack of relevance, cost and skills — Medium.
  DAI/Ipsos MSME brief: https://www.dai.com/uploads/final-msme-reports/bangladesh-country-brief-revised.pdf
  SME adoption study: https://www.universepg.com/public/img/storage/journal-pdf/1761673235_Adoption_of_digital_technologies_in_Bangladeshi_SMEs_barriers,_enablers,_and_strategic_responses.pdf
- [R] Consequence for every niche: the product must be usable without training, in Bangla, on a phone, and must show
  value in the first week (e.g. "AI answered 120 messages for you").

---

## 1. Doctor chambers & dental clinics

**Market [F]:** an aggregator lists 38K+ active doctor chambers in Bangladesh (vendor directory, Low–Medium).
https://epharma.com.bd/en/doctors

### Verified pain points
| # | Business problem | Target user | Current workflow | Workaround | Frequency [A] | Impact | Evidence | Conf. |
|---|---|---|---|---|---|---|---|---|
| 1.1 | Getting an appointment is hard; serial access is opaque | Patients, chamber assistants | Phone call / in-person serial at the chamber | Call repeatedly; brokers | Daily, every chamber | Lost patients, distrust | TBS "Getting doctors' appointments same as waiting on lottery tickets" https://www.tbsnews.net/node/666326 | Medium |
| 1.2 | Brokers sell fake priority in queues | Patients | Manual queue lists | None reliable | Daily at large hospitals | Patient harm, reputation | Observer editorial (2026): patients should verify queue position on phone/display https://observerbd.com/news/585352 ; Daily Star on brokers https://www.thedailystar.net/news/brokers-lure-dmch-patients-away-to-clinics | High (public hospitals) / Low (private chambers) |
| 1.3 | Specialists are scarce, demand is high | Patients, doctors | Long waits | Go abroad | Constant | Revenue leakage abroad | TBS: ~1,200 medicine & ~1,300 paediatric specialists for ~17 crore people https://www.tbsnews.net/node/399878 ; patients go abroad https://www.tbsnews.net/bangladesh/health/poor-services-home-driving-patients-overseas-treatment-399886 | Medium |

[A] Unverified but likely (validate in interviews): the assistant answers the same 5 questions all day (fee, time,
doctor present today?, location, serial available?); serials are kept in a notebook; no-shows are not followed up;
Facebook messages at night go unanswered.

### Solution mapping
| Pain | Approach | Why |
|---|---|---|
| Serial booking & queue visibility | **A + B** (booking engine, SMS/Messenger confirmation, live queue page) | Deterministic; must never be "creative". Already built (atomic serial allocation). |
| Repeated questions in Bangla/Banglish | **C** AI chatbot on approved clinic data | Free-text, mixed language — a menu bot fails here. |
| Medical questions | **E** human-assisted: AI refuses diagnosis, hands off | Safety; legal risk. |
| No-show / follow-up reminders | **B** rule-based | Time-triggered; no AI needed. |

### Chatbot design
- Data: doctors, chambers, schedules, fees, services, leave days, clinic FAQ/PDF.
- Integrations: Messenger (done), WhatsApp (later), SMS gateway, the booking engine.
- Actions: answer facts, show free serials, book/cancel/reschedule a serial, send booking code.
- Human approval: none for booking within rules; required for refunds, fee exceptions, anything medical.
- Escalate when: medical symptom words, angry tone, low confidence, patient asks for a person, 2 failed attempts.

### Automation flow — night-time serial booking
Trigger: Messenger message "কাল ডা. রহমানের সিরিয়াল দিন" → Input: name, phone, doctor, date →
Validation: doctor exists, session open, capacity left, phone format → AI: intent + entity extraction (Bangla/Banglish) →
Rules: one active serial per phone per session; booking closes N hours before → Action: allocate serial atomically →
Notification: booking code to patient, new booking on reception queue → Audit: who/what/when, AI vs agent source.

### Business value [A — assumptions stated]
Assume 40 messages/day, 60% repetitive, 1.5 min each → ~36 min/day saved; night messages (assume 25%) answered
instead of lost. If 3 extra bookings/week at ৳800 fee → ~৳9,600/month extra for the doctor. Validate both numbers.

### Product strategy
- MVP: **AI Messenger receptionist + serial booking** (built in Phases 3–4; AI engine is Phase 5).
- Core features: serial booking & queue, AI answers from clinic data, human handoff inbox.
- Advanced AI: PDF/FAQ knowledge (RAG); patient follow-up assistant (recall for dental check-ups).
- Integrations: Messenger, WhatsApp Cloud API, SMS, bKash (deposit for serial, later).
- Complexity: Medium (mostly done). Pricing hypothesis: ৳799–1,499/month per chamber; ৳2,999 multi-doctor clinic.
- Validation plan: 10 chamber interviews (5 dental, 5 general); 3 free pilots for 30 days; success = ≥50% of messages
  answered without staff and ≥2 pilots willing to pay.

---

## 2. F-commerce sellers (Facebook / Instagram shops)

**Market [F]:** 300,000+ f-commerce pages (DHL BD, source not named, Medium)
https://www.dhl.com/discover/en-bd/e-commerce-advice/e-commerce-trends/guide-to-f-commerce-in-bangladesh ;
older e-CAB figure 2.5 lakh Facebook-based sites https://www.thedailystar.net/node/2206541 .
Market size estimates conflict: US$3–3.5 bn (Dhaka Tribune citing e-CAB/Statista)
https://www.dhakatribune.com/bangladesh/409462/the-price-puzzle-in-bangladesh%E2%80%99s-booming-online vs US$6.0 bn (ECDB)
https://ecdb.com/resources/sample-data/market/bd/all .

### Verified pain points
| # | Problem | User | Current workflow | Workaround | Freq. [A] | Impact | Evidence | Conf. |
|---|---|---|---|---|---|---|---|---|
| 2.1 | Buyers refuse COD delivery or become unreachable | Small sellers | Order in Messenger → courier → COD | Phone-confirm before dispatch | Daily | Seller pays shipping + return | Observer BD https://observerbd.com/news/588969 ; >90% prefer COD (e-CAB via US trade guide) https://www.trade.gov/country-commercial-guides/bangladesh-ecommerce | High |
| 2.2 | Fake orders | Sellers | Manual | Call each customer before dispatch reduces fake orders | Daily | Lost goods & fees | Future Startup https://futurestartup.com/2017/01/31/practical-tips-deal-fake-orders-e-commerce-f-commerce/ | Medium (2017) |
| 2.3 | Return costs | Sellers | Courier return | Choose courier by return fee | Weekly | Margin loss | Pathao: 50% return charge outside Dhaka https://help.pathao.com/?p=1725 ; Steadfast terms https://steadfast.com.bd/terms-and-condition | High |
| 2.4 | Trust problems / scams hurt honest sellers | Buyers & sellers | — | — | — | Lower conversion | TBS https://www.tbsnews.net/bangladesh/crime/5-arrested-defrauding-clients-fake-f-commerce-203515 | Medium |

[A] Likely, validate: hundreds of "price?", "দাম কত?", "size আছে?" comments/messages per post; order details typed
manually into a courier panel; no record of repeat buyers.

**Competition [F]:** Pathao Commerce (storefront, orders, payments, delivery, chat; targets ~200,000 merchants)
https://futurestartup.com/2026/09/15/pathao-launches-pathao-commerce-strategic-coherence-and-pathaos-motivation/ ;
local chatbot players (Engaze.ai, Revora/ex-MyAlice, BotSailor) — https://futurestartup.com/?p=49007 ,
https://botsailor.com/blog/botsailor-a-global-ai-automation-brand-built-in-bangladesh (vendor claims, Low).

### Solution mapping
| Pain | Approach | Why |
|---|---|---|
| Price/stock/size questions | **C** AI chatbot on product catalogue | High volume, free text, Banglish |
| Order capture → courier booking | **D** AI extracts address/phone → rules validate → courier API | AI for messy text, rules for correctness |
| COD refusal / fake orders | **B** confirmation message + phone OTP/"confirm" reply, risk flag on repeat refusers | Deterministic rules beat AI here |
| Return tracking | **A** dashboard from courier status | Plain software |

### Chatbot design
Data: catalogue (price, variants, stock), delivery charges, policies. Integrations: Messenger, Instagram, WhatsApp,
Steadfast/Pathao courier API (unofficial wrappers exist; official docs to verify), bKash for advance payment.
Actions: answer, create draft order, request confirmation, book courier after seller approval (MVP) / automatically
(later). Human approval: first 30 days every order; discounts; out-of-policy requests. Escalate: complaint,
"damaged", refund, abusive language, low confidence.

### Automation flow — order to courier
Trigger: buyer confirms order in chat → Input: name, phone, address, items → Validation: phone format, stock,
delivery zone, duplicate-order check → AI: parse Bangla address into area/thana → Rules: block phone with ≥2 past
refusals unless advance paid → Action: create courier consignment → Notification: tracking to buyer, summary to
seller → Audit: order, AI parse, who approved.

### Business value [A]
Assume 100 messages/day, 70% routine → ~1.5 hours/day saved; if confirmation cuts failed deliveries from an assumed
15% to 10% on 300 orders/month at ৳120 shipping → ~৳1,800/month saved. Both rates are assumptions.

### Product strategy
- MVP: **Bangla AI order assistant** (catalogue Q&A + order capture + confirmation).
- Core: product Q&A, order capture, COD confirmation. Advanced AI: comment-to-DM auto reply on posts; refuser risk score.
- Integrations: Messenger, Instagram, courier APIs, bKash. Complexity: Medium–High (courier APIs, catalogue sync).
- Pricing hypothesis: ৳799–1,999/month, or per-order tiers. Validation: 15 seller interviews across fashion,
  cosmetics, gadgets; measure message volume from their own Page Insights; 5 pilots.

---

## 3. Diagnostic centres

**Market [F]:** DGHS data show 35,597 private diagnostic centres, only ~5% renewed licences so far in the fiscal
year (Daily Star, Medium) https://www.thedailystar.net/node/3890846 ; two-thirds of private clinics/diagnostics ran
without licence (older) https://www.thedailystar.net/frontpage/news/private-clinics-diagnostic-centres-two-thirds-run-without-licence-1928441 .

### Verified pain points
| # | Problem | User | Workflow | Workaround | Freq. [A] | Impact | Evidence | Conf. |
|---|---|---|---|---|---|---|---|---|
| 3.1 | Report delays and patients chasing reports | Patients, front desk | Paper slip, come back / call | Repeated phone calls | Daily | Front-desk load, distrust | Daily Star "The long wait for test reports" https://d11.thedailystar.net/city/news/long-wait-test-reports-1899829 (COVID-era) | Medium (dated) |
| 3.2 | Low trust in reports | Patients, doctors | — | Go to big brands / abroad | — | Lost customers | Dhaka Tribune https://www.dhakatribune.com/bangladesh/422708/billions-spent-abroad-as-patients-question-care-at | Medium |

[A] Validate: "what does CBC cost / is fasting needed / when is my report ready" are the top questions; home sample
collection booked by phone.

### Solution mapping
Test-price & preparation Q&A → **C**; report-ready notification → **B** (trigger from LIS status) ; report
interpretation → **never AI**; doctor explains (**E**: AI only says "your report is ready, please consult your
doctor"). Home sample booking → **A + C**.

### Chatbot design
Data: test catalogue (price, preparation, turnaround), branches, timings. Integrations: LIS/lab software (varies per
centre — biggest risk), SMS, Messenger/WhatsApp. Actions: answer prices, book home sample slot, tell report status
(by invoice no. + phone OTP). Approval: discounts. Escalate: any result-related or symptom question.

### Automation flow — report ready
Trigger: lab marks report "verified" → Input: invoice id, phone → Validation: patient consent to notify → AI: none →
Rules: send only status + collection/download link with OTP, never values → Action: message → Notification: front desk
dashboard → Audit: sent time, channel.

### Value [A]
Assume 150 report-status calls/day at a mid-size centre, 1 min each → 2.5 hours/day of front-desk time.

### Product strategy
MVP: **test-price & report-status assistant**. Core: test catalogue Q&A, home-sample booking, report-ready
notifications. Advanced AI: Bangla preparation instructions from lab PDFs (RAG); doctor referral analytics.
Integrations: LIS (per vendor), SMS, Messenger, WhatsApp. Complexity: Medium–High (LIS integration).
Pricing: ৳2,999–7,999/month per branch [A]. Validation: 8 centre interviews; ask which LIS they use (decides feasibility).

---

## 4. Coaching centres

**Market [F]:** BBS 2024 survey — 6,587 registered coaching centres serving ~917,000 students (Financial Express)
https://thefinancialexpress.com.bd/national/bangladesh-has-nearly-01m-privately-owned-edn-instts ; 92% of students
took private tutoring in 2017 (UNESCO via search, Medium); families spend ৳5,000–10,000/month per child (TBS)
https://www.tbsnews.net/features/pursuit/ban-or-band-aid-reality-coaching-centres-bangladesh-1418276 .

Pain [A] (no public evidence found): fee collection follow-up, batch/schedule questions, admission inquiries in
season, parent updates. Existing software [F]: several local vendors sell coaching software with fees, attendance
and SMS — e.g. https://bizitbd.com/software-details/coaching-management-software (vendor, Low).

Mapping: fees/attendance/SMS → **A + B** (not AI). Admission inquiries → **C**. Parent "how is my child doing" →
**D** (AI summary of marks, teacher approves).
MVP: **admission-season inquiry bot + fee reminders**. Complexity: Low. Pricing: ৳999–2,499/month [A].
Validation: 8 centre owners; check whether they already pay for software (if yes, AI must integrate, not replace).

---

## 5. Hotels & resorts (Cox's Bazar, Sylhet, Sreemangal, Gazipur)

**Facts [F]:** demand is very seasonal — 60–70% advance bookings before Eid for 500+ hotels
https://www.tbsnews.net/node/1389486 ; bookings fell to 15% in Feb 2026
https://today.thefinancialexpress.com.bd/print/tourism-slumps-in-coxs-bazar-as-hotel-bookings-drop-to-15pc-1771082798 ;
resorts promote discounts on Facebook https://bangladeshmonitor.com.bd/en/bangladesh-s-hotels-look-beyond-peak-season-as-resorts-chase-year-round-gue ;
guests use Facebook-listed phone numbers to reach hotels (review anecdote, Low)
https://m.booking.com/reviews/bd/city/coxs-bazar.en-gb.html .

Pain [A]: peak-season flood of "room available? price?" messages; double booking between OTA, phone and Facebook;
advance payment collection. Mapping: availability Q&A → **C** connected to inventory (**A**); advance via bKash →
**B**; channel sync → **A**. MVP: **availability & price assistant with bKash advance link**. Complexity: Medium
(needs room inventory). Pricing: ৳1,499–4,999/month, seasonal plans [A]. Risk: seasonal churn.

---

## 6. Beauty salons & parlours

**Facts [F]:** recognised as an industry in 2020; >1 million women engaged; turnover >Tk 5 billion (2020 figure)
https://thefinancialexpress.com.bd/home/beauty-industry-in-bangladesh-women-leading-the-way-1670404022 ; mostly
women-run, access to finance is an obstacle https://library.ien.bg.ac.rs/index.php/jwee/article/view/1374 .

Pain [A]: price list questions on Facebook, bridal package inquiries, appointment clashes, no-shows. Mapping: price/package
Q&A → **C**; appointment slots → **A**; reminders → **B**. MVP: **price & appointment assistant**. Complexity: Low
(reuses healthcare booking engine). Pricing: ৳499–999/month [A] — low willingness to pay is the main risk.

---

## 7. Restaurants & cloud kitchens

**Facts [F]:** 436,274 hotels & restaurants (VAT survey 2021) to ~482,000 (BBS 2023); association says ~60,000 with
trade licences https://www.dhakatribune.com/bangladesh/344647/restaurant-businesses-are-thriving-dodging-vat ;
delivery-platform commissions reported up to 35–40%, owners ask for 10% cap
https://www.tbsnews.net/features/panorama/restaurants-vs-food-delivery-companies-face-over-commissions-343852 ;
Competition Commission fined Foodpanda Tk10 lakh https://www.tbsnews.net/bangladesh/foodpanda-fined-tk10-lakh-abusing-its-dominant-position-775898 .

Pain: commission (verified) — **not solvable by AI**; the opportunity is direct ordering through the restaurant's own
Facebook/WhatsApp. Mapping: menu Q&A + order capture → **C/D**; kitchen ticket → **A**. MVP: **direct-order Messenger
bot**. Complexity: Medium (delivery logistics). Pricing ৳999–1,999 [A]. Risk: thin margins, high churn [A].

---

## 8. Retail pharmacies

**Facts [F]:** ~170,000–191,500 licensed retail pharmacies plus a similar number unlicensed
https://mdpi.com/2226-4787/13/1/26 ; only 9% of surveyed drug shops kept a stock register, 10% a sales record
https://link.springer.com/article/10.1186/s40545-017-0108-8 ; expired drugs in pharmacies "not unusual"
https://www.thedailystar.net/node/1757170 .

Mapping: stock/expiry → **A** (inventory software, barcode) — AI not needed; medicine-availability questions → **C**
but **medicine advice must never come from AI** (regulatory and safety risk). MVP: not recommended for us now —
it is an inventory/POS product, not a conversation product. Lowest AI fit of all ten.

---

## 9. Real-estate developers & agents

**Facts [F]:** apartment registrations fell from 146,000 (2023) to 104,000 (2025); demand at 30–40% of normal for some
developers; defaults ~26.7% https://www.tbsnews.net/economy/housing-sector-sinks-deeper-amid-plunging-sales-soaring-costs-1489586 ,
https://www.tbsnews.net/node/1412596 .

Pain [A]: expensive Facebook leads not followed up; same questions (size, price/sqft, handover date, location).
Mapping: lead qualification → **C**; follow-up sequence → **B**; site-visit booking → **A**. MVP: **lead qualifier +
site-visit booking**. Willingness to pay high per lead [A], but the market slump makes acquisition hard now.
Pricing ৳2,999–9,999/month [A].

---

## 10. Travel & Hajj/Umrah agencies

**Facts [F]:** ~1,300 approved Hajj/Umrah agencies, ~600 operational (HAAB)
https://www.bangladeshmonitor.com.bd/lead-news-pdf/unregulated-umrah-market-putting-pilgrims-agencies-at-risk-haab-leaders ;
fare manipulation cases against 27 agencies + 7 GSAs (Competition Commission, 2025)
https://www.tbsnews.net/bangladesh/air-ticket-fleecing-fingers-pointed-34-firms-inflating-mid-east-fares-1271816 ;
online agencies Flight Expert and Fly Far collapsed with customer money
https://www.thedailystar.net/tech-startup/news/flight-expert-flies-away-users-panic-3954526 .

Pain: customer trust (verified); package/visa/document questions (A). Mapping: package Q&A → **C**; document checklist
& deadline reminders → **B**; payment receipts → **A** (transparency builds trust). MVP: **Umrah package & document
assistant**. Pricing ৳1,499–3,999/month [A]. Risk: reputational association with a troubled sector.

---

## Assumptions to validate first (most decision-critical)
1. Message volume per business per day (drives AI cost per plan) — ask for Page Insights screenshots.
2. Share of messages that are repetitive (drives value claim).
3. Who pays and how much: the doctor, the clinic manager, or the seller — and willingness at ৳799 / ৳1,499.
4. For diagnostics: which LIS software they use and whether it exposes data.
5. For F-commerce: which courier they use and whether they'd let AI book parcels.

## Recommendations
1. **[R]** Stay focused on the **healthcare pack** (chambers + dental now, diagnostic centres next). It has the
   strongest documented trust problem, the least crowded competition, and reuses everything built so far.
2. **[R]** Build the **AI engine (Phase 5) and RAG (Phase 6)** so they are industry-neutral; industry packs only add data
   + actions. This keeps F-commerce, salon and hotel cheap to add later.
3. **[R]** Enter **F-commerce** only with a narrow wedge (Bangla order capture + COD confirmation + courier booking),
   not a full suite — Pathao and others already sell suites.
4. **[R]** Do not build pharmacy or restaurant packs now (ranked 9–10): their main pains are solved by traditional software or are
   not AI problems.
5. **[R]** Before more building: 10 healthcare interviews + 3 paid-intent pilots. A signed "I will pay ৳X after the
   pilot" is the evidence we lack.

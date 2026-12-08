# FeeLedger — Student Fee & Due Ledger

A fee-collection system for a training institute with several branches: admit students into programs,
take instalments at any branch counter, issue gap-free receipt numbers, reverse wrong payments without
ever deleting them, and reconcile each branch's cash with a daily collection report.

| | |
| --- | --- |
| **Backend** | C# / ASP.NET Core (.NET 8), EF Core, PostgreSQL 16, Redis 7 |
| **Frontend** | React 19, TypeScript, Vite, TanStack Query, Tailwind CSS |
| **Tests** | 129 backend tests (xUnit + Testcontainers, real PostgreSQL and Redis, two app instances), 19 frontend tests (Vitest), k6 load test with a ledger audit |

![Student details: fees, payments, reversal and the payment form](docs/screenshots/student-details.png)

More screens: [students](docs/screenshots/students.png) ·
[admission](docs/screenshots/admission.png) ·
[receipt](docs/screenshots/receipt.png) ·
[daily collection](docs/screenshots/collections.png) ·
[due report](docs/screenshots/due-report.png) ·
[setup](docs/screenshots/setup.png) ·
[mobile](docs/screenshots/mobile.png)

**Other documents:** [DECISIONS.md](DECISIONS.md) (assumptions, trade-offs, production changes) ·
[AI_USAGE.md](AI_USAGE.md)

---

## 1. Run it

### With Docker (recommended)

Needs only Docker Desktop (or Docker Engine with the compose plugin).

```bash
docker compose up --build
```

| What | Where |
| --- | --- |
| UI | <http://localhost:5173> |
| Backend | <http://localhost:8080> |
| API explorer (Swagger) | <http://localhost:8080/swagger> |
| Health | <http://localhost:8080/health/ready> |

The database schema is created automatically on first start. The system starts empty: open the UI, go
to **Setup**, create a branch and a program, then **New admission**.

PostgreSQL and Redis are not published to the host, so they cannot clash with a PostgreSQL or Redis that
is already installed on your machine. To stop and delete all data: `docker compose down -v`.

If port 8080 or 5173 is taken, copy `.env.example` to `.env` and change `BACKEND_PORT` / `FRONTEND_PORT`
(and `API_BASE_URL` to match the backend port).

### Without Docker for the application (local development)

Needs the .NET 8 SDK (or newer), Node.js 20+, and a PostgreSQL and a Redis. The easiest way to get the
last two is the compose file:

```bash
# 1. PostgreSQL on localhost:5432 and Redis on localhost:6379
docker compose -f docker-compose.yml -f docker-compose.dev.yml up -d postgres redis

# 2. Backend on http://localhost:8080
cd backend
dotnet run --project src/FeeLedger.Api

# 3. Frontend on http://localhost:5173 (in a second terminal)
cd frontend
npm install
npm run dev
```

To use your own PostgreSQL / Redis, set the environment variables below before `dotnet run`.

---

## 2. Configuration

Everything is set with environment variables; nothing has to be edited in the code.

### Backend

| Variable | Default | Meaning |
| --- | --- | --- |
| `ConnectionStrings__Postgres` | `Host=localhost;Port=5432;Database=feeledger;Username=feeledger;Password=feeledger` | PostgreSQL connection string (Npgsql format) |
| `ConnectionStrings__Redis` | `localhost:6379` | Redis connection string (StackExchange.Redis format, e.g. `host:6379,password=...`) |
| `ASPNETCORE_URLS` | `http://localhost:8080` (`http://+:8080` in the container) | Address the backend listens on |
| `Cors__AllowedOrigins` | `*` | Comma-separated origins allowed to call the API |
| `Database__MigrateOnStartup` | `true` | Apply database migrations at start-up |

Example (PowerShell):

```powershell
$env:ConnectionStrings__Postgres = "Host=db.example;Port=5432;Database=feeledger;Username=app;Password=secret"
$env:ConnectionStrings__Redis = "cache.example:6379"
dotnet run --project src/FeeLedger.Api
```

### Frontend

| Variable | When | Default | Meaning |
| --- | --- | --- | --- |
| `VITE_API_BASE_URL` | `npm run dev` / `npm run build` (put it in `frontend/.env`) | `http://localhost:8080` | Backend address used by the browser |
| `API_BASE_URL` | Docker image, at container start | `http://localhost:8080` | Same, without rebuilding the image |

### Docker compose (`.env` next to `docker-compose.yml`)

`BACKEND_PORT`, `FRONTEND_PORT`, `API_BASE_URL`, `CORS_ALLOWED_ORIGINS`, `POSTGRES_PORT`, `REDIS_PORT` —
see [.env.example](.env.example).

---

## 3. Tests

### Backend

```bash
cd backend
dotnet test
```

Docker must be running: the integration tests start their own throw-away PostgreSQL and Redis containers
(Testcontainers), so they need no set-up and never touch your data. To run them against servers you
already have instead, set `FEELEDGER_TEST_POSTGRES` and `FEELEDGER_TEST_REDIS` to connection strings.

What is covered (129 tests):

| Area | Examples |
| --- | --- |
| Discount arithmetic | 87.5 → 88; two-decimal percentages; per-course lines always add up to the total (also for thousands of random inputs) |
| Admission | fee snapshot; a later fee change does not touch an admitted student; validation of every field |
| Payments | overpayment → 422; `receivedAt` in the future → 422; receipt number format |
| Reversals | reason required; second reversal → 409; receipt number not reused; due restored |
| **Concurrency, across two application instances** | many cashiers on one student never collect more than the due; receipt numbers stay gap-free and unique while payments race and some fail; a payment reversed by many people at once is reversed exactly once; a double click creates one payment |
| Reports | Bangladesh day boundaries (23:59:59 vs 00:00:00 +06:00); a reversal is counted on its own day at the original branch and never changes a past day |
| Redis outage | with Redis unreachable, payments still work and every money rule still holds |
| Immutability | `UPDATE`/`DELETE` on payments and reversals is rejected by the database itself |

### Frontend

```bash
cd frontend
npm install
npm test        # unit tests
npm run lint
npm run build   # includes the TypeScript type check
```

---

## 4. Using the UI

There is no login. Choose **your branch** in the selector at the top; payments are recorded under it.

| Screen | What you do there |
| --- | --- |
| **Students** | List with program, payable, paid and due. Search by name or mobile. Click a row for details. |
| **New admission** | Name, mobile, program, one or more courses, discount %. A live preview shows the fee; after saving you see the course-wise fee, discount and payable as stored. |
| **Student details** | Course-wise fee / discount / payable, total paid and due, every payment and reversal. **Receive payment** (amount, optional time of receipt) gives a printable receipt. **Reverse** on a payment asks for a reason. |
| **Daily collection** | Branch + date → payments received, reversals made, net collection. Printable. |
| **Due report** *(bonus)* | Total due of the students admitted at a branch, grouped by program. |
| **Setup** | Create branches, create programs with courses, change a course fee. |

Things the UI takes care of:

* A fast double click on **Receive payment** or **Reverse** results in exactly one payment / reversal.
* Every date and time is shown in Bangladesh time (UTC+6), whatever the computer's time zone is.
* Every failure — more than the due, invalid input, server not reachable — is shown as a readable
  message next to the thing that failed. If the outcome of a payment is unknown (connection lost while
  saving), the UI says so and retrying is safe: the same receipt is returned, not a second payment.

---

## 5. API

Base URL `http://localhost:8080`. JSON in and out. Amounts are whole taka (integers). Date-times are
returned with a `+06:00` offset; a date-time sent without an offset is read as Bangladesh time.
The interactive version is at `/swagger`.

| # | Method and path | Purpose | Success |
| --- | --- | --- | --- |
| 1 | `POST /branches` | Create a branch | 201 |
| 2 | `GET /branches` | List branches | 200 |
| 3 | `POST /programs` | Create a program with its courses | 201 |
| 4 | `GET /programs` | List programs with courses and current fees | 200 |
| 5 | `PATCH /courses/{courseId}` | Change a course fee | 200 |
| 6 | `POST /students` | Admit a student | 201 |
| 7 | `GET /students?search=&page=&pageSize=` | List students with their due | 200 |
| 8 | `GET /students/{studentId}` | Student details with payments and reversals | 200 |
| 9 | `POST /students/{studentId}/payments` | Receive a payment | 201 |
| 10 | `POST /payments/{paymentId}/reversal` | Reverse a payment | 201 |
| 11 | `GET /branches/{branchId}/collections?date=YYYY-MM-DD` | Daily collection (default: today in Bangladesh) | 200 |
| + | `GET /branches/{branchId}/due-report` | Bonus: due by program for a branch | 200 |

### Requests

```jsonc
// 1  POST /branches
{ "name": "Dhanmondi" }
// → 201 { "id": 1, "name": "Dhanmondi", "code": "101", "createdAt": "2026-12-08T10:00:00+06:00" }

// 3  POST /programs
{ "name": "Web Development - Spring 2027 Batch",
  "courses": [ { "name": "Frontend", "fee": 12000 }, { "name": "Backend", "fee": 15000 } ] }

// 5  PATCH /courses/3
{ "fee": 16000 }

// 6  POST /students
{ "name": "Rahim Uddin", "mobile": "01712345678", "branchId": 1, "programId": 1,
  "courseIds": [1, 2], "discountPercent": 12.5 }
// → 201 { "id": 1, ..., "totalFee": 27000, "totalDiscount": 3375, "totalPayable": 23625,
//         "totalPaid": 0, "due": 23625,
//         "courses": [ { "courseId": 1, "courseName": "Frontend", "fee": 12000, "discount": 1500, "payable": 10500 },
//                      { "courseId": 2, "courseName": "Backend",  "fee": 15000, "discount": 1875, "payable": 13125 } ],
//         "payments": [] }

// 9  POST /students/1/payments          (receivedAt is optional; branchId = the counter taking the money)
{ "amount": 5000, "branchId": 1, "receivedAt": "2026-12-08T10:30:00+06:00" }
// → 201 { "id": 1, "receiptNo": "1010000001", "amount": 5000, "receivedAt": "...",
//         "totalPayable": 23625, "totalPaid": 5000, "due": 18625, ... }

// 10 POST /payments/1/reversal          (branchId is optional: the counter doing the reversal)
{ "reason": "Entered for the wrong student", "branchId": 1 }
// → 201 { "id": 1, "paymentId": 1, "receiptNo": "1010000001", "amount": 5000, "due": 23625, ... }

// 11 GET /branches/1/collections?date=2026-12-08
// → 200 { "branchId": 1, "branchName": "Dhanmondi", "branchCode": "101", "date": "2026-12-08",
//         "totalCollected": 5000, "totalReversed": 5000, "netCollection": 0,
//         "paymentCount": 1, "reversalCount": 1, "payments": [ ... ], "reversals": [ ... ] }
```

`GET /students` returns a JSON array; the total number of matches is in the `X-Total-Count` response
header (`page` starts at 1, `pageSize` defaults to 50, maximum 200).

### Errors

Every error is `application/problem+json` with a stable `code` and a `detail` meant to be shown to the user:

```json
{
  "type": "https://httpstatuses.io/422",
  "title": "Not allowed",
  "status": 422,
  "detail": "Amount 30,000 is more than the current due of 18,625 taka. You can receive at most 18,625.",
  "code": "amount_exceeds_due",
  "due": 18625,
  "traceId": "0HN..."
}
```

| Status | When | Example `code` |
| --- | --- | --- |
| 400 | Malformed input; has an `errors` object with a message per field | `validation_failed` |
| 404 | The resource in the URL does not exist | `not_found` |
| 409 | Conflict with existing data | `payment_already_reversed`, `student_already_admitted`, `branch_name_taken` |
| 422 | A business rule says no | `amount_exceeds_due`, `received_at_in_future`, `course_not_in_program` |
| 503 | Database unreachable or busy; nothing was saved | `database_unavailable`, `busy` |

### Safe retries (optional)

`POST /students`, `POST /students/{id}/payments` and `POST /payments/{id}/reversal` accept an
`Idempotency-Key: <uuid>` header. Sending the same request again with the same key returns the original
result (`200`, header `Idempotent-Replayed: true`) instead of creating a second record. The UI uses this
for every money button.

---

## 6. How the hard rules are enforced

| Rule from the brief | Where it is guaranteed |
| --- | --- |
| No overpayment, even with many cashiers | Payment runs in a transaction that first locks the student row (`SELECT … FOR UPDATE`); the due is checked on the locked row. Backstop: `CHECK (total_paid BETWEEN 0 AND total_payable)`. |
| Receipt number: 10 digits, branch-specific, sequential, no gaps, no duplicates | `BBB` branch code + `SSSSSSS` serial. The serial comes from a per-branch counter row incremented **inside** the payment transaction, so a failed payment rolls its number back. Unique indexes as backstop. |
| Payments are never changed or deleted | No such endpoints; a reversal is a separate row; database triggers reject `UPDATE`/`DELETE` on the ledger tables. |
| A payment is reversed only once (409) | Checked under the student lock; unique index on `payment_reversals.payment_id`. |
| Fee change does not affect admitted students | Fees, discounts and payables are copied at admission; a trigger makes the snapshot immutable. |
| Discount: ×% rounded to whole taka, .5 up | Integer arithmetic in basis points: `(fee × bp + 5000) / 10000`. |
| Report day = Bangladesh day; a reversal counts on its own day, at the original branch | UTC storage, day window `[00:00 +06:00, next 00:00 +06:00)`; reversal rows carry the original branch and their own timestamp. |
| Several application instances | No in-process state. All guarantees are in PostgreSQL; Redis adds a cross-instance per-student lock and a small cache, and the system stays correct if Redis is lost. |
| Concurrent operations on one student | Redis lock as a gate, PostgreSQL row lock as the guarantee. |

The reasoning, and the alternatives that were rejected, are in [DECISIONS.md](DECISIONS.md).

---

## 7. Several instances

```bash
docker compose -f docker-compose.yml -f docker-compose.scale.yml up --build
```

starts **three** backend instances behind an nginx round-robin load balancer, still at
<http://localhost:8080>, sharing one PostgreSQL and one Redis. Every response carries an `X-Served-By`
header showing which instance answered. This is the set-up used for the load test below.

---

## 8. Load test (bonus)

The script is [loadtest/payments.js](loadtest/payments.js) (needs [k6](https://grafana.com/docs/k6/latest/set-up/install-k6/)).

```bash
docker compose -f docker-compose.yml -f docker-compose.scale.yml up --build -d
k6 run loadtest/payments.js

# optional second opinion, straight from the database (every query must return 0 rows)
docker compose -f docker-compose.yml -f docker-compose.scale.yml exec -T postgres \
  psql -U feeledger -d feeledger < loadtest/verify.sql
```

It does not only measure speed. After the run it re-reads every branch and every student through the API
and counts each broken money rule in an `integrity_violations` metric whose threshold is **zero** — so a
fast run that loses one receipt number fails.

**What it does**

| Phase | Scenario | Load |
| --- | --- | --- |
| 1 — realistic | `steady` | Payments **arrive** at 50 per second (3,000 per minute) for 30 s, independent of response time |
| 2 — saturation | `rush` | 40 cashiers who never pause, 2 branches, 800 students, for 40 s |
| | `hot_student` | 20 cashiers send 400 payments of 100 taka to **one** student who owes 10,000 |
| | `reversals` | 6 cashiers: take a payment, then reverse it from two places at the same instant |

In `steady` and `rush`, one request in ten asks for far more than the due (must get 422) and one in ten
is a double click (the same `Idempotency-Key` sent twice at the same moment).

**Result** — 8 December 2026, three backend instances + nginx + PostgreSQL + Redis + k6 all on one laptop
(Intel Core i5-1235U, 16 GB RAM, Windows 11, Docker Desktop). Raw output:
[loadtest/results/last-run.txt](loadtest/results/last-run.txt),
[last-audit.txt](loadtest/results/last-audit.txt).

| Measure | Result |
| --- | --- |
| HTTP requests | 17,418 — **0 failed, 0 unexpected responses** |
| Integrity violations (API audit) | **0** |
| SQL audit (`verify.sql`, 5 queries) | **0 rows** each |
| Receipts issued | 11,053 — branch 101: serials 1…5,506, branch 102: serials 1…5,547, no gap, no duplicate |
| Students audited | 807 — stored paid amount = ledger sum for every one, nobody over-collected |
| Over-payment attempts refused (422) | 1,639 |
| Double clicks absorbed | 1,014 (one `201`, one replay with the same receipt number) |
| Reversal races | 895 payments reversed from two places at once → 895 × exactly one `201` and one `409` |
| Hot student | 400 requests → exactly **100** accepted, paid 10,000 of 10,000, 300 refused |

| Latency of `POST …/payments` | median | p95 | p99 | max |
| --- | --- | --- | --- | --- |
| Phase 1, 50 arrivals/s (no arrival dropped) | 9.7 ms | **18 ms** | 35 ms | 132 ms |
| Phase 2, saturation (`rush`) | 72 ms | 598 ms | — | 3.3 s |

| Throughput at saturation | |
| --- | --- |
| Payments accepted | **236 per second** on average (≈ 14,000 per minute), peak 316 in one second |
| Per branch | ≈ 121 per second each |

**Reading the numbers**

* The brief speaks of *hundreds of payments per minute*. At ten times that (3,000 per minute) a cashier
  waits about 18 ms for a receipt.
* The ceiling is **per branch**, and it is there by design: a gap-free serial means the payments of one
  branch commit one after another. Each branch added brings its own counter and its own ≈ 120 per second.
* In phase 2 the latency is queueing time: 66 clients that never pause against that ceiling. It grows
  with the number of clients and says little about the system; the throughput and the audit are the
  findings of that phase.
* The hot student is the worst case on purpose: 20 requests queue for one row while both branch counters
  are saturated. The longest wait was 3.5 s, nothing timed out, and exactly 100 payments were accepted.
  91 of those requests waited longer than 1.5 s at the Redis lock and continued under the PostgreSQL row
  lock alone — the designed fall-through, with no effect on correctness.

The load test also found three real problems while it was being built (an unfair lock wait, log noise,
and a load-balancer health-check default); they are described in [AI_USAGE.md](AI_USAGE.md).

---

## 9. Project layout

```
backend/
  src/FeeLedger.Api/
    Domain/            pure rules: discount, receipt number, Bangladesh time, entities
    Services/          use cases: catalogue, admission, payment + reversal, reports
    Infrastructure/    EF Core context + migrations, Redis lock and cache
    Controllers/       HTTP endpoints
    Contracts/         request and response shapes
    Common/            error model, exception handler, JSON date handling, idempotency
  tests/FeeLedger.Tests/
    Unit/              rules without a database
    Integration/       the API against real PostgreSQL + Redis, on two instances
frontend/
  src/lib/             API client, formatting (Bangladesh time, taka), discount preview
  src/hooks/           double-click guard, debounce
  src/components/      UI kit, layout, receipt and reversal dialogs
  src/pages/           one file per screen
loadtest/              k6 script, SQL audit, last results
deploy/                nginx config for the three-instance run
docker-compose.yml     the whole system
docker-compose.dev.yml publishes PostgreSQL and Redis for local development
docker-compose.scale.yml  three backend instances behind a load balancer
```

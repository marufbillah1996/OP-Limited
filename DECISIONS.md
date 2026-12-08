# Decisions

Where the brief was silent or open, I picked one behaviour, wrote it down here and covered it with a test.
Each entry says **what** I decided and **why**. The last two sections list the trade-offs I accepted and
what I would change before running this in production.

---

## 1. The three rules that drove the design

Most of the design follows from three sentences in the brief:

1. *"Overpayment must be refused even when many cashiers work at the same time."*
2. *"Receipt numbers are sequential per branch, with no gaps and no duplicates — under concurrency and
   when a payment fails."*
3. *"Production runs several instances of the application."*

Rule 3 removes every in-process answer (`lock`, `SemaphoreSlim`, static counters). The correctness has to
live in something all instances share, and it has to be transactional, because rule 2 says a failed
payment must give its number back. That is PostgreSQL. So:

> **PostgreSQL is the only source of truth for money and the only guarantee of correctness.
> Redis makes the system faster and kinder to the database, but nothing breaks if Redis is lost.**

### 1.1 Overpayment and concurrent operations on one student

Payment and reversal both run inside one database transaction that starts with

```sql
SELECT * FROM students WHERE id = @id FOR UPDATE;
```

Every operation that moves a student's money takes this row lock first, so for one student they run
strictly one after another, no matter which instance receives the request. The due is checked against
the locked row, so two cashiers can never both see "due 1,000" and both take 1,000.

I chose **pessimistic** locking over optimistic concurrency (a `version` column and retries) because the
contended case here is exactly the case the brief cares about. With optimistic locking, twenty cashiers
on one student produce nineteen failed attempts per round; with a row lock they simply queue.

There is a second line of defence that does not depend on the application code being right: the table
has `CHECK (total_paid BETWEEN 0 AND total_payable)`. If a future bug skipped the lock, the database
would reject the commit instead of storing an over-collection.

`lock_timeout` is set to 10 s inside the transaction. A request that cannot get the lock in that time
gets `503 busy` with "nothing was saved, try again" rather than hanging.

### 1.2 Receipt numbers: 10 digits, per branch, no gaps

**Format: `BBBSSSSSSS`** — a 3-digit branch code followed by a 7-digit serial, e.g. `1010000042`.

* The branch code is assigned by the system when the branch is created (`101`, `102`, …). It starts at
  101 so that a receipt number never begins with `0` and survives being typed into Excel.
* The serial starts at 1 for each branch.

**How the serial is produced.** Each branch has one row in `receipt_counters`. Inside the payment
transaction, after every check has passed:

```sql
UPDATE receipt_counters SET last_seq = last_seq + 1 WHERE branch_id = @b RETURNING last_seq;
```

* *No duplicates:* the `UPDATE` locks the counter row until commit, so the next payment of that branch
  waits. A unique index on `(branch_id, receipt_seq)` and on `receipt_no` backs this up.
* *No gaps:* the increment is part of the payment's transaction. If the payment fails for any reason,
  the increment is rolled back with it.

**Why not a PostgreSQL `SEQUENCE` or Redis `INCR`?** Both are faster, and both are wrong for this rule:
neither is transactional. A value taken by a transaction that later rolls back is lost for good — a gap.

**The cost, stated honestly.** Payments of one branch are committed one at a time. That is not an
accident of the implementation; "no gaps" *means* serial issue. On my laptop the ceiling is roughly a
hundred payments per second per branch (see the load test in the README), far above the "hundreds per
minute" of the brief, and branches do not slow each other down.

**Limits of the format.** 899 branches and 9,999,999 receipts per branch. A `CHECK` constraint stops the
counter at 9,999,999, so a number can never silently grow to 11 digits; the API answers
`409 receipt_range_exhausted`. If either limit were close I would talk to the business before changing
the split (for example 4 + 6).

**Lock order.** Every transaction locks the student first and the branch counter second, and nothing
locks them in the other order, so the two locks cannot deadlock.

### 1.3 A payment is never changed or deleted

* There is no `UPDATE` or `DELETE` endpoint for payments.
* A reversal is a **new row** in `payment_reversals`; the payment row is never touched. "Is reversed" is
  derived from the existence of that row.
* `payment_reversals.payment_id` has a **unique index**: the database itself refuses a second reversal.
  The service answers `409 payment_already_reversed`.
* Database **triggers** reject `UPDATE` and `DELETE` on `payments`, `payment_reversals` and
  `student_courses`, and reject changes to the fee columns of `students`. A mistake in a later feature,
  or somebody with a SQL console, cannot quietly rewrite the ledger.
* A reversed payment keeps its receipt number for ever; the next payment gets the next serial.

---

## 2. What Redis is used for, and what it is not

| Use | Key | Why |
| --- | --- | --- |
| Per-student distributed lock | `feeledger:lock:student:{id}` (`SET NX PX 15000`, released with a compare-and-delete Lua script) | Requests for the same student queue in Redis *before* they open a database transaction, so a burst of clicks on one student does not tie up one PostgreSQL connection per waiting request. |
| Catalogue cache | `feeledger:catalog:branches:v1`, `feeledger:catalog:programs:v1` (5 min TTL, deleted on every write) | Branches and programs are read on every screen and change a few times a year. |

**The Redis lock is a gate, not the guarantee.** A Redis lock can be lost (the key expires while its
holder is paused, or a failover drops it), so relying on it alone would be a money bug waiting to happen.
The row lock in PostgreSQL (§1.1) is what makes the result correct; Redis only reduces the pressure on it.

**Everything in Redis fails open.** If Redis is down, slow, or the wait for the lock exceeds 1.5 s, the
request continues and is serialised by the row lock alone. An integration test runs the application
against a Redis that cannot be reached and proves that payments, the overpayment rule and the receipt sequence still hold.

**What I deliberately did not put in Redis:**

* *Receipt counters* — `INCR` leaves gaps on rollback (§1.2).
* *Balances, dues, reports* — a stale number on a cash-reconciliation report is worse than a slow one.
* *Fees used for admission* — admission always reads the fee from PostgreSQL. A cached fee could be up
  to five minutes old and would be frozen into the student's record for ever.
* *Idempotency keys* — they are stored in PostgreSQL, in the same transaction as the payment (§5).
  In Redis the key and the payment could disagree after a crash between the two writes.

The 1.5 s wait is a measured value, not a guess: with a 5 s wait the first load test showed a 5.6 s
outlier, because polling a Redis key is not a fair queue. PostgreSQL's lock queue is fair, so after a
short wait a request is better off there.

---

## 3. Money and the discount

* All amounts are `bigint` whole taka. There is no `decimal` or floating point anywhere in the money path.
* `discountPercent` is accepted with at most two decimals and stored as **basis points** (12.5 % → 1250),
  so the calculation is pure integer arithmetic:

  ```
  totalDiscount = (totalFee × basisPoints + 5000) / 10000      -- integer division
  ```

  Adding 5000 before dividing is "round half up": 87.5 → 88, as the brief requires. A value with more
  than two decimals (`12.345`) is rejected with 400, not silently rounded.

* **The discount is calculated on the total, then split over the courses.** The brief defines the total
  discount; the UI must also show a discount per course. Rounding each course separately can make the
  lines add up to one taka more or less than the total. I use the largest-remainder method: every course
  gets the floor of its share, and the remaining taka go to the courses with the largest fractional
  parts (ties: the earlier course). The lines always add up to the total exactly; a test checks this for
  thousands of random combinations.

* **Fee snapshot.** At admission the fee of each chosen course is copied into `student_courses`
  together with its discount and payable, and the totals are copied into `students`. Nothing reads
  `courses.fee` for an admitted student afterwards, so a later fee change cannot reach them — and the
  trigger in §1.3 makes the snapshot physically immutable.

* `students.total_paid` is stored (and maintained in the same transaction as each payment and reversal)
  rather than summed on every read. It makes the student list a single indexed query and gives the
  `CHECK` constraint something to guard. The load test and `loadtest/verify.sql` verify that it always
  equals the sum of the payments that are not reversed.

* A course fee must be greater than zero (a free course is not a "fee"), and at most 10,000,000.
  Fee changes are recorded in `course_fee_changes` (old fee, new fee, time).

---

## 4. Time

* Every timestamp is stored as `timestamptz` in UTC. "Bangladesh" appears only at the edges.
* The API **writes** every date-time with an explicit `+06:00` offset and **reads** a value without an
  offset as Bangladesh wall-clock time, so `"2026-12-08T10:30"` typed into a form means 10:30 in Dhaka on
  every server.
* A report day is the half-open UTC range `[date 00:00 +06:00, next day 00:00 +06:00)`. A payment at
  23:59:59 belongs to that day, one at 00:00:00 to the next; both edges are tested.
* The server never uses its own time zone (the test suite and the Docker image run in UTC), and the UI
  formats with `timeZone: 'Asia/Dhaka'` explicitly, so the browser's zone does not matter either. I ran
  the UI tests and a browser session with the time zone set to `America/New_York` to confirm it.
* `receivedAt` is optional. Empty means "now". A value in the future is refused with 422.
  **There is no lower limit**: a cashier may enter yesterday's forgotten payment, and it then appears in
  yesterday's report. I allowed this because the brief makes `receivedAt` an input; `createdAt` (always
  the server's clock) is stored next to it, so a back-dated entry is always visible as such. Closing a day
  so that it can no longer be back-dated into is listed under production changes.

### The daily collection report

For a branch and a day the report lists

* the **payments** whose `receivedAt` falls on that day at that branch — *including payments that were
  reversed later*, and
* the **reversals** done on that day, counted at the branch of the **original payment** (regardless of
  which counter clicked "Reverse"),

and `netCollection = totalCollected − totalReversed`.

A payment taken on Monday and reversed on Wednesday therefore stays in Monday's total and appears as a
minus in Wednesday's. Monday's report, which the branch has already reconciled against its cash, never
changes. The report lines do not even carry an "is reversed" flag, so the same request gives the same
answer for a past day for ever.

---

## 5. Double clicks and retries

The brief asks that a double click produces one payment. I solved it at two levels, because a UI-only
fix does not survive a retry after a timeout or a second browser tab.

* **UI:** the submit handler takes a synchronous lock (a ref, not React state, which updates too late for
  two clicks in the same frame) and disables the button while the request is running.
* **API:** `POST /students`, `POST /students/{id}/payments` and `POST /payments/{id}/reversal` accept an
  optional `Idempotency-Key` header (a UUID). The key is stored with the row under a unique index, in the
  same transaction. A repeat with the same key returns the **original result** with `200` and
  `Idempotent-Replayed: true` instead of creating a second row. The same key with a different body is a
  client bug and gets `422 idempotency_key_reused`.

The UI creates one key per *attempt to do one thing* and keeps it until that attempt succeeds, so
"network error → click again" is safe: if the first request did reach the server, the second one returns
the same receipt.

The header is optional so that the eleven endpoints work exactly as the brief describes when called
without it.

---

## 6. API conventions

| Status | Used for |
| --- | --- |
| `400` | The request itself is malformed: missing or wrongly typed field, bad date format. The body has a per-field `errors` map. |
| `404` | The resource **in the URL** does not exist. |
| `409` | Conflict with existing state: duplicate branch/program name, student already admitted to the program, payment already reversed. |
| `422` | The request is well-formed but breaks a business rule: more than the due, `receivedAt` in the future, a course that is not part of the program, a `branchId`/`programId` **in the body** that does not exist. |
| `503` | Database unreachable, or a lock could not be obtained in time. Always with "nothing was saved". |

* Every error is `application/problem+json` (RFC 7807) with a stable machine-readable `code` and a
  `detail` written for a cashier, not for a developer. The UI shows `detail` as it is.
* `POST /students/{id}/payments` needs `branchId` in the body. The brief has no login and says payments
  are recorded under the branch chosen in the dropdown, so the client has to send it.
* `POST /payments/{id}/reversal` takes a required `reason` (3–500 characters) and an optional `branchId`
  (who clicked the button — stored for the audit trail only; the report uses the original branch).
* A reversal has no receipt number of its own. Receipt numbers count money received.
* `GET /students` returns a plain JSON array (as the brief's "list" suggests) with paging in the query
  (`page`, `pageSize`, default 50, maximum 200) and the total in the `X-Total-Count` header. `search`
  matches name or mobile, case-insensitively; `%` and `_` typed by the user are escaped.
* Numbers sent as strings (`"amount": "100"`) are accepted — this is ASP.NET Core's default for web
  APIs. I kept it rather than fight the framework; a non-numeric string is a 400.

---

## 7. Smaller assumptions

* **One student row = one admission.** The same person in two programs is two admissions with separate
  ledgers. The same mobile number cannot be admitted twice to the same program (`409`) — it is almost
  always a duplicate entry — but may be admitted to different programs.
* Mobile numbers are Bangladeshi: `01XXXXXXXXX`. `+88` / `88` prefixes, spaces and hyphens are accepted
  and normalised.
* A student must choose at least one course, all from the chosen program. A course sent twice counts once.
* Branch and program names are unique, compared without regard to case and extra spaces.
* Courses belong to exactly one program and are created with it (the brief has no "add course" endpoint,
  so there is none; the fee is the only thing that can change).
* A student is admitted at one branch but can pay at any branch. The daily collection belongs to the
  branch that **took the money**; the bonus due report belongs to the branch that **admitted** the student.
* A 100 % discount is allowed. Such a student has nothing to pay, and any payment is refused.
* A zero-amount payment is refused; so is a negative one.
* A reversal is allowed at any time and from any branch. There is no "undo reversal": to correct a wrong
  reversal, take the payment again (new receipt number).
* The UI is in English with Bangladeshi number grouping (`1,25,000`) and the ৳ sign.
* No authentication (the brief says so), therefore CORS is open by default. It can be restricted with
  `Cors__AllowedOrigins`.

---

## 8. Structure and tooling

* **One API project, organised in folders** (`Domain`, `Services`, `Infrastructure`, `Controllers`,
  `Contracts`). Eleven endpoints do not need four projects and a mediator; the rules live in small
  pure classes (`DiscountCalculator`, `ReceiptNumber`, `BangladeshTime`) that are unit-tested without a
  database.
* **EF Core with Npgsql**, but raw SQL for the two statements where the exact SQL *is* the design
  (`SELECT … FOR UPDATE` and the counter `UPDATE … RETURNING`).
* **Migrations run at start-up under a PostgreSQL advisory lock**, so several instances starting together
  do not migrate at the same time (verified with three replicas: one migrates, two report "up to date").
* **Tests run against real PostgreSQL and Redis** (Testcontainers), not an in-memory provider: row locks,
  triggers, constraints and time zones are the things under test. The concurrency tests start **two
  application instances** on the same database and fire requests at both.
* **.NET 8** (LTS) target with roll-forward, so it also runs where only a newer runtime is installed.
* Frontend: React 19 + TypeScript + Vite, TanStack Query for server state, Tailwind for styling, no
  component library — the handful of components needed (button, field, modal, table) are in
  `src/components/ui`.
* The backend URL of the frontend can be set at **build time** (`VITE_API_BASE_URL`) and at **run time**
  (`API_BASE_URL` in the container, served as `/config.js`), so one built image works in every environment.

---

## 9. Trade-offs I accepted

| Decision | What it costs | Why I accepted it |
| --- | --- | --- |
| Gap-free counter row per branch | Payments of one branch commit one at a time | It is what "no gaps" means. Measured ceiling is far above the stated load. |
| Pessimistic row lock per student | A hot student's requests queue | Correct by construction; queueing is the desired behaviour here. |
| Stored `total_paid` | Redundant data that could drift | Maintained in the same transaction, guarded by a `CHECK`, verified by the audit script. |
| Redis lock in front of the row lock | One extra round trip per payment, and a polling lock is not fair | Saves database connections under bursts; short wait, then the fair queue in PostgreSQL. |
| Triggers for immutability | Logic in the database, invisible from C# | Money history should not depend on every future code path being careful. |
| Report computed on every request | A branch-day is aggregated each time | Always correct; an index on `(branch_id, received_at)` makes it a range scan. |
| No paging on the daily report | A very busy day is one large response | The cashier needs the whole day to reconcile; a branch-day is bounded. |
| Migrations at start-up | Slower start, needs DDL rights | One command to run for the evaluator. See below for production. |

---

## 10. What I would change for production

1. **Authentication and authorisation.** Cashier logins; the branch comes from the user, not from a
   dropdown; only supervisors may reverse; who did what is stored on every payment and reversal.
2. **Day closing.** Once a branch closes a day, nothing may be back-dated into it; reversals stay possible
   (they land on the day they are made).
3. **Migrations as a deployment step** with a separate database role; the application role without DDL
   rights and without permission to disable the immutability triggers.
4. **Observability.** Structured logs with a correlation id, metrics (payment latency, lock wait, Redis
   fall-through rate, 4xx/5xx by code), tracing, and an alert on the `verify.sql` audit queries.
5. **Database operations.** PgBouncer or tuned pool sizes per instance, point-in-time recovery, a read
   replica for reports, partitioning `payments` by month when it grows.
6. **Redis** with replication/Sentinel. The design already tolerates losing it.
7. **Rate limiting and a request size limit** at the edge; CORS restricted to the real origin; HTTPS.
8. **Idempotency keys required** (not optional) for the three money endpoints, with a retention policy.
9. **Receipt printing** as a server-rendered PDF with a verification QR code, and an SMS to the student.
10. **Reports** as paged/CSV exports, and a nightly reconciliation job that runs the audit queries.
11. **A real load balancer with active health checks** on `/health/ready` (the nginx file in `deploy/`
    is only there to demonstrate several instances locally).

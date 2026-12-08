# AI usage

**Tool:** Claude Code (Anthropic), used as a coding agent in VS Code. No other AI tool was used.

## Where it was used

| Part | How AI was used |
| --- | --- |
| Reading the brief, design | Listing the rules, proposing the locking / receipt-number / Redis design and the alternatives rejected in `DECISIONS.md`. |
| Backend (`backend/`) | Entities, migrations, services, controllers, error handling. |
| Tests | Unit tests, the Testcontainers integration tests, the two-instance concurrency tests, the Redis-outage test. |
| Frontend (`frontend/`) | Components, screens, API client, formatting helpers and their tests. |
| Docker, load test | Dockerfiles, compose files, the k6 script and `verify.sql`. |
| Documentation | `README.md`, `DECISIONS.md` and this file. |

In short: most of the code was written by the AI. What was not delegated is the checking — everything
below was found by running the code (tests, a real browser, a load test), not by reading the AI's own
assurance that it worked.

## Where the AI was wrong, and how it was caught

1. **Validation errors lost their content type.** The controllers carried `[Produces("application/json")]`,
   which silently overrode `application/problem+json` on 400 responses. *Caught by:* five failing
   integration tests that assert the content type of every error. *Fix:* attribute removed.

2. **A wrong assumption about ASP.NET Core.** A test assumed `"amount": "100"` (a number sent as a
   string) is rejected. ASP.NET Core's web defaults accept it. *Caught by:* the failing test. *Fix:* kept
   the framework behaviour, documented it, and tested a really invalid value instead.

3. **An unfair Redis lock.** The first version waited up to 5 s for the per-student Redis lock, retrying
   at a fixed interval. Functionally correct — every test passed — but the first load test showed one
   request taking 5.6 s: a polled lock is not a queue, and an unlucky waiter can be overtaken again and
   again. *Caught by:* the k6 latency figures. *Fix:* wait at most 1.5 s with jittered back-off, then fall
   through to PostgreSQL's row lock, which is a fair queue.

4. **Every refused payment was logged as an "unhandled exception".** Expected rejections (422 over the
   due, 409 already reversed) were logged twice, once by ASP.NET Core's exception middleware at `fail`
   level with a full stack trace. *Caught by:* reading the container logs after the load test (7,000
   "errors" in a run where nothing went wrong). *Fix:* that logger is silenced; the application's own
   handler logs rejections as information and real failures as errors.

5. **502s from the demo load balancer.** The nginx config used for the three-instance run kept nginx's
   default passive health check. Replicas that refused connections for a second during start-up were
   marked failed, and a burst of connections got `502 no live upstreams`. *Caught by:* the load test's
   "unexpected responses must be zero" threshold, on a run started right after start-up. *Fix:*
   `max_fails=0`, with a note that production needs active health checks.

6. **A misleading latency threshold.** The first load test put all scenarios into one latency figure,
   including one where 20 cashiers deliberately queue for a single student. The p95 said more about the
   number of virtual users than about the system. *Caught by:* reviewing why the threshold flickered
   between runs. *Fix:* a separate steady-arrival-rate phase for latency, and saturation reported apart.

7. **A bug in the load test itself.** Mobile numbers were built by cutting a string, which dropped the
   student index, so the second admission was refused as a duplicate. *Caught by:* the script's own
   set-up check on the first run.

8. **UI details that only show on screen.** The ৳ sign rendered tiny because the UI font has no Bengali
   glyphs (fixed by adding a Bengali font to the stack); the modal registered its Escape handler twice;
   a success toast repeated what the receipt dialog already said. *Caught by:* screenshots from an
   automated browser run and a manual pass through every screen.

## What I take from it

The AI was reliable at producing code that is plausible and passes the tests it wrote for itself. The
mistakes above were all in places where *behaviour under real conditions* differs from what the code
looks like: framework defaults, fairness under contention, log volume, start-up timing. That is why the
repository has tests against a real PostgreSQL and Redis, concurrency tests across two instances, and a
load test that audits the ledger afterwards — those are what I trust, not the generated code by itself.

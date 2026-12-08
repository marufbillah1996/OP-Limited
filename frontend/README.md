# FeeLedger UI

React 19 + TypeScript + Vite + Tailwind CSS. See the [root README](../README.md) for how to run the whole system.

```bash
npm install
npm run dev      # http://localhost:5173, talks to the backend at VITE_API_BASE_URL (default http://localhost:8080)
npm test         # unit tests (Vitest)
npm run lint     # oxlint
npm run build    # type-check + production build into dist/
```

## Where things are

| Path | What lives there |
| --- | --- |
| `src/lib/api.ts` | The only place that calls the backend. Turns every failure into an `ApiError` with a message a cashier can read. |
| `src/lib/format.ts` | Money and date formatting. Every date/time is rendered in `Asia/Dhaka`, whatever the computer's time zone. |
| `src/lib/discount.ts` | Fee preview on the admission form (mirrors the backend calculation; the server's figures are the ones saved). |
| `src/hooks/useGuardedSubmit.ts` | Double-click protection + `Idempotency-Key` handling for every "money" button. |
| `src/context/` | Selected branch (remembered in `localStorage`) and toast notifications. |
| `src/components/ui/` | Small design-system components: button, form fields, card, table, modal, alerts. |
| `src/pages/` | One file per screen: students, admission, student details, daily collection, due report, setup. |

## Backend URL

- **Development / build time:** `VITE_API_BASE_URL` in `.env` (copy `.env.example`).
- **Docker image / run time:** the `API_BASE_URL` environment variable of the container. nginx serves it to the
  browser as `/config.js`, so the same image works against any backend without a rebuild.

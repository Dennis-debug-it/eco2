# Ecosys Finance: web app

React 19, TypeScript, Tailwind 4 and TanStack Query, built with Vite. It talks only to the REST API in [`backend/`](../backend/README.md).

## Run locally

Start the API on port 8080 (`docker compose up -d --build` from the repository root, or `dotnet run` in `backend/` with `ASPNETCORE_URLS=http://localhost:8080`), then:

```bash
npm install
```

```bash
npm run dev
```

Open http://localhost:5173. Vite proxies `/api` and `/dev` to `ECOSYS_API_URL` (default http://localhost:8080).

Sign in with any user name. The Development API's `/dev/token` issues a token with every permission. The tenant field keeps the same books between sessions; a new tenant starts empty. Create a company from the Kenyan chart template, and it opens with its first fiscal year.

## Check

```bash
npm run typecheck
```

```bash
npm test
```

```bash
npm run build
```

CI runs all three on every change under `frontend/`.

## What it covers

| Area | Screens |
|---|---|
| General ledger | Chart of accounts and account ledgers, journals with submit, approve, return and reverse |
| Receivables and payables | Customers and suppliers with statements; invoices, bills and credit notes; receipts and payments with allocations |
| Cash and banking | Bank and cash accounts, statement import, auto-match, matching or booking each line, reconciliation; M-Pesa endpoints and the review queue |
| Reports | Trial balance, profit and loss, balance sheet, ageing with control account reconciliation. Reports print cleanly from the browser. |
| Setup | Periods, KRA eTIMS settings and submissions, data migration imports |

Buttons for actions the user's token does not permit are hidden; the API enforces the same permissions.

## Layout

| Folder | Contents |
|---|---|
| `src/api` | Fetch client (problem responses become `ApiError`), API types and query hooks |
| `src/auth` | Session: the access token in session storage, its claims and permissions |
| `src/components` | Form controls, tables, account and party pickers, the journal lines editor, the company layout |
| `src/pages` | One file per area |
| `src/lib` | Formatting: money in minor units, dates in Africa/Nairobi |

## Production

The Docker image (`frontend/Dockerfile`, built from the repository root) serves the built app from Nginx, with the API behind `/api`. In production the access token comes from Ecosys authentication (OpenID Connect). The sign-in redirect is not built yet: the app currently signs in only through the Development token endpoint.

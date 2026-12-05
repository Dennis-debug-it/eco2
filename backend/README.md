# Ecosys Finance: back end

ASP.NET Core 10 REST API with EF Core 10 and PostgreSQL 16. This first slice is the platform core and general ledger: companies, branches, currencies and rates, chart of accounts, fiscal years and periods, journals with maker-checker approval, the posting engine, reversals, the trial balance, account ledgers and the audit trail.

Design decisions are recorded in [docs/decisions.md](../docs/decisions.md).

## Projects

| Project | Role |
|---|---|
| `src/Ecosys.Finance.Domain` | Entities and accounting rules. No database or web dependencies. |
| `src/Ecosys.Finance.Infrastructure` | EF Core context, migrations, services, posting engine, reports. |
| `src/Ecosys.Finance.Api` | Controllers, authentication, permissions, error mapping. |
| `tests/Ecosys.Finance.Domain.Tests` | Unit tests of the accounting rules. |
| `tests/Ecosys.Finance.IntegrationTests` | The API in memory against a real PostgreSQL database. |

## Run locally

You need the .NET 10 SDK and PostgreSQL 16, or Docker.

With Docker, from the repository root:

```bash
docker compose up -d --build
```

Without Docker, with PostgreSQL on localhost:5432 (user `postgres`, password `postgres`):

```bash
dotnet run --project src/Ecosys.Finance.Api
```

In Development the API applies migrations on startup and serves the OpenAPI document at `/openapi/v1.json`.

## Test

The integration tests create a temporary database per test class and drop it afterwards. They connect to localhost as `postgres` unless `ECOSYS_TEST_DB` says otherwise.

```bash
dotnet test
```

## Try it

The Development environment has a token endpoint. Use it in place of Ecosys authentication. Through Docker the base URL is http://localhost:8080; with `dotnet run` it is http://localhost:5219.

```bash
curl -s -X POST http://localhost:8080/dev/token -H 'content-type: application/json' -d '{"tenantId":"7d0c6a52-9a59-4a8e-9a43-5c1d3f2b8e11","userId":"dev@example.test"}'
```

Send the returned `access_token` as `Authorization: Bearer <token>`. By default the token carries every permission. Pass `"permissions": [...]` to try narrower roles.

## Authentication and permissions

In production, set `Auth:Authority` to the Ecosys authentication server (OpenID Connect). Tokens must carry:

- `sub`: the user
- `tenant_id`: the tenant, as a UUID. Every query and write is scoped to it.
- `permission`: one claim per permission. `finance.*` grants them all.

| Permission | Allows |
|---|---|
| `finance.ledger.view` | Read companies, accounts, journals and reports |
| `finance.setup.manage` | Companies, branches, exchange rates, fiscal years |
| `finance.accounts.manage` | Chart of accounts |
| `finance.journals.create` | Create, edit, submit and delete draft journals |
| `finance.journals.approve` | Post or return submitted journals |
| `finance.journals.reverse` | Reverse posted journals |
| `finance.periods.close` | Close periods |
| `finance.periods.reopen` | Reopen periods |
| `finance.postings.system` | Use the posting API (for integrations) |
| `finance.audit.view` | Read the audit trail |

## API

All routes are under `/api/v1`. Company routes are under `/api/v1/companies/{companyId}`.

| Method and route | Purpose |
|---|---|
| `GET /currencies` | Currencies and their decimal places |
| `GET, POST /companies`; `GET, PUT /companies/{id}` | Companies. `PUT` also sets the rounding account. |
| `GET, POST …/branches`; `PUT …/branches/{id}` | Branches |
| `GET, POST …/exchange-rates` | Stored rates into the base currency |
| `GET, POST …/accounts`; `GET, PUT …/accounts/{id}` | Chart of accounts |
| `GET …/accounts/{id}/ledger?from=&to=` | Account postings with running balance |
| `GET, POST …/fiscal-years` | Fiscal years, created with monthly periods |
| `POST …/periods/{id}/close`, `…/reopen`; `GET …/history` | Period control |
| `GET, POST …/journals`; `GET, PUT, DELETE …/journals/{id}` | Manual journals |
| `POST …/journals/{id}/submit`, `/return`, `/post`, `/reverse` | Approval and reversal |
| `POST …/postings` | Posting API for sub-ledgers and Ecosys products. Idempotent by `idempotencyKey`. |
| `GET …/reports/trial-balance?asOf=&from=` | Trial balance |
| `GET /audit?entityType=&entityId=` | Audit trail |

Errors are RFC 9457 problem responses with a stable `code`, such as `unbalanced`, `period_closed`, `segregation_of_duties`, `control_account` or `idempotency_key_reused`.

### Posting from another Ecosys product

```json
POST /api/v1/companies/{companyId}/postings
{
  "idempotencyKey": "hrmis-payroll-2026-11",
  "sourceSystem": "HRMIS",
  "sourceReference": "PAYRUN-2026-11",
  "entryDate": "2026-11-30",
  "description": "November payroll",
  "lines": [
    { "accountId": "…", "debit": 1250000, "credit": 0 },
    { "accountId": "…", "debit": 0, "credit": 1250000 }
  ]
}
```

The first call returns `201 Created`. A retry with the same key and content returns `200 OK` with the same journal. The same key with different content returns `409 idempotency_key_reused`. A line without `currencyCode` is in the base currency. A foreign-currency line without `exchangeRate` uses the stored rate for the entry date.

## Migrations

```bash
dotnet tool restore
dotnet ef migrations add <Name> --project src/Ecosys.Finance.Infrastructure --startup-project src/Ecosys.Finance.Api --output-dir Persistence/Migrations
```

CI fails if the model has changes without a migration.

# Non-functional requirements

The plan asks for a stated target for each item before build. These are the targets. Each one has a way to measure it, and where possible a measured baseline.

**Baseline conditions:**

- The API ran as a Release build on 4 vCPU against PostgreSQL 16 on the same machine. Rate limits were off for the run.
- There were 8 concurrent clients.
- The company used the Kenyan SME chart and had 6,200 journal lines.
- Measured on 5 December 2026 with [`deploy/perf/baseline.py`](../deploy/perf/baseline.py).

Numbers from short runs straight after the API starts include JIT warm-up and are noisier. Use at least 3,000 postings when comparing against targets.

The baseline proves the code paths are cheap. It does not prove behaviour at the volume targets. Running the same script against a copy loaded to the peak volumes below is a go-live gate (see "Before go-live").

## Performance

These are server-side response times at the 95th percentile, at the peak volumes below.

| Operation | Target (p95) | Baseline | Notes |
|---|---|---|---|
| Post a journal through `POST /postings` | 300 ms | 151 ms (p50 68 ms, p99 229 ms) | Includes the gap-free number lock, the balance check and the audit trail. |
| Create and post a sales invoice | 500 ms | 62 ms (p50 52 ms) | Without eTIMS: signing happens in the outbox, not in the request. |
| Trial balance, profit and loss, balance sheet | 2 s | 12 ms median, 115 ms worst | One company, one year. |
| Receivables or payables ageing | 2 s | 11 ms median, 71 ms worst | |
| Account ledger, one month | 1 s | 14 ms median, 64 ms worst | Full year: 26 ms median. |
| PDF or Excel export of a report or document | 10 s | not yet measured | Limited to 30 a minute per user (heavy rate limit). |
| Consolidation of a group, one period | 30 s | not yet measured | Enterprise. |
| Assistant answer | 60 s | depends on the Claude API | Up to 8 lookups; the HTTP client times out at 5 minutes. |

**Throughput:**

- Target: at least 50 postings a second for one installation, sustained over 10 minutes. This covers month-end integration bursts.
- Baseline: 101 a second sustained, from 3,000 postings in 29.8 s.

**Web app:**

- The initial JavaScript must be 200 kB gzip or less. It is 158 kB today; the other screens load on first visit.
- Largest Contentful Paint within 2.5 s on a 4G connection for the dashboard.

## Data volumes

| | Expected | Peak (design and test target) |
|---|---|---|
| Companies per tenant | 1 to 10 | 50 |
| Users per tenant | up to 50 | 300 |
| Journal lines per company per month | 20,000 | 200,000 |
| Journal lines per company per year | 240,000 | 2.4 million |
| Sales and purchase documents per company per month | 2,000 | 20,000 |
| M-Pesa callbacks per installation per day | 5,000 | 50,000 |
| Attachments per company per year | 10,000 (10 MB each at most) | 100,000 |
| Tenants per installation (shared database) | 100 | 500 |

Reports read from indexed journal lines and do not keep summary tables. If the peak test shows reports above target, the first step is monthly balance snapshots per account and dimension, refreshed when a period closes. The ledger design allows this without changing posted data.

## Availability and recovery

| | Target |
|---|---|
| Uptime | 99.5% a month, excluding announced maintenance. Business hours (07:00 to 20:00 EAT, Monday to Saturday) aim for 99.9%. |
| Maintenance window | Sunday 22:00 to 02:00 EAT. Announced 72 hours ahead. Urgent security fixes may be applied at any time, with notice. |
| Recovery point objective (RPO) | 15 minutes: continuous WAL archiving with point-in-time recovery. Nightly logical backups are the second line, with an RPO of 24 hours on their own. |
| Recovery time objective (RTO) | 1 hour to restore the database in the same region. 4 hours to restore service in another region after losing the primary. |
| Backup retention | 35 days of nightly backups, 12 month-end backups, and 7 year-end backups (as long as records are kept, see compliance.md). |
| Restore testing | Weekly, automatically (`deploy/backup/restore-test.sh`). A full disaster recovery drill once a quarter. |

**Why these figures:**

- The RPO is set by what the business can re-key. Fifteen minutes of postings is recoverable from source documents and integration retries: the inbox and the posting API are idempotent, so replayed events do not double-post.
- The RTO is set by month-end and VAT deadlines. A day's outage near the 20th (the VAT due date) is a filing risk; a few hours is not.

**Measured:**

- The restore test of the smoke-test database took 2 s to restore and check.
- The quarterly drill on 5 December 2026 restored a backup to a new database and started the API against it. Reports balanced, and tenant isolation held. See [operations.md](operations.md#drill-log).
- Production-sized restore times are recorded by the weekly restore test. Size the RTO against those, not against this.

## API

- **Versioned:** every endpoint is under `/api/v1`.
  - Additive changes (new endpoints, new optional fields, new enum values) happen within v1. Clients must ignore fields they do not know.
  - Breaking changes go to `/api/v2`. v1 keeps running for at least 12 months after v2 is released.
- **Documented:** an OpenAPI 3 description at `/openapi/v1.json` (Development), and the endpoint tables in [backend/README.md](../backend/README.md#api).
- **Authenticated:** OAuth 2.0 bearer tokens from Ecosys authentication.
  - The web app uses Authorization Code with PKCE.
  - Integrations use client credentials with the `finance.postings.system` permission.
- **Rate limited:** limits are per minute, and refusals are `429` with `Retry-After`. All are configurable under `RateLimiting`.

  | Who | Limit |
  |---|---|
  | One user of one tenant | 600 requests |
  | One whole tenant | 3,000 requests |
  | Exports, imports, consolidation and assistant questions | 30 requests a user |
  | Anonymous callers, per address | 300 requests |

- **Idempotent:**
  - Postings and integration events carry an idempotency key. A replay returns the original result.
  - A replay with a different body is refused with `409`.

## Security

- **Encryption in transit:** TLS 1.2 or later everywhere (`deploy/nginx/tls.conf.example`), with HSTS.
- **Encryption at rest:** the database volume and backups are encrypted, either by the platform's volume encryption or by `BACKUP_GPG_RECIPIENT` for off-site copies.
- **Tenant isolation:** PostgreSQL row-level security is forced on every tenant table, and the API connects as a role that cannot bypass it. The weekly restore test checks that this is still true.
- **Immutable records:** posted journals and the audit trail are immutable in the database itself, not only in the application. The only exception is erasing personal data for a data subject request (see [compliance.md](compliance.md#data-subject-rights)).
- **Secrets:** signing keys, database passwords, SMTP credentials, the eTIMS key and the assistant API key come from the environment or a secret store. None are in configuration files or the repository.

## Before go-live

1. **Volume test:**
   - Load a copy to the peak volumes above: 50 companies, 2.4 million lines a year, 300 users.
   - Run `deploy/perf/baseline.py` against it with 16 clients.
   - Record the results in this file. Fix anything over target first.
2. **Recovery in production:** switch on WAL archiving and point-in-time recovery, and prove a recovery to a chosen time.
3. **Backup schedule:** run the nightly backup and the weekly restore test on the production schedule for two weeks, with alerts on failure.
4. **Recovery drill:** run the quarterly drill once on production infrastructure and record the measured RTO.

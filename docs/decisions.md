# Design decisions

The code takes a position on several of the plan's open decisions, because the general ledger could not be built without one. Each is marked **Adopted in code**: confirm it, or change it now while there is no production data.

## 1. Money handling

**Adopted in code.** Amounts are C# `decimal`, stored as `numeric(19,4)`. Exchange rates are `numeric(18,8)`. Floating point is never used.

- Each amount must have no more decimal places than its currency allows (KES 2, UGX 0). The API refuses extra decimals rather than silently rounding.
- Conversion to base currency rounds half away from zero, to the base currency's decimal places.
- When conversion rounding leaves a journal out of balance by at most one minor unit per foreign-currency line, the posting engine adds a line to the company's rounding account. A larger difference is refused.

## 2. Multi-currency

**Adopted in code: in the data model from the start.** Every journal line stores its transaction currency, exchange rate, transaction amount and base-currency amount. Balancing is checked in base currency. Stored rates are looked up by date (the latest rate on or before the entry date); a caller may send its own rate on a line.

Not built yet: revaluation of open foreign-currency balances.

## 3. Tenant isolation

**Adopted in code: shared database, `tenant_id` on every table, enforced by the application.**

- The tenant comes only from the signed access token (`tenant_id` claim).
- EF Core global query filters scope every query to the current tenant.
- On save, new rows are stamped with the tenant, and writes to another tenant's rows are refused.

**Planned:** PostgreSQL row-level security as a second layer, so a missed filter or a raw SQL query cannot cross tenants. A separate database per tenant remains possible for large clients, because the connection string is per deployment.

## 4. Journal numbering

**Adopted in code: gap-free, assigned at posting.** One counter row per company, series and fiscal year (`number_series`). The posting transaction takes the next number with `UPDATE … RETURNING`, which holds a row lock until commit. A failed posting rolls the number back, so there are no gaps. Drafts have no number. Format: `JV-FY2026-000001`.

Concurrent postings in one company queue briefly on that row. This is the cost of gap-free numbering, and the integration tests show 25 concurrent postings receiving numbers 1 to 25.

## 5. Immutability and integrity

**Adopted in code, enforced twice.**

| Rule | Application | Database |
|---|---|---|
| Posted journals and their lines never change or get deleted | Domain refuses edits; `SaveChanges` refuses changes to posted rows | `BEFORE UPDATE OR DELETE` triggers |
| Every posted journal balances and has at least two lines | Domain check at submission and posting | Deferred constraint trigger, checked at commit |
| Each line has exactly one positive side | Domain validation | Check constraint |
| Audit entries and period history are append-only | `SaveChanges` refuses changes | Triggers |
| A journal is reversed at most once | Checked before reversing | Unique index |

## 6. Approval and segregation of duties

**Adopted in code.** Manual journals go Draft → Submitted → Posted. The approver who posts must be a different user from the creator. System journals (from sub-ledgers and integrations) post directly through the posting API and are idempotent by key. Reversals post directly but need their own permission.

Not built yet: approval limits by value, and delegated approvals.

## 7. Control accounts

**Adopted in code.** An account flagged as a control account (receivables, payables and so on) refuses manual journals and accepts only system journals, so its sub-ledger stays reconcilable.

## 8. Periods

**Adopted in code.** A fiscal year is split into calendar-month periods. Posting needs an open period covering the entry date. Closing a period is refused while journals dated in it await approval. Reopening needs a reason and its own permission, and every close and reopen is recorded. A posting holds a share lock on its period row, so a close waits for postings in progress.

Not built yet: year-end close to retained earnings, and sub-ledger close order (no sub-ledgers exist yet).

## Still open

These plan decisions are not touched by the code so far: reporting framework (IFRS or IFRS for SMEs), master data ownership, inventory valuation, data migration scope, consolidation, expense claims.

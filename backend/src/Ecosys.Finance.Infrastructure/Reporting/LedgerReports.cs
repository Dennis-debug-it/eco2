using Ecosys.Finance.Domain.Common;
using Ecosys.Finance.Domain.Journals;
using Ecosys.Finance.Domain.Ledger;
using Ecosys.Finance.Infrastructure.Persistence;
using Ecosys.Finance.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace Ecosys.Finance.Infrastructure.Reporting;

public sealed record TrialBalanceRow(
    Guid AccountId,
    string Code,
    string Name,
    AccountType Type,
    decimal PeriodDebit,
    decimal PeriodCredit,
    decimal Debit,
    decimal Credit);

/// <summary>
/// Trial balance in base currency. Debit and Credit show each account's closing balance on its side;
/// PeriodDebit and PeriodCredit show movements between From and AsOf.
/// </summary>
public sealed record TrialBalance(
    Guid CompanyId,
    string Currency,
    DateOnly? From,
    DateOnly AsOf,
    IReadOnlyList<TrialBalanceRow> Rows,
    decimal TotalDebit,
    decimal TotalCredit)
{
    public bool IsBalanced => TotalDebit == TotalCredit;
}

public sealed record LedgerLine(
    Guid JournalId,
    string? JournalNumber,
    DateOnly EntryDate,
    JournalType JournalType,
    string Description,
    string? Reference,
    string? SourceSystem,
    string? SourceReference,
    string CurrencyCode,
    decimal ExchangeRate,
    decimal Debit,
    decimal Credit,
    decimal BaseDebit,
    decimal BaseCredit,
    decimal RunningBalance);

/// <summary>An account's postings with running balance: the drill-down from the trial balance to source journals.</summary>
public sealed record AccountLedger(
    Guid AccountId,
    string Code,
    string Name,
    string Currency,
    DateOnly From,
    DateOnly To,
    decimal OpeningBalance,
    IReadOnlyList<LedgerLine> Lines,
    decimal ClosingBalance);

public sealed class LedgerReports(FinanceDbContext db, CompanyContext companies)
{
    public const int MaxLedgerLines = 5000;

    public async Task<TrialBalance> TrialBalanceAsync(Guid companyId, DateOnly asOf, DateOnly? from, CancellationToken ct)
    {
        var company = await companies.GetAsync(companyId, ct);
        if (from > asOf)
            throw new DomainException("validation", "The start date must not be after the as-of date.");

        var postedLines =
            from line in db.JournalLines
            join journal in db.JournalEntries on line.JournalEntryId equals journal.Id
            where journal.CompanyId == companyId && journal.Status == JournalStatus.Posted && journal.EntryDate <= asOf
            select new { line.AccountId, journal.EntryDate, line.BaseDebit, line.BaseCredit };

        var totals = await postedLines
            .GroupBy(l => l.AccountId)
            .Select(g => new
            {
                AccountId = g.Key,
                Debit = g.Sum(l => l.BaseDebit),
                Credit = g.Sum(l => l.BaseCredit),
                PeriodDebit = g.Sum(l => from == null || l.EntryDate >= from ? l.BaseDebit : 0m),
                PeriodCredit = g.Sum(l => from == null || l.EntryDate >= from ? l.BaseCredit : 0m),
            })
            .ToListAsync(ct);

        var accountIds = totals.Select(t => t.AccountId).ToList();
        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => accountIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, ct);

        var rows = totals
            .Select(t =>
            {
                var account = accounts[t.AccountId];
                var net = t.Debit - t.Credit;
                return new TrialBalanceRow(account.Id, account.Code, account.Name, account.Type,
                    t.PeriodDebit, t.PeriodCredit, net > 0 ? net : 0m, net < 0 ? -net : 0m);
            })
            .Where(r => r.Debit != 0 || r.Credit != 0 || r.PeriodDebit != 0 || r.PeriodCredit != 0)
            .OrderBy(r => r.Code, StringComparer.Ordinal)
            .ToList();

        return new TrialBalance(companyId, company.BaseCurrency, from, asOf, rows, rows.Sum(r => r.Debit), rows.Sum(r => r.Credit));
    }

    public async Task<AccountLedger> AccountLedgerAsync(Guid companyId, Guid accountId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var company = await companies.GetAsync(companyId, ct);
        if (from > to)
            throw new DomainException("validation", "The start date must not be after the end date.");
        var account = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.Id == accountId && a.CompanyId == companyId, ct)
            ?? throw new NotFoundException("Account", accountId);

        var posted =
            from line in db.JournalLines
            join journal in db.JournalEntries on line.JournalEntryId equals journal.Id
            where line.AccountId == accountId && journal.CompanyId == companyId && journal.Status == JournalStatus.Posted
            select new { line, journal };

        var opening = await posted
            .Where(x => x.journal.EntryDate < from)
            .SumAsync(x => x.line.BaseDebit - x.line.BaseCredit, ct);

        var rows = await posted
            .Where(x => x.journal.EntryDate >= from && x.journal.EntryDate <= to)
            .OrderBy(x => x.journal.EntryDate).ThenBy(x => x.journal.Number).ThenBy(x => x.line.LineNumber)
            .Take(MaxLedgerLines + 1)
            .Select(x => new
            {
                x.journal.Id, x.journal.Number, x.journal.EntryDate, x.journal.Type, x.journal.Description, x.journal.Reference,
                x.journal.SourceSystem, x.journal.SourceReference,
                x.line.CurrencyCode, x.line.ExchangeRate, x.line.Debit, x.line.Credit, x.line.BaseDebit, x.line.BaseCredit,
                LineDescription = x.line.Description,
            })
            .ToListAsync(ct);
        if (rows.Count > MaxLedgerLines)
            throw new DomainException("too_many_lines", $"More than {MaxLedgerLines} postings in this range. Narrow the dates.");

        var running = opening;
        var lines = rows.Select(r =>
        {
            running += r.BaseDebit - r.BaseCredit;
            return new LedgerLine(r.Id, r.Number, r.EntryDate, r.Type, r.LineDescription ?? r.Description, r.Reference,
                r.SourceSystem, r.SourceReference, r.CurrencyCode, r.ExchangeRate, r.Debit, r.Credit, r.BaseDebit, r.BaseCredit, running);
        }).ToList();

        return new AccountLedger(account.Id, account.Code, account.Name, company.BaseCurrency, from, to, opening, lines, running);
    }
}

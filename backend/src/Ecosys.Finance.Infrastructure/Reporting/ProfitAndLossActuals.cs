using Ecosys.Finance.Domain.Journals;
using Ecosys.Finance.Domain.Ledger;
using Ecosys.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Ecosys.Finance.Infrastructure.Reporting;

/// <summary>A posted income or expense amount, positive in the account's normal direction.</summary>
public sealed record ActualRow(Guid AccountId, AccountType Type, Guid? BranchId, Guid? CostCentreId, Guid? DepartmentId, Guid? ProjectId, DateOnly Date, decimal Amount);

internal static class ProfitAndLossActuals
{
    /// <summary>
    /// Income and expense lines posted between the dates, leaving out year-end closing journals (and reversals of them),
    /// which would otherwise cancel the year's results.
    /// </summary>
    public static async Task<List<ActualRow>> QueryAsync(FinanceDbContext db, Guid companyId, DateOnly start, DateOnly end, CancellationToken ct,
        ResolvedLineFilter? filter = null)
    {
        var lines = (filter ?? ResolvedLineFilter.None).Apply(db.JournalLines.AsNoTracking());
        var rows = await (
                from line in lines
                join journal in db.JournalEntries on line.JournalEntryId equals journal.Id
                join account in db.Accounts on line.AccountId equals account.Id
                where line.CompanyId == companyId && journal.CompanyId == companyId && journal.Status == JournalStatus.Posted && journal.EntryDate >= start && line.EntryDate >= start && journal.EntryDate <= end && line.EntryDate <= end
                      && journal.Type != JournalType.Closing
                      && !(journal.Type == JournalType.Reversal && db.JournalEntries.Any(c => c.Id == journal.ReversesJournalId && c.Type == JournalType.Closing))
                      && (account.Type == AccountType.Revenue || account.Type == AccountType.Expense)
                select new { line.AccountId, account.Type, line.BranchId, line.CostCentreId, line.DepartmentId, line.ProjectId, journal.EntryDate, Net = line.BaseDebit - line.BaseCredit })
            .ToListAsync(ct);
        return rows.Select(r => new ActualRow(r.AccountId, r.Type, r.BranchId, r.CostCentreId, r.DepartmentId, r.ProjectId, r.EntryDate,
            r.Type.IsDebitNormal() ? r.Net : -r.Net)).ToList();
    }
}

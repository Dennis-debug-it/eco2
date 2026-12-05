using Ecosys.Finance.Domain.Common;
using Ecosys.Finance.Domain.Journals;
using Ecosys.Finance.Domain.Ledger;
using Ecosys.Finance.Infrastructure.Persistence;
using Ecosys.Finance.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace Ecosys.Finance.Infrastructure.Reporting;

public sealed record StatementLine(Guid AccountId, string Code, string Name, decimal Amount);

public sealed record StatementSection(AccountCategory Category, string Title, IReadOnlyList<StatementLine> Lines, decimal Total);

public sealed record Subtotal(string Title, decimal Amount);

/// <summary>Profit and loss by function of expense (IAS 1.103, IFRS for SMEs 5.11(b)). Amounts are positive as presented.</summary>
public sealed record ProfitAndLoss(
    Guid CompanyId,
    string Currency,
    DateOnly From,
    DateOnly To,
    IReadOnlyList<StatementSection> Sections,
    decimal GrossProfit,
    decimal OperatingProfit,
    decimal ProfitBeforeTax,
    decimal ProfitForPeriod);

/// <summary>Statement of financial position, current and non-current split (IAS 1.60).</summary>
public sealed record BalanceSheet(
    Guid CompanyId,
    string Currency,
    DateOnly AsOf,
    IReadOnlyList<StatementSection> Assets,
    IReadOnlyList<StatementSection> Liabilities,
    IReadOnlyList<StatementSection> Equity,
    decimal UnclosedProfit,
    decimal TotalAssets,
    decimal TotalLiabilities,
    decimal TotalEquity)
{
    public bool IsBalanced => TotalAssets == TotalLiabilities + TotalEquity;
}

public sealed class FinancialStatements(FinanceDbContext db, CompanyContext companies)
{
    private static readonly (AccountCategory Category, string Title)[] ProfitAndLossOrder =
    [
        (AccountCategory.Revenue, "Revenue"),
        (AccountCategory.CostOfSales, "Cost of sales"),
        (AccountCategory.OtherIncome, "Other income"),
        (AccountCategory.OperatingExpense, "Operating expenses"),
        (AccountCategory.FinanceCost, "Finance costs"),
        (AccountCategory.IncomeTaxExpense, "Income tax expense"),
    ];

    private static readonly (AccountCategory Category, string Title)[] AssetOrder =
    [
        (AccountCategory.PropertyPlantEquipment, "Property, plant and equipment"),
        (AccountCategory.IntangibleAsset, "Intangible assets"),
        (AccountCategory.OtherNonCurrentAsset, "Other non-current assets"),
        (AccountCategory.Inventory, "Inventories"),
        (AccountCategory.Receivables, "Trade and other receivables"),
        (AccountCategory.OtherCurrentAsset, "Other current assets"),
        (AccountCategory.CashAndBank, "Cash and cash equivalents"),
    ];

    private static readonly (AccountCategory Category, string Title)[] LiabilityOrder =
    [
        (AccountCategory.Borrowings, "Borrowings"),
        (AccountCategory.OtherNonCurrentLiability, "Other non-current liabilities"),
        (AccountCategory.Payables, "Trade and other payables"),
        (AccountCategory.TaxLiability, "Tax liabilities"),
        (AccountCategory.OtherCurrentLiability, "Other current liabilities"),
    ];

    private static readonly (AccountCategory Category, string Title)[] EquityOrder =
    [
        (AccountCategory.ShareCapital, "Share capital"),
        (AccountCategory.RetainedEarnings, "Retained earnings"),
        (AccountCategory.OtherEquity, "Other equity"),
    ];

    public async Task<ProfitAndLoss> ProfitAndLossAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var company = await companies.GetAsync(companyId, ct);
        if (from > to) throw new DomainException("validation", "The start date must not be after the end date.");

        // Year-end closing journals, and reversals of them, move profit to equity; they are not performance.
        var balances = await BalancesAsync(companyId, from, to, excludeClosing: true, ct);
        var accounts = await AccountsAsync(companyId, balances.Keys, ct);

        var sections = ProfitAndLossOrder.Select(o =>
        {
            // Income is presented positive as a credit, expenses positive as a debit.
            var sign = o.Category.TypeOf() == AccountType.Revenue ? -1m : 1m;
            return Section(o.Category, o.Title, accounts, balances, sign);
        }).ToList();

        decimal T(AccountCategory c) => sections.Single(s => s.Category == c).Total;
        var gross = T(AccountCategory.Revenue) - T(AccountCategory.CostOfSales);
        var operating = gross + T(AccountCategory.OtherIncome) - T(AccountCategory.OperatingExpense);
        var beforeTax = operating - T(AccountCategory.FinanceCost);
        var profit = beforeTax - T(AccountCategory.IncomeTaxExpense);
        return new ProfitAndLoss(companyId, company.BaseCurrency, from, to, sections, gross, operating, beforeTax, profit);
    }

    public async Task<BalanceSheet> BalanceSheetAsync(Guid companyId, DateOnly asOf, CancellationToken ct)
    {
        var company = await companies.GetAsync(companyId, ct);
        var balances = await BalancesAsync(companyId, null, asOf, excludeClosing: false, ct);
        var accounts = await AccountsAsync(companyId, balances.Keys, ct);

        var assets = AssetOrder.Select(o => Section(o.Category, o.Title, accounts, balances, 1m)).ToList();
        var liabilities = LiabilityOrder.Select(o => Section(o.Category, o.Title, accounts, balances, -1m)).ToList();
        var equity = EquityOrder.Select(o => Section(o.Category, o.Title, accounts, balances, -1m)).ToList();

        // Revenue and expense balances not yet closed to retained earnings: the profit of open years.
        var unclosed = -balances.Where(b => accounts[b.Key].Type is AccountType.Revenue or AccountType.Expense).Sum(b => b.Value);

        var totalAssets = assets.Sum(s => s.Total);
        var totalLiabilities = liabilities.Sum(s => s.Total);
        var totalEquity = equity.Sum(s => s.Total) + unclosed;
        return new BalanceSheet(companyId, company.BaseCurrency, asOf, assets, liabilities, equity, unclosed, totalAssets, totalLiabilities, totalEquity);
    }

    /// <summary>Net base-currency balance (debit minus credit) per account over posted journals.</summary>
    internal async Task<Dictionary<Guid, decimal>> BalancesAsync(Guid companyId, DateOnly? from, DateOnly to, bool excludeClosing, CancellationToken ct)
    {
        var journals = db.JournalEntries.Where(j => j.CompanyId == companyId && j.Status == JournalStatus.Posted && j.EntryDate <= to);
        if (from is { } f) journals = journals.Where(j => j.EntryDate >= f);
        if (excludeClosing)
        {
            journals = journals.Where(j => j.Type != JournalType.Closing
                && !(j.Type == JournalType.Reversal && db.JournalEntries.Any(c => c.Id == j.ReversesJournalId && c.Type == JournalType.Closing)));
        }

        return await (
                from line in db.JournalLines
                join journal in journals on line.JournalEntryId equals journal.Id
                group line by line.AccountId into g
                select new { AccountId = g.Key, Net = g.Sum(l => l.BaseDebit - l.BaseCredit) })
            .ToDictionaryAsync(x => x.AccountId, x => x.Net, ct);
    }

    private async Task<Dictionary<Guid, Account>> AccountsAsync(Guid companyId, IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.ToList();
        return await db.Accounts.AsNoTracking().Where(a => a.CompanyId == companyId && list.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
    }

    private static StatementSection Section(AccountCategory category, string title, Dictionary<Guid, Account> accounts, Dictionary<Guid, decimal> balances, decimal sign)
    {
        var lines = balances
            .Where(b => accounts[b.Key].Category == category && b.Value != 0)
            .Select(b => new StatementLine(b.Key, accounts[b.Key].Code, accounts[b.Key].Name, sign * b.Value))
            .OrderBy(l => l.Code, StringComparer.Ordinal)
            .ToList();
        return new StatementSection(category, title, lines, lines.Sum(l => l.Amount));
    }
}

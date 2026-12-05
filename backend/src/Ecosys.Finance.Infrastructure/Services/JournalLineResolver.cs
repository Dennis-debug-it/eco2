using Ecosys.Finance.Domain.Common;
using Ecosys.Finance.Domain.Journals;
using Ecosys.Finance.Domain.Setup;
using Ecosys.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Ecosys.Finance.Infrastructure.Services;

/// <summary>
/// Turns client line requests into domain line specs: fills in currency and exchange rate,
/// and checks that every account and branch belongs to the company and can take the posting.
/// </summary>
public sealed class JournalLineResolver(FinanceDbContext db)
{
    public const int MaxLines = 1000;

    public async Task<List<JournalLineSpec>> ResolveAsync(
        Company company, DateOnly entryDate, IReadOnlyList<JournalLineRequest>? lines, JournalType type, CancellationToken ct)
    {
        if (lines is null || lines.Count < 2)
            throw new DomainException("validation", "A journal needs at least two lines.");
        if (lines.Count > MaxLines)
            throw new DomainException("validation", $"A journal can have at most {MaxLines} lines.");

        var rates = new Dictionary<string, decimal>();
        var specs = new List<JournalLineSpec>(lines.Count);
        foreach (var line in lines)
        {
            var currency = string.IsNullOrWhiteSpace(line.CurrencyCode) ? company.BaseCurrency : line.CurrencyCode.Trim().ToUpperInvariant();
            var rate = line.ExchangeRate
                ?? (currency == company.BaseCurrency ? 1m : await RateAsync(company, currency, entryDate, rates, ct));
            specs.Add(new JournalLineSpec(line.AccountId, line.Debit, line.Credit, currency, rate, line.BranchId, line.Description));
        }

        await ValidateAsync(company.Id, specs.Select(s => (s.AccountId, s.CurrencyCode, s.BranchId)), type, ct);
        return specs;
    }

    /// <summary>Checks accounts and branches. Run at draft time and again inside the posting transaction.</summary>
    public async Task ValidateAsync(Guid companyId, IEnumerable<(Guid AccountId, string Currency, Guid? BranchId)> lines, JournalType type, CancellationToken ct)
    {
        var list = lines.ToList();
        var accountIds = list.Select(l => l.AccountId).Distinct().ToList();
        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.CompanyId == companyId && accountIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, ct);

        var branchIds = list.Where(l => l.BranchId is not null).Select(l => l.BranchId!.Value).Distinct().ToList();
        var branches = branchIds.Count == 0
            ? []
            : await db.Branches.AsNoTracking()
                .Where(b => b.CompanyId == companyId && branchIds.Contains(b.Id))
                .ToDictionaryAsync(b => b.Id, ct);

        foreach (var (accountId, currency, branchId) in list)
        {
            if (!accounts.TryGetValue(accountId, out var account))
                throw new NotFoundException("Account", accountId);
            account.EnsureCanPost(type, currency);

            if (branchId is { } id)
            {
                if (!branches.TryGetValue(id, out var branch))
                    throw new NotFoundException("Branch", id);
                if (!branch.IsActive)
                    throw new DomainException("branch_inactive", $"Branch {branch.Code} is inactive.");
            }
        }
    }

    /// <summary>The rate to base currency for a document: 1 for base currency, else the latest stored rate on or before the date.</summary>
    public Task<decimal> ExchangeRateAsync(Company company, string currency, DateOnly date, CancellationToken ct) =>
        currency == company.BaseCurrency ? Task.FromResult(1m) : RateAsync(company, currency, date, [], ct);

    /// <summary>The latest stored rate on or before the entry date.</summary>
    private async Task<decimal> RateAsync(Company company, string currency, DateOnly date, Dictionary<string, decimal> cache, CancellationToken ct)
    {
        if (cache.TryGetValue(currency, out var cached)) return cached;

        var rate = await db.ExchangeRates.AsNoTracking()
            .Where(r => r.CompanyId == company.Id && r.FromCurrency == currency && r.ToCurrency == company.BaseCurrency && r.RateDate <= date)
            .OrderByDescending(r => r.RateDate)
            .Select(r => (decimal?)r.Rate)
            .FirstOrDefaultAsync(ct)
            ?? throw new DomainException("no_exchange_rate", $"No {currency} to {company.BaseCurrency} rate is stored on or before {date:yyyy-MM-dd}. Add one or send the rate on the line.");

        cache[currency] = rate;
        return rate;
    }
}

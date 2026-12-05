using Ecosys.Finance.Domain.Common;
using Ecosys.Finance.Domain.Ledger;
using Ecosys.Finance.Domain.Setup;
using Ecosys.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Ecosys.Finance.Infrastructure.Services;

public sealed class SetupService(FinanceDbContext db, CompanyContext companies, TimeProvider clock)
{
    public Task<List<Currency>> ListCurrenciesAsync(CancellationToken ct) =>
        db.Currencies.AsNoTracking().OrderBy(c => c.Code).ToListAsync(ct);

    public Task<List<Company>> ListCompaniesAsync(CancellationToken ct) =>
        db.Companies.AsNoTracking().OrderBy(c => c.Code).ToListAsync(ct);

    public Task<Company> GetCompanyAsync(Guid companyId, CancellationToken ct) => companies.GetAsync(companyId, ct);

    public async Task<Company> CreateCompanyAsync(CreateCompanyRequest request, CancellationToken ct)
    {
        var company = Company.Create(request.Code, request.Name, request.BaseCurrency, request.TaxPin, clock.GetUtcNow());
        if (!await db.Currencies.AnyAsync(c => c.Code == company.BaseCurrency, ct))
            throw new DomainException("unknown_currency", $"Currency {company.BaseCurrency} is not set up.");
        if (await db.Companies.AnyAsync(c => c.Code == company.Code, ct))
            throw new ConflictException("duplicate_code", $"A company with code {company.Code} already exists.");

        db.Companies.Add(company);
        await db.SaveChangesAsync(ct);
        return company;
    }

    public async Task<Company> UpdateCompanyAsync(Guid companyId, UpdateCompanyRequest request, CancellationToken ct)
    {
        var company = await companies.GetAsync(companyId, ct);
        company.Rename(request.Name);
        company.SetTaxPin(request.TaxPin);

        if (request.RoundingAccountId is { } accountId)
        {
            var account = await db.Accounts.SingleOrDefaultAsync(a => a.Id == accountId && a.CompanyId == companyId, ct)
                ?? throw new NotFoundException("Account", accountId);
            if (!account.IsPostable || account.IsControlAccount || account.CurrencyCode is not null && account.CurrencyCode != company.BaseCurrency)
                throw new DomainException("validation", "The rounding account must be a postable, non-control account in the base currency.");
        }
        company.SetRoundingAccount(request.RoundingAccountId);

        await db.SaveChangesAsync(ct);
        return company;
    }

    public async Task<List<Branch>> ListBranchesAsync(Guid companyId, CancellationToken ct)
    {
        await companies.EnsureExistsAsync(companyId, ct);
        return await db.Branches.AsNoTracking().Where(b => b.CompanyId == companyId).OrderBy(b => b.Code).ToListAsync(ct);
    }

    public async Task<Branch> CreateBranchAsync(Guid companyId, CreateBranchRequest request, CancellationToken ct)
    {
        await companies.EnsureExistsAsync(companyId, ct);
        var branch = Branch.Create(companyId, request.Code, request.Name);
        if (await db.Branches.AnyAsync(b => b.CompanyId == companyId && b.Code == branch.Code, ct))
            throw new ConflictException("duplicate_code", $"A branch with code {branch.Code} already exists.");

        db.Branches.Add(branch);
        await db.SaveChangesAsync(ct);
        return branch;
    }

    public async Task<Branch> UpdateBranchAsync(Guid companyId, Guid branchId, UpdateBranchRequest request, CancellationToken ct)
    {
        var branch = await db.Branches.SingleOrDefaultAsync(b => b.Id == branchId && b.CompanyId == companyId, ct)
            ?? throw new NotFoundException("Branch", branchId);
        branch.Update(request.Name, request.IsActive);
        await db.SaveChangesAsync(ct);
        return branch;
    }

    public async Task<List<ExchangeRate>> ListExchangeRatesAsync(Guid companyId, string? fromCurrency, CancellationToken ct)
    {
        await companies.EnsureExistsAsync(companyId, ct);
        var query = db.ExchangeRates.AsNoTracking().Where(r => r.CompanyId == companyId);
        if (!string.IsNullOrWhiteSpace(fromCurrency))
            query = query.Where(r => r.FromCurrency == fromCurrency.ToUpperInvariant());
        return await query.OrderByDescending(r => r.RateDate).ThenBy(r => r.FromCurrency).Take(500).ToListAsync(ct);
    }

    public async Task<ExchangeRate> CreateExchangeRateAsync(Guid companyId, CreateExchangeRateRequest request, CancellationToken ct)
    {
        var company = await companies.GetAsync(companyId, ct);
        var rate = ExchangeRate.Create(companyId, request.FromCurrency, company.BaseCurrency, request.RateDate, request.Rate, request.Source ?? "manual");
        if (!await db.Currencies.AnyAsync(c => c.Code == rate.FromCurrency, ct))
            throw new DomainException("unknown_currency", $"Currency {rate.FromCurrency} is not set up.");
        if (await db.ExchangeRates.AnyAsync(r => r.CompanyId == companyId && r.FromCurrency == rate.FromCurrency && r.ToCurrency == rate.ToCurrency && r.RateDate == rate.RateDate, ct))
            throw new ConflictException("duplicate_rate", $"A {rate.FromCurrency} rate for {rate.RateDate:yyyy-MM-dd} already exists.");

        db.ExchangeRates.Add(rate);
        await db.SaveChangesAsync(ct);
        return rate;
    }
}

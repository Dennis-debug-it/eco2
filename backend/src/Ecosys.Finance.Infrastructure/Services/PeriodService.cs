using Ecosys.Finance.Domain.Common;
using Ecosys.Finance.Domain.Journals;
using Ecosys.Finance.Domain.Periods;
using Ecosys.Finance.Infrastructure.Persistence;
using Ecosys.Finance.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Ecosys.Finance.Infrastructure.Services;

public sealed class PeriodService(FinanceDbContext db, CompanyContext companies, ICurrentUser user, TimeProvider clock)
{
    public async Task<List<FiscalYear>> ListFiscalYearsAsync(Guid companyId, CancellationToken ct)
    {
        await companies.EnsureExistsAsync(companyId, ct);
        return await db.FiscalYears.AsNoTracking()
            .Include(y => y.Periods.OrderBy(p => p.Number))
            .Where(y => y.CompanyId == companyId)
            .OrderBy(y => y.StartDate)
            .ToListAsync(ct);
    }

    public async Task<FiscalYear> CreateFiscalYearAsync(Guid companyId, CreateFiscalYearRequest request, CancellationToken ct)
    {
        await companies.EnsureExistsAsync(companyId, ct);
        var year = FiscalYear.Create(companyId, request.Name, request.StartDate, request.EndDate);

        var existing = await db.FiscalYears.AsNoTracking().Where(y => y.CompanyId == companyId).ToListAsync(ct);
        if (existing.Any(y => y.Name == year.Name))
            throw new ConflictException("duplicate_name", $"Fiscal year {year.Name} already exists.");
        if (existing.FirstOrDefault(y => y.Overlaps(year.StartDate, year.EndDate)) is { } clash)
            throw new ConflictException("overlapping_year", $"The dates overlap fiscal year {clash.Name}.");

        db.FiscalYears.Add(year);
        db.NumberSeries.Add(NumberSeries.Create(companyId, year.Id, NumberSeries.Journal, year.Name));
        await db.SaveChangesAsync(ct);
        return year;
    }

    /// <summary>
    /// Closes a period. Journals still awaiting approval must be posted or returned first.
    /// A posting already in progress holds a share lock on the period row, so the close waits for it.
    /// </summary>
    public async Task<AccountingPeriod> CloseAsync(Guid companyId, Guid periodId, string? reason, CancellationToken ct)
    {
        var period = await GetPeriodAsync(companyId, periodId, ct);

        var pending = await db.JournalEntries.CountAsync(j =>
            j.CompanyId == companyId && j.Status == JournalStatus.Submitted &&
            j.EntryDate >= period.StartDate && j.EntryDate <= period.EndDate, ct);
        if (pending > 0)
            throw new DomainException("pending_journals", $"{pending} journal(s) dated in {period.Name} are awaiting approval. Post or return them before closing.");

        db.PeriodStatusChanges.Add(period.Close(user.UserId, reason, clock.GetUtcNow()));
        await SaveAsync(ct);
        return period;
    }

    public async Task<AccountingPeriod> ReopenAsync(Guid companyId, Guid periodId, string? reason, CancellationToken ct)
    {
        var period = await GetPeriodAsync(companyId, periodId, ct);
        db.PeriodStatusChanges.Add(period.Reopen(user.UserId, reason ?? "", clock.GetUtcNow()));
        await SaveAsync(ct);
        return period;
    }

    public async Task<List<PeriodStatusChange>> HistoryAsync(Guid companyId, Guid periodId, CancellationToken ct)
    {
        await GetPeriodAsync(companyId, periodId, ct);
        return await db.PeriodStatusChanges.AsNoTracking()
            .Where(c => c.PeriodId == periodId)
            .OrderBy(c => c.ChangedAt)
            .ToListAsync(ct);
    }

    private async Task<AccountingPeriod> GetPeriodAsync(Guid companyId, Guid periodId, CancellationToken ct) =>
        await db.AccountingPeriods.SingleOrDefaultAsync(p => p.Id == periodId && p.CompanyId == companyId, ct)
        ?? throw new NotFoundException("Period", periodId);

    private async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("concurrent_change", "The period was changed by someone else. Reload and try again.");
        }
    }
}

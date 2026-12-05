using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Ecosys.Finance.Domain.Common;
using Ecosys.Finance.Domain.Journals;
using Ecosys.Finance.Domain.Periods;
using Ecosys.Finance.Domain.Setup;
using Ecosys.Finance.Infrastructure.Persistence;
using Ecosys.Finance.Infrastructure.Persistence.Configurations;
using Ecosys.Finance.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Ecosys.Finance.Infrastructure.Services;

/// <summary>
/// The one way into the general ledger. Every posting, from any module, runs here in a single
/// database transaction that:
/// <list type="number">
/// <item>finds the period for the entry date and holds a share lock on it, so it cannot close mid-posting;</item>
/// <item>re-checks every account and branch;</item>
/// <item>takes the next gap-free number under a row lock;</item>
/// <item>applies the domain's final balance checks and marks the journal posted.</item>
/// </list>
/// A failure at any step rolls everything back, including the number.
/// </summary>
public sealed class PostingEngine(
    FinanceDbContext db,
    CompanyContext companies,
    JournalService journals,
    JournalLineResolver resolver,
    ICurrentUser user,
    TimeProvider clock)
{
    /// <summary>Approves and posts a submitted manual journal. The approver must not be its creator.</summary>
    public async Task<JournalEntry> PostAsync(Guid companyId, Guid journalId, CancellationToken ct)
    {
        var company = await companies.GetAsync(companyId, ct);
        var journal = await journals.GetAsync(companyId, journalId, ct);
        if (journal.Status == JournalStatus.Posted)
            throw new ConflictException("already_posted", $"Journal {journal.Number} is already posted.");

        await InTransactionAsync(() => PostCoreAsync(journal, company, ct), ct);
        return journal;
    }

    /// <summary>
    /// Posts a journal from a sub-ledger or integration in one step. Idempotent: a retry with the same
    /// key and content returns the original journal (Created is false); the same key with different
    /// content is refused.
    /// </summary>
    public async Task<(JournalEntry Journal, bool Created)> PostSystemAsync(Guid companyId, SystemPostingRequest request, CancellationToken ct)
    {
        var company = await companies.GetAsync(companyId, ct);
        var key = request.IdempotencyKey?.Trim();
        if (string.IsNullOrEmpty(key))
            throw new DomainException("validation", "An idempotency key is required.");
        var hash = RequestHash(request);

        if (await FindByKeyAsync(companyId, key, ct) is { } existing)
            return (EnsureSameRequest(existing, hash), false);

        var journal = JournalEntry.CreateDraft(companyId, JournalType.System, request.EntryDate, request.Description,
            request.Reference, user.UserId, clock.GetUtcNow());
        journal.SetSource(request.SourceSystem, request.SourceReference, key, hash);
        var specs = await resolver.ResolveAsync(company, request.EntryDate, request.Lines, JournalType.System, ct);
        journal.ReplaceLines(specs, await companies.CurrenciesAsync(company, ct));

        try
        {
            db.JournalEntries.Add(journal);
            await InTransactionAsync(() => PostCoreAsync(journal, company, ct), ct);
            return (journal, true);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex, IndexNames.JournalIdempotencyKey))
        {
            // A concurrent request with the same key won the race. Return its journal.
            db.ChangeTracker.Clear();
            var winner = await FindByKeyAsync(companyId, key, ct)
                ?? throw new ConflictException("idempotency_race", "A concurrent posting with this key failed. Retry the request.");
            return (EnsureSameRequest(winner, hash), false);
        }
    }

    /// <summary>Posts a mirror-image journal that cancels a posted journal. Each journal can be reversed once.</summary>
    public async Task<JournalEntry> ReverseAsync(Guid companyId, Guid journalId, ReverseJournalRequest request, CancellationToken ct)
    {
        var company = await companies.GetAsync(companyId, ct);
        var original = await journals.GetAsync(companyId, journalId, ct);
        if (await db.JournalEntries.AnyAsync(j => j.ReversesJournalId == journalId, ct))
            throw new ConflictException("already_reversed", $"Journal {original.Number} has already been reversed.");

        var reversal = JournalEntry.CreateReversal(original, request.ReversalDate, request.Reason, user.UserId, clock.GetUtcNow());
        try
        {
            db.JournalEntries.Add(reversal);
            await InTransactionAsync(() => PostCoreAsync(reversal, company, ct), ct);
            return reversal;
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex, IndexNames.JournalReversal))
        {
            throw new ConflictException("already_reversed", $"Journal {original.Number} has already been reversed.");
        }
    }

    private async Task PostCoreAsync(JournalEntry journal, Company company, CancellationToken ct)
    {
        var period = await db.AccountingPeriods.AsNoTracking()
            .SingleOrDefaultAsync(p => p.CompanyId == company.Id && p.StartDate <= journal.EntryDate && p.EndDate >= journal.EntryDate, ct)
            ?? throw new DomainException("no_period", $"No accounting period covers {journal.EntryDate:yyyy-MM-dd}. Create the fiscal year first.");

        // Share lock: concurrent postings proceed together, but a close waits until they commit.
        var status = await db.Database.QuerySingleOrDefaultAsync(
            "SELECT status FROM accounting_periods WHERE id = @p0 AND tenant_id = @p1 FOR SHARE",
            r => r.GetString(0), ct, period.Id, company.TenantId);
        if (status != nameof(PeriodStatus.Open))
            throw new DomainException("period_closed", $"Period {period.Name} is closed.");

        var currencies = await companies.CurrenciesAsync(company, ct);
        var number = await NextNumberAsync(company, period.FiscalYearId, NumberSeries.Journal, ct);
        journal.Post(number, period.Id, user.UserId, clock.GetUtcNow(), company.RoundingAccountId, currencies);

        // Re-check accounts inside the transaction: one may have been deactivated since the draft was saved.
        await resolver.ValidateAsync(company.Id, journal.Lines.Select(l => (l.AccountId, l.CurrencyCode, l.BranchId)), journal.Type, ct);

        await db.SaveChangesAsync(ct);
    }

    /// <summary>Takes the next number under the series row lock. A rollback returns the number, so there are no gaps.</summary>
    private async Task<string> NextNumberAsync(Company company, Guid fiscalYearId, string series, CancellationToken ct)
    {
        var next = await db.Database.QuerySingleOrDefaultAsync(
            """
            UPDATE number_series SET next_number = next_number + 1
            WHERE tenant_id = @p0 AND company_id = @p1 AND fiscal_year_id = @p2 AND code = @p3
            RETURNING prefix, next_number - 1, padding
            """,
            r => NumberSeries.Format(r.GetString(0), r.GetInt64(1), r.GetInt32(2)),
            ct, company.TenantId, company.Id, fiscalYearId, series);
        return next ?? throw new InvalidOperationException($"Number series {series} is missing for fiscal year {fiscalYearId}.");
    }

    private async Task InTransactionAsync(Func<Task> work, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        try
        {
            await work();
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("concurrent_change", "The journal was changed by someone else. Reload and try again.");
        }
    }

    private Task<JournalEntry?> FindByKeyAsync(Guid companyId, string key, CancellationToken ct) =>
        db.JournalEntries.AsNoTracking()
            .Include(j => j.Lines.OrderBy(l => l.LineNumber))
            .SingleOrDefaultAsync(j => j.CompanyId == companyId && j.IdempotencyKey == key, ct);

    private static JournalEntry EnsureSameRequest(JournalEntry existing, string hash) =>
        existing.RequestHash == hash
            ? existing
            : throw new ConflictException("idempotency_key_reused",
                $"Idempotency key '{existing.IdempotencyKey}' was already used for a different posting (journal {existing.Number}).");

    private static bool IsUniqueViolation(DbUpdateException ex, string indexName) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg && pg.ConstraintName == indexName;

    /// <summary>
    /// SHA-256 of the request in canonical form. Amounts are normalised, so 10 and 10.00 hash the same.
    /// </summary>
    internal static string RequestHash(SystemPostingRequest request)
    {
        static string N(decimal? value) => value?.ToString("0.############################", CultureInfo.InvariantCulture) ?? "";
        static string S(string? value) => (value ?? "").Trim().Replace("|", "||", StringComparison.Ordinal);

        var text = new StringBuilder()
            .Append(S(request.SourceSystem)).Append('|')
            .Append(S(request.SourceReference)).Append('|')
            .Append(request.EntryDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('|')
            .Append(S(request.Description)).Append('|')
            .Append(S(request.Reference));
        foreach (var line in request.Lines ?? [])
        {
            text.Append("\n").Append(line.AccountId).Append('|').Append(N(line.Debit)).Append('|').Append(N(line.Credit)).Append('|')
                .Append(S(line.CurrencyCode).ToUpperInvariant()).Append('|').Append(N(line.ExchangeRate)).Append('|')
                .Append(line.BranchId).Append('|').Append(S(line.Description));
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }
}

using System.Globalization;
using Ecosys.Finance.Domain.Banking;
using Ecosys.Finance.Domain.Common;
using Ecosys.Finance.Domain.Trade;
using Ecosys.Finance.Infrastructure.Persistence;
using Ecosys.Finance.Infrastructure.Services.Trade;
using Ecosys.Finance.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Ecosys.Finance.Infrastructure.Services.Banking;

/// <summary>
/// M-Pesa C2B: Safaricom confirms each Paybill or Till payment by callback. The payment is stored once per
/// transaction id, then matched by the account number the payer typed: an invoice number, else a customer
/// code. A match becomes a customer receipt allocated to open invoices (oldest first); anything else is
/// posted to the suspense account and waits in the review queue. Failures stay queued and are retried.
/// </summary>
public sealed class MpesaService(
    FinanceDbContext db,
    CompanyContext companies,
    BankAccountService banks,
    SettlementService settlements,
    PostingEngine posting,
    TenantScope scope,
    ICurrentUser user,
    TimeProvider clock,
    ILogger<MpesaService> logger)
{
    public const int MaxAttempts = 10;
    private static readonly TimeSpan Eat = TimeSpan.FromHours(3);

    public async Task<(MpesaEndpoint Endpoint, string Secret)> RegisterAsync(Guid companyId, RegisterMpesaRequest request, CancellationToken ct)
    {
        var bank = await banks.GetAsync(companyId, request.BankAccountId, ct);
        var (endpoint, secret) = MpesaEndpoint.Create(user.TenantId, bank, request.ShortCode, clock.GetUtcNow());
        if (await db.MpesaEndpoints.AnyAsync(e => e.ShortCode == endpoint.ShortCode && e.IsActive, ct))
            throw new ConflictException("duplicate_short_code", $"Short code {endpoint.ShortCode} is already registered.");
        db.MpesaEndpoints.Add(endpoint);
        await db.SaveChangesAsync(ct);
        return (endpoint, secret);
    }

    public async Task<List<MpesaEndpoint>> ListEndpointsAsync(Guid companyId, CancellationToken ct)
    {
        await companies.EnsureExistsAsync(companyId, ct);
        var tenant = user.TenantId;
        return await db.MpesaEndpoints.AsNoTracking().Where(e => e.TenantId == tenant && e.CompanyId == companyId).ToListAsync(ct);
    }

    public async Task DeactivateAsync(Guid companyId, Guid endpointId, CancellationToken ct)
    {
        var tenant = user.TenantId;
        var endpoint = await db.MpesaEndpoints.SingleOrDefaultAsync(e => e.Id == endpointId && e.TenantId == tenant && e.CompanyId == companyId, ct)
            ?? throw new NotFoundException("M-Pesa endpoint", endpointId);
        endpoint.Deactivate();
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Checks that a validation or confirmation callback carries a known secret and short code.</summary>
    public async Task<MpesaEndpoint> EndpointForSecretAsync(string secret, string? shortCode, CancellationToken ct)
    {
        var hash = MpesaEndpoint.HashSecret(secret ?? "");
        var endpoint = await db.MpesaEndpoints.AsNoTracking().SingleOrDefaultAsync(e => e.SecretHash == hash && e.IsActive, ct)
            ?? throw new NotFoundException("M-Pesa endpoint", Guid.Empty);
        if (shortCode is not null && shortCode != endpoint.ShortCode)
            throw new DomainException("validation", "The short code does not belong to this endpoint.");
        return endpoint;
    }

    /// <summary>Stores a confirmation (once per transaction id) and tries to post it. Storage failures throw; posting failures are retried later.</summary>
    public async Task<MpesaTransaction> ReceiveAsync(string secret, MpesaC2BRequest request, string rawPayload, CancellationToken ct)
    {
        var endpoint = await EndpointForSecretAsync(secret, request.BusinessShortCode?.Trim(), ct);
        scope.Enter(endpoint.TenantId, $"mpesa:{endpoint.ShortCode}");

        var transId = request.TransID?.Trim().ToUpperInvariant() ?? "";
        if (await FindAsync(endpoint, transId, ct) is { } existing) return existing;

        if (!decimal.TryParse(request.TransAmount, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount))
            throw new DomainException("validation", $"'{request.TransAmount}' is not an amount.");
        if (!DateTime.TryParseExact(request.TransTime, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
            throw new DomainException("validation", $"'{request.TransTime}' is not an M-Pesa time.");
        var payer = string.Join(' ', new[] { request.FirstName, request.MiddleName, request.LastName }.Where(n => !string.IsNullOrWhiteSpace(n)));

        var transaction = MpesaTransaction.Receive(endpoint, transId, request.TransactionType, new DateTimeOffset(local, Eat), amount,
            request.BillRefNumber, request.MSISDN, payer, rawPayload, clock.GetUtcNow());
        db.MpesaTransactions.Add(transaction);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Safaricom sent the same confirmation twice at once.
            db.ChangeTracker.Clear();
            return (await FindAsync(endpoint, transId, ct))!;
        }

        await TryProcessAsync(transaction.Id, ct);
        return transaction;
    }

    /// <summary>Retries payments still waiting to post, for the tenant in scope. Used by the background processor.</summary>
    public async Task<int> RetryPendingAsync(TimeSpan olderThan, CancellationToken ct)
    {
        var cutoff = clock.GetUtcNow() - olderThan;
        var ids = await db.MpesaTransactions.AsNoTracking()
            .Where(t => t.Status == MpesaStatus.Received && t.Attempts < MaxAttempts && t.ReceivedAt <= cutoff)
            .OrderBy(t => t.ReceivedAt).Select(t => t.Id).Take(100).ToListAsync(ct);
        foreach (var id in ids) await TryProcessAsync(id, ct);
        return ids.Count;
    }

    /// <summary>Tenants with an active M-Pesa endpoint. Read from the routing table, which has no tenant policy.</summary>
    public Task<List<Guid>> TenantsWithEndpointsAsync(CancellationToken ct) =>
        db.MpesaEndpoints.AsNoTracking().Where(e => e.IsActive).Select(e => e.TenantId).Distinct().ToListAsync(ct);

    public async Task<List<MpesaTransaction>> ListAsync(Guid companyId, MpesaStatus? status, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        await companies.EnsureExistsAsync(companyId, ct);
        var query = db.MpesaTransactions.AsNoTracking().Where(t => t.CompanyId == companyId);
        if (status is { } s) query = query.Where(t => t.Status == s);
        if (from is { } f) query = query.Where(t => t.TransTime >= new DateTimeOffset(f.ToDateTime(TimeOnly.MinValue), Eat).ToUniversalTime());
        if (to is { } t2) query = query.Where(t => t.TransTime < new DateTimeOffset(t2.AddDays(1).ToDateTime(TimeOnly.MinValue), Eat).ToUniversalTime());
        return await query.OrderByDescending(t => t.TransTime).Take(1000).ToListAsync(ct);
    }

    /// <summary>Takes a suspense payment out of suspense and receipts it to the customer the user identified.</summary>
    public async Task<MpesaTransaction> AssignAsync(Guid companyId, Guid transactionId, AssignMpesaRequest request, CancellationToken ct)
    {
        var company = await companies.GetAsync(companyId, ct);
        var transaction = await db.MpesaTransactions.SingleOrDefaultAsync(t => t.Id == transactionId && t.CompanyId == companyId, ct)
            ?? throw new NotFoundException("M-Pesa transaction", transactionId);
        if (transaction.Status != MpesaStatus.Suspense)
            throw new ConflictException("mpesa_status", $"M-Pesa transaction {transaction.TransId} is {transaction.Status}, not in suspense.");
        var customer = await CustomerAsync(companyId, request.CustomerId, ct);
        var bank = await banks.GetAsync(companyId, transaction.BankAccountId, ct);
        var date = request.Date ?? transaction.Date;

        await posting.ExecuteInTransactionAsync(async () =>
        {
            var suspense = await db.JournalEntries.Include(j => j.Lines).SingleAsync(j => j.Id == transaction.SuspenseJournalId, ct);
            await posting.ReverseCoreAsync(company, suspense, new Infrastructure.Services.ReverseJournalRequest(date, $"M-Pesa {transaction.TransId} assigned to {customer.Code}"), ct);
            var allocations = request.Allocations ?? await OldestFirstAsync(companyId, customer.Id, transaction.Amount, ct);
            var receipt = await settlements.CreateAsync(companyId, TradeLedger.Receivables, Receipt(transaction, customer, bank, date, allocations), ct);
            transaction.MarkAssigned(customer.Id, receipt.Id, user.UserId, clock.GetUtcNow());
            await db.SaveChangesAsync(ct);
        }, ct);
        return transaction;
    }

    private async Task TryProcessAsync(Guid transactionId, CancellationToken ct)
    {
        try
        {
            await ProcessAsync(transactionId, ct);
        }
        catch (Exception ex) when (ex is DomainException or DbUpdateException or InvalidOperationException)
        {
            logger.LogWarning(ex, "M-Pesa transaction {Id} could not be posted; it will be retried.", transactionId);
            db.ChangeTracker.Clear();
            var transaction = await db.MpesaTransactions.SingleAsync(t => t.Id == transactionId, ct);
            if (transaction.Status != MpesaStatus.Received) return;
            transaction.RecordFailure(ex.Message);
            await db.SaveChangesAsync(ct);
        }
    }

    private async Task ProcessAsync(Guid transactionId, CancellationToken ct)
    {
        await posting.ExecuteInTransactionAsync(async () =>
        {
            // Row lock: the inline attempt and the background processor never post the same payment twice.
            var status = await db.Database.QuerySingleOrDefaultAsync(
                "SELECT status FROM mpesa_transactions WHERE id = @p0 FOR UPDATE", r => r.GetString(0), ct, transactionId);
            if (status != nameof(MpesaStatus.Received)) return;

            var transaction = await db.MpesaTransactions.SingleAsync(t => t.Id == transactionId, ct);
            var company = await companies.GetAsync(transaction.CompanyId, ct);
            var bank = await banks.GetAsync(company.Id, transaction.BankAccountId, ct);
            var (customer, allocations) = await MatchAsync(company.Id, bank, transaction, ct);

            if (customer is not null)
            {
                var receipt = await settlements.CreateAsync(company.Id, TradeLedger.Receivables,
                    Receipt(transaction, customer, bank, transaction.Date, allocations), ct);
                transaction.MarkReceipted(customer.Id, receipt.Id, clock.GetUtcNow());
            }
            else
            {
                var suspense = company.SuspenseAccountId
                    ?? throw new DomainException("suspense_account_missing", "Set the company's suspense account to receive unmatched M-Pesa payments.");
                var journal = await posting.PostDocumentAsync(company, new DocumentPosting(CashService.SourceSystem, transaction.TransId,
                    $"mpesa:{transaction.ShortCode}:{transaction.TransId}", transaction.Date,
                    $"M-Pesa {transaction.TransId} from {transaction.PayerName}: account '{transaction.BillRefNumber}' not matched", transaction.TransId,
                    [
                        new(bank.GlAccountId, transaction.Amount, 0m, bank.CurrencyCode, 1m, null, transaction.TransId),
                        new(suspense, 0m, transaction.Amount, bank.CurrencyCode, 1m, null, transaction.TransId),
                    ]), ct);
                transaction.MarkSuspense(journal.Id, clock.GetUtcNow());
            }
            await db.SaveChangesAsync(ct);
        }, ct);
    }

    /// <summary>An invoice number first (that invoice, then the rest oldest first), else a customer code.</summary>
    private async Task<(Party? Customer, IReadOnlyList<AllocationLineRequest> Allocations)> MatchAsync(
        Guid companyId, BankAccount bank, MpesaTransaction transaction, CancellationToken ct)
    {
        var reference = transaction.BillRefNumber?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(reference)) return (null, []);

        var invoice = await db.TradeDocuments.AsNoTracking().SingleOrDefaultAsync(d => d.CompanyId == companyId && d.Ledger == TradeLedger.Receivables
            && d.Kind != TradeDocumentKind.CreditNote && d.Status == DocumentStatus.Posted && d.Number == reference, ct);
        var customer = invoice is not null
            ? await db.Parties.AsNoTracking().SingleAsync(p => p.Id == invoice.PartyId, ct)
            : await db.Parties.AsNoTracking().SingleOrDefaultAsync(p => p.CompanyId == companyId && p.Ledger == TradeLedger.Receivables && p.Code == reference, ct);
        if (customer is null || !customer.IsActive || customer.CurrencyCode != bank.CurrencyCode) return (null, []);

        return (customer, await OldestFirstAsync(companyId, customer.Id, transaction.Amount, ct, invoice?.Id));
    }

    private async Task<IReadOnlyList<AllocationLineRequest>> OldestFirstAsync(Guid companyId, Guid customerId, decimal amount, CancellationToken ct, Guid? first = null)
    {
        var open = await db.TradeDocuments.AsNoTracking()
            .Where(d => d.CompanyId == companyId && d.PartyId == customerId && d.Kind != TradeDocumentKind.CreditNote
                && d.Status == DocumentStatus.Posted && d.AllocatedAmount < d.Total)
            .Select(d => new { d.Id, d.DueDate, d.Date, Outstanding = d.Total - d.AllocatedAmount })
            .ToListAsync(ct);

        var result = new List<AllocationLineRequest>();
        var left = amount;
        foreach (var d in open.OrderByDescending(d => d.Id == first).ThenBy(d => d.DueDate).ThenBy(d => d.Date))
        {
            if (left <= 0) break;
            var share = Math.Min(left, d.Outstanding);
            result.Add(new AllocationLineRequest(d.Id, share));
            left -= share;
        }
        return result;
    }

    private static SettlementRequest Receipt(MpesaTransaction t, Party customer, BankAccount bank, DateOnly date, IReadOnlyList<AllocationLineRequest> allocations) =>
        new(customer.Id, date, bank.GlAccountId, PaymentMethod.MPesa, CashAmount: t.Amount, ExchangeRate: 1m, Reference: t.TransId,
            Description: $"M-Pesa {t.TransId} {t.PayerName}".Trim(), Withholdings: [], Allocations: allocations);

    private async Task<Party> CustomerAsync(Guid companyId, Guid customerId, CancellationToken ct) =>
        await db.Parties.AsNoTracking().SingleOrDefaultAsync(p => p.Id == customerId && p.CompanyId == companyId && p.Ledger == TradeLedger.Receivables, ct)
        ?? throw new NotFoundException("Customer", customerId);

    private Task<MpesaTransaction?> FindAsync(MpesaEndpoint endpoint, string transId, CancellationToken ct) =>
        db.MpesaTransactions.AsNoTracking().SingleOrDefaultAsync(t => t.ShortCode == endpoint.ShortCode && t.TransId == transId, ct);
}

using Ecosys.Finance.Domain.Approvals;
using Ecosys.Finance.Domain.Common;
using Ecosys.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Ecosys.Finance.Infrastructure.Services;

public sealed record SetApprovalLimitRequest(string UserId, ApprovalDocumentType DocumentType, decimal MaxAmount);

/// <summary>Approval limits by user and document type, in base currency.</summary>
public sealed class ApprovalPolicy(FinanceDbContext db, CompanyContext companies)
{
    /// <summary>
    /// With no limits configured for the document type, the approve permission alone suffices.
    /// Once any limit exists, the approver needs one at least the document's value.
    /// </summary>
    public async Task EnsureCanApproveAsync(Guid companyId, ApprovalDocumentType type, string userId, decimal baseAmount, string currency, CancellationToken ct)
    {
        var limits = await db.ApprovalLimits.AsNoTracking()
            .Where(l => l.CompanyId == companyId && l.DocumentType == type)
            .ToListAsync(ct);
        if (limits.Count == 0) return;

        var mine = limits.FirstOrDefault(l => string.Equals(l.UserId, userId, StringComparison.OrdinalIgnoreCase));
        if (mine is null)
            throw new DomainException("approval_limit", $"You have no approval limit for {type} documents.");
        if (baseAmount > mine.MaxAmount)
            throw new DomainException("approval_limit", $"The amount {baseAmount:N2} {currency} exceeds your approval limit of {mine.MaxAmount:N2} {currency}.");
    }

    public async Task<List<ApprovalLimit>> ListAsync(Guid companyId, CancellationToken ct)
    {
        await companies.EnsureExistsAsync(companyId, ct);
        return await db.ApprovalLimits.AsNoTracking().Where(l => l.CompanyId == companyId)
            .OrderBy(l => l.DocumentType).ThenBy(l => l.UserId).ToListAsync(ct);
    }

    public async Task<ApprovalLimit> SetAsync(Guid companyId, SetApprovalLimitRequest request, CancellationToken ct)
    {
        await companies.EnsureExistsAsync(companyId, ct);
        var existing = await db.ApprovalLimits.SingleOrDefaultAsync(l =>
            l.CompanyId == companyId && l.DocumentType == request.DocumentType && l.UserId == request.UserId, ct);
        if (existing is null)
        {
            existing = ApprovalLimit.Create(companyId, request.UserId, request.DocumentType, request.MaxAmount);
            db.ApprovalLimits.Add(existing);
        }
        else
        {
            existing.Change(request.MaxAmount);
        }
        await db.SaveChangesAsync(ct);
        return existing;
    }

    public async Task RemoveAsync(Guid companyId, Guid limitId, CancellationToken ct)
    {
        var limit = await db.ApprovalLimits.SingleOrDefaultAsync(l => l.Id == limitId && l.CompanyId == companyId, ct)
            ?? throw new NotFoundException("Approval limit", limitId);
        db.ApprovalLimits.Remove(limit);
        await db.SaveChangesAsync(ct);
    }
}

using Ecosys.Finance.Domain.Common;

namespace Ecosys.Finance.Domain.Periods;

/// <summary>Permanent record of every period close and reopening: who, when and why.</summary>
public sealed class PeriodStatusChange : ITenantOwned
{
    private PeriodStatusChange() { }

    internal static PeriodStatusChange Record(AccountingPeriod period, PeriodStatus from, PeriodStatus to, string userId, string? reason, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        CompanyId = period.CompanyId,
        PeriodId = period.Id,
        FromStatus = from,
        ToStatus = to,
        Reason = Guard.Optional(reason, "Reason", 500),
        ChangedBy = Guard.Required(userId, "User", 100),
        ChangedAt = now,
    };

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid CompanyId { get; private set; }
    public Guid PeriodId { get; private set; }
    public PeriodStatus FromStatus { get; private set; }
    public PeriodStatus ToStatus { get; private set; }
    public string? Reason { get; private set; }
    public string ChangedBy { get; private set; } = null!;
    public DateTimeOffset ChangedAt { get; private set; }
}

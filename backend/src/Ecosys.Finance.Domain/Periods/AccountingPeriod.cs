using Ecosys.Finance.Domain.Common;

namespace Ecosys.Finance.Domain.Periods;

public sealed class AccountingPeriod : ITenantOwned
{
    private AccountingPeriod() { }

    internal static AccountingPeriod Create(FiscalYear year, int number, DateOnly start, DateOnly end) => new()
    {
        Id = Guid.NewGuid(),
        CompanyId = year.CompanyId,
        FiscalYearId = year.Id,
        Number = number,
        Name = $"{year.Name}-P{number:00}",
        StartDate = start,
        EndDate = end,
        Status = PeriodStatus.Open,
    };

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid CompanyId { get; private set; }
    public Guid FiscalYearId { get; private set; }
    public int Number { get; private set; }
    public string Name { get; private set; } = null!;
    public DateOnly StartDate { get; private set; }
    public DateOnly EndDate { get; private set; }
    public PeriodStatus Status { get; private set; }

    /// <summary>Optimistic concurrency token (PostgreSQL xmin).</summary>
    public uint Version { get; private set; }

    public bool Contains(DateOnly date) => date >= StartDate && date <= EndDate;

    public PeriodStatusChange Close(string userId, string? reason, DateTimeOffset now)
    {
        if (Status == PeriodStatus.Closed)
            throw new DomainException("period_closed", $"Period {Name} is already closed.");
        Status = PeriodStatus.Closed;
        return PeriodStatusChange.Record(this, PeriodStatus.Open, PeriodStatus.Closed, userId, reason, now);
    }

    /// <summary>Reopening is a controlled exception: it always needs a reason, which is kept with the audit record.</summary>
    public PeriodStatusChange Reopen(string userId, string reason, DateTimeOffset now)
    {
        if (Status == PeriodStatus.Open)
            throw new DomainException("period_open", $"Period {Name} is already open.");
        var why = Guard.Required(reason, "Reason for reopening", 500);
        Status = PeriodStatus.Open;
        return PeriodStatusChange.Record(this, PeriodStatus.Closed, PeriodStatus.Open, userId, why, now);
    }
}

using Ecosys.Finance.Domain.Audit;
using Ecosys.Finance.Domain.Journals;
using Ecosys.Finance.Domain.Ledger;
using Ecosys.Finance.Domain.Periods;
using Ecosys.Finance.Domain.Setup;

namespace Ecosys.Finance.Api.Contracts;

public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

public sealed record CurrencyResponse(string Code, string Name, int DecimalPlaces)
{
    public static CurrencyResponse From(Currency c) => new(c.Code, c.Name, c.DecimalPlaces);
}

public sealed record CompanyResponse(Guid Id, string Code, string Name, string BaseCurrency, string? TaxPin, Guid? RoundingAccountId, DateTimeOffset CreatedAt)
{
    public static CompanyResponse From(Company c) => new(c.Id, c.Code, c.Name, c.BaseCurrency, c.TaxPin, c.RoundingAccountId, c.CreatedAt);
}

public sealed record BranchResponse(Guid Id, string Code, string Name, bool IsActive)
{
    public static BranchResponse From(Branch b) => new(b.Id, b.Code, b.Name, b.IsActive);
}

public sealed record ExchangeRateResponse(Guid Id, string FromCurrency, string ToCurrency, DateOnly RateDate, decimal Rate, string Source)
{
    public static ExchangeRateResponse From(ExchangeRate r) => new(r.Id, r.FromCurrency, r.ToCurrency, r.RateDate, r.Rate, r.Source);
}

public sealed record AccountResponse(
    Guid Id, string Code, string Name, AccountType Type, Guid? ParentId,
    bool IsPostable, bool IsControlAccount, string? CurrencyCode, bool IsActive)
{
    public static AccountResponse From(Account a) =>
        new(a.Id, a.Code, a.Name, a.Type, a.ParentId, a.IsPostable, a.IsControlAccount, a.CurrencyCode, a.IsActive);
}

public sealed record PeriodResponse(Guid Id, int Number, string Name, DateOnly StartDate, DateOnly EndDate, PeriodStatus Status)
{
    public static PeriodResponse From(AccountingPeriod p) => new(p.Id, p.Number, p.Name, p.StartDate, p.EndDate, p.Status);
}

public sealed record FiscalYearResponse(Guid Id, string Name, DateOnly StartDate, DateOnly EndDate, IReadOnlyList<PeriodResponse> Periods)
{
    public static FiscalYearResponse From(FiscalYear y) =>
        new(y.Id, y.Name, y.StartDate, y.EndDate, y.Periods.OrderBy(p => p.Number).Select(PeriodResponse.From).ToList());
}

public sealed record PeriodStatusChangeResponse(Guid Id, PeriodStatus FromStatus, PeriodStatus ToStatus, string? Reason, string ChangedBy, DateTimeOffset ChangedAt)
{
    public static PeriodStatusChangeResponse From(PeriodStatusChange c) => new(c.Id, c.FromStatus, c.ToStatus, c.Reason, c.ChangedBy, c.ChangedAt);
}

public sealed record JournalLineResponse(
    Guid Id, int LineNumber, Guid AccountId, Guid? BranchId, string? Description, string CurrencyCode,
    decimal ExchangeRate, decimal Debit, decimal Credit, decimal BaseDebit, decimal BaseCredit)
{
    public static JournalLineResponse From(JournalLine l) =>
        new(l.Id, l.LineNumber, l.AccountId, l.BranchId, l.Description, l.CurrencyCode, l.ExchangeRate, l.Debit, l.Credit, l.BaseDebit, l.BaseCredit);
}

public sealed record JournalResponse(
    Guid Id,
    string? Number,
    JournalType Type,
    JournalStatus Status,
    DateOnly EntryDate,
    Guid? PeriodId,
    string Description,
    string? Reference,
    string? SourceSystem,
    string? SourceReference,
    string? IdempotencyKey,
    Guid? ReversesJournalId,
    string? ReversalReason,
    string CreatedBy,
    DateTimeOffset CreatedAt,
    string? SubmittedBy,
    DateTimeOffset? SubmittedAt,
    string? PostedBy,
    DateTimeOffset? PostedAt,
    decimal TotalBaseDebit,
    decimal TotalBaseCredit,
    IReadOnlyList<JournalLineResponse> Lines)
{
    public static JournalResponse From(JournalEntry j) => new(
        j.Id, j.Number, j.Type, j.Status, j.EntryDate, j.PeriodId, j.Description, j.Reference,
        j.SourceSystem, j.SourceReference, j.IdempotencyKey, j.ReversesJournalId, j.ReversalReason,
        j.CreatedBy, j.CreatedAt, j.SubmittedBy, j.SubmittedAt, j.PostedBy, j.PostedAt,
        j.Balance.BaseDebit, j.Balance.BaseCredit,
        j.Lines.OrderBy(l => l.LineNumber).Select(JournalLineResponse.From).ToList());
}

public sealed record AuditEntryResponse(Guid Id, string EntityType, string EntityId, string Action, string Changes, string UserId, DateTimeOffset OccurredAt)
{
    public static AuditEntryResponse From(AuditEntry a) => new(a.Id, a.EntityType, a.EntityId, a.Action, a.Changes, a.UserId, a.OccurredAt);
}

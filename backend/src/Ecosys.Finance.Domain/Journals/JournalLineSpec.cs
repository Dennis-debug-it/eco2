namespace Ecosys.Finance.Domain.Journals;

/// <summary>A journal line as requested, with its currency and exchange rate already resolved.</summary>
public sealed record JournalLineSpec(
    Guid AccountId,
    decimal Debit,
    decimal Credit,
    string CurrencyCode,
    decimal ExchangeRate,
    Guid? BranchId = null,
    string? Description = null);

public sealed record JournalBalance(decimal BaseDebit, decimal BaseCredit)
{
    public decimal Difference => BaseDebit - BaseCredit;
    public bool IsBalanced => Difference == 0m;
}

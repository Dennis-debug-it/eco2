using Ecosys.Finance.Domain.Common;

namespace Ecosys.Finance.Domain.Setup;

/// <summary>A legal entity with its own books, inside a tenant.</summary>
public sealed class Company : ITenantOwned
{
    private Company() { }

    public static Company Create(string code, string name, string baseCurrency, string? taxPin, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        Code = Guard.Required(code, "Company code", 20).ToUpperInvariant(),
        Name = Guard.Required(name, "Company name", 200),
        BaseCurrency = Guard.CurrencyCode(baseCurrency),
        TaxPin = Guard.Optional(taxPin, "Tax PIN", 20)?.ToUpperInvariant(),
        CreatedAt = now,
    };

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Code { get; private set; } = null!;
    public string Name { get; private set; } = null!;

    /// <summary>Functional currency. Fixed once the company exists: every base amount is in it.</summary>
    public string BaseCurrency { get; private set; } = null!;

    /// <summary>KRA PIN or equivalent tax identifier.</summary>
    public string? TaxPin { get; private set; }

    /// <summary>Account that absorbs base-currency rounding differences from currency conversion.</summary>
    public Guid? RoundingAccountId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public void Rename(string name) => Name = Guard.Required(name, "Company name", 200);

    public void SetTaxPin(string? taxPin) => TaxPin = Guard.Optional(taxPin, "Tax PIN", 20)?.ToUpperInvariant();

    public void SetRoundingAccount(Guid? accountId) => RoundingAccountId = accountId;
}

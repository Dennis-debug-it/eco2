namespace Ecosys.Finance.Infrastructure.Persistence;

/// <summary>
/// Which tenants a background job must visit. Background jobs start without a tenant, and row-level security
/// hides every tenant table from them, so this small table (no tenant policy, no financial data) lists them.
/// </summary>
public sealed class JobTenant
{
    public const string Etims = "etims";

    private JobTenant() { }

    public JobTenant(string job, Guid tenantId)
    {
        Job = job;
        TenantId = tenantId;
    }

    public string Job { get; private set; } = null!;
    public Guid TenantId { get; private set; }
}

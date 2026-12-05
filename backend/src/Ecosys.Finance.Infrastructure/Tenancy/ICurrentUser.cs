namespace Ecosys.Finance.Infrastructure.Tenancy;

/// <summary>Who is acting, and in which tenant. Every query and every write is scoped to <see cref="TenantId"/>.</summary>
public interface ICurrentUser
{
    Guid TenantId { get; }
    string UserId { get; }
}

/// <summary>A fixed identity for migrations, seeding and background jobs that act for one tenant.</summary>
public sealed class SystemUser(Guid tenantId, string userId = "system") : ICurrentUser
{
    public Guid TenantId { get; } = tenantId;
    public string UserId { get; } = userId;
}

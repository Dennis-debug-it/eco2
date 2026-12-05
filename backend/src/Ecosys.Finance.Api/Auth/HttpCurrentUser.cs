using Ecosys.Finance.Infrastructure.Tenancy;

namespace Ecosys.Finance.Api.Auth;

/// <summary>Reads the tenant and user from the access token. Requests without a valid tenant claim are refused.</summary>
public sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public const string TenantClaim = "tenant_id";
    public const string SubjectClaim = "sub";

    public Guid TenantId =>
        TenantIdOrNull ?? throw new UnauthorizedAccessException("The access token carries no valid tenant.");

    public Guid? TenantIdOrNull =>
        Guid.TryParse(accessor.HttpContext?.User.FindFirst(TenantClaim)?.Value, out var id) && id != Guid.Empty ? id : null;

    public string UserId =>
        accessor.HttpContext?.User.FindFirst(SubjectClaim)?.Value
        ?? throw new UnauthorizedAccessException("The access token carries no subject.");
}

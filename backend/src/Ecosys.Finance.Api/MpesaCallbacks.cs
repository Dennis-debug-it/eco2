using System.Net;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace Ecosys.Finance.Api;

/// <summary>Settings for the M-Pesa C2B callback URLs (section <c>Mpesa:Callbacks</c>).</summary>
public sealed class MpesaCallbackOptions
{
    public const string Section = "Mpesa:Callbacks";

    /// <summary>
    /// Addresses Safaricom sends callbacks from, as single addresses or CIDR ranges. Copy them from Safaricom's current
    /// published list. Outside Development and Testing, callbacks are refused while this is empty, unless
    /// <see cref="AllowAnyAddress"/> is set.
    /// </summary>
    public string[] AllowedNetworks { get; set; } = [];

    /// <summary>Accepts callbacks from any address. For a staging system on the Daraja sandbox only.</summary>
    public bool AllowAnyAddress { get; set; }

    /// <summary>
    /// The public https address of the API, for example https://finance.example.co.ke, used to build the callback
    /// URLs. Unset: the scheme and host of the request that registers the Paybill or Till.
    /// </summary>
    public string? PublicBaseUrl { get; set; }

    /// <summary>The allowed networks, parsed. Throws <see cref="FormatException"/> for an entry that is not an address or range.</summary>
    public IReadOnlyList<IPNetwork> Networks() => AllowedNetworks
        .Where(n => !string.IsNullOrWhiteSpace(n))
        .Select(n => n.Trim())
        .Select(n => n.Contains('/') ? IPNetwork.Parse(n) : new IPNetwork(IPAddress.Parse(n), IPAddress.Parse(n).GetAddressBytes().Length * 8))
        .ToList();

    public bool IsValid()
    {
        try
        {
            _ = Networks();
            return PublicBaseUrl is null || PublicBaseUrl.Length == 0
                || (Uri.TryCreate(PublicBaseUrl, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" && uri.PathAndQuery == "/");
        }
        catch (FormatException)
        {
            return false;
        }
    }
}

/// <summary>
/// Refuses an M-Pesa callback from an address that is not Safaricom's. Safaricom sends no token, so the secret in the
/// URL and this check are the only proof that a payment confirmation is genuine. Behind Nginx the address is the one
/// Nginx saw (X-Forwarded-For, one proxy hop).
/// </summary>
public sealed class MpesaCallbackAddressFilter : IAsyncActionFilter
{
    public const string RefusedCode = "callback_address_refused";

    private readonly bool allowAny;
    private readonly IReadOnlyList<IPNetwork> networks;
    private readonly ILogger<MpesaCallbackAddressFilter> logger;

    public MpesaCallbackAddressFilter(IOptions<MpesaCallbackOptions> options, IHostEnvironment environment, ILogger<MpesaCallbackAddressFilter> logger)
    {
        networks = options.Value.Networks();
        // With no list, only a developer's machine and the tests accept callbacks from anywhere.
        allowAny = options.Value.AllowAnyAddress
            || (networks.Count == 0 && (environment.IsDevelopment() || environment.IsEnvironment("Testing")));
        this.logger = logger;
    }

    public bool Allows(IPAddress? address)
    {
        if (allowAny) return true;
        if (address is null) return false;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return networks.Any(n => n.Contains(address));
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var address = context.HttpContext.Connection.RemoteIpAddress;
        if (Allows(address))
        {
            await next();
            return;
        }

        logger.LogWarning("M-Pesa callback refused from {Address}: not in Mpesa:Callbacks:AllowedNetworks", address);
        context.Result = new ObjectResult(new ProblemDetails
        {
            Status = StatusCodes.Status403Forbidden,
            Title = "Forbidden",
            Detail = "Callbacks are accepted only from Safaricom's addresses.",
            Type = $"urn:ecosys:finance:problem:{RefusedCode}",
            Extensions = { ["code"] = RefusedCode },
        })
        {
            StatusCode = StatusCodes.Status403Forbidden,
            ContentTypes = { "application/problem+json" },
        };
    }
}

public static class MpesaCallbackSetup
{
    public static IServiceCollection AddMpesaCallbacks(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<MpesaCallbackOptions>()
            .Bind(configuration.GetSection(MpesaCallbackOptions.Section))
            .Validate(o => o.IsValid(), "Mpesa:Callbacks: AllowedNetworks must be addresses or CIDR ranges, and PublicBaseUrl an absolute URL with no path.")
            .ValidateOnStart();
        services.AddSingleton<MpesaCallbackAddressFilter>();
        return services;
    }
}

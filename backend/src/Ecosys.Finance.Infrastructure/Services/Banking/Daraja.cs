using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Ecosys.Finance.Infrastructure.Services.Banking;

/// <summary>
/// Safaricom Daraja settings (section <c>Mpesa:Daraja</c>). Each Paybill or Till is linked to a Daraja app; its consumer
/// key and secret come from the secret store, keyed by short code, or from the "default" app.
/// </summary>
public sealed class DarajaOptions
{
    public const string Section = "Mpesa:Daraja";
    public const string HttpClientName = "daraja";

    /// <summary>https://sandbox.safaricom.co.ke for the sandbox, https://api.safaricom.co.ke in production. Unset: Daraja is off.</summary>
    public string? BaseUrl { get; set; }

    /// <summary>What Safaricom does when the validation URL does not answer: "Completed" accepts the payment, "Cancelled" refuses it.</summary>
    public string ResponseType { get; set; } = "Completed";

    /// <summary>Daraja apps by short code, plus an optional "default".</summary>
    public Dictionary<string, DarajaApp> Apps { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public DarajaApp? AppFor(string shortCode) =>
        Apps.TryGetValue(shortCode, out var app) && app.IsComplete ? app
        : Apps.TryGetValue("default", out var fallback) && fallback.IsComplete ? fallback
        : null;
}

public sealed class DarajaApp
{
    public string? ConsumerKey { get; set; }
    public string? ConsumerSecret { get; set; }
    public bool IsComplete => !string.IsNullOrWhiteSpace(ConsumerKey) && !string.IsNullOrWhiteSpace(ConsumerSecret);
}

/// <summary>What happened when the callback URLs were sent to Safaricom.</summary>
public sealed record DarajaRegistration(bool Registered, string Message);

public interface IDarajaClient
{
    /// <summary>Registers the C2B confirmation and validation URLs for a short code (Daraja C2B Register URL).</summary>
    Task<DarajaRegistration> RegisterUrlsAsync(string shortCode, string confirmationUrl, string validationUrl, CancellationToken ct);
}

/// <summary>
/// Calls Daraja: an OAuth client-credentials token, then C2B Register URL (v2). Never throws for Safaricom's answer:
/// the Paybill is already set up on our side, and the URLs can still be registered by hand on the Daraja portal.
/// Verify against the current Daraja documentation and the sandbox before production use.
/// </summary>
public sealed class DarajaClient(IHttpClientFactory httpClients, IOptions<DarajaOptions> options, ILogger<DarajaClient> logger) : IDarajaClient
{
    /// <summary>Daraja refuses callback URLs that contain these words, in any case (Daraja C2B documentation; confirm the current list).</summary>
    public static readonly string[] RefusedUrlWords = ["m-pesa", "mpesa", "safaricom", "exe", "exec", "cmd", "sql", "query"];

    public static string? UrlProblem(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return "Safaricom calls back over https only. Set Mpesa:Callbacks:PublicBaseUrl to the API's public https address.";
        var word = RefusedUrlWords.FirstOrDefault(w => url.Contains(w, StringComparison.OrdinalIgnoreCase));
        return word is null ? null : $"Safaricom refuses callback URLs that contain \"{word}\".";
    }

    public async Task<DarajaRegistration> RegisterUrlsAsync(string shortCode, string confirmationUrl, string validationUrl, CancellationToken ct)
    {
        var settings = options.Value;
        if (string.IsNullOrWhiteSpace(settings.BaseUrl) || settings.AppFor(shortCode) is not { } app)
            return new(false, $"Daraja is not set up for {shortCode}. Register the two URLs on the Daraja portal.");
        if (!Uri.TryCreate(settings.BaseUrl, UriKind.Absolute, out var baseUri) || baseUri.Scheme != Uri.UriSchemeHttps)
            return new(false, "Mpesa:Daraja:BaseUrl must be an https address.");
        if ((UrlProblem(confirmationUrl) ?? UrlProblem(validationUrl)) is { } problem)
            return new(false, problem);

        var http = httpClients.CreateClient(DarajaOptions.HttpClientName);
        try
        {
            using var tokenRequest = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUri, "/oauth/v1/generate?grant_type=client_credentials"));
            tokenRequest.Headers.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes($"{app.ConsumerKey}:{app.ConsumerSecret}")));
            using var tokenResponse = await http.SendAsync(tokenRequest, ct);
            if (!tokenResponse.IsSuccessStatusCode)
                return new(false, $"Safaricom refused the Daraja app's key and secret (HTTP {(int)tokenResponse.StatusCode}).");
            var token = await tokenResponse.Content.ReadFromJsonAsync<TokenResponse>(ct);
            if (string.IsNullOrWhiteSpace(token?.AccessToken))
                return new(false, "Safaricom returned no access token.");

            using var register = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUri, "/mpesa/c2b/v2/registerurl"))
            {
                Content = JsonContent.Create(new RegisterUrlRequest(shortCode, settings.ResponseType, confirmationUrl, validationUrl)),
            };
            register.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
            using var response = await http.SendAsync(register, ct);
            var answer = await ReadAnswerAsync(response, ct);
            if (response.IsSuccessStatusCode && (answer?.ResponseCode == "0" || answer?.ResponseDescription?.Contains("success", StringComparison.OrdinalIgnoreCase) == true))
            {
                logger.LogInformation("Daraja registered the C2B URLs for {ShortCode}", shortCode);
                return new(true, "Safaricom registered the URLs.");
            }

            var said = Cut(answer?.ResponseDescription ?? answer?.ErrorMessage) ?? $"HTTP {(int)response.StatusCode}";
            logger.LogWarning("Daraja refused the C2B URLs for {ShortCode}: {Answer}", shortCode, said);
            return new(false, $"Safaricom did not register the URLs: {said}");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Daraja could not be reached for {ShortCode}", shortCode);
            return new(false, "Safaricom could not be reached. Try again, or register the URLs on the Daraja portal.");
        }
    }

    private static async Task<RegisterUrlAnswer?> ReadAnswerAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<RegisterUrlAnswer>(ct);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private static string? Cut(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Length <= 200 ? text : text[..200];

    private sealed record TokenResponse([property: JsonPropertyName("access_token")] string? AccessToken);

    private sealed record RegisterUrlRequest(
        [property: JsonPropertyName("ShortCode")] string ShortCode,
        [property: JsonPropertyName("ResponseType")] string ResponseType,
        [property: JsonPropertyName("ConfirmationURL")] string ConfirmationUrl,
        [property: JsonPropertyName("ValidationURL")] string ValidationUrl);

    private sealed record RegisterUrlAnswer(
        [property: JsonPropertyName("ResponseCode")] string? ResponseCode,
        [property: JsonPropertyName("ResponseDescription")] string? ResponseDescription,
        [property: JsonPropertyName("errorMessage")] string? ErrorMessage);
}

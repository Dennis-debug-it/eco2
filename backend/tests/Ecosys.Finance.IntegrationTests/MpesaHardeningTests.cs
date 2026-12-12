using System.Net;
using System.Text;
using System.Text.Json;
using Ecosys.Finance.Api;
using Ecosys.Finance.Api.Contracts;
using Ecosys.Finance.Domain.Banking;
using Ecosys.Finance.Infrastructure.Services.Banking;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Ecosys.Finance.IntegrationTests;

/// <summary>M-Pesa callbacks only from Safaricom's addresses, and callback URLs that Daraja accepts.</summary>
public sealed class MpesaHardeningTests : IAsyncLifetime
{
    private readonly FakeDaraja daraja = new();
    private readonly FinanceApiFactory factory;

    public MpesaHardeningTests()
    {
        factory = new FinanceApiFactory { ConfigureTestServices = s => s.AddSingleton<IDarajaClient>(daraja) };
        factory.Settings["Mpesa:Callbacks:AllowedNetworks:0"] = "196.201.214.0/24";
        factory.Settings["Mpesa:Callbacks:AllowedNetworks:1"] = "196.201.213.44";
        factory.Settings["Mpesa:Callbacks:PublicBaseUrl"] = "https://finance.example.co.ke/";
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await factory.DisposeAsync();

    [Fact]
    public async Task Callbacks_are_accepted_only_from_the_allowed_addresses()
    {
        var b = await TemplateBooks.Create(factory);
        var (endpoint, _) = await Register(b, registerWithSafaricom: false);
        var confirmation = new Uri(endpoint.ConfirmationUrl!).AbsolutePath;
        Assert.StartsWith("/api/v1/c2b/", confirmation);
        Assert.DoesNotContain("mpesa", endpoint.ConfirmationUrl!, StringComparison.OrdinalIgnoreCase);
        Assert.Null(endpoint.Safaricom);

        var (status, body) = await Callback(confirmation, "203.0.113.5", endpoint.ShortCode, "SAFREFUSE1");
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Contains(MpesaCallbackAddressFilter.RefusedCode, body);
        (status, _) = await Callback(confirmation, null, endpoint.ShortCode, "SAFREFUSE2");
        Assert.Equal(HttpStatusCode.Forbidden, status);

        (status, body) = await Callback(confirmation, "196.201.214.17", endpoint.ShortCode, "SAFACCEPT1");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(0, JsonDocument.Parse(body).RootElement.GetProperty("resultCode").GetInt32());
        (status, _) = await Callback(confirmation, "::ffff:196.201.213.44", endpoint.ShortCode, "SAFACCEPT2");
        Assert.Equal(HttpStatusCode.OK, status);
        // The route from before the change still works, under the same check.
        var old = confirmation.Replace("/api/v1/c2b/", "/api/v1/mpesa/c2b/");
        (status, _) = await Callback(old, "196.201.214.18", endpoint.ShortCode, "SAFACCEPT3");
        Assert.Equal(HttpStatusCode.OK, status);
        (status, _) = await Callback(old, "203.0.113.5", endpoint.ShortCode, "SAFREFUSE3");
        Assert.Equal(HttpStatusCode.Forbidden, status);

        var stored = await b.Maker.Get<List<MpesaTransactionResponse>>(b.Url("/mpesa/transactions"));
        Assert.Equal(["SAFACCEPT1", "SAFACCEPT2", "SAFACCEPT3"], stored.Select(t => t.TransId).Order());
    }

    [Fact]
    public async Task Registering_a_paybill_can_send_its_urls_to_safaricom()
    {
        var b = await TemplateBooks.Create(factory);
        var (endpoint, request) = await Register(b, registerWithSafaricom: true);

        Assert.Equal(new MpesaSafaricomRegistration(true, "Safaricom registered the URLs."), endpoint.Safaricom);
        var call = Assert.Single(daraja.Calls, c => c.ShortCode == request.ShortCode);
        Assert.Equal((endpoint.ConfirmationUrl, endpoint.ValidationUrl), (call.Confirmation, call.Validation));
        Assert.StartsWith("https://finance.example.co.ke/api/v1/c2b/", call.Confirmation);

        // Safaricom's refusal does not undo the endpoint: the one-time URLs come back to register by hand.
        daraja.Answer = new DarajaRegistration(false, "Safaricom did not register the URLs: Invalid ShortCode");
        var (refused, _) = await Register(b, registerWithSafaricom: true, endpoint.BankAccountId);
        Assert.False(refused.Safaricom!.Registered);
        Assert.NotNull(refused.ConfirmationUrl);
        Assert.Equal(2, (await b.Maker.Get<List<MpesaEndpointResponse>>(b.Url("/mpesa/endpoints"))).Count);
    }

    private static async Task<(MpesaEndpointResponse, RegisterMpesaRequest)> Register(TemplateBooks b, bool registerWithSafaricom, Guid? accountId = null)
    {
        if (accountId is null)
        {
            var account = await b.Maker.Post<BankAccountResponse>(b.Url("/bank-accounts"),
                new CreateBankAccountRequest("PAYBILL", "Paybill", BankAccountKind.MobileMoney, b.Account("1130"), "Safaricom", null), HttpStatusCode.Created);
            accountId = account.Id;
        }
        var request = new RegisterMpesaRequest(accountId.Value, Random.Shared.Next(100000, 999999).ToString(), registerWithSafaricom);
        return (await b.Maker.Post<MpesaEndpointResponse>(b.Url("/mpesa/endpoints"), request, HttpStatusCode.Created), request);
    }

    private async Task<(HttpStatusCode, string)> Callback(string path, string? from, string shortCode, string transId)
    {
        var json = JsonSerializer.Serialize(new
        {
            TransactionType = "Pay Bill", TransID = transId, TransTime = "20260115143000", TransAmount = "100.00", BusinessShortCode = shortCode,
            BillRefNumber = "UNKNOWN", MSISDN = "254712345678", FirstName = "Jane",
        });
        var context = await factory.Server.SendAsync(c =>
        {
            c.Request.Method = "POST";
            c.Request.Path = path;
            c.Request.ContentType = "application/json";
            c.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
            c.Connection.RemoteIpAddress = from is null ? null : IPAddress.Parse(from);
        });
        using var reader = new StreamReader(context.Response.Body);
        return ((HttpStatusCode)context.Response.StatusCode, await reader.ReadToEndAsync());
    }

    private sealed class FakeDaraja : IDarajaClient
    {
        public DarajaRegistration Answer { get; set; } = new(true, "Safaricom registered the URLs.");
        public List<(string ShortCode, string Confirmation, string Validation)> Calls { get; } = [];

        public Task<DarajaRegistration> RegisterUrlsAsync(string shortCode, string confirmationUrl, string validationUrl, CancellationToken ct)
        {
            lock (Calls) Calls.Add((shortCode, confirmationUrl, validationUrl));
            return Task.FromResult(Answer);
        }
    }
}

/// <summary>Callback address settings that are wrong, or missing outside Development, fail closed.</summary>
public sealed class MpesaCallbackSettingsTests
{
    [Fact]
    public async Task An_address_list_that_does_not_parse_stops_the_api_starting()
    {
        await using var factory = new FinanceApiFactory();
        factory.Settings["Mpesa:Callbacks:AllowedNetworks:0"] = "safaricom";
        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains("Mpesa:Callbacks", error.ToString());
    }

    [Theory]
    [InlineData("Production", false, null, false)]
    [InlineData("Production", true, null, true)]
    [InlineData("Production", false, "196.201.214.0/24", false)]
    [InlineData("Development", false, null, true)]
    [InlineData("Testing", false, "196.201.214.0/24", false)]
    public void Empty_lists_accept_anyone_only_on_a_developers_machine(string environment, bool allowAny, string? network, bool acceptsStranger)
    {
        var options = new MpesaCallbackOptions { AllowAnyAddress = allowAny, AllowedNetworks = network is null ? [] : [network] };
        var filter = new MpesaCallbackAddressFilter(Options.Create(options), new Environment(environment), NullLogger<MpesaCallbackAddressFilter>.Instance);
        Assert.Equal(acceptsStranger, filter.Allows(IPAddress.Parse("203.0.113.5")));
        Assert.Equal(acceptsStranger, filter.Allows(null));
        if (network is not null) Assert.True(filter.Allows(IPAddress.Parse("196.201.214.200")));
    }

    private sealed class Environment(string name) : Microsoft.Extensions.Hosting.IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "test";
        public string ContentRootPath { get; set; } = "/";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}

/// <summary>The Daraja client against a recorded Safaricom, without the network.</summary>
public sealed class DarajaClientTests
{
    private const string Confirmation = "https://finance.example.co.ke/api/v1/c2b/0123abcd/confirmation";
    private const string Validation = "https://finance.example.co.ke/api/v1/c2b/0123abcd/validation";

    [Fact]
    public async Task Gets_a_token_then_registers_both_urls()
    {
        var safaricom = new RecordedSafaricom("""{"OriginatorCoversationID":"7619-37765134-1","ResponseCode":"0","ResponseDescription":"success"}""");
        var result = await Client(safaricom).RegisterUrlsAsync("600984", Confirmation, Validation, default);

        Assert.Equal(new DarajaRegistration(true, "Safaricom registered the URLs."), result);
        Assert.Equal(2, safaricom.Requests.Count);
        var token = safaricom.Requests[0];
        Assert.Equal("https://sandbox.safaricom.co.ke/oauth/v1/generate?grant_type=client_credentials", token.Url);
        Assert.Equal("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("app-key:app-secret")), token.Authorization);
        var register = safaricom.Requests[1];
        Assert.Equal(("POST", "https://sandbox.safaricom.co.ke/mpesa/c2b/v2/registerurl", "Bearer token-123"), (register.Method, register.Url, register.Authorization));
        using var body = JsonDocument.Parse(register.Body!);
        Assert.Equal("600984", body.RootElement.GetProperty("ShortCode").GetString());
        Assert.Equal("Completed", body.RootElement.GetProperty("ResponseType").GetString());
        Assert.Equal(Confirmation, body.RootElement.GetProperty("ConfirmationURL").GetString());
        Assert.Equal(Validation, body.RootElement.GetProperty("ValidationURL").GetString());
    }

    [Fact]
    public async Task Safaricoms_refusal_is_reported_not_thrown()
    {
        var safaricom = new RecordedSafaricom("""{"requestId":"1","errorCode":"400.003.02","errorMessage":"Bad Request - Invalid ShortCode"}""", HttpStatusCode.BadRequest);
        var result = await Client(safaricom).RegisterUrlsAsync("600984", Confirmation, Validation, default);
        Assert.Equal(new DarajaRegistration(false, "Safaricom did not register the URLs: Bad Request - Invalid ShortCode"), result);
    }

    [Theory]
    [InlineData("https://finance.example.co.ke/api/v1/mpesa/c2b/0123abcd/confirmation", "\"mpesa\"")]
    [InlineData("https://finance.example.co.ke/api/v1/c2b/QUERY/confirmation", "\"query\"")]
    [InlineData("http://finance.example.co.ke/api/v1/c2b/0123abcd/confirmation", "https only")]
    public async Task Urls_safaricom_would_refuse_are_never_sent(string confirmation, string reason)
    {
        var safaricom = new RecordedSafaricom("{}");
        var result = await Client(safaricom).RegisterUrlsAsync("600984", confirmation, Validation, default);
        Assert.False(result.Registered);
        Assert.Contains(reason, result.Message);
        Assert.Empty(safaricom.Requests);
    }

    [Fact]
    public async Task Without_an_app_for_the_short_code_nothing_is_sent()
    {
        var safaricom = new RecordedSafaricom("{}");
        var options = new DarajaOptions { BaseUrl = "https://sandbox.safaricom.co.ke" };
        options.Apps["174379"] = new DarajaApp { ConsumerKey = "k", ConsumerSecret = "s" };
        var result = await Client(safaricom, options).RegisterUrlsAsync("600984", Confirmation, Validation, default);
        Assert.Equal(new DarajaRegistration(false, "Daraja is not set up for 600984. Register the two URLs on the Daraja portal."), result);
        Assert.Empty(safaricom.Requests);
    }

    private static DarajaClient Client(RecordedSafaricom safaricom, DarajaOptions? options = null)
    {
        if (options is null)
        {
            options = new DarajaOptions { BaseUrl = "https://sandbox.safaricom.co.ke" };
            options.Apps["default"] = new DarajaApp { ConsumerKey = "app-key", ConsumerSecret = "app-secret" };
        }
        return new DarajaClient(new Factory(safaricom), Options.Create(options), NullLogger<DarajaClient>.Instance);
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed record Recorded(string Method, string Url, string? Authorization, string? Body);

    private sealed class RecordedSafaricom(string registerAnswer, HttpStatusCode registerStatus = HttpStatusCode.OK) : HttpMessageHandler
    {
        public List<Recorded> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            Requests.Add(new(request.Method.Method, request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(), body));
            return request.RequestUri!.AbsolutePath == "/oauth/v1/generate"
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"access_token":"token-123","expires_in":"3599"}""", Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(registerStatus) { Content = new StringContent(registerAnswer, Encoding.UTF8, "application/json") };
        }
    }
}

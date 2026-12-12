using System.Net;
using System.Text.Json;
using Ecosys.Finance.Api;
using Ecosys.Finance.Api.Contracts;
using Ecosys.Finance.Api.Controllers;
using Ecosys.Finance.Infrastructure.Services.Banking;
using Ecosys.Finance.Infrastructure.Services.Etims;
using Ecosys.Finance.Domain.Banking;
using Ecosys.Finance.Infrastructure.Services.Monitoring;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using static Ecosys.Finance.IntegrationTests.TradeBooks;

namespace Ecosys.Finance.IntegrationTests;

public sealed class MonitoringTests(FinanceApiFactory factory) : IClassFixture<FinanceApiFactory>
{
    [Fact]
    public async Task Queue_check_counts_unsigned_sales_and_suspense_and_reports_degraded_then_stale()
    {
        var b = await TemplateBooks.Create(factory);
        var serial = $"KRACU{Guid.NewGuid():N}"[..20];
        await b.Maker.Send<EtimsSettingsResponse>(HttpMethod.Put, b.Url("/etims/settings"), new EtimsSettingsRequest(true, "00", serial), HttpStatusCode.OK);
        var customer = await b.Customer("C300");
        await b.Invoice(customer, Jan10, Line(b.Account("4200"), 1, 1_000m, b.Tax("VAT16")));

        var mpesa = await b.Maker.Post<BankAccountResponse>(b.Url("/bank-accounts"),
            new CreateBankAccountRequest("PAYBILL", "Paybill", BankAccountKind.MobileMoney, b.Account("1130"), "Safaricom", "0"), HttpStatusCode.Created);
        var endpoint = await b.Maker.Post<MpesaEndpointResponse>(b.Url("/mpesa/endpoints"),
            new RegisterMpesaRequest(mpesa.Id, Random.Shared.Next(100000, 999999).ToString()), HttpStatusCode.Created);
        await factory.CreateClient().Post<MpesaAck>(new Uri(endpoint.ConfirmationUrl!).PathAndQuery, new
        {
            TransactionType = "Pay Bill", TransID = "SAFMON0001", TransTime = "20260115143000", TransAmount = "500.00",
            BusinessShortCode = endpoint.ShortCode, BillRefNumber = "NO-SUCH-REF", MSISDN = "254712345678", FirstName = "Jane", LastName = "W",
        });

        var state = factory.Services.GetRequiredService<OperationsState>();
        var health = factory.CreateClient();
        Assert.Equal(("Healthy", "Background jobs are off on this instance."), await Operations(health, HttpStatusCode.OK));

        // Two days on, the sale is still unsigned: an alert. Suspense is shown but is not an alert by itself.
        var later = DateTimeOffset.UtcNow.AddDays(2);
        var snapshot = await factory.Services.GetRequiredService<OperationsMonitorService>().CheckAsync(later, CancellationToken.None);
        Assert.Equal(1, snapshot.Tenants);
        Assert.Equal((1, 0, 1, 0), (snapshot.Counts.EtimsUnsignedOverDay, snapshot.Counts.EtimsRetrying, snapshot.Counts.MpesaInSuspense, snapshot.Counts.MpesaUnposted));
        Assert.Equal(["etims.unsigned_over_day"], snapshot.Counts.Alerts().Select(a => a.Signal));

        state.Enabled = true;
        try
        {
            var (status, description) = await Operations(health, HttpStatusCode.OK);
            Assert.Equal("Degraded", status);
            Assert.Contains("not signed by KRA", description);

            state.Set(snapshot with { CheckedAt = DateTimeOffset.UtcNow.AddHours(-1) });
            Assert.Equal("Unhealthy", (await Operations(health, HttpStatusCode.ServiceUnavailable)).Status);

            state.Set(new OperationsSnapshot(OperationsCounts.Zero, 1, DateTimeOffset.UtcNow));
            Assert.Equal(("Healthy", "No queue needs attention."), await Operations(health, HttpStatusCode.OK));
        }
        finally
        {
            state.Enabled = false;
        }

        // The liveness probe stays on the database alone.
        using var live = await health.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
    }

    [Theory]
    [InlineData("/api/v1/invoices", true)]
    [InlineData("/health", false)]
    [InlineData("/health/operations", false)]
    [InlineData("/api/v1/mpesa/c2b/secret/confirmation", false)]
    [InlineData("/api/v1/c2b/secret/confirmation", false)]
    public void Traces_leave_out_health_probes_and_callback_secrets(string path, bool traced) =>
        Assert.Equal(traced, Telemetry.Traced(new PathString(path)));

    private static async Task<(string Status, string Description)> Operations(HttpClient client, HttpStatusCode expected)
    {
        using var response = await client.GetAsync("/health/operations");
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {text}");
        using var json = JsonDocument.Parse(text);
        return (json.RootElement.GetProperty("status").GetString()!, json.RootElement.GetProperty("description").GetString()!);
    }
}

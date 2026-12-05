using System.Net.Http.Headers;
using Ecosys.Finance.Api.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;

namespace Ecosys.Finance.IntegrationTests;

/// <summary>
/// Runs the API in memory against a real PostgreSQL database, created for each test class and dropped afterwards.
/// Set ECOSYS_TEST_DB to point at another server (default: localhost, user postgres).
/// </summary>
public sealed class FinanceApiFactory : WebApplicationFactory<Program>
{
    public const string SigningKey = "integration-test-signing-key-0123456789abcdef";

    private static readonly string ServerConnection =
        Environment.GetEnvironmentVariable("ECOSYS_TEST_DB") ?? "Host=localhost;Port=5432;Username=postgres;Password=postgres";

    public FinanceApiFactory()
    {
        DatabaseName = $"ecosys_finance_test_{Guid.NewGuid():N}";
        ConnectionString = new NpgsqlConnectionStringBuilder(ServerConnection) { Database = DatabaseName }.ConnectionString;
    }

    public string DatabaseName { get; }
    public string ConnectionString { get; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Finance", ConnectionString);
        builder.UseSetting("Auth:Issuer", "ecosys-test");
        builder.UseSetting("Auth:Audience", "ecosys-finance");
        builder.UseSetting("Auth:SigningKey", SigningKey);
        builder.UseSetting("Database:MigrateOnStartup", "true");
    }

    /// <summary>An HTTP client signed in as the given user of the given tenant.</summary>
    public HttpClient ClientFor(Guid tenantId, string userId, params string[] permissions)
    {
        var client = CreateClient();
        var token = DevTokenEndpoint.Issue(
            new AuthOptions { Issuer = "ecosys-test", Audience = "ecosys-finance", SigningKey = SigningKey },
            tenantId, userId, permissions.Length == 0 ? [Permissions.All] : permissions);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var connection = new NpgsqlConnection(ServerConnection);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{DatabaseName}\" WITH (FORCE)", connection);
        await command.ExecuteNonQueryAsync();
    }
}

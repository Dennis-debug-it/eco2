using System.Text.Json;
using Ecosys.Finance.Infrastructure.Services.Monitoring;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Ecosys.Finance.Api;

/// <summary>
/// Metrics and traces over OpenTelemetry (OTLP), switched on by the standard OTEL_EXPORTER_OTLP_ENDPOINT setting:
/// ASP.NET Core, Kestrel, HTTP client, runtime and Npgsql, plus the finance meter's queue sizes.
/// </summary>
public static class Telemetry
{
    public static IServiceCollection AddFinanceTelemetry(this IServiceCollection services, IConfiguration configuration)
    {
        if (string.IsNullOrWhiteSpace(configuration["OTEL_EXPORTER_OTLP_ENDPOINT"])) return services;

        services.AddOpenTelemetry()
            .ConfigureResource(r => r.AddService(configuration["OTEL_SERVICE_NAME"] ?? "ecosys-finance-api"))
            .WithMetrics(m => m
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation()
                .AddMeter(FinanceMetrics.MeterName, "Npgsql")
                .AddOtlpExporter())
            .WithTracing(t => t
                .AddAspNetCoreInstrumentation(o => o.Filter = context => Traced(context.Request.Path))
                .AddHttpClientInstrumentation()
                .AddSource("Npgsql")
                .AddOtlpExporter());
        return services;
    }

    /// <summary>
    /// Health probes are not traced, and neither are M-Pesa callbacks: their path carries the endpoint's secret,
    /// which must not reach a tracing backend.
    /// </summary>
    public static bool Traced(PathString path) =>
        !path.StartsWithSegments("/health") && !path.StartsWithSegments("/api/v1/c2b") && !path.StartsWithSegments("/api/v1/mpesa/c2b");
}

public static class HealthEndpoints
{
    public const string Live = "live";
    public const string Operations = "operations";

    /// <summary>
    /// /health: the API and its database (for the load balancer and uptime checks).
    /// /health/operations: the work queues, as JSON. Degraded (still 200) when a queue needs a person;
    /// 503 when the checks have stopped. For internal monitoring: Nginx does not expose it.
    /// </summary>
    public static void MapFinanceHealthChecks(this WebApplication app)
    {
        app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = c => c.Tags.Contains(Live) }).AllowAnonymous();
        app.MapHealthChecks("/health/operations", new HealthCheckOptions
        {
            Predicate = c => c.Tags.Contains(Operations),
            ResponseWriter = WriteJson,
        }).AllowAnonymous();
    }

    private static Task WriteJson(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json";
        var entry = report.Entries.Values.FirstOrDefault();
        return context.Response.WriteAsync(JsonSerializer.Serialize(new
        {
            status = report.Status.ToString(),
            description = entry.Description,
            data = entry.Data,
        }, JsonSerializerOptions.Web));
    }
}

/// <summary>Reports the latest operations check: healthy, degraded with the queues that need a person, or stale.</summary>
public sealed class OperationsHealthCheck(OperationsState state, TimeProvider clock) : IHealthCheck
{
    /// <summary>Three missed checks: the monitor has stopped.</summary>
    public static readonly TimeSpan Stale = OperationsMonitorService.Interval * 3;

    private readonly DateTimeOffset started = clock.GetUtcNow();

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var now = clock.GetUtcNow();
        if (!state.Enabled) return Task.FromResult(HealthCheckResult.Healthy("Background jobs are off on this instance."));
        if (state.Latest is not { } snapshot)
            return Task.FromResult(now - started < Stale
                ? HealthCheckResult.Healthy("Waiting for the first check.")
                : HealthCheckResult.Unhealthy("No operations check has completed."));
        if (now - snapshot.CheckedAt > Stale)
            return Task.FromResult(HealthCheckResult.Unhealthy($"The last operations check was at {snapshot.CheckedAt:u}."));

        var alerts = snapshot.Counts.Alerts().ToList();
        var data = new Dictionary<string, object>
        {
            ["checkedAt"] = snapshot.CheckedAt,
            ["tenants"] = snapshot.Tenants,
            ["mpesa.suspense"] = snapshot.Counts.MpesaInSuspense,
        };
        foreach (var (signal, count, _) in alerts) data[signal] = count;
        return Task.FromResult(alerts.Count == 0
            ? HealthCheckResult.Healthy("No queue needs attention.", data)
            : HealthCheckResult.Degraded(string.Join(" ", alerts.Select(a => a.Action)), data: data));
    }
}

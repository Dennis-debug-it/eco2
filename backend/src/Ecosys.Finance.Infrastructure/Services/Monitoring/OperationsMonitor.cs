using System.Diagnostics.Metrics;
using Ecosys.Finance.Domain.Banking;
using Ecosys.Finance.Domain.Integration;
using Ecosys.Finance.Domain.Messaging;
using Ecosys.Finance.Domain.Tax;
using Ecosys.Finance.Infrastructure.Persistence;
using Ecosys.Finance.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Ecosys.Finance.Infrastructure.Services.Monitoring;

/// <summary>
/// The work queues that need a person when they back up, counted across all tenants. Every count except
/// <see cref="MpesaInSuspense"/> is an alert when it is above zero (docs/operations.md, "Monitoring and alerts").
/// </summary>
public sealed record OperationsCounts(
    int EtimsRetrying, int EtimsUnsignedOverDay, int EtimsRejectedThisWeek, int IntegrationFailedOverHour, int EmailFailedThisWeek,
    int MpesaUnposted, int MpesaInSuspense)
{
    public static readonly OperationsCounts Zero = new(0, 0, 0, 0, 0, 0, 0);

    public OperationsCounts Add(OperationsCounts other) => new(
        EtimsRetrying + other.EtimsRetrying, EtimsUnsignedOverDay + other.EtimsUnsignedOverDay, EtimsRejectedThisWeek + other.EtimsRejectedThisWeek,
        IntegrationFailedOverHour + other.IntegrationFailedOverHour, EmailFailedThisWeek + other.EmailFailedThisWeek,
        MpesaUnposted + other.MpesaUnposted, MpesaInSuspense + other.MpesaInSuspense);

    /// <summary>Signal name, count, and what a person should do, for each count that is an alert.</summary>
    public IEnumerable<(string Signal, int Count, string Action)> Alerts()
    {
        if (EtimsRetrying > 0) yield return ("etims.retrying", EtimsRetrying, "eTIMS submissions failing repeatedly: check KRA's service and the eTIMS screen.");
        if (EtimsUnsignedOverDay > 0) yield return ("etims.unsigned_over_day", EtimsUnsignedOverDay, "Sales not signed by KRA within 24 hours.");
        if (EtimsRejectedThisWeek > 0) yield return ("etims.rejected", EtimsRejectedThisWeek, "KRA rejected invoices this week: correct them with credit notes.");
        if (IntegrationFailedOverHour > 0) yield return ("integration.failed", IntegrationFailedOverHour, "Integration events failed for over an hour: fix and retry them in the inbox.");
        if (EmailFailedThisWeek > 0) yield return ("email.failed", EmailFailedThisWeek, "Emails failed this week: check the mail server settings.");
        if (MpesaUnposted > 0) yield return ("mpesa.unposted", MpesaUnposted, "M-Pesa payments received but not posted for over 15 minutes.");
    }
}

public sealed record OperationsSnapshot(OperationsCounts Counts, int Tenants, DateTimeOffset CheckedAt);

/// <summary>The latest check, shared by the health check and the metrics.</summary>
public sealed class OperationsState
{
    private volatile OperationsSnapshot? latest;

    public OperationsSnapshot? Latest => latest;

    /// <summary>False when background jobs are switched off, so no check will ever run.</summary>
    public bool Enabled { get; set; }

    public void Set(OperationsSnapshot snapshot) => latest = snapshot;
}

/// <summary>Counts the queues of the tenant in scope; row-level security keeps it to that tenant.</summary>
public sealed class OperationsCounter(FinanceDbContext db)
{
    public async Task<OperationsCounts> CountAsync(DateTimeOffset now, CancellationToken ct)
    {
        var day = now.AddHours(-24);
        var week = now.AddDays(-7);
        var hour = now.AddHours(-1);
        var quarter = now.AddMinutes(-15);
        return new OperationsCounts(
            await db.EtimsSubmissions.CountAsync(s => s.Status == EtimsStatus.Pending && s.Attempts >= EtimsSubmission.AlertAfterAttempts, ct),
            await db.EtimsSubmissions.CountAsync(s => s.Status == EtimsStatus.Pending && s.CreatedAt <= day, ct),
            await db.EtimsSubmissions.CountAsync(s => s.Status == EtimsStatus.Rejected && s.CompletedAt >= week, ct),
            await db.IntegrationEvents.CountAsync(e => e.Status == IntegrationEventStatus.Failed && e.ReceivedAt <= hour, ct),
            await db.EmailMessages.CountAsync(m => m.Status == EmailStatus.Failed && m.CreatedAt >= week, ct),
            await db.MpesaTransactions.CountAsync(t => t.Status == MpesaStatus.Received && t.ReceivedAt <= quarter, ct),
            await db.MpesaTransactions.CountAsync(t => t.Status == MpesaStatus.Suspense, ct));
    }

    /// <summary>Tenants with background work: eTIMS, scheduled work (integrations, email) or M-Pesa. Read from tables with no tenant policy.</summary>
    public async Task<List<Guid>> TenantsAsync(CancellationToken ct)
    {
        var jobs = await db.JobTenants.AsNoTracking().Select(j => j.TenantId).Distinct().ToListAsync(ct);
        var mpesa = await db.MpesaEndpoints.AsNoTracking().Where(e => e.IsActive).Select(e => e.TenantId).Distinct().ToListAsync(ct);
        return jobs.Union(mpesa).Order().ToList();
    }
}

/// <summary>
/// Checks the queues every few minutes, tenant by tenant. Each alert is logged as a warning with its signal name,
/// so a log-based alert can fire on it, and is published as a metric and on /health/operations.
/// </summary>
public sealed class OperationsMonitorService(IServiceScopeFactory scopes, OperationsState state, TimeProvider clock, ILogger<OperationsMonitorService> logger)
    : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        state.Enabled = true;
        return base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                await CheckAsync(clock.GetUtcNow(), stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Operations check failed.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>One check of every tenant, as of <paramref name="now"/>.</summary>
    public async Task<OperationsSnapshot> CheckAsync(DateTimeOffset now, CancellationToken ct)
    {
        List<Guid> tenants;
        using (var scope = scopes.CreateScope())
            tenants = await scope.ServiceProvider.GetRequiredService<OperationsCounter>().TenantsAsync(ct);

        var total = OperationsCounts.Zero;
        foreach (var tenant in tenants)
        {
            using var scope = scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<TenantScope>().Enter(tenant, "system:monitor");
            var counts = await scope.ServiceProvider.GetRequiredService<OperationsCounter>().CountAsync(now, ct);
            foreach (var (signal, count, action) in counts.Alerts())
                logger.LogWarning("Operations alert {Signal}: {Count} for tenant {Tenant}. {Action}", signal, count, tenant, action);
            total = total.Add(counts);
        }

        var snapshot = new OperationsSnapshot(total, tenants.Count, now);
        state.Set(snapshot);
        return snapshot;
    }
}

/// <summary>
/// The finance meter, "Ecosys.Finance": queue sizes from the latest operations check, exported over OpenTelemetry
/// with the ASP.NET Core, HTTP client and runtime metrics.
/// </summary>
public sealed class FinanceMetrics
{
    public const string MeterName = "Ecosys.Finance";

    public FinanceMetrics(IMeterFactory meters, OperationsState state, TimeProvider clock)
    {
        var meter = meters.Create(MeterName);
        void Gauge(string name, string description, Func<OperationsCounts, int> value) =>
            meter.CreateObservableGauge(name, () => state.Latest is { } s ? new[] { new Measurement<int>(value(s.Counts)) } : [],
                unit: "{item}", description: description);

        Gauge("ecosys.finance.etims.retrying", "eTIMS submissions still pending after repeated failures", c => c.EtimsRetrying);
        Gauge("ecosys.finance.etims.unsigned_over_day", "Sales waiting more than 24 hours for KRA's signature", c => c.EtimsUnsignedOverDay);
        Gauge("ecosys.finance.etims.rejected", "Invoices KRA rejected in the last 7 days", c => c.EtimsRejectedThisWeek);
        Gauge("ecosys.finance.integration.failed", "Integration events failed for more than an hour", c => c.IntegrationFailedOverHour);
        Gauge("ecosys.finance.email.failed", "Emails that failed in the last 7 days", c => c.EmailFailedThisWeek);
        Gauge("ecosys.finance.mpesa.unposted", "M-Pesa payments received but not posted after 15 minutes", c => c.MpesaUnposted);
        Gauge("ecosys.finance.mpesa.suspense", "M-Pesa payments waiting to be assigned to a customer", c => c.MpesaInSuspense);
        meter.CreateObservableGauge("ecosys.finance.operations.check_age",
            () => state.Latest is { } s ? new[] { new Measurement<double>((clock.GetUtcNow() - s.CheckedAt).TotalSeconds) } : [],
            unit: "s", description: "Time since the last operations check; grows if the monitor stops");
    }
}

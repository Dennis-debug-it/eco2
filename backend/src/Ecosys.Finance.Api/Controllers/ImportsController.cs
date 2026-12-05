using Microsoft.AspNetCore.RateLimiting;
using System.Text;
using Ecosys.Finance.Api.Auth;
using Ecosys.Finance.Domain.Common;
using Ecosys.Finance.Domain.Migration;
using Ecosys.Finance.Infrastructure.Services.Migration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecosys.Finance.Api.Controllers;

public sealed record ImportBatchResponse(
    Guid Id, ImportKind Kind, ImportStatus Status, string FileName, DateOnly? OpeningDate, int RowCount,
    IReadOnlyList<string> Errors, IReadOnlyList<string> Summary, string CreatedBy, DateTimeOffset CreatedAt, DateTimeOffset? ValidatedAt,
    string? CommittedBy, DateTimeOffset? CommittedAt, string? DiscardedBy, DateTimeOffset? DiscardedAt)
{
    public static ImportBatchResponse From(ImportBatch b) => new(b.Id, b.Kind, b.Status, b.FileName, b.OpeningDate, b.RowCount,
        b.Errors, b.Summary, b.CreatedBy, b.CreatedAt, b.ValidatedAt, b.CommittedBy, b.CommittedAt, b.DiscardedBy, b.DiscardedAt);
}

/// <summary>
/// Data migration from a previous system, one CSV file at a time: upload (validated at once by a dry run),
/// review the errors or the summary, then commit or discard. Import in this order: accounts, customers,
/// suppliers, open receivables, open payables, opening balances.
/// </summary>
[ApiController]
[Route("api/v1/companies/{companyId:guid}/imports")]
[Authorize(Permissions.MigrationManage)]
[EnableRateLimiting(RateLimits.Heavy)]
public sealed class ImportsController(ImportService imports) : ControllerBase
{
    /// <summary>An empty CSV file with the column headings for a kind of import.</summary>
    [HttpGet("templates/{kind}")]
    public FileContentResult Template(ImportKind kind) =>
        File(Encoding.UTF8.GetBytes(ImportService.Template(kind)), "text/csv", $"{kind.ToString().ToLowerInvariant()}-template.csv");

    [HttpPost]
    [RequestSizeLimit(ImportBatch.MaxBytes + 64 * 1024)]
    public async Task<ActionResult<ImportBatchResponse>> Upload(Guid companyId, [FromQuery] ImportKind kind, [FromQuery] DateOnly? openingDate,
        IFormFile file, CancellationToken ct)
    {
        if (file.Length == 0 || file.Length > ImportBatch.MaxBytes)
            throw new DomainException("validation", "Upload a CSV file of up to 5 MB.");
        using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var batch = await imports.UploadAsync(companyId, kind, Path.GetFileName(file.FileName), await reader.ReadToEndAsync(ct), openingDate, ct);
        return CreatedAtAction(nameof(Get), new { companyId, batchId = batch.Id }, ImportBatchResponse.From(batch));
    }

    [HttpGet]
    public async Task<IEnumerable<ImportBatchResponse>> List(Guid companyId, CancellationToken ct) =>
        (await imports.ListAsync(companyId, ct)).Select(ImportBatchResponse.From);

    [HttpGet("{batchId:guid}")]
    public async Task<ImportBatchResponse> Get(Guid companyId, Guid batchId, CancellationToken ct) =>
        ImportBatchResponse.From(await imports.GetAsync(companyId, batchId, ct));

    [HttpPost("{batchId:guid}/commit")]
    public async Task<ImportBatchResponse> Commit(Guid companyId, Guid batchId, CancellationToken ct) =>
        ImportBatchResponse.From(await imports.CommitAsync(companyId, batchId, ct));

    [HttpPost("{batchId:guid}/discard")]
    public async Task<ImportBatchResponse> Discard(Guid companyId, Guid batchId, CancellationToken ct) =>
        ImportBatchResponse.From(await imports.DiscardAsync(companyId, batchId, ct));
}

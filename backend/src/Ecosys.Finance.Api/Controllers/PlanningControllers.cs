using System.Text;
using Ecosys.Finance.Api.Auth;
using Ecosys.Finance.Domain.Budgets;
using Ecosys.Finance.Domain.Common;
using Ecosys.Finance.Domain.Dimensions;
using Ecosys.Finance.Infrastructure.Reporting;
using Ecosys.Finance.Infrastructure.Services.Planning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecosys.Finance.Api.Controllers;

public sealed record DimensionResponse(
    Guid Id, DimensionType Type, string Code, string Name, Guid? ParentId, string? ManagerUserId, bool IsActive,
    Guid? CustomerId, DateOnly? StartDate, DateOnly? EndDate, decimal? ContractValue, ProjectStatus? ProjectStatus,
    ProjectKind? ProjectKind = null, decimal? EstimatedTotalCost = null)
{
    public static DimensionResponse From(Dimension d) => new(d.Id, d.Type, d.Code, d.Name, d.ParentId, d.ManagerUserId, d.IsActive,
        d.CustomerId, d.StartDate, d.EndDate, d.ContractValue, d.ProjectStatus, d.ProjectKind, d.EstimatedTotalCost);
}

public sealed record DimensionRuleResponse(Guid AccountId, DimensionType Type);

/// <summary>
/// Cost centres, departments and projects: tags on journal, invoice and cashbook lines that reports filter and group by.
/// A cost centre or project can sit under a parent, and reports on the parent include its children.
/// </summary>
[ApiController]
[Route("api/v1/companies/{companyId:guid}/dimensions")]
public sealed class DimensionsController(DimensionService service) : ControllerBase
{
    [HttpGet]
    [Authorize(Permissions.LedgerView)]
    public async Task<IEnumerable<DimensionResponse>> List(Guid companyId, CancellationToken ct, [FromQuery] DimensionType? type = null,
        [FromQuery] bool includeInactive = false) =>
        (await service.ListAsync(companyId, type, includeInactive, ct)).Select(DimensionResponse.From);

    [HttpGet("{id:guid}")]
    [Authorize(Permissions.LedgerView)]
    public async Task<DimensionResponse> Get(Guid companyId, Guid id, CancellationToken ct) => DimensionResponse.From(await service.GetAsync(companyId, id, ct));

    [HttpPost]
    [Authorize(Permissions.DimensionsManage)]
    [RequiresEdition(Edition.Professional)]
    public async Task<ActionResult<DimensionResponse>> Create(Guid companyId, DimensionRequest request, CancellationToken ct)
    {
        var dimension = await service.CreateAsync(companyId, request, ct);
        return CreatedAtAction(nameof(Get), new { companyId, id = dimension.Id }, DimensionResponse.From(dimension));
    }

    [HttpPut("{id:guid}")]
    [Authorize(Permissions.DimensionsManage)]
    [RequiresEdition(Edition.Professional)]
    public async Task<DimensionResponse> Update(Guid companyId, Guid id, DimensionUpdateRequest request, CancellationToken ct) =>
        DimensionResponse.From(await service.UpdateAsync(companyId, id, request, ct));

    /// <summary>Customer, dates, contract value and status of a project.</summary>
    [HttpPut("{id:guid}/project")]
    [Authorize(Permissions.DimensionsManage)]
    [RequiresEdition(Edition.Professional)]
    public async Task<DimensionResponse> SetProject(Guid companyId, Guid id, ProjectDetailsRequest request, CancellationToken ct) =>
        DimensionResponse.From(await service.SetProjectAsync(companyId, id, request, ct));

    [HttpGet("rules")]
    [Authorize(Permissions.LedgerView)]
    public async Task<IEnumerable<DimensionRuleResponse>> Rules(Guid companyId, CancellationToken ct) =>
        (await service.RulesAsync(companyId, ct)).Select(r => new DimensionRuleResponse(r.AccountId, r.Type));

    /// <summary>Sets the dimensions every line on the account must carry; an empty list removes the requirement.</summary>
    [HttpPut("rules")]
    [Authorize(Permissions.DimensionsManage)]
    [RequiresEdition(Edition.Professional)]
    public async Task<IEnumerable<DimensionRuleResponse>> SetRules(Guid companyId, DimensionRulesRequest request, CancellationToken ct) =>
        (await service.SetRulesAsync(companyId, request, ct)).Select(r => new DimensionRuleResponse(r.AccountId, r.Type));
}

public sealed record BudgetResponse(
    Guid Id, Guid FiscalYearId, BudgetKind Kind, string Name, int Revision, Guid? RevisionOf, int PeriodCount, string? Notes,
    BudgetStatus Status, DateOnly? ActualsThrough, decimal Income, decimal Expenses, IReadOnlyList<BudgetLine>? Lines,
    string CreatedBy, DateTimeOffset CreatedAt, string? SubmittedBy, DateTimeOffset? SubmittedAt, string? ApprovedBy,
    DateTimeOffset? ApprovedAt, string? ReturnReason, DateTimeOffset? SupersededAt)
{
    public static BudgetResponse From(Budget b, IReadOnlyDictionary<Guid, Domain.Ledger.AccountType>? types = null, bool lines = true) => new(
        b.Id, b.FiscalYearId, b.Kind, b.Name, b.Revision, b.RevisionOf, b.PeriodCount, b.Notes, b.Status, b.ActualsThrough,
        Sum(b, types, Domain.Ledger.AccountType.Revenue), Sum(b, types, Domain.Ledger.AccountType.Expense), lines ? b.Lines : null,
        b.CreatedBy, b.CreatedAt, b.SubmittedBy, b.SubmittedAt, b.ApprovedBy, b.ApprovedAt, b.ReturnReason, b.SupersededAt);

    private static decimal Sum(Budget b, IReadOnlyDictionary<Guid, Domain.Ledger.AccountType>? types, Domain.Ledger.AccountType type) =>
        types is null ? 0m : b.Lines.Where(l => types.GetValueOrDefault(l.AccountId) == type).Sum(l => l.Total);
}

public sealed record BudgetReturnRequest(string Reason);

public sealed record RollForwardRequest(DateOnly ActualsThrough);

/// <summary>
/// Budgets and forecasts for a fiscal year, by account and period, optionally by branch and dimension. Prepared in
/// draft, submitted, and approved by someone else; a change to an approved version is a new revision that supersedes it
/// when approved.
/// </summary>
[RequiresEdition(Edition.Professional)]
[ApiController]
[Route("api/v1/companies/{companyId:guid}/budgets")]
public sealed class BudgetsController(BudgetService service, Infrastructure.Persistence.FinanceDbContext db) : ControllerBase
{
    [HttpGet]
    [Authorize(Permissions.LedgerView)]
    public async Task<IEnumerable<BudgetResponse>> List(Guid companyId, CancellationToken ct, [FromQuery] Guid? fiscalYearId = null, [FromQuery] BudgetKind? kind = null)
    {
        var budgets = await service.ListAsync(companyId, fiscalYearId, kind, ct);
        var types = await TypesAsync(companyId, ct);
        return budgets.Select(b => BudgetResponse.From(b, types, lines: false));
    }

    [HttpGet("{id:guid}")]
    [Authorize(Permissions.LedgerView)]
    public async Task<BudgetResponse> Get(Guid companyId, Guid id, CancellationToken ct) => await Respond(companyId, await service.GetAsync(companyId, id, ct), ct);

    [HttpPost]
    [Authorize(Permissions.BudgetsManage)]
    public async Task<ActionResult<BudgetResponse>> Create(Guid companyId, BudgetRequest request, CancellationToken ct)
    {
        var budget = await service.CreateAsync(companyId, request, ct);
        return CreatedAtAction(nameof(Get), new { companyId, id = budget.Id }, await Respond(companyId, budget, ct));
    }

    [HttpPut("{id:guid}")]
    [Authorize(Permissions.BudgetsManage)]
    public async Task<BudgetResponse> Update(Guid companyId, Guid id, BudgetUpdateRequest request, CancellationToken ct) =>
        await Respond(companyId, await service.UpdateAsync(companyId, id, request, ct), ct);

    [HttpDelete("{id:guid}")]
    [Authorize(Permissions.BudgetsManage)]
    public async Task<IActionResult> Delete(Guid companyId, Guid id, CancellationToken ct)
    {
        await service.DeleteAsync(companyId, id, ct);
        return NoContent();
    }

    /// <summary>A CSV with the columns for a budget's lines.</summary>
    [HttpGet("template.csv")]
    [Authorize(Permissions.LedgerView)]
    public FileContentResult Template([FromQuery] int periods = 12) =>
        File(Encoding.UTF8.GetBytes("account_code,branch_code,cost_centre,department,project," + string.Join(",", Enumerable.Range(1, Math.Clamp(periods, 1, 13)).Select(n => $"p{n}")) + ",annual\n"),
            "text/csv", "budget-template.csv");

    /// <summary>Replaces a draft's lines from a CSV file.</summary>
    [HttpPost("{id:guid}/import")]
    [Authorize(Permissions.BudgetsManage)]
    [RequestSizeLimit(2 * 1024 * 1024)]
    public async Task<BudgetResponse> Import(Guid companyId, Guid id, IFormFile file, CancellationToken ct)
    {
        if (file.Length == 0) throw new DomainException("validation", "Upload a CSV file.");
        using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return await Respond(companyId, await service.ImportLinesAsync(companyId, id, await reader.ReadToEndAsync(ct), ct), ct);
    }

    [HttpPost("{id:guid}/submit")]
    [Authorize(Permissions.BudgetsManage)]
    public async Task<BudgetResponse> Submit(Guid companyId, Guid id, CancellationToken ct) =>
        await Respond(companyId, await service.SubmitAsync(companyId, id, ct), ct);

    [HttpPost("{id:guid}/return")]
    [Authorize(Permissions.BudgetsApprove)]
    public async Task<BudgetResponse> Return(Guid companyId, Guid id, BudgetReturnRequest request, CancellationToken ct) =>
        await Respond(companyId, await service.ReturnAsync(companyId, id, request.Reason, ct), ct);

    [HttpPost("{id:guid}/approve")]
    [Authorize(Permissions.BudgetsApprove)]
    public async Task<BudgetResponse> Approve(Guid companyId, Guid id, CancellationToken ct) =>
        await Respond(companyId, await service.ApproveAsync(companyId, id, ct), ct);

    /// <summary>A new draft revision of an approved version.</summary>
    [HttpPost("{id:guid}/revise")]
    [Authorize(Permissions.BudgetsManage)]
    public async Task<BudgetResponse> Revise(Guid companyId, Guid id, CancellationToken ct) =>
        await Respond(companyId, await service.ReviseAsync(companyId, id, ct), ct);

    /// <summary>A draft revision of an approved forecast with actual results for the periods ended by the date.</summary>
    [HttpPost("{id:guid}/roll-forward")]
    [Authorize(Permissions.BudgetsManage)]
    public async Task<BudgetResponse> RollForward(Guid companyId, Guid id, RollForwardRequest request, CancellationToken ct) =>
        await Respond(companyId, await service.RollForwardAsync(companyId, id, request.ActualsThrough, ct), ct);

    private async Task<BudgetResponse> Respond(Guid companyId, Budget budget, CancellationToken ct) => BudgetResponse.From(budget, await TypesAsync(companyId, ct));

    private async Task<Dictionary<Guid, Domain.Ledger.AccountType>> TypesAsync(Guid companyId, CancellationToken ct) =>
        await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToDictionaryAsync(
            db.Accounts.Where(a => a.CompanyId == companyId && (a.Type == Domain.Ledger.AccountType.Revenue || a.Type == Domain.Ledger.AccountType.Expense)),
            a => a.Id, a => a.Type, ct);
}

[RequiresEdition(Edition.Professional)]
[ApiController]
[Route("api/v1/companies/{companyId:guid}/reports")]
public sealed class PlanningReportsController(PlanningReports reports) : ControllerBase
{
    [HttpGet("budget-vs-actual")]
    [Authorize(Permissions.LedgerView)]
    public Task<BudgetVsActual> BudgetVsActual(Guid companyId, [FromQuery] Guid budgetId, CancellationToken ct, [FromQuery] int? throughPeriod = null,
        [FromQuery] Guid? branchId = null, [FromQuery] Guid? costCentreId = null, [FromQuery] Guid? departmentId = null, [FromQuery] Guid? projectId = null) =>
        reports.BudgetVsActualAsync(companyId, budgetId, throughPeriod, new LineFilter(branchId, costCentreId, departmentId, projectId), ct);

    [HttpGet("rolling-forecast")]
    [Authorize(Permissions.LedgerView)]
    public Task<RollingForecast> RollingForecast(Guid companyId, [FromQuery] Guid forecastId, [FromQuery] DateOnly asOf, CancellationToken ct,
        [FromQuery] Guid? budgetId = null) =>
        reports.RollingForecastAsync(companyId, forecastId, asOf, budgetId, ct);

    [HttpGet("project-profitability")]
    [Authorize(Permissions.LedgerView)]
    public Task<ProjectProfitability> ProjectProfitability(Guid companyId, [FromQuery] DateOnly to, CancellationToken ct, [FromQuery] DateOnly? from = null,
        [FromQuery] Guid? projectId = null) =>
        reports.ProjectProfitabilityAsync(companyId, from, to, projectId, ct);
}

/// <summary>Job and project costing: profitability by customer, contract, work order, site and dimension; cost centres; contract WIP.</summary>
[RequiresEdition(Edition.Professional)]
[ApiController]
[Route("api/v1/companies/{companyId:guid}/reports")]
public sealed class CostingReportsController(CostingReports reports) : ControllerBase
{
    [HttpGet("profitability")]
    [Authorize(Permissions.LedgerView)]
    public Task<Profitability> Profitability(Guid companyId, [FromQuery] ProfitabilityBy by, [FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken ct) =>
        reports.ProfitabilityAsync(companyId, by, from, to, ct);

    [HttpGet("cost-centre-performance")]
    [Authorize(Permissions.LedgerView)]
    public Task<CostCentrePerformance> CostCentrePerformance(Guid companyId, [FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken ct,
        [FromQuery] Guid? budgetId = null) =>
        reports.CostCentrePerformanceAsync(companyId, from, to, budgetId, ct);

    [HttpGet("contract-wip")]
    [Authorize(Permissions.LedgerView)]
    public Task<ContractWip> ContractWip(Guid companyId, [FromQuery] DateOnly asOf, CancellationToken ct) =>
        reports.ContractWipAsync(companyId, asOf, ct);

    /// <summary>Drafts the revenue adjustment journal; it reverses the next day and needs approval like any manual journal.</summary>
    [HttpPost("contract-wip/journal")]
    [Authorize(Permissions.JournalsCreate)]
    public async Task<ActionResult<Contracts.JournalResponse>> ContractWipJournal(Guid companyId, ContractWipJournalRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, Contracts.JournalResponse.From(await reports.DraftContractWipJournalAsync(companyId, request, ct)));
}

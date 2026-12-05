using Ecosys.Finance.Api.Auth;
using Ecosys.Finance.Api.Contracts;
using Ecosys.Finance.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecosys.Finance.Api.Controllers;

[ApiController]
[Route("api/v1/currencies")]
public sealed class CurrenciesController(SetupService setup) : ControllerBase
{
    [HttpGet]
    public async Task<IEnumerable<CurrencyResponse>> List(CancellationToken ct) =>
        (await setup.ListCurrenciesAsync(ct)).Select(CurrencyResponse.From);
}

[ApiController]
[Route("api/v1/companies")]
public sealed class CompaniesController(SetupService setup) : ControllerBase
{
    [HttpGet]
    [Authorize(Permissions.LedgerView)]
    public async Task<IEnumerable<CompanyResponse>> List(CancellationToken ct) =>
        (await setup.ListCompaniesAsync(ct)).Select(CompanyResponse.From);

    [HttpGet("{companyId:guid}")]
    [Authorize(Permissions.LedgerView)]
    public async Task<CompanyResponse> Get(Guid companyId, CancellationToken ct) =>
        CompanyResponse.From(await setup.GetCompanyAsync(companyId, ct));

    [HttpPost]
    [Authorize(Permissions.SetupManage)]
    public async Task<ActionResult<CompanyResponse>> Create(CreateCompanyRequest request, CancellationToken ct)
    {
        var company = await setup.CreateCompanyAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { companyId = company.Id }, CompanyResponse.From(company));
    }

    [HttpPut("{companyId:guid}")]
    [Authorize(Permissions.SetupManage)]
    public async Task<CompanyResponse> Update(Guid companyId, UpdateCompanyRequest request, CancellationToken ct) =>
        CompanyResponse.From(await setup.UpdateCompanyAsync(companyId, request, ct));
}

[ApiController]
[Route("api/v1/companies/{companyId:guid}/branches")]
public sealed class BranchesController(SetupService setup) : ControllerBase
{
    [HttpGet]
    [Authorize(Permissions.LedgerView)]
    public async Task<IEnumerable<BranchResponse>> List(Guid companyId, CancellationToken ct) =>
        (await setup.ListBranchesAsync(companyId, ct)).Select(BranchResponse.From);

    [HttpPost]
    [Authorize(Permissions.SetupManage)]
    public async Task<ActionResult<BranchResponse>> Create(Guid companyId, CreateBranchRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, BranchResponse.From(await setup.CreateBranchAsync(companyId, request, ct)));

    [HttpPut("{branchId:guid}")]
    [Authorize(Permissions.SetupManage)]
    public async Task<BranchResponse> Update(Guid companyId, Guid branchId, UpdateBranchRequest request, CancellationToken ct) =>
        BranchResponse.From(await setup.UpdateBranchAsync(companyId, branchId, request, ct));
}

[ApiController]
[Route("api/v1/companies/{companyId:guid}/exchange-rates")]
public sealed class ExchangeRatesController(SetupService setup) : ControllerBase
{
    [HttpGet]
    [Authorize(Permissions.LedgerView)]
    public async Task<IEnumerable<ExchangeRateResponse>> List(Guid companyId, [FromQuery] string? fromCurrency, CancellationToken ct) =>
        (await setup.ListExchangeRatesAsync(companyId, fromCurrency, ct)).Select(ExchangeRateResponse.From);

    [HttpPost]
    [Authorize(Permissions.SetupManage)]
    public async Task<ActionResult<ExchangeRateResponse>> Create(Guid companyId, CreateExchangeRateRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, ExchangeRateResponse.From(await setup.CreateExchangeRateAsync(companyId, request, ct)));
}

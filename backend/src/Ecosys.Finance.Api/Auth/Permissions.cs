namespace Ecosys.Finance.Api.Auth;

/// <summary>
/// Permissions carried as "permission" claims in the access token issued by Ecosys authentication.
/// "finance.*" grants all of them.
/// </summary>
public static class Permissions
{
    public const string ClaimType = "permission";
    public const string All = "finance.*";

    public const string SetupManage = "finance.setup.manage";
    public const string AccountsManage = "finance.accounts.manage";
    public const string PeriodsClose = "finance.periods.close";
    public const string PeriodsReopen = "finance.periods.reopen";
    public const string JournalsCreate = "finance.journals.create";
    public const string JournalsApprove = "finance.journals.approve";
    public const string JournalsReverse = "finance.journals.reverse";
    public const string PostingsSystem = "finance.postings.system";
    public const string LedgerView = "finance.ledger.view";
    public const string AuditView = "finance.audit.view";
    public const string TaxManage = "finance.tax.manage";
    public const string YearEndClose = "finance.yearend.close";

    public static readonly IReadOnlyList<string> Every =
    [
        SetupManage, AccountsManage, PeriodsClose, PeriodsReopen, JournalsCreate,
        JournalsApprove, JournalsReverse, PostingsSystem, LedgerView, AuditView, TaxManage, YearEndClose,
    ];
}

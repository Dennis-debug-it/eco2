using Ecosys.Finance.Domain.Common;
using Ecosys.Finance.Domain.Periods;
using static Ecosys.Finance.Domain.Tests.TestData;

namespace Ecosys.Finance.Domain.Tests;

public class PeriodTests
{
    [Fact]
    public void Calendar_year_gets_twelve_monthly_periods()
    {
        var year = FiscalYear.Create(CompanyId, "FY2026", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31));

        Assert.Equal(12, year.Periods.Count);
        Assert.Equal(new DateOnly(2026, 2, 28), year.Periods[1].EndDate);
        Assert.Equal("FY2026-P12", year.Periods[11].Name);
        Assert.Equal(new DateOnly(2026, 12, 31), year.Periods[11].EndDate);
    }

    [Fact]
    public void July_to_June_year_covers_a_leap_february()
    {
        var year = FiscalYear.Create(CompanyId, "FY2027", new DateOnly(2027, 7, 1), new DateOnly(2028, 6, 30));

        Assert.Equal(12, year.Periods.Count);
        Assert.Equal(new DateOnly(2028, 2, 29), year.Periods[7].EndDate);
        AssertContiguous(year);
    }

    [Fact]
    public void Mid_month_start_gives_a_short_first_period()
    {
        var year = FiscalYear.Create(CompanyId, "FY2026", new DateOnly(2026, 3, 15), new DateOnly(2027, 3, 14));

        Assert.Equal(new DateOnly(2026, 3, 31), year.Periods[0].EndDate);
        Assert.Equal(new DateOnly(2027, 3, 14), year.Periods[^1].EndDate);
        AssertContiguous(year);
    }

    [Fact]
    public void Year_longer_than_eighteen_months_is_refused() =>
        Assert.ThrowsAny<DomainException>(() => FiscalYear.Create(CompanyId, "X", new DateOnly(2026, 1, 1), new DateOnly(2027, 7, 1)));

    [Fact]
    public void Reopening_needs_a_reason_and_is_recorded()
    {
        var period = FiscalYear.Create(CompanyId, "FY2026", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)).Periods[0];

        var close = period.Close("controller", null, Now);
        Assert.Equal(PeriodStatus.Closed, period.Status);
        Assert.Equal(PeriodStatus.Closed, close.ToStatus);

        Assert.ThrowsAny<DomainException>(() => period.Reopen("controller", "  ", Now));
        var reopen = period.Reopen("controller", "Late supplier invoice", Now);
        Assert.Equal(PeriodStatus.Open, period.Status);
        Assert.Equal("Late supplier invoice", reopen.Reason);
        Assert.Equal("controller", reopen.ChangedBy);
    }

    private static void AssertContiguous(FiscalYear year)
    {
        Assert.Equal(year.StartDate, year.Periods[0].StartDate);
        Assert.Equal(year.EndDate, year.Periods[^1].EndDate);
        for (var i = 1; i < year.Periods.Count; i++)
            Assert.Equal(year.Periods[i - 1].EndDate.AddDays(1), year.Periods[i].StartDate);
    }
}

using Finance.Api.Domain.Returns;

namespace Finance.Api.Tests.Unit;

/// <summary>Spec 039 unit tests 1–4: one CDB's days, worked by hand.</summary>
public sealed class FixedIncomeSeriesTests
{
    /// <summary>0.5% a day of CDI, at 200% of it: the CDB grows 1% on each day that has a rate.</summary>
    private static readonly DailyPoint[] Cdi = [new(Day(2), 0.5m), new(Day(4), 0.5m)];

    private static DateOnly Day(int day) => new(2026, 1, day);

    private static FixedIncomeReading Reading(int day, decimal value, decimal? invested = 1000m) => new(Day(day), value, invested);

    private static IReadOnlyList<ReturnDay> Build(
        int last, FixedIncomeReading[] readings, int? bought = 1, string? rateType = "CDI", DailyPoint[]? cdi = null) =>
        FixedIncomeSeries.Build(
            readings, bought is { } day ? Day(day) : null, 200m, rateType, cdi ?? Cdi, Day(last));

    private static ReturnDay Held(int day, decimal value, decimal flow = 0m) => new(Day(day), value, 0m, flow);

    /// <summary>g = 1, 1.01, 1.01, 1.0201: the 2nd has 0.01/0.0201 of the bank's 40.20.</summary>
    [Fact]
    public void Between_the_purchase_and_the_first_reading_the_path_follows_the_cdi() =>
        Assert.Equal(
            [Held(1, 1000m, 1000m), Held(2, 1020m), Held(3, 1020m), Held(4, 1040.20m)],
            Build(4, [Reading(4, 1040.20m)]));

    [Theory]
    [InlineData("CDI", false)]
    [InlineData("IPCA", true)]
    [InlineData(null, true)]
    public void With_no_cdi_or_another_kind_of_rate_the_path_is_a_line(string? rateType, bool hasCdi) =>
        Assert.Equal(
            [Held(1, 1000m, 1000m), Held(2, 1013.40m), Held(3, 1026.80m), Held(4, 1040.20m)],
            Build(4, [Reading(4, 1040.20m)], rateType: rateType, cdi: hasCdi ? Cdi : []));

    [Fact]
    public void The_path_stops_on_the_last_day_even_before_the_first_reading() =>
        Assert.Equal([Held(1, 1000m, 1000m), Held(2, 1020m)], Build(2, [Reading(4, 1040.20m)]));

    [Fact]
    public void A_reading_is_carried_over_the_days_without_one() =>
        Assert.Equal(
            [Held(1, 1000m, 1000m), Held(2, 1005m), Held(3, 1005m), Held(4, 1012m), Held(5, 1012m)],
            Build(5, [Reading(4, 1012m), Reading(2, 1005m)]));

    /// <summary>A quarter of what was put in leaves: a quarter of the previous 1200 is withdrawn.</summary>
    [Fact]
    public void A_partial_withdrawal_is_that_proportion_of_the_previous_value() =>
        Assert.Equal(
            [Held(1, 1200m, 1000m), Held(2, 909m, -300m)],
            Build(2, [Reading(1, 1200m), Reading(2, 909m, 750m)]));

    [Fact]
    public void When_it_is_gone_the_whole_previous_value_is_withdrawn() =>
        Assert.Equal(
            [Held(1, 1000m, 1000m), Held(2, 1010m), Held(3, 0m, -1010m), Held(4, 0m)],
            Build(4, [Reading(1, 1000m), Reading(2, 1010m), Reading(3, 0m)]));

    [Fact]
    public void More_put_in_between_two_readings_is_a_contribution() =>
        Assert.Equal(
            [Held(1, 1000m, 1000m), Held(2, 1500m, 500m)],
            Build(2, [Reading(1, 1000m), Reading(2, 1500m, 1500m)]));

    [Theory]
    [InlineData(null, 1000)]
    [InlineData(1, null)]
    [InlineData(1, 0)]
    public void With_no_purchase_date_or_amount_it_enters_as_its_first_value(int? bought, int? invested) =>
        Assert.Equal(
            [Held(3, 1040m, 1040m), Held(4, 1040m)],
            Build(4, [Reading(3, 1040m, invested)], bought));

    /// <summary>Spec test 4: no day to estimate, so the bank's value on the day, and what was put in as the flow.</summary>
    [Fact]
    public void A_first_reading_on_the_day_of_the_purchase() =>
        Assert.Equal([Held(1, 999m, 1000m), Held(2, 999m)], Build(2, [Reading(1, 999m)]));

    [Fact]
    public void Buying_and_withdrawing_it_all_is_no_return_to_the_portfolio()
    {
        ReturnDay[] other = [Held(1, 500m), Held(2, 500m), Held(3, 500m), Held(4, 500m)];
        var cdb = Build(4, [Reading(2, 1000m), Reading(3, 0m)], bought: 2);

        var twr = TimeWeightedReturn.Compute(PortfolioAggregation.Sum([other, cdb]))!;

        Assert.Equal(0m, twr.Total.Value);
        Assert.All(twr.Index, point => Assert.Equal(100m, point.Value));
    }

    /// <summary>008's signs: what was in on the base day and what was put in go out, the last value comes in.</summary>
    [Fact]
    public void The_money_weighted_flows_open_on_the_base_day_and_close_on_the_last()
    {
        ReturnDay[] days = [Held(2, 1000m, 1000m), Held(3, 1500m, 500m), Held(4, 800m, -750m)];

        var opened = FixedIncomeSeries.Flows(days, Day(2)).Select(flow => (flow.Date, flow.Amount.Amount));
        var bought = FixedIncomeSeries.Flows(days, Day(1)).Select(flow => (flow.Date, flow.Amount.Amount));

        Assert.Equal([(Day(2), -1000m), (Day(3), -500m), (Day(4), 750m), (Day(4), 800m)], opened);
        Assert.Equal((Day(2), -1000m), bought.First());
    }
}

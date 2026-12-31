using Finance.Api.Domain.Investments;
using Finance.Api.Domain.Transactions;

namespace Finance.Api.Domain.Returns;

/// <summary>What the bank reported for one CDB on one day.</summary>
public readonly record struct FixedIncomeReading(DateOnly Date, decimal Value, decimal? Invested);

/// <summary>
/// One CDB's <see cref="ReturnDay"/>s in BRL, one per calendar day (039). The banks send a
/// balance and no movements, so the flows are read off what was put in.
/// </summary>
/// <remarks>
/// <para>
/// Between the purchase and the first reading the value is estimated:
/// <c>invested + (first - invested) x (g(d) - 1) / (g(first) - 1)</c>, <c>g</c> accumulating
/// the CDI at the CDB's percentage as <see cref="BenchmarkAccumulator"/> does: a rate dated
/// after the purchase compounds on its own date. With <c>g(first) = 1</c> (no CDI, or a rate
/// that is not a percentage of it) the path is a straight line. Only the path is estimated;
/// both ends are what was put in and what the bank said.
/// </para>
/// <para>
/// With no purchase date or amount, it enters on the first reading at its value.
/// </para>
/// </remarks>
public static class FixedIncomeSeries
{
    /// <param name="readings">At least the first one, in any order; it is used even past <paramref name="last"/>.</param>
    /// <param name="rate">In percent of <paramref name="rateType"/>: 120 is 120% of the CDI.</param>
    /// <param name="cdi">The CDI's daily rates, in percent a day.</param>
    public static IReadOnlyList<ReturnDay> Build(
        IReadOnlyList<FixedIncomeReading> readings,
        DateOnly? purchaseDate,
        decimal? rate,
        string? rateType,
        IReadOnlyList<DailyPoint> cdi,
        DateOnly last)
    {
        var ordered = readings.OrderBy(reading => reading.Date).ToList();
        var first = ordered[0];
        var estimated = purchaseDate <= first.Date && first.Invested > 0m;
        var start = estimated ? purchaseDate!.Value : first.Date;
        var contribution = estimated ? first.Invested!.Value : first.Value;
        var growth = Growth(start, first.Date, rateType == "CDI" ? rate ?? 0m : 0m, cdi);

        var days = new List<ReturnDay>();
        var value = 0m;
        var putIn = first.Invested ?? 0m;
        var next = 1;
        for (var day = start; day <= last; day = day.AddDays(1))
        {
            var flow = day == start ? contribution : 0m;
            if (day < first.Date)
            {
                var offset = day.DayNumber - start.DayNumber;
                var total = growth[^1] - 1m;
                var share = total != 0m ? (growth[offset] - 1m) / total : (decimal)offset / (growth.Count - 1);
                value = Cents(contribution + (first.Value - contribution) * share);
            }
            else if (day == first.Date)
            {
                value = first.Value;
            }
            else if (next < ordered.Count && ordered[next].Date == day)
            {
                var reading = ordered[next++];
                flow = FlowOf(reading, value, putIn);
                value = reading.Value;
                putIn = reading.Invested ?? putIn;
            }

            days.Add(new ReturnDay(day, value, 0m, flow));
        }

        return days;
    }

    /// <summary>
    /// The XIRR flows of <see cref="Build"/>'s days, by the convention of
    /// <see cref="MoneyWeightedReturn.FlowsInBrl"/>: the value on <paramref name="opening"/>
    /// out, each later contribution out and withdrawal in, and the last value in.
    /// </summary>
    public static IReadOnlyList<CashFlow> Flows(IReadOnlyList<ReturnDay> days, DateOnly opening)
    {
        var flows = new List<CashFlow>();
        foreach (var day in days)
        {
            var amount = day.Date == opening ? -day.Value : day.Date > opening ? -day.Flow : 0m;
            if (amount != 0m)
            {
                flows.Add(Brl(day.Date, amount));
            }
        }

        if (days.Count > 0 && days[^1].Date > opening && days[^1].Value != 0m)
        {
            flows.Add(Brl(days[^1].Date, days[^1].Value));
        }

        return flows;
    }

    /// <summary>What moved between two readings: a withdrawal takes the same proportion of the value as of what was put in.</summary>
    private static decimal FlowOf(FixedIncomeReading reading, decimal previousValue, decimal putIn)
    {
        if (reading.Value == 0m)
        {
            return -previousValue;
        }

        if (previousValue == 0m)
        {
            return reading.Invested ?? reading.Value;
        }

        if (reading.Invested is not { } now || putIn <= 0m)
        {
            return 0m;
        }

        return now < putIn ? -Cents(previousValue * (putIn - now) / putIn) : now - putIn;
    }

    /// <summary><c>g(d)</c> for each day from <paramref name="start"/>, where it is 1, to <paramref name="end"/>.</summary>
    private static List<decimal> Growth(DateOnly start, DateOnly end, decimal percentOfCdi, IReadOnlyList<DailyPoint> cdi)
    {
        var byDate = cdi.ToDictionary(point => point.Date, point => point.Value);
        var growth = new List<decimal> { 1m };
        for (var day = start.AddDays(1); day <= end; day = day.AddDays(1))
        {
            growth.Add(growth[^1] * (1m + byDate.GetValueOrDefault(day) * percentOfCdi / 10_000m));
        }

        return growth;
    }

    private static decimal Cents(decimal amount) => new Money(amount, SnapshotBuilder.BaseCurrency).Amount;

    private static CashFlow Brl(DateOnly date, decimal amount) => new(date, new Money(amount, SnapshotBuilder.BaseCurrency));
}

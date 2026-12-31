using Finance.Api.Domain.Import;

namespace Finance.Api.Tests.Unit;

/// <summary>035 spec test 1.</summary>
public sealed class OwnMoneyTests
{
    private static DateOnly Day(int day) => new(2026, 3, day);

    [Fact]
    public void Each_transfer_takes_one_row_of_its_amount_the_same_day_before_the_next()
    {
        BankRow second = new(Guid.NewGuid(), Day(2), -5_000m), third = new(Guid.NewGuid(), Day(3), -5_000m),
            spare = new(Guid.NewGuid(), Day(3), -5_000m);

        // Both are dated the 2nd: one has its own day, the other the day after.
        var matched = OwnMoney.Match([new(Day(2), -5_000m), new(Day(2), -5_000m)], [third, second]);
        Assert.Equal([second.Id, third.Id], matched);

        // The 3rd keeps the row of the 3rd.
        Assert.Equal([third.Id], OwnMoney.Match([new(Day(3), -5_000m)], [second, third]));
        Assert.Equal(2, OwnMoney.Match([new(Day(2), -5_000m), new(Day(3), -5_000m)], [second, third, spare]).Count);
    }

    [Fact]
    public void Another_amount_the_other_direction_and_two_days_apart_are_not_it()
    {
        BankRow[] rows = [new(Guid.NewGuid(), Day(2), -5_000.01m), new(Guid.NewGuid(), Day(2), 5_000m), new(Guid.NewGuid(), Day(4), -5_000m)];

        Assert.Empty(OwnMoney.Match([new(Day(2), -5_000m)], rows));

        // 036 spec test 1: as many days as the caller allows.
        Assert.Equal([rows[2].Id], OwnMoney.Match([new(Day(2), -5_000m)], rows, daysApart: 2));
    }
}

namespace Finance.Api.Domain.Import;

/// <summary>Money that left for an exchange or a card, or came back, as the other side says it (035, 036).</summary>
/// <param name="Amount">As the bank account sees it: a deposit at the exchange is negative.</param>
public sealed record ExchangeTransfer(DateOnly Date, decimal Amount);

public sealed record BankRow(Guid Id, DateOnly Date, decimal Amount);

public static class OwnMoney
{
    /// <summary>The bank and the exchange may date the same Pix one day apart.</summary>
    public const int DaysApart = 1;

    /// <summary>A card may post a payment after a weekend (036).</summary>
    public const int BillDaysApart = 3;

    /// <summary>The bank's row for each transfer that has one: same amount, nearest day, each row used once.</summary>
    public static IReadOnlyList<Guid> Match(IEnumerable<ExchangeTransfer> transfers, IEnumerable<BankRow> rows, int daysApart = DaysApart)
    {
        var free = rows.ToLookup(row => row.Amount);
        var used = new HashSet<Guid>();

        // Same-day pairs first, or a deposit could take the row that belongs to the next day's.
        var waiting = transfers.OrderBy(transfer => transfer.Date).ToList();
        for (var apart = 0; apart <= daysApart; apart++)
        {
            waiting.RemoveAll(transfer => free[transfer.Amount]
                .Where(row => !used.Contains(row.Id) && Math.Abs(row.Date.DayNumber - transfer.Date.DayNumber) == apart)
                .OrderBy(row => row.Date).ThenBy(row => row.Id)
                .Take(1)
                .Any(row => used.Add(row.Id)));
        }

        return [.. used];
    }
}

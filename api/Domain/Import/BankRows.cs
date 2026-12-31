namespace Finance.Api.Domain.Import;

/// <summary>One movement as the bank connection sent it (030), before anything is decided about it.</summary>
/// <param name="Amount">In <paramref name="Currency"/>. On a card a purchase is positive.</param>
/// <param name="AmountInAccountCurrency">What the bank converted a foreign purchase to; null when it sent none.</param>
public sealed record BankTransaction(
    string Id,
    DateTimeOffset Date,
    string Description,
    decimal Amount,
    string Currency,
    decimal? AmountInAccountCurrency,
    bool Pending,
    string? Category);

/// <summary>The rows ready for the staging, and how many the bank has not settled yet.</summary>
public sealed record BankRowsRead(IReadOnlyList<ParsedRow> Rows, int Pending);

/// <summary>What the bank connection sends, as the rows an uploaded statement would give (030).</summary>
public static class BankRows
{
    /// <summary>The width of <c>ProviderCategory</c>.</summary>
    private const int CategoryLength = 100;

    /// <summary>
    /// Brazil has had no daylight saving time since 2019 and these rows are newer, so the
    /// offset is a constant and needs no time zone database in the container.
    /// </summary>
    private static readonly TimeSpan Brazil = TimeSpan.FromHours(-3);

    /// <summary>
    /// The categories that mean the owner's own money changed place, so it is neither
    /// income nor spending (030, decision 12).
    /// </summary>
    private static readonly HashSet<string> OwnTransfers = new(StringComparer.OrdinalIgnoreCase)
    {
        "Same person transfer",
        "Credit card payment",
        "Investments",
        "Fixed income",
    };

    /// <summary>
    /// A card's amounts are turned around, so a purchase leaves and a bill payment
    /// arrives. A pending row can still change or vanish, so it is counted, not read.
    /// </summary>
    public static BankRowsRead Read(IReadOnlyList<BankTransaction> transactions, bool card, string accountCurrency)
    {
        var settled = transactions.Where(transaction => !transaction.Pending).ToList();
        var rows = settled.Select((transaction, index) => ToRow(transaction, index + 1, card, accountCurrency)).ToList();

        return new BankRowsRead(rows, transactions.Count - settled.Count);
    }

    public static bool IsOwnTransfer(string? category) => category is not null && OwnTransfers.Contains(category);

    private static ParsedRow ToRow(BankTransaction transaction, int number, bool card, string accountCurrency)
    {
        // Left in its own currency when the bank converted nothing: the staging then
        // marks the row Invalid and says which currency it is in.
        var (amount, currency) = transaction.Currency != accountCurrency && transaction.AmountInAccountCurrency is { } converted
            ? (converted, accountCurrency)
            : (transaction.Amount, transaction.Currency);

        return new ParsedRow(
            number,
            DayOf(transaction.Date),
            card ? -amount : amount,
            currency,
            transaction.Description,
            transaction.Id,
            [],
            Category(transaction.Category));
    }

    /// <summary>The day in Brazil. Exactly midnight UTC is a day the bank sent without a time.</summary>
    private static DateOnly DayOf(DateTimeOffset instant)
    {
        var utc = instant.UtcDateTime;

        return DateOnly.FromDateTime(utc.TimeOfDay == TimeSpan.Zero ? utc : utc + Brazil);
    }

    private static string? Category(string? sent) =>
        string.IsNullOrWhiteSpace(sent) ? null : sent.Length <= CategoryLength ? sent : sent[..CategoryLength];
}

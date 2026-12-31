namespace Finance.Api.Domain.Import;

/// <summary>One movement as the bank connection sent it (030), before anything is decided about it.</summary>
/// <param name="Amount">In <paramref name="Currency"/>. On a card a purchase is positive.</param>
/// <param name="AmountInAccountCurrency">What the bank converted a foreign purchase to; null when it sent none.</param>
/// <param name="LaterInstalment">An instalment the card has not charged yet: it falls on a later bill.</param>
public sealed record BankTransaction(
    string Id,
    DateTimeOffset Date,
    string Description,
    decimal Amount,
    string Currency,
    decimal? AmountInAccountCurrency,
    bool Pending,
    string? Category,
    bool LaterInstalment = false);

/// <summary>The rows ready for the staging, and what was left out of them.</summary>
/// <param name="Pending">How many a bank account has not settled yet.</param>
/// <param name="LaterInstalments">What a card will only charge on later bills, as a positive sum (031).</param>
public sealed record BankRowsRead(IReadOnlyList<ParsedRow> Rows, int Pending, decimal LaterInstalments);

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
    /// arrives. What is pending on a card is its open bill, so it is read and marked; on a
    /// bank account the balance does not hold it yet, so it is only counted (031).
    /// </summary>
    public static BankRowsRead Read(IReadOnlyList<BankTransaction> transactions, bool card, string accountCurrency)
    {
        var later = transactions.Where(transaction => card && transaction.LaterInstalment).ToList();
        var due = transactions.Where(transaction => card ? !transaction.LaterInstalment : !transaction.Pending).ToList();
        var rows = due.Select((transaction, index) => ToRow(transaction, index + 1, card, accountCurrency)).ToList();

        return new BankRowsRead(
            rows,
            transactions.Count - due.Count - later.Count,
            later.Sum(transaction => transaction.AmountInAccountCurrency ?? transaction.Amount));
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
            Category(transaction.Category),
            transaction.Pending);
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

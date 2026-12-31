using Finance.Api.Domain.Transactions;

namespace Finance.Api.Domain.Import;

/// <summary>What money received by a linked account is, when that is not plain income (040).</summary>
public enum MoneyInKind
{
    /// <summary>Nothing to add to what the bank or the sign says.</summary>
    Unexplained,

    /// <summary>From the owner's own company.</summary>
    Company,

    /// <summary>A friend paying their share of a purchase.</summary>
    Reimbursement,

    /// <summary>The owner's savings coming back.</summary>
    Savings,

    /// <summary>A wallet filled from a card, whose charge is already in "Outros".</summary>
    TopUp,

    /// <summary>A purchase, or a Pix, given back.</summary>
    Refund,
}

public static class MoneyIn
{
    public const string CompanyCategory = "Empresa (PJ)";

    public const string ReimbursementCategory = "Reembolsos";

    /// <summary>From here on, a Pix from a person is a gift and not their share of a purchase.</summary>
    public const decimal GiftFrom = 500m;

    /// <summary>Below it, what leaves PicPay's "Cofrinho" is the card's cashback and not savings.</summary>
    public const decimal SavingsFrom = 200m;

    public const int RefundWithinDays = 90;

    // PicPay's own words for things its categories do not tell apart.
    private const string SavingsBack = "Resgate na carteira Cofrinho";

    private const string CardTopUp = "Recarga em carteira";

    private const string SentBack = "Devolução";

    /// <param name="companies">The CNPJs of the owner's companies, digits only.</param>
    public static MoneyInKind KindOf(BankTransaction row, bool card, IReadOnlySet<string> companies)
    {
        // A card's amounts are turned around: what it receives is negative.
        if (card)
        {
            return row.Amount < 0m && NamesNoIncome(row.Category) ? MoneyInKind.Refund : MoneyInKind.Unexplained;
        }

        return row switch
        {
            { Amount: <= 0m } => MoneyInKind.Unexplained,
            { PayerDocument: { } payer } when companies.Contains(Digits(payer)) => MoneyInKind.Company,
            _ when Says(row, SentBack) => MoneyInKind.Refund,
            _ when Says(row, CardTopUp) => MoneyInKind.TopUp,
            { Amount: >= SavingsFrom } when Says(row, SavingsBack) => MoneyInKind.Savings,
            { Amount: < GiftFrom, PayerIsPerson: true } when BankCategories.NameFor(row.Category) is null =>
                MoneyInKind.Reimbursement,
            _ => MoneyInKind.Unexplained,
        };
    }

    /// <summary>
    /// The category of the purchase a refund gives back: same amount, not after it, an expense
    /// before a transfer, then the nearest. Null when there is none.
    /// </summary>
    public static Guid? GivenBack(BankRow refund, IEnumerable<Purchase> purchases) =>
        purchases
            .Where(purchase => purchase.Amount == -refund.Amount)
            .Select(purchase => (purchase, Apart: refund.Date.DayNumber - purchase.Date.DayNumber))
            .Where(each => each.Apart is >= 0 and <= RefundWithinDays)
            .OrderBy(each => each.purchase.Kind == CategoryKind.Transfer)
            .ThenBy(each => each.Apart)
            .ThenBy(each => each.purchase.CategoryId)
            .Select(each => (Guid?)each.purchase.CategoryId)
            .FirstOrDefault();

    public static string Digits(string document) => string.Concat(document.Where(char.IsAsciiDigit));

    private static bool Says(BankTransaction row, string words) =>
        row.Description.TrimStart().StartsWith(words, StringComparison.OrdinalIgnoreCase);

    private static bool NamesNoIncome(string? bankCategory) =>
        BankCategories.NameFor(bankCategory) is not { } name
        || DefaultCategories.All.Single(category => category.Name == name).Kind == CategoryKind.Expense;
}

/// <summary>Money that left, and where it is filed.</summary>
public sealed record Purchase(DateOnly Date, decimal Amount, Guid CategoryId, CategoryKind Kind);

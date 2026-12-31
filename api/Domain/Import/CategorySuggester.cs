using Finance.Api.Domain.Transactions;

namespace Finance.Api.Domain.Import;

/// <summary>A category the suggester may pick, with the kind it must agree with.</summary>
public sealed record CategoryChoice(Guid Id, CategoryKind Kind)
{
    /// <summary>003's rule 3: the kind agrees with the sign, and a transfer takes either.</summary>
    public bool Accepts(decimal amount) =>
        Kind == CategoryKind.Transfer || (amount != 0m && Kind == (amount < 0m ? CategoryKind.Expense : CategoryKind.Income));
}

/// <summary>
/// ADR-012, rung 2, the bank's own category (030, 032) and the default. Rung 1 (user rules)
/// does not exist yet; rung 3 (AI) is 009.
/// </summary>
/// <remarks>
/// The caller resolves the inputs — the most recent committed transaction with the
/// same normalized description, and the two defaults by name among the user's
/// top-level categories — so this stays a pure function of a sign and three
/// candidates.
/// </remarks>
public static class CategorySuggester
{
    /// <summary>
    /// Null when nothing acceptable exists, which makes the row Invalid with
    /// "Categoria não encontrada" rather than filed somewhere at random. Every
    /// candidate is held to 003's rule 3: its kind has to agree with the sign, or the
    /// commit would be refused anyway. The sign default is only ever Expense or
    /// Income, never a Transfer.
    /// </summary>
    /// <param name="bank">
    /// What the bank's category means here (<see cref="BankCategories"/>); null when it says
    /// too little. A remembered category wins over it.
    /// </param>
    public static Guid? Suggest(
        decimal amount,
        CategoryChoice? history,
        CategoryChoice? defaultExpense,
        CategoryChoice? defaultIncome,
        CategoryChoice? bank = null)
    {
        if (amount == 0m)
        {
            return null;
        }

        // 005 amendment 2: a remembered transfer is kept whichever side of it this statement shows.
        if (history?.Accepts(amount) == true)
        {
            return history.Id;
        }

        if (bank?.Accepts(amount) == true)
        {
            return bank.Id;
        }

        var kind = amount < 0m ? CategoryKind.Expense : CategoryKind.Income;
        var fallback = kind == CategoryKind.Expense ? defaultExpense : defaultIncome;

        return fallback is { } chosen && chosen.Kind == kind ? chosen.Id : null;
    }
}

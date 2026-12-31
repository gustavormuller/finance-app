namespace Finance.Api.Domain.Transactions;

/// <summary>
/// Somewhere money sits: a bank account, a card, a wallet.
/// </summary>
/// <remarks>
/// Anaemic on purpose. A transaction has a date, an amount and a category, and there
/// is no invariant here worth an aggregate to protect (ADR-014, ADR-017).
/// </remarks>
public sealed class Account : IUserOwned
{
    /// <summary>
    /// The currency a new account gets when the caller does not name one. Only BRL
    /// exists in practice until the investments module.
    /// </summary>
    public const string DefaultCurrency = "BRL";

    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public string Name { get; set; } = "";

    public AccountType Type { get; set; }

    /// <summary>
    /// The currency of every transaction posted to this account. Held here rather
    /// than per transaction so a statement cannot end up mixing two currencies in one
    /// balance.
    /// </summary>
    public string Currency { get; set; } = DefaultCurrency;

    /// <summary>
    /// The balance before every recorded transaction. The dashboard's balance is
    /// this plus the sum of the account's transactions. No date: importing older data
    /// later means adjusting it by hand.
    /// </summary>
    public decimal OpeningBalance { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    /// The bank connection's id for the account this one mirrors (030). Null for an account
    /// kept by hand or by files.
    /// </summary>
    public string? ExternalId { get; set; }
}

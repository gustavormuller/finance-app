namespace Finance.Api.Domain.Investments;

/// <summary>
/// Fixed income held at a linked bank, as the bank reported it on one day (033). A fact
/// and not a derivation: the banks send no movements to compute it from (ADR-006,
/// amendment 033), so the days already stored are the only history there is.
/// </summary>
public sealed class BankInvestmentDaily : IUserOwned
{
    public Guid UserId { get; set; }

    /// <summary>The bank connection's id for the investment.</summary>
    public string ExternalId { get; set; } = "";

    public DateOnly Date { get; set; }

    /// <summary>The bank's name, as <c>Pluggy:Items</c> gives it.</summary>
    public string Bank { get; set; } = "";

    /// <summary>What it is, such as CDB. The name the person gave the cofrinho is not sent.</summary>
    public string Name { get; set; } = "";

    /// <summary>In the terms of <see cref="RateType"/>: 120 of "CDI" is 120% of the CDI.</summary>
    public decimal? Rate { get; set; }

    public string? RateType { get; set; }

    public DateOnly? PurchaseDate { get; set; }

    public DateOnly? DueDate { get; set; }

    /// <summary>What was put in and is still there, in BRL.</summary>
    public decimal? Invested { get; set; }

    /// <summary>Net of taxes, in BRL. Zero once withdrawn.</summary>
    public decimal Value { get; set; }
}

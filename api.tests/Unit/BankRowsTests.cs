using Finance.Api.Domain.Import;

namespace Finance.Api.Tests.Unit;

/// <summary>030 spec tests 1 to 5: what a bank's row becomes. Every row here is invented.</summary>
public sealed class BankRowsTests
{
    private static BankTransaction Row(
        decimal amount = 10m,
        string date = "2026-03-10T15:00:00.000Z",
        string currency = "BRL",
        decimal? converted = null,
        bool pending = false,
        string? category = null,
        string id = "tx-1",
        bool later = false) =>
        new(id, DateTimeOffset.Parse(date, System.Globalization.CultureInfo.InvariantCulture), "Padaria", amount, currency, converted, pending, category, later);

    private static ParsedRow Only(BankTransaction row, bool card = false) =>
        Assert.Single(BankRows.Read([row], card, "BRL").Rows);

    /// <summary>030 spec test 1.</summary>
    [Fact]
    public void A_card_is_turned_around_and_a_bank_account_is_kept()
    {
        Assert.Equal(-10m, Only(Row(10m), card: true).Amount);
        Assert.Equal(10m, Only(Row(-10m), card: true).Amount);
        Assert.Equal(-10m, Only(Row(-10m)).Amount);
        Assert.Equal(10m, Only(Row(10m)).Amount);
    }

    /// <summary>030 spec test 2.</summary>
    [Theory]
    [InlineData("2026-03-10T01:30:00.000Z", "2026-03-09")]
    [InlineData("2026-03-10T03:00:00.000Z", "2026-03-10")]
    [InlineData("2026-03-10T00:00:00.000Z", "2026-03-10")]
    [InlineData("2026-03-10T00:00:00.001Z", "2026-03-09")]
    public void The_day_is_brazils_and_a_date_without_a_time_keeps_its_own(string sent, string day)
    {
        Assert.Equal(DateOnly.Parse(day, System.Globalization.CultureInfo.InvariantCulture), Only(Row(date: sent)).Date);
    }

    /// <summary>030 spec test 3. The staging turns a currency that is not the account's into an Invalid row.</summary>
    [Fact]
    public void A_foreign_purchase_is_in_the_accounts_currency_or_keeps_its_own()
    {
        var converted = Only(Row(20m, currency: "USD", converted: 108.40m), card: true);
        Assert.Equal((-108.40m, "BRL"), (converted.Amount, converted.Currency));

        var unconverted = Only(Row(20m, currency: "USD"), card: true);
        Assert.Equal((-20m, "USD"), (unconverted.Amount, unconverted.Currency));
    }

    /// <summary>030 spec test 4.</summary>
    [Fact]
    public void Pending_rows_are_left_out_and_counted()
    {
        var read = BankRows.Read([Row(id: "a"), Row(id: "b", pending: true), Row(id: "c")], card: false, "BRL");

        Assert.Equal(1, read.Pending);
        Assert.Equal(["a", "c"], read.Rows.Select(row => row.ExternalId));
        Assert.Equal([1, 2], read.Rows.Select(row => row.RowNumber));
    }

    /// <summary>031 spec tests 1 and 2.</summary>
    [Fact]
    public void A_cards_open_bill_is_read_and_marked_and_its_later_instalments_are_only_summed()
    {
        var read = BankRows.Read(
            [
                Row(10m, id: "posted"),
                Row(20m, id: "open bill", pending: true),
                Row(30m, id: "2/3", pending: true, later: true),
                Row(6m, id: "3/3", pending: true, later: true, currency: "USD", converted: 30m),
            ],
            card: true,
            "BRL");

        Assert.Equal([("posted", false), ("open bill", true)], read.Rows.Select(row => (row.ExternalId!, row.Pending)));
        Assert.Equal((0, 60m), (read.Pending, read.LaterInstalments));
    }

    [Fact]
    public void The_banks_category_is_kept_and_cut_to_the_column()
    {
        Assert.Equal("Groceries", Only(Row(category: "Groceries")).ProviderCategory);
        Assert.Null(Only(Row(category: " ")).ProviderCategory);
        Assert.Equal(100, Only(Row(category: new string('x', 150))).ProviderCategory!.Length);
    }

    /// <summary>030 spec test 5.</summary>
    [Theory]
    [InlineData("Same person transfer", true)]
    [InlineData("Credit card payment", true)]
    [InlineData("Investments", true)]
    [InlineData("Fixed income", true)]
    [InlineData("Transfer - PIX", false)]
    [InlineData("Proceeds interests and dividends", false)]
    [InlineData("Groceries", false)]
    [InlineData(null, false)]
    public void Only_the_owners_own_money_moving_is_a_transfer(string? category, bool expected)
    {
        Assert.Equal(expected, BankRows.IsOwnTransfer(category));
    }
}

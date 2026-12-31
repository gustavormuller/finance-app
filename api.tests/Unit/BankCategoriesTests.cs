using Finance.Api.Domain.Import;
using Finance.Api.Domain.Transactions;

namespace Finance.Api.Tests.Unit;

/// <summary>032 spec tests 1 and 2, and 030's test 5.</summary>
public sealed class BankCategoriesTests
{
    [Theory]
    [InlineData("Same person transfer", "Transferência")]
    [InlineData("Credit card payment", "Transferência")]
    [InlineData("Investments", "Transferência")]
    [InlineData("Fixed income", "Transferência")]
    [InlineData("Variable income", "Transferência")]
    [InlineData("Proceeds interests and dividends", "Rendimentos")]
    [InlineData("Salary", "Salário")]
    [InlineData("groceries", "Alimentação")]
    [InlineData("Taxi and ride-hailing", "Transporte")]
    [InlineData("Tax on financial operations", "Taxas e impostos")]
    [InlineData("Transfer - PIX", null)]
    [InlineData("Other", null)]
    [InlineData("Something new", null)]
    [InlineData(null, null)]
    public void The_banks_category_is_the_apps_or_nothing(string? sent, string? expected) =>
        Assert.Equal(expected, BankCategories.NameFor(sent));

    [Fact]
    public void Every_category_the_table_names_is_a_default_one() =>
        Assert.Empty(BankCategories.Targets.Except(DefaultCategories.All.Select(category => category.Name)));
}

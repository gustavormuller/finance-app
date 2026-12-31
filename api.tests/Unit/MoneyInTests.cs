using Finance.Api.Domain.Import;
using Finance.Api.Domain.Transactions;

namespace Finance.Api.Tests.Unit;

/// <summary>040 spec tests 3 and 4.</summary>
public sealed class MoneyInTests
{
    private const string Company = "11222333000144";

    private static MoneyInKind Kind(
        double amount, string description = "PIX recebido", string? category = "Transfer - PIX",
        bool card = false, string? document = null, bool person = false) =>
        MoneyIn.KindOf(
            new BankTransaction("id", default, description, (decimal)amount, "BRL", null, false, category,
                PayerDocument: document, PayerIsPerson: person),
            card,
            new HashSet<string> { Company });

    [Fact]
    public void A_pix_is_the_company_a_friend_or_neither_by_who_sent_it()
    {
        Assert.Equal(MoneyInKind.Company, Kind(9000, document: "11.222.333/0001-44"));
        Assert.Equal(MoneyInKind.Unexplained, Kind(-9000, document: Company));
        Assert.Equal(MoneyInKind.Unexplained, Kind(90, document: "99888777000155"));

        Assert.Equal(MoneyInKind.Reimbursement, Kind(499.99, person: true));
        Assert.Equal(MoneyInKind.Unexplained, Kind(500, person: true));
        Assert.Equal(MoneyInKind.Unexplained, Kind(40, category: "Same person transfer", person: true));
    }

    [Theory]
    [InlineData(200, "Resgate na carteira Cofrinho", "Proceeds interests and dividends", MoneyInKind.Savings)]
    [InlineData(199.99, "Resgate na carteira Cofrinho", "Proceeds interests and dividends", MoneyInKind.Unexplained)]
    [InlineData(900, "Rendimento de Conta de Pagamento", "Proceeds interests and dividends", MoneyInKind.Unexplained)]
    [InlineData(80, "Recarga em carteira via Cartão de Crédito", "Telecommunications", MoneyInKind.TopUp)]
    [InlineData(80, "Devolução de recebimento via PIX", "Third party transfer - PIX", MoneyInKind.Refund)]
    [InlineData(-80, "Devolução de recebimento via PIX", "Third party transfer - PIX", MoneyInKind.Unexplained)]
    public void The_wallets_own_words_tell_the_rest_apart(double amount, string description, string category, MoneyInKind expected) =>
        Assert.Equal(expected, Kind(amount, description, category));

    [Theory]
    [InlineData(-30, "Shopping", MoneyInKind.Refund)]
    [InlineData(-30, "Transfers", MoneyInKind.Refund)]
    [InlineData(-30, null, MoneyInKind.Refund)]
    [InlineData(-30, "Credit card payment", MoneyInKind.Unexplained)]
    [InlineData(-30, "Proceeds interests and dividends", MoneyInKind.Unexplained)]
    [InlineData(30, "Shopping", MoneyInKind.Unexplained)]
    public void What_a_card_receives_is_a_refund_unless_it_pays_the_bill(double amount, string? category, MoneyInKind expected) =>
        Assert.Equal(expected, Kind(amount, "Estorno", category, card: true));

    [Fact]
    public void A_refund_gives_back_an_expense_before_a_transfer_and_the_nearest_one()
    {
        var day = new DateOnly(2026, 6, 30);
        Guid far = Guid.NewGuid(), near = Guid.NewGuid(), own = Guid.NewGuid();
        Purchase Bought(int daysBefore, Guid id, decimal amount = -50m, CategoryKind kind = CategoryKind.Expense) =>
            new(day.AddDays(-daysBefore), amount, id, kind);
        Guid? Back(params Purchase[] purchases) => MoneyIn.GivenBack(new BankRow(Guid.NewGuid(), day, 50m), purchases);

        Assert.Equal(near, Back(Bought(90, far), Bought(3, near), Bought(0, own, kind: CategoryKind.Transfer)));
        Assert.Equal(own, Back(Bought(0, own, kind: CategoryKind.Transfer)));
        Assert.Null(Back(Bought(91, far), Bought(-1, near), Bought(1, own, -50.01m)));
    }
}

using Finance.Api.Domain.Investments;

namespace Finance.Api.Tests.Unit;

/// <summary>034 spec test 1.</summary>
public sealed class ExchangeTradesTests
{
    private static ExchangeTrade Fill(
        long order, decimal quantity, decimal paid, decimal fee = 0m, string feeAsset = "BTC", bool buy = true, string at = "2026-03-10T15:00:00Z") =>
        new("BTCBRL", order, quantity, paid, fee, feeAsset, DateTimeOffset.Parse(at, System.Globalization.CultureInfo.InvariantCulture), buy);

    [Fact]
    public void The_fills_of_an_order_are_one_purchase_net_of_the_fee_paid_in_the_coin()
    {
        var order = Assert.Single(ExchangeTrades.Orders([Fill(1, 0.01m, 3_000m, 0.00001m), Fill(1, 0.02m, 6_100m, 0.00002m)], "BTC", "BRL"));

        Assert.Equal("binance:BTCBRL:1:20260310", order.ExternalId);
        Assert.Equal((MovementKind.Buy, 0.02997m, 9_100m, 0m), (order.Kind, order.Quantity, order.Paid, order.Fee));
    }

    [Fact]
    public void A_sale_takes_the_coin_fee_too_and_a_fee_in_the_quote_or_a_third_coin_does_not_touch_the_quantity()
    {
        var orders = ExchangeTrades.Orders(
            [
                Fill(1, 0.5m, 100m, 0.001m, buy: false),
                Fill(2, 0.5m, 100m, 0.1m, "BRL", buy: false, at: "2026-03-10T16:00:00Z"),
                Fill(3, 0.5m, 100m, 0.0002m, "BNB", at: "2026-03-10T17:00:00Z"),
            ],
            "BTC", "BRL");

        Assert.Equal([(0.501m, 0m), (0.5m, 0.1m), (0.5m, 0m)], orders.Select(order => (order.Quantity, order.Fee)));
        Assert.Equal([MovementKind.Sell, MovementKind.Sell, MovementKind.Buy], orders.Select(order => order.Kind));
    }

    [Fact]
    public void The_day_is_the_one_in_Brazil()
    {
        var orders = ExchangeTrades.Orders([Fill(1, 1m, 1m, at: "2026-03-11T02:59:00Z"), Fill(1, 1m, 1m, at: "2026-03-11T03:01:00Z")], "BTC", "BRL");

        Assert.Equal([new DateOnly(2026, 3, 10), new DateOnly(2026, 3, 11)], orders.Select(order => order.Date));
    }
}

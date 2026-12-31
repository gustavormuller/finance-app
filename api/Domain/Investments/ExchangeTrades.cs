using Finance.Api.Domain.Import;

namespace Finance.Api.Domain.Investments;

/// <summary>One fill at an exchange (034).</summary>
/// <param name="Paid">In the pair's quote currency, before fees.</param>
public sealed record ExchangeTrade(
    string Symbol, long OrderId, decimal Quantity, decimal Paid, decimal Fee, string FeeAsset, DateTimeOffset At, bool IsBuy);

/// <summary>The fills of one order on one day, as a movement needs them.</summary>
/// <param name="Quantity">What the position gained or lost, fees in the coin included.</param>
/// <param name="Fee">In the quote currency.</param>
public sealed record ExchangeOrder(
    string ExternalId, DateOnly Date, DateTimeOffset At, MovementKind Kind, decimal Quantity, decimal Paid, decimal Fee);

public static class ExchangeTrades
{
    /// <remarks>A fee paid in a third coin changes neither side of the trade and is left out (034, decision 3).</remarks>
    public static IReadOnlyList<ExchangeOrder> Orders(IEnumerable<ExchangeTrade> trades, string coin, string quote) =>
        [.. trades
            .GroupBy(trade => (trade.Symbol, trade.OrderId, trade.IsBuy, Date: BankRows.DayOf(trade.At)))
            .Select(fills =>
            {
                var inCoin = fills.Where(fill => fill.FeeAsset == coin).Sum(fill => fill.Fee);

                return new ExchangeOrder(
                    $"binance:{fills.Key.Symbol}:{fills.Key.OrderId}:{fills.Key.Date:yyyyMMdd}",
                    fills.Key.Date,
                    fills.Min(fill => fill.At),
                    fills.Key.IsBuy ? MovementKind.Buy : MovementKind.Sell,
                    fills.Sum(fill => fill.Quantity) + (fills.Key.IsBuy ? -inCoin : inCoin),
                    fills.Sum(fill => fill.Paid),
                    fills.Where(fill => fill.FeeAsset == quote).Sum(fill => fill.Fee));
            })
            .OrderBy(order => order.At)];
}

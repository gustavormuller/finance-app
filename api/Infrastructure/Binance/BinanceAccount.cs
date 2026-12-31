using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Finance.Api.Domain.Import;
using Finance.Api.Domain.Investments;
using Microsoft.Extensions.Options;

namespace Finance.Api.Infrastructure.Binance;

public enum BinanceFailure
{
    Unavailable,
    KeyRefused,

    /// <summary>The key can do more than read (034, decision 8).</summary>
    KeyTooStrong,
}

/// <summary>Why Binance gave no answer. The message is for the log and names no credential.</summary>
public sealed class BinanceException(string message, BinanceFailure failure = BinanceFailure.Unavailable, Exception? inner = null)
    : Exception(message, inner)
{
    public BinanceFailure Failure { get; } = failure;
}

/// <summary>
/// The owner's account at Binance, read only (034). The public prices are
/// <see cref="MarketData.BinanceProvider"/>'s. Called directly and not through a port (ADR-015).
/// </summary>
public sealed class BinanceAccount(HttpClient http, IOptions<BinanceOptions> options, TimeProvider clock)
{
    /// <summary>Binance's cap on fills per request.</summary>
    public const int PageSize = 1000;

    private const int MaxPages = 100;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    /// <summary>How far this computer's clock is from Binance's, which refuses a request dated ahead of its own.</summary>
    private TimeSpan? offset;

    private sealed record ServerTimeAnswer(long ServerTime);

    private sealed record Permissions(
        bool EnableReading, bool EnableWithdrawals, bool EnableInternalTransfer, bool PermitsUniversalTransfer,
        bool EnableSpotAndMarginTrading, bool EnableMargin, bool EnableFutures, bool EnableVanillaOptions,
        bool EnablePortfolioMarginTrading, bool EnableFixApiTrade)
    {
        public bool OnlyReads => EnableReading && !(EnableWithdrawals || EnableInternalTransfer || PermitsUniversalTransfer
            || EnableSpotAndMarginTrading || EnableMargin || EnableFutures || EnableVanillaOptions
            || EnablePortfolioMarginTrading || EnableFixApiTrade);
    }

    private sealed record Balance(string Asset, decimal Free, decimal Locked);

    private sealed record Account(IReadOnlyList<Balance> Balances);

    private sealed record Ticker(string Symbol, decimal Price);

    private sealed record Trade(
        long Id, long OrderId, decimal Qty, decimal QuoteQty, decimal Commission, string CommissionAsset, long Time, bool IsBuyer);

    private sealed record FiatOrder(string FiatCurrency, decimal Amount, string Status, long CreateTime);

    private sealed record FiatOrders(IReadOnlyList<FiatOrder>? Data);

    /// <summary>The deposits and withdrawals in BRL that went through (035), the latest 500 of each.</summary>
    public async Task<IReadOnlyList<ExchangeTransfer>> GetTransfersAsync(DateOnly from, CancellationToken ct)
    {
        var transfers = new List<ExchangeTransfer>();
        var begin = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).ToUnixTimeMilliseconds();
        var end = clock.GetUtcNow().ToUnixTimeMilliseconds();

        foreach (var (type, sign) in new[] { (0, -1), (1, 1) })
        {
            var read = await SignedAsync<FiatOrders>(
                "sapi/v1/fiat/orders",
                string.Create(CultureInfo.InvariantCulture, $"transactionType={type}&beginTime={begin}&endTime={end}&rows=500"), ct);

            transfers.AddRange((read.Data ?? [])
                .Where(order => order is { Status: "Successful", FiatCurrency: "BRL" })
                .Select(order => new ExchangeTransfer(
                    BankRows.DayOf(DateTimeOffset.FromUnixTimeMilliseconds(order.CreateTime)), sign * order.Amount)));
        }

        return transfers;
    }

    /// <exception cref="BinanceException">The key can do more than read, or was refused.</exception>
    public async Task EnsureReadOnlyAsync(CancellationToken ct)
    {
        if (!(await SignedAsync<Permissions>("sapi/v1/account/apiRestrictions", "", ct)).OnlyReads)
        {
            throw new BinanceException("The Binance key can do more than read.", BinanceFailure.KeyTooStrong);
        }
    }

    /// <summary>What the spot wallet holds, by coin.</summary>
    public async Task<IReadOnlyDictionary<string, decimal>> GetBalancesAsync(CancellationToken ct) =>
        (await SignedAsync<Account>("api/v3/account", "omitZeroBalances=true", ct)).Balances
            .ToDictionary(balance => balance.Asset, balance => balance.Free + balance.Locked);

    /// <summary>The last price of every pair, by symbol.</summary>
    public async Task<IReadOnlyDictionary<string, decimal>> GetPricesAsync(CancellationToken ct) =>
        (await SendAsync<List<Ticker>>("api/v3/ticker/price", "", ct)).ToDictionary(ticker => ticker.Symbol, ticker => ticker.Price);

    /// <summary>Every fill of a pair, from the first.</summary>
    public async Task<IReadOnlyList<ExchangeTrade>> GetTradesAsync(string symbol, CancellationToken ct)
    {
        var trades = new List<ExchangeTrade>();
        var from = 0L;

        for (var page = 0; page < MaxPages; page++)
        {
            var read = await SignedAsync<List<Trade>>(
                "api/v3/myTrades", string.Create(CultureInfo.InvariantCulture, $"symbol={Uri.EscapeDataString(symbol)}&fromId={from}&limit={PageSize}"), ct);

            trades.AddRange(read.Select(trade => new ExchangeTrade(
                symbol, trade.OrderId, trade.Qty, trade.QuoteQty, trade.Commission, trade.CommissionAsset,
                DateTimeOffset.FromUnixTimeMilliseconds(trade.Time), trade.IsBuyer)));

            if (read.Count < PageSize)
            {
                return trades;
            }

            from = read[^1].Id + 1;
        }

        throw new BinanceException($"Binance sent more than {MaxPages} pages of trades.");
    }

    private async Task<T> SignedAsync<T>(string path, string query, CancellationToken ct)
    {
        offset ??= DateTimeOffset.FromUnixTimeMilliseconds((await SendAsync<ServerTimeAnswer>("api/v3/time", "", ct)).ServerTime) - clock.GetUtcNow();

        var stamp = (clock.GetUtcNow() + offset.Value).ToUnixTimeMilliseconds();
        var signed = string.Create(CultureInfo.InvariantCulture, $"{query}{(query.Length > 0 ? "&" : "")}recvWindow=10000&timestamp={stamp}");
        var signature = HMACSHA256.HashData(Encoding.UTF8.GetBytes(options.Value.SecretKey), Encoding.UTF8.GetBytes(signed));

        return await SendAsync<T>(path, $"{signed}&signature={Convert.ToHexStringLower(signature)}", ct);
    }

    private async Task<T> SendAsync<T>(string path, string query, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(new Uri(options.Value.BaseUrl), $"{path}?{query}"));
        request.Headers.Add("X-MBX-APIKEY", options.Value.ApiKey);

        try
        {
            using var response = await http.SendAsync(request, ct);

            if (!response.IsSuccessStatusCode)
            {
                // -2014 and -2015 (a bad key) come as 401; a signature that does not match, -1022, as 400.
                var refused = response.StatusCode is HttpStatusCode.Unauthorized
                    || (response.StatusCode is HttpStatusCode.BadRequest
                        && (await response.Content.ReadAsStringAsync(ct)).Contains("-1022", StringComparison.Ordinal));

                throw new BinanceException(
                    $"Binance answered {(int)response.StatusCode} to {path}.",
                    refused ? BinanceFailure.KeyRefused : BinanceFailure.Unavailable);
            }

            return await response.Content.ReadFromJsonAsync<T>(Json, ct)
                ?? throw new BinanceException($"Binance answered nothing to {path}.");
        }
        catch (Exception failure) when (failure is HttpRequestException or JsonException
            || (failure is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new BinanceException($"Binance could not be read at {path}: {failure.GetType().Name}.", inner: failure);
        }
    }
}

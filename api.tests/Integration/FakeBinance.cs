using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Finance.Api.Infrastructure.Binance;
using Microsoft.Extensions.DependencyInjection;

namespace Finance.Api.Tests.Integration;

/// <summary>Binance's HTTP, in memory, with an invented account (034). It checks the signature as Binance does.</summary>
internal sealed class FakeBinance
{
    public const string Key = "fake-binance-key-never-shown";

    public const string Secret = "fake-binance-secret-never-shown";

    public sealed record Trade(
        long Id, long OrderId, string Qty, string QuoteQty, string Commission, string CommissionAsset, long Time, bool IsBuyer);

    public Dictionary<string, string> Balances { get; } = [];

    public Dictionary<string, string> Prices { get; } = [];

    public Dictionary<string, List<Trade>> Trades { get; } = [];

    public sealed record Order(string Amount, string Status, long CreateTime)
    {
        public string FiatCurrency => "BRL";
    }

    public List<Order> Deposits { get; } = [];

    public bool DepositsBroken { get; set; }

    /// <summary>Permissions beyond reading.</summary>
    public string? Allows { get; set; }

    public bool Down { get; set; }

    public int Calls { get; private set; }

    public static Trade Fill(
        long id, long order, string quantity, string paid, string fee = "0", string feeAsset = "BTC", bool buy = true, string at = "2026-03-10T15:00:00Z") =>
        new(id, order, quantity, paid, fee, feeAsset, DateTimeOffset.Parse(at, CultureInfo.InvariantCulture).ToUnixTimeMilliseconds(), buy);

    /// <summary>The fake price providers keep a market-data sync off the network.</summary>
    public static Dictionary<string, string?> Settings(string allowedEmails, string secret = Secret) => new()
    {
        ["Auth:AllowedEmails"] = allowedEmails,
        ["Binance:BaseUrl"] = "https://binance.test/",
        ["Binance:ApiKey"] = Key,
        ["Binance:SecretKey"] = secret,
        ["MarketData:FakeProviders"] = "true",
    };

    public void Install(IServiceCollection services) =>
        services.AddHttpClient<BinanceAccount>().ConfigurePrimaryHttpMessageHandler(() => new Shared(this));

    /// <summary>The factory disposes its handlers; this one outlives them.</summary>
    private sealed class Shared(FakeBinance binance) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(binance.Answer(request));
    }

    private HttpResponseMessage Answer(HttpRequestMessage request)
    {
        Calls++;
        var path = request.RequestUri!.AbsolutePath;
        var sent = request.RequestUri.Query.TrimStart('?');
        var query = System.Web.HttpUtility.ParseQueryString(sent);

        if (Down)
        {
            return Json(HttpStatusCode.ServiceUnavailable, new { });
        }

        switch (path)
        {
            case "/api/v3/time":
                return Json(HttpStatusCode.OK, new { serverTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
            case "/api/v3/ticker/price":
                return Json(HttpStatusCode.OK, Prices.Select(price => new { symbol = price.Key, price = price.Value }));
        }

        var signed = sent[..sent.IndexOf("&signature=", StringComparison.Ordinal)];
        var expected = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secret), Encoding.UTF8.GetBytes(signed)));
        if (query["signature"] != expected || request.Headers.GetValues("X-MBX-APIKEY").Single() != Key)
        {
            return Json(HttpStatusCode.BadRequest, new { code = -1022, msg = "Signature for this request is not valid." });
        }

        switch (path)
        {
            case "/sapi/v1/account/apiRestrictions":
                var permissions = new Dictionary<string, object> { ["enableReading"] = true, ["enableWithdrawals"] = false };
                if (Allows is not null)
                {
                    permissions[Allows] = true;
                }

                return Json(HttpStatusCode.OK, permissions);
            case "/api/v3/account":
                return Json(HttpStatusCode.OK, new { balances = Balances.Select(held => new { asset = held.Key, free = held.Value, locked = "0.00000000" }) });
            case "/sapi/v1/fiat/orders":
                return DepositsBroken
                    ? Json(HttpStatusCode.TooManyRequests, new { })
                    : Json(HttpStatusCode.OK, new { data = query["transactionType"] == "0" ? Deposits : [] });
            case "/api/v3/myTrades":
                var from = long.Parse(query["fromId"]!, CultureInfo.InvariantCulture);
                return Json(HttpStatusCode.OK, Trades.GetValueOrDefault(query["symbol"]!, []).Where(trade => trade.Id >= from).Take(BinanceAccount.PageSize));
            default:
                return Json(HttpStatusCode.NotFound, new { });
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode status, object body) => new(status)
    {
        Content = new StringContent(JsonSerializer.Serialize(body, JsonSerializerOptions.Web), Encoding.UTF8, "application/json"),
    };
}

using System.Net;
using System.Text;
using System.Text.Json;
using Finance.Api.Infrastructure.BankSync;
using Microsoft.Extensions.DependencyInjection;

namespace Finance.Api.Tests.Integration;

/// <summary>
/// Pluggy's HTTP, in memory, with invented accounts and rows (030). Two rows a page, so
/// anything longer has to follow the cursor.
/// </summary>
internal sealed class FakePluggy : HttpMessageHandler
{
    public const string ClientId = "fake-client-id";

    public const string Secret = "fake-client-secret-never-shown";

    private const int PageSize = 2;

    public sealed record Account(string Id, string Item, string Type, string Name, decimal Balance);

    public sealed record Row(
        string Id,
        decimal Amount,
        string Description = "Padaria Central",
        string Date = "2026-03-10T15:00:00.000Z",
        string? Category = null,
        string Status = "POSTED",
        string CurrencyCode = "BRL",
        decimal? AmountInAccountCurrency = null,
        CardMetadata? CreditCardMetadata = null,
        PaymentData? PaymentData = null);

    public sealed record PaymentData(PaymentParty? Payer);

    public sealed record PaymentParty(string? RoutingNumberISPB, PartyDocument? DocumentNumber = null);

    public sealed record PartyDocument(string Type, string Value);

    public static PaymentData PixFrom(string ispb) => new(new PaymentParty(ispb));

    public static PaymentData PixBy(string type, string document) => new(new PaymentParty(null, new PartyDocument(type, document)));

    public sealed record CardMetadata(int TotalInstallments, string? BillPostDate);

    public sealed record Investment(
        string Id, string ItemId, decimal Balance, decimal? AmountOriginal = null, string Type = "FIXED_INCOME",
        string? PurchaseDate = null, string? DueDate = null, decimal Rate = 120m)
    {
        public string Name => "CDB - BANCO AZUL S.A.";

        public string Subtype => "CDB";

        public string CurrencyCode => "BRL";

        public string RateType => "CDI";
    }

    /// <summary>One a page.</summary>
    public List<Investment> Investments { get; } = [];

    public bool InvestmentsBroken { get; set; }

    public List<Account> Accounts { get; } = [];

    public Dictionary<string, List<Row>> Rows { get; } = [];

    /// <summary>Accounts and connections that answer 500.</summary>
    public HashSet<string> Broken { get; } = [];

    public bool KeyRefused { get; set; }

    public int Calls { get; private set; }

    public FakePluggy With(Account account, params Row[] rows)
    {
        Accounts.Add(account);
        Rows[account.Id] = [.. rows];
        return this;
    }

    /// <summary>The settings a host needs to reach it, for one allowed address.</summary>
    public static Dictionary<string, string?> Settings(string allowedEmails) => new()
    {
        ["Auth:AllowedEmails"] = allowedEmails,
        ["Pluggy:BaseUrl"] = "https://pluggy.test/",
        ["Pluggy:ClientId"] = ClientId,
        ["Pluggy:ClientSecret"] = Secret,
        ["Pluggy:Items:Banco Azul"] = "item-azul",
        ["Pluggy:Items:Banco Verde"] = "item-verde",
    };

    public void Install(IServiceCollection services) =>
        services.AddHttpClient<PluggyClient>().ConfigurePrimaryHttpMessageHandler(() => new Shared(this));

    /// <summary>The factory disposes its handlers; this one outlives them.</summary>
    private sealed class Shared(FakePluggy pluggy) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            pluggy.SendAsync(request, ct);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Calls++;
        var path = request.RequestUri!.AbsolutePath;
        var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);

        if (path == "/auth")
        {
            var body = await request.Content!.ReadAsStringAsync(ct);
            return KeyRefused || !body.Contains(Secret, StringComparison.Ordinal)
                ? Answer(HttpStatusCode.Unauthorized, new { message = $"Client keys are invalid: {body}" })
                : Answer(HttpStatusCode.OK, new { apiKey = "fake-api-key" });
        }

        if (request.Headers.GetValues("X-API-KEY").Single() != "fake-api-key")
        {
            return Answer(HttpStatusCode.Forbidden, new { });
        }

        var id = query["itemId"] ?? query["accountId"] ?? path.Split('/')[^1];
        if (Broken.Contains(id))
        {
            return Answer(HttpStatusCode.InternalServerError, new { });
        }

        if (path.StartsWith("/items/", StringComparison.Ordinal))
        {
            return Answer(HttpStatusCode.OK, new { id, lastUpdatedAt = "2026-03-11T09:00:00.000Z" });
        }

        if (path == "/investments")
        {
            var held = Investments.Where(each => each.ItemId == id).ToList();
            var page = int.Parse(query["page"]!, System.Globalization.CultureInfo.InvariantCulture);
            return InvestmentsBroken
                ? Answer(HttpStatusCode.InternalServerError, new { })
                : Answer(HttpStatusCode.OK, new { results = held.Skip(page - 1).Take(1), totalPages = held.Count });
        }

        if (path == "/accounts")
        {
            return Answer(HttpStatusCode.OK, new { results = Accounts.Where(account => account.Item == id).Select(Describe) });
        }

        if (path.StartsWith("/accounts/", StringComparison.Ordinal))
        {
            return Accounts.SingleOrDefault(account => account.Id == id) is { } account
                ? Answer(HttpStatusCode.OK, Describe(account))
                : Answer(HttpStatusCode.NotFound, new { });
        }

        var start = int.Parse(query["after"] ?? "0", System.Globalization.CultureInfo.InvariantCulture);
        var rows = Rows[id];
        var end = start + PageSize;
        return Answer(HttpStatusCode.OK, new
        {
            results = rows.Skip(start).Take(PageSize),
            next = end < rows.Count ? $"?accountId={id}&after={end}" : null,
        });
    }

    private static object Describe(Account account) => new
    {
        id = account.Id,
        type = account.Type,
        name = account.Name,
        number = "0001/12345-6",
        currencyCode = "BRL",
        balance = account.Balance,
    };

    private static HttpResponseMessage Answer(HttpStatusCode status, object body) => new(status)
    {
        Content = new StringContent(JsonSerializer.Serialize(body, JsonSerializerOptions.Web), Encoding.UTF8, "application/json"),
    };
}

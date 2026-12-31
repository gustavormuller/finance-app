using System.Net;
using System.Text.Json;
using Finance.Api.Domain.Import;
using Microsoft.Extensions.Options;

namespace Finance.Api.Infrastructure.BankSync;

/// <summary>An account at the bank, as the connection describes it.</summary>
/// <param name="Balance">On a card, what is owed.</param>
public sealed record BankAccount(string Id, string Name, bool IsCard, string? Number, string Currency, decimal Balance);

/// <summary>A connected bank, when Pluggy last read it, and its accounts.</summary>
public sealed record BankConnection(DateTimeOffset? ReadAt, IReadOnlyList<BankAccount> Accounts);

/// <summary>An investment at the bank (033).</summary>
/// <param name="Balance">Net of taxes; zero once withdrawn.</param>
/// <param name="Invested">What was put in and is still there.</param>
public sealed record BankInvestment(
    string Id, bool FixedIncome, string Name, string Currency, decimal Balance, decimal? Invested,
    decimal? Rate, string? RateType, DateTimeOffset? PurchasedAt, DateTimeOffset? DueAt);

/// <summary>Why Pluggy gave no answer. The message is for the log and names no credential.</summary>
/// <param name="keyRefused">The credentials themselves were refused, which is what an expired pair gets.</param>
public sealed class PluggyException(string message, bool keyRefused = false, Exception? inner = null)
    : Exception(message, inner)
{
    public bool KeyRefused { get; } = keyRefused;
}

/// <summary>
/// Pluggy's read-only API (030). Called directly and not through a port: there is one
/// implementation and no second foreseen (ADR-015).
/// </summary>
/// <remarks>
/// Transient, and it signs in once per instance. Every failure leaves as a
/// <see cref="PluggyException"/> that names the route and never the request's content.
/// </remarks>
public sealed class PluggyClient(HttpClient http, IOptions<PluggyOptions> options)
{
    /// <summary>Far above a year of one person's card, so only a server repeating itself reaches it.</summary>
    private const int MaxPages = 100;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly Uri baseUrl = new(options.Value.BaseUrl);

    private string? apiKey;

    private sealed record AuthResponse(string ApiKey);

    private sealed record ItemResponse(DateTimeOffset? LastUpdatedAt);

    private sealed record AccountResponse(
        string Id, string Type, string Name, string? MarketingName, string? Number, string CurrencyCode, decimal Balance);

    private sealed record AccountsResponse(IReadOnlyList<AccountResponse> Results);

    private sealed record InvestmentResponse(
        string Id, string Type, string? Subtype, string Name, string CurrencyCode, decimal Balance, decimal? AmountOriginal,
        decimal? Rate, string? RateType, DateTimeOffset? PurchaseDate, DateTimeOffset? DueDate);

    private sealed record InvestmentsResponse(IReadOnlyList<InvestmentResponse> Results, int TotalPages);

    private sealed record TransactionResponse(
        string Id,
        DateTimeOffset Date,
        string? Description,
        decimal Amount,
        string CurrencyCode,
        decimal? AmountInAccountCurrency,
        string? Status,
        string? Category,
        CardMetadata? CreditCardMetadata,
        PaymentData? PaymentData);

    private sealed record CardMetadata(int? TotalInstallments, DateTimeOffset? BillPostDate);

    private sealed record PaymentData(PaymentParty? Payer);

    private sealed record PaymentParty(string? RoutingNumberISPB, PartyDocument? DocumentNumber);

    private sealed record PartyDocument(string? Type, string? Value);

    private sealed record TransactionsResponse(IReadOnlyList<TransactionResponse> Results, string? Next);

    public async Task<BankConnection> GetConnectionAsync(string itemId, CancellationToken ct)
    {
        var item = await GetAsync<ItemResponse>($"items/{Uri.EscapeDataString(itemId)}", ct);
        var accounts = await GetAsync<AccountsResponse>($"accounts?itemId={Uri.EscapeDataString(itemId)}", ct);

        return new BankConnection(item.LastUpdatedAt, [.. accounts.Results.Select(Describe)]);
    }

    public async Task<BankAccount> GetAccountAsync(string accountId, CancellationToken ct) =>
        Describe(await GetAsync<AccountResponse>($"accounts/{Uri.EscapeDataString(accountId)}", ct));

    /// <summary>Every movement Pluggy holds for the account, all pages.</summary>
    public async Task<IReadOnlyList<BankTransaction>> GetTransactionsAsync(string accountId, CancellationToken ct)
    {
        const string route = "v2/transactions";
        var rows = new List<BankTransaction>();
        string? next = $"{route}?accountId={Uri.EscapeDataString(accountId)}";

        for (var page = 0; next is not null; page++)
        {
            if (page == MaxPages)
            {
                throw new PluggyException($"Pluggy sent more than {MaxPages} pages of transactions.");
            }

            var read = await GetAsync<TransactionsResponse>(next, ct);

            rows.AddRange(read.Results.Select(Describe));

            // The cursor comes back as "?accountId=...&after=...": only its query is used,
            // so the key never follows an address the answer chose.
            var query = read.Next?.IndexOf('?') ?? -1;
            next = query < 0 ? null : route + read.Next![query..];
        }

        return rows;
    }

    /// <summary>Every investment of the connection, the withdrawn ones included.</summary>
    public async Task<IReadOnlyList<BankInvestment>> GetInvestmentsAsync(string itemId, CancellationToken ct)
    {
        var investments = new List<BankInvestment>();

        for (var page = 1; page <= MaxPages; page++)
        {
            var read = await GetAsync<InvestmentsResponse>(
                $"investments?itemId={Uri.EscapeDataString(itemId)}&pageSize=500&page={page}", ct);

            investments.AddRange(read.Results.Select(each => new BankInvestment(
                each.Id, each.Type == "FIXED_INCOME", each.Subtype ?? each.Name, each.CurrencyCode, each.Balance,
                each.AmountOriginal, each.Rate, each.RateType, each.PurchaseDate, each.DueDate)));

            if (page >= read.TotalPages)
            {
                return investments;
            }
        }

        throw new PluggyException($"Pluggy sent more than {MaxPages} pages of investments.");
    }

    private static BankTransaction Describe(TransactionResponse row)
    {
        var pending = string.Equals(row.Status, "PENDING", StringComparison.OrdinalIgnoreCase);

        return new BankTransaction(
            row.Id,
            row.Date,
            row.Description ?? "",
            row.Amount,
            row.CurrencyCode,
            row.AmountInAccountCurrency,
            pending,
            row.Category,
            // Checked against the bank's own figure for its instalment limit (spec 031).
            LaterInstalment: pending && row.CreditCardMetadata is { TotalInstallments: > 1, BillPostDate: null },
            PayerBank: row.PaymentData?.Payer?.RoutingNumberISPB?.Trim(),
            PayerDocument: row.PaymentData?.Payer?.DocumentNumber?.Value,
            PayerIsPerson: string.Equals(row.PaymentData?.Payer?.DocumentNumber?.Type, "CPF", StringComparison.OrdinalIgnoreCase));
    }

    private static BankAccount Describe(AccountResponse account) => new(
        account.Id,
        string.IsNullOrWhiteSpace(account.MarketingName) ? account.Name : account.MarketingName,
        account.Type == "CREDIT",
        account.Number,
        account.CurrencyCode,
        account.Balance);

    private async Task<T> GetAsync<T>(string path, CancellationToken ct)
    {
        apiKey ??= await SignInAsync(ct);

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUrl, path));
        request.Headers.Add("X-API-KEY", apiKey);

        return await SendAsync<T>(request, ct);
    }

    private async Task<string> SignInAsync(CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUrl, "auth"))
        {
            Content = JsonContent.Create(new { clientId = options.Value.ClientId, clientSecret = options.Value.ClientSecret }),
        };

        return (await SendAsync<AuthResponse>(request, ct)).ApiKey;
    }

    private async Task<T> SendAsync<T>(HttpRequestMessage request, CancellationToken ct)
    {
        // The path alone: the query holds account ids.
        var route = $"{request.Method} {request.RequestUri!.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)[0]}";

        try
        {
            using var response = await http.SendAsync(request, ct);

            if (!response.IsSuccessStatusCode)
            {
                throw new PluggyException(
                    $"Pluggy answered {(int)response.StatusCode} to {route}.",
                    keyRefused: request.Method == HttpMethod.Post
                        && response.StatusCode is (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden));
            }

            return await response.Content.ReadFromJsonAsync<T>(Json, ct)
                ?? throw new PluggyException($"Pluggy answered nothing to {route}.");
        }
        catch (Exception failure) when (failure is HttpRequestException or JsonException
            || (failure is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new PluggyException($"Pluggy could not be read at {route}: {failure.GetType().Name}.", inner: failure);
        }
    }
}

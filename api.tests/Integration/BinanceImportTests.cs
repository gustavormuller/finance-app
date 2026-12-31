using System.Net;
using System.Net.Http.Json;
using Finance.Api.Domain.Import;
using Finance.Api.Domain.Investments;
using Finance.Api.Domain.Transactions;
using Finance.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static Finance.Api.Tests.Integration.FakeBinance;

namespace Finance.Api.Tests.Integration;

/// <summary>034 spec tests 2 to 8 and 035's, against <see cref="FakeBinance"/> and a real PostgreSQL.</summary>
[Collection(nameof(PostgresCollection))]
public sealed class BinanceImportTests(PostgresFixture postgres)
{
    private sealed record Status(bool Imported, List<string> Problems);

    private sealed record Coin(string Ticker, int Added, decimal Quantity, decimal Held, string? Problem);

    private sealed record Session(IdentityApiFactory Factory, SignedInUser User, string Database, string Email) : IAsyncDisposable
    {
        public AppDbContext Context() => TransactionsFixtures.ContextFor(Database, User.Id);

        public async ValueTask DisposeAsync()
        {
            await Factory.DisposeAsync();
            PostgresFixture.ReleaseConnections(Database);
        }
    }

    /// <summary>Two orders, the first in two fills: 0.2997 BTC for R$ 90 000.</summary>
    private static FakeBinance ABitcoinBuyer() => new()
    {
        Balances = { ["BTC"] = "0.29970000", ["LTC"] = "0.00000765", ["BRL"] = "1.90" },
        Prices = { ["BTCBRL"] = "300000.00", ["LTCBRL"] = "400.00", ["USDTBRL"] = "5.00", ["BTCUSDT"] = "60000.00" },
        Trades =
        {
            ["BTCBRL"] =
            [
                Fill(1, 10, "0.10000000", "30000.00", "0.00010000"),
                Fill(2, 10, "0.10000000", "31000.00", "0.00010000"),
                Fill(3, 11, "0.10000000", "29000.00", "0.00010000", at: "2026-04-10T15:00:00Z"),
            ],
        },
    };

    /// <summary>A database of its own: the catalogue is shared by every user in it.</summary>
    private async Task<Session> OwnerAsync(FakeBinance binance, CancellationToken ct, string secret = Secret, string? allowed = null)
    {
        var database = await postgres.CreateEmptyDatabaseAsync(ct);
        var email = $"owner-{Guid.NewGuid():N}@example.com";
        var factory = new IdentityApiFactory(database, services: binance.Install, settings: Settings(allowed ?? email, secret));
        await factory.MigrateAsync(ct);
        var client = await factory.CreateSignedInClientAsync(email, "Owner", ct);
        var me = await client.GetFromJsonAsync<TransactionsFixtures.Created>("/api/auth/me", ct);
        return new Session(factory, new SignedInUser(client, me!.Id), database, email);
    }

    private static Task<HttpResponseMessage> PostAsync(SignedInUser user, CancellationToken ct) =>
        user.Client.SendAsync(ImportFixtures.Post("/api/investments/binance"), ct);

    private static async Task<List<Coin>> ImportAsync(Session session, CancellationToken ct)
    {
        using var response = await PostAsync(session.User, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<List<Coin>>(ct))!;
    }

    [Fact]
    public async Task The_purchases_become_the_position_once()
    {
        var ct = TestContext.Current.CancellationToken;
        var binance = ABitcoinBuyer();
        await using var session = await OwnerAsync(binance, ct);
        Assert.False((await session.User.Client.GetFromJsonAsync<Status>("/api/investments/binance", ct))!.Imported);

        Assert.Equal([new Coin("BTC", 2, 0.2997m, 0.2997m, null)], await ImportAsync(session, ct));
        Assert.Equal([new Coin("BTC", 0, 0.2997m, 0.2997m, null)], await ImportAsync(session, ct));

        Assert.True((await session.User.Client.GetFromJsonAsync<Status>("/api/investments/binance", ct))!.Imported);
        await using var context = session.Context();
        var movements = await context.Movements.OrderBy(movement => movement.Date).ToListAsync(ct);
        Assert.Equal([0.1998m, 0.0999m], movements.Select(movement => movement.Quantity));
        Assert.Equal(90_000m, decimal.Round(movements.Sum(movement => movement.Quantity * movement.UnitPrice), 2));
        Assert.Equal("BTCBRL", (await context.MarketAssets.SingleAsync(ct)).ProviderSymbol);
    }

    [Fact]
    public async Task A_trade_in_dollars_is_converted_and_a_sale_is_a_sale()
    {
        var ct = TestContext.Current.CancellationToken;
        var binance = ABitcoinBuyer();
        binance.Balances["BTC"] = "0.29970000";
        binance.Trades["BTCUSDT"] =
        [
            Fill(1, 20, "0.10000000", "6000.00", at: "2026-05-10T15:00:00Z"),
            Fill(2, 21, "0.10000000", "7000.00", "7.00", "USDT", buy: false, at: "2026-05-10T16:00:00Z"),
        ];
        await using var session = await OwnerAsync(binance, ct);

        Assert.Equal([new Coin("BTC", 4, 0.2997m, 0.2997m, null)], await ImportAsync(session, ct));

        await using var context = session.Context();
        var inDollars = await context.Movements.Where(movement => movement.ExternalId!.Contains("USDT"))
            .OrderBy(movement => movement.CreatedAt).ToListAsync(ct);
        // The fake USDTBRL close is 10 on the last day asked for, which is the day of both.
        Assert.Equal(
            [(MovementKind.Buy, 600_000m, 0m), (MovementKind.Sell, 700_000m, 70m)],
            inDollars.Select(movement => (movement.Kind, movement.UnitPrice, movement.Fees)));
    }

    [Fact]
    public async Task An_order_still_filling_is_corrected()
    {
        var ct = TestContext.Current.CancellationToken;
        var binance = ABitcoinBuyer();
        await using var session = await OwnerAsync(binance, ct);
        await ImportAsync(session, ct);
        binance.Trades["BTCBRL"].Add(Fill(4, 11, "0.10000000", "31000.00", "0.00010000", at: "2026-04-10T15:05:00Z"));
        binance.Balances["BTC"] = "0.39960000";

        Assert.Equal([new Coin("BTC", 0, 0.3996m, 0.3996m, null)], await ImportAsync(session, ct));

        await using var context = session.Context();
        Assert.Equal(2, await context.Movements.CountAsync(ct));
    }

    [Fact]
    public async Task Coins_that_came_or_went_another_way_are_told_and_never_invented()
    {
        var ct = TestContext.Current.CancellationToken;
        var binance = ABitcoinBuyer();
        await using var session = await OwnerAsync(binance, ct);
        await ImportAsync(session, ct);

        // All of it moved away: worth nothing there now, and still a position here.
        binance.Balances.Remove("BTC");
        Assert.Equal([new Coin("BTC", 0, 0.2997m, 0m, null)], await ImportAsync(session, ct));

        // Sold without ever having been bought there.
        binance.Balances["ETH"] = "1.00000000";
        binance.Prices["ETHBRL"] = "10000.00";
        binance.Trades["ETHBRL"] = [Fill(1, 30, "2.00000000", "20000.00", buy: false)];
        var ether = (await ImportAsync(session, ct)).Single(coin => coin.Ticker == "ETH");
        Assert.NotNull(ether.Problem);
        await using var context = session.Context();
        Assert.Equal(2, await context.Movements.CountAsync(ct));
        Assert.Single(await context.Assets.ToListAsync(ct));
    }

    /// <summary>035 spec test 2.</summary>
    [Fact]
    public async Task A_deposit_at_the_bank_becomes_a_transfer_unless_a_person_chose()
    {
        var ct = TestContext.Current.CancellationToken;
        var binance = ABitcoinBuyer();
        long At(int day) => new DateTimeOffset(2026, 3, day, 15, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        binance.Deposits.AddRange(
        [
            new("5000", "Successful", At(2)), new("700", "Successful", At(3)), new("400", "Successful", At(4)),
            new("50", "Successful", At(5)), new("900", "Expired", At(6)),
        ]);
        await using var session = await OwnerAsync(binance, ct);
        await using var context = session.Context();
        var leisure = await context.Categories.SingleAsync(category => category.Name == "Lazer", ct);
        var account = new Account
        {
            Id = Guid.NewGuid(), UserId = session.User.Id, Name = "Banco", Type = AccountType.Checking, Currency = "BRL",
            ExternalId = "bank", CreatedAt = DateTimeOffset.UtcNow,
        };
        Transaction Row(string id, int day, decimal amount, CategorySource source = CategorySource.Provider, string sent = "Gaming") => new()
        {
            Id = Guid.NewGuid(), UserId = session.User.Id, AccountId = account.Id, CategoryId = leisure.Id, Date = new(2026, 3, day),
            Description = "PIX ENVIADO", Money = new Money(amount, "BRL"), ExternalId = id, ProviderCategory = sent,
            CategorySource = source, CreatedAt = DateTimeOffset.UtcNow,
        };
        context.Add(account);
        context.AddRange(
            Row("deposit", 3, -5_000m), Row("chosen", 3, -700m, CategorySource.User), Row("cofrinho", 4, -400m, sent: "Investments"),
            Row("small", 5, -50m), Row("expired", 6, -900m), Row("purchase", 2, -4_999m));
        await context.SaveChangesAsync(ct);

        await ImportAsync(session, ct);

        context.ChangeTracker.Clear();
        var moved = await context.Transactions.Where(row => row.CategoryId != leisure.Id).ToListAsync(ct);
        Assert.Equal("deposit", Assert.Single(moved).ExternalId);
        Assert.Equal("Transferência", (await context.Categories.SingleAsync(category => category.Id == moved[0].CategoryId, ct)).Name);
        Assert.Equal(CategorySource.Provider, moved[0].CategorySource);

        // 035 spec test 3.
        binance.DepositsBroken = true;
        Assert.Single(await ImportAsync(session, ct));
    }

    /// <summary>037 spec test 3.</summary>
    [Fact]
    public async Task A_difference_and_a_failure_are_told_to_that_user_until_a_clean_run()
    {
        var ct = TestContext.Current.CancellationToken;
        var binance = ABitcoinBuyer();
        await using var session = await OwnerAsync(binance, ct, allowed: "@example.com");
        async Task<List<string>> ProblemsAsync(HttpClient client) =>
            (await client.GetFromJsonAsync<Status>("/api/investments/binance", ct))!.Problems;
        Assert.Empty(await ProblemsAsync(session.User.Client));

        binance.Balances["BTC"] = "1234.50000000";
        await ImportAsync(session, ct);
        Assert.Equal(
            ["BTC: A Binance mostra 1.234,5 e as compras e vendas somam 0,2997. Depósitos, saques e Earn não são importados."],
            await ProblemsAsync(session.User.Client));

        // Another listed user sees none of it.
        var other = await session.Factory.CreateSignedInClientAsync($"other-{Guid.NewGuid():N}@example.com", "Other", ct);
        Assert.Empty(await ProblemsAsync(other));

        binance.Allows = "enableWithdrawals";
        using (var refused = await PostAsync(session.User, ct))
        {
            Assert.Equal(HttpStatusCode.BadGateway, refused.StatusCode);
        }

        Assert.Contains("permite mais do que leitura", Assert.Single(await ProblemsAsync(session.User.Client)), StringComparison.Ordinal);

        binance.Allows = null;
        binance.Balances["BTC"] = "0.29970000";
        await ImportAsync(session, ct);
        Assert.Empty(await ProblemsAsync(session.User.Client));
    }

    [Theory]
    [InlineData("enableWithdrawals", Secret, "permite mais do que leitura")]
    [InlineData("enableSpotAndMarginTrading", Secret, "permite mais do que leitura")]
    [InlineData(null, "another-secret-never-shown", "recusou a chave")]
    public async Task A_key_that_does_more_than_read_or_is_wrong_is_refused(string? allows, string secret, string said)
    {
        var ct = TestContext.Current.CancellationToken;
        var binance = ABitcoinBuyer();
        binance.Allows = allows;
        await using var session = await OwnerAsync(binance, ct, secret);

        using var response = await PostAsync(session.User, ct);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(ct);
        Assert.Contains(said, body, StringComparison.Ordinal);
        Assert.DoesNotContain("never-shown", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("someone-else@example.com", Secret)]
    [InlineData("@example.com", "")]
    public async Task Nobody_but_the_listed_user_of_a_configured_host_finds_it(string allowed, string secret)
    {
        var ct = TestContext.Current.CancellationToken;
        var binance = ABitcoinBuyer();
        var email = $"stranger-{Guid.NewGuid():N}@example.com";

        // Signed in on an open host: the cookie outlives a change of the list.
        var keys = Path.Combine(Path.GetTempPath(), "finance-app-tests", Guid.NewGuid().ToString("N"));
        await using var open = new IdentityApiFactory(postgres.ConnectionString, keys);
        using var login = await open.CreateApiClient().SendAsync(AuthRequests.DevLogin(email, "Stranger"), ct);
        await using var factory = new IdentityApiFactory(
            postgres.ConnectionString, keys, services: binance.Install, settings: Settings(allowed, secret));
        var request = ImportFixtures.Post("/api/investments/binance");
        request.Headers.Add("Cookie", IdentityApiFactory.ReadSessionCookie(login));

        using var response = await factory.CreateApiClient().SendAsync(request, ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, binance.Calls);
    }

    [Fact]
    public async Task The_job_reads_it_only_for_whoever_imported_once()
    {
        var ct = TestContext.Current.CancellationToken;
        var binance = ABitcoinBuyer();
        await using var session = await OwnerAsync(binance, ct);
        using var other = await session.Factory.CreateApiClient().SendAsync(AuthRequests.DevLogin("nobody@example.com", "Nobody"), ct);
        await ImportAsync(session, ct);
        binance.Trades["BTCBRL"].Add(Fill(4, 12, "0.10000000", "31000.00", at: "2026-05-10T15:00:00Z"));

        var settings = Settings("@example.com");
        settings["Pluggy:SyncEveryMinutes"] = "60";
        await using var host = new IdentityApiFactory(session.Database, services: binance.Install, settings: settings);
        using var started = host.CreateApiClient();

        await using var context = session.Context();
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (await context.Movements.CountAsync(ct) < 3 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(100, ct);
        }

        Assert.Equal(3, await context.Movements.IgnoreQueryFilters().CountAsync(ct));
    }
}

using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static Finance.Api.Tests.Integration.FakePluggy;

namespace Finance.Api.Tests.Integration;

/// <summary>030 spec tests 7 and 9 to 16, against <see cref="FakePluggy"/> and a real PostgreSQL.</summary>
[Collection(nameof(PostgresCollection))]
public sealed class BankSyncEndpointTests(PostgresFixture postgres)
{
    private static readonly Account Checking = new("bank-1", "item-azul", "BANK", "Conta Azul", 1_000.00m);

    private static readonly Account Card = new("card-1", "item-azul", "CREDIT", "Cartão Azul", 55.00m);

    private sealed record BankAccountItem(
        string ExternalId, string Bank, string Name, string Type, string? LastDigits, decimal Balance,
        string Currency, DateTimeOffset? ReadAt, Guid? AccountId);

    private sealed record BankAccounts(List<BankAccountItem> Accounts, List<string> Problems);

    private sealed record Linked(Guid Id, string Name, string Type, decimal OpeningBalance);

    private sealed record SyncItem(
        Guid AccountId, string AccountName, Guid? BatchId, int Ready, int Duplicates, int Invalid, int Pending, string? Problem);

    private sealed record Session(IdentityApiFactory Factory, SignedInUser User) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => Factory.DisposeAsync();
    }

    private async Task<Session> OwnerAsync(FakePluggy pluggy, CancellationToken ct, ILoggerProvider? logs = null)
    {
        var email = $"owner-{Guid.NewGuid():N}@example.com";
        var factory = new IdentityApiFactory(
            postgres.ConnectionString,
            services: services =>
            {
                pluggy.Install(services);
                if (logs is not null)
                {
                    services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Trace).AddProvider(logs));
                }
            },
            settings: Settings(email));
        var client = await factory.CreateSignedInClientAsync(email, "Owner", ct);
        var me = await client.GetFromJsonAsync<TransactionsFixtures.Created>("/api/auth/me", ct);

        return new Session(factory, new SignedInUser(client, me!.Id));
    }

    private static async Task<Linked> CreateFromAsync(SignedInUser user, Account bank, CancellationToken ct)
    {
        using var response = await user.Client.SendAsync(
            TransactionsFixtures.Put($"/api/bank-sync/accounts/{bank.Id}/link", new { create = new { name = bank.Name } }), ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Linked>(ct))!;
    }

    private static async Task<List<SyncItem>> SyncAsync(SignedInUser user, CancellationToken ct)
    {
        using var response = await user.Client.SendAsync(ImportFixtures.Post("/api/bank-sync"), ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<List<SyncItem>>(ct))!;
    }

    /// <summary>030 spec test 7: a stranger, an empty list and a host without the key all look like no feature.</summary>
    [Theory]
    [InlineData("someone-else@example.com, @other.example", true)]
    [InlineData("", true)]
    [InlineData("@example.com", false)]
    public async Task Nobody_but_the_listed_user_of_a_configured_host_finds_the_endpoints(string allowed, bool configured)
    {
        var ct = TestContext.Current.CancellationToken;
        var pluggy = new FakePluggy().With(Checking);
        var email = $"stranger-{Guid.NewGuid():N}@example.com";

        // Signed in on an open host: the cookie outlives a change of the list.
        var keys = Path.Combine(Path.GetTempPath(), "finance-app-tests", Guid.NewGuid().ToString("N"));
        await using var open = new IdentityApiFactory(postgres.ConnectionString, keys);
        using var response = await open.CreateApiClient().SendAsync(AuthRequests.DevLogin(email, "Stranger"), ct);
        var cookie = IdentityApiFactory.ReadSessionCookie(response);

        var settings = Settings(allowed);
        if (!configured)
        {
            settings["Pluggy:ClientSecret"] = "";
        }

        await using var factory = new IdentityApiFactory(postgres.ConnectionString, keys, services: pluggy.Install, settings: settings);
        using var client = factory.CreateApiClient();
        client.DefaultRequestHeaders.Add("Cookie", cookie);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/bank-sync/accounts", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(ImportFixtures.Post("/api/bank-sync"), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(
            TransactionsFixtures.Put("/api/bank-sync/accounts/bank-1/link", new { create = new { name = "X" } }), ct)).StatusCode);
        Assert.Equal(0, pluggy.Calls);
    }

    [Fact]
    public async Task The_banks_accounts_are_listed_with_their_link_and_a_failing_bank_is_named()
    {
        var ct = TestContext.Current.CancellationToken;
        var pluggy = new FakePluggy().With(Checking).With(Card);
        pluggy.Broken.Add("item-verde");
        await using var session = await OwnerAsync(pluggy, ct);
        var linked = await CreateFromAsync(session.User, Card, ct);

        var listed = (await session.User.Client.GetFromJsonAsync<BankAccounts>("/api/bank-sync/accounts", ct))!;

        Assert.Equal(["Banco Verde"], listed.Problems);
        Assert.Equal(
            [
                new BankAccountItem("bank-1", "Banco Azul", "Conta Azul", "Checking", "3456", 1_000.00m, "BRL",
                    new DateTimeOffset(2026, 3, 11, 9, 0, 0, TimeSpan.Zero), null),
                new BankAccountItem("card-1", "Banco Azul", "Cartão Azul", "CreditCard", "3456", 55.00m, "BRL",
                    new DateTimeOffset(2026, 3, 11, 9, 0, 0, TimeSpan.Zero), linked.Id),
            ],
            listed.Accounts);
    }

    /// <summary>030 spec tests 9 and 12: equal rows with their own ids both count, and the balance is the bank's.</summary>
    [Fact]
    public async Task A_new_account_ends_at_the_banks_balance_and_a_second_sync_brings_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        var pluggy = new FakePluggy().With(
            Checking,
            new Row("a", -12.50m), new Row("b", -12.50m), new Row("c", 300.00m, "Pix recebido"), new Row("d", -7m, Status: "PENDING"));
        await using var session = await OwnerAsync(pluggy, ct);
        var account = await CreateFromAsync(session.User, Checking, ct);
        Assert.Equal(725.00m, account.OpeningBalance);

        var first = Assert.Single(await SyncAsync(session.User, ct));
        Assert.Equal((account.Id, 3, 0, 0, 1, null), (first.AccountId, first.Ready, first.Duplicates, first.Invalid, first.Pending, first.Problem));
        var batch = await session.User.GetBatchAsync(first.BatchId!.Value, ct);
        Assert.Equal("Pluggy", batch.Batch.Source);
        await session.User.CommitAsync(first.BatchId.Value, ct);

        var transactions = await session.User.ListTransactionsAsync(ct);
        Assert.Equal(1_000.00m, account.OpeningBalance + transactions.Items.Sum(item => item.Amount));

        var second = Assert.Single(await SyncAsync(session.User, ct));
        Assert.Equal((null, 0, 3, 1), (second.BatchId, second.Ready, second.Duplicates, second.Pending));

        // Only what is new is put in front of the person, not the year around it.
        pluggy.Rows["bank-1"].Add(new Row("e", -1.00m));
        var third = Assert.Single(await SyncAsync(session.User, ct));
        Assert.Equal((1, 3), (third.Ready, third.Duplicates));
        Assert.Equal("e", Assert.Single((await session.User.GetBatchAsync(third.BatchId!.Value, ct)).Rows.Items).ExternalId);
    }

    /// <summary>030 spec tests 10 and 13's decision: the bank's transfer loses to what the person chose before.</summary>
    [Fact]
    public async Task A_remembered_category_beats_the_banks_transfer_and_the_banks_word_is_kept()
    {
        var ct = TestContext.Current.CancellationToken;
        var pluggy = new FakePluggy().With(Checking, new Row("a", -50m, "Aplicacao cofrinho", Category: "Investments"));
        await using var session = await OwnerAsync(pluggy, ct);
        var user = session.User;
        await CreateFromAsync(user, Checking, ct);
        var categories = await user.CategoriesAsync(ct);

        var first = Assert.Single(await SyncAsync(user, ct)).BatchId!.Value;
        var row = Assert.Single((await user.GetBatchAsync(first, ct)).Rows.Items);
        Assert.Equal((categories["Transferência"].Id, "Provider"), (row.CategoryId, row.CategorySource));

        using var patched = await user.Client.SendAsync(
            ImportFixtures.Patch($"/api/imports/{first}/rows/{row.Id}", new { categoryId = categories["Lazer"].Id }), ct);
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        await user.CommitAsync(first, ct);

        await using var context = TransactionsFixtures.ContextFor(postgres.ConnectionString, user.Id);
        Assert.Equal("Investments", (await context.Transactions.SingleAsync(ct)).ProviderCategory);

        pluggy.Rows["bank-1"].Add(new Row("b", -60m, "Aplicacao cofrinho", Category: "Investments"));
        var second = Assert.Single(await SyncAsync(user, ct)).BatchId!.Value;
        var remembered = Assert.Single((await user.GetBatchAsync(second, ct)).Rows.Items);
        Assert.Equal((categories["Lazer"].Id, "History"), (remembered.CategoryId, remembered.CategorySource));
    }

    /// <summary>030 spec tests 11 and 15.</summary>
    [Fact]
    public async Task An_open_review_holds_its_own_account_only_and_undo_takes_back_one_sync()
    {
        var ct = TestContext.Current.CancellationToken;
        var pluggy = new FakePluggy().With(Checking, new Row("a", -5m)).With(Card, new Row("b", 20m));
        await using var session = await OwnerAsync(pluggy, ct);
        var checking = await CreateFromAsync(session.User, Checking, ct);
        var card = await CreateFromAsync(session.User, Card, ct);
        Assert.Equal(("CreditCard", 0m), (card.Type, card.OpeningBalance));

        var first = await SyncAsync(session.User, ct);
        Assert.All(first, item => Assert.NotNull(item.BatchId));
        await session.User.CommitAsync(first.Single(item => item.AccountId == card.Id).BatchId!.Value, ct);
        pluggy.Rows["card-1"].Add(new Row("c", 30m));

        var second = await SyncAsync(session.User, ct);
        var held = second.Single(item => item.AccountId == checking.Id);
        Assert.Equal(first.Single(item => item.AccountId == checking.Id).BatchId, held.BatchId);
        Assert.Contains("em revisão", held.Problem);
        var staged = second.Single(item => item.AccountId == card.Id);
        Assert.Equal((1, null), (staged.Ready, staged.Problem));
        await session.User.CommitAsync(staged.BatchId!.Value, ct);

        using var undo = await session.User.Client.SendAsync(ImportFixtures.Post($"/api/imports/{staged.BatchId}/undo"), ct);
        Assert.Equal(HttpStatusCode.OK, undo.StatusCode);
        Assert.Equal(-20m, Assert.Single((await session.User.ListTransactionsAsync(ct)).Items).Amount);
    }

    /// <summary>030 spec test 13.</summary>
    [Fact]
    public async Task One_account_failing_leaves_the_others_staged()
    {
        var ct = TestContext.Current.CancellationToken;
        var pluggy = new FakePluggy().With(Checking, new Row("a", -5m)).With(Card, new Row("b", 20m));
        await using var session = await OwnerAsync(pluggy, ct);
        var checking = await CreateFromAsync(session.User, Checking, ct);
        await CreateFromAsync(session.User, Card, ct);
        pluggy.Broken.Add("bank-1");

        var synced = await SyncAsync(session.User, ct);

        var failed = synced.Single(item => item.AccountId == checking.Id);
        Assert.Null(failed.BatchId);
        Assert.NotNull(failed.Problem);
        Assert.Equal(1, synced.Single(item => item.AccountId != checking.Id).Ready);
    }

    /// <summary>030 spec test 14.</summary>
    [Fact]
    public async Task An_expired_key_says_so_and_the_secret_reaches_neither_the_answer_nor_the_log()
    {
        var ct = TestContext.Current.CancellationToken;
        var pluggy = new FakePluggy().With(Checking, new Row("a", -5m));
        using var logs = new RecordingLogs();
        await using var session = await OwnerAsync(pluggy, ct, logs);
        await CreateFromAsync(session.User, Checking, ct);
        pluggy.KeyRefused = true;

        using var list = await session.User.Client.GetAsync("/api/bank-sync/accounts", ct);
        using var sync = await session.User.Client.SendAsync(ImportFixtures.Post("/api/bank-sync"), ct);

        foreach (var refused in new[] { list, sync })
        {
            var body = await refused.Content.ReadAsStringAsync(ct);
            Assert.Equal(HttpStatusCode.BadGateway, refused.StatusCode);
            Assert.Contains("recusou a chave", body);
            Assert.DoesNotContain(Secret, body);
        }

        Assert.NotEmpty(logs.Lines);
        Assert.DoesNotContain(logs.Lines, line => line.Contains(Secret, StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_account_is_linked_once_and_only_to_one_of_the_same_currency()
    {
        var ct = TestContext.Current.CancellationToken;
        var pluggy = new FakePluggy().With(Checking).With(Card);
        await using var session = await OwnerAsync(pluggy, ct);
        var user = session.User;
        var mine = await user.CreateAccountAsync("Minha", ct);
        var euros = await user.CreateAccountAsync("Euros", "Checking", "EUR", ct);

        async Task<HttpStatusCode> LinkAsync(string externalId, object body)
        {
            using var response = await user.Client.SendAsync(
                TransactionsFixtures.Put($"/api/bank-sync/accounts/{externalId}/link", body), ct);
            return response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.NotFound, await LinkAsync("made-up", new { accountId = mine }));
        Assert.Equal(HttpStatusCode.BadRequest, await LinkAsync("bank-1", new { }));
        Assert.Equal(HttpStatusCode.BadRequest, await LinkAsync("bank-1", new { accountId = euros }));
        Assert.Equal(HttpStatusCode.Conflict, await LinkAsync("bank-1", new { create = new { name = "Minha" } }));
        Assert.Equal(HttpStatusCode.OK, await LinkAsync("bank-1", new { accountId = mine }));
        Assert.Equal(HttpStatusCode.Conflict, await LinkAsync("card-1", new { accountId = mine }));
        Assert.Equal(HttpStatusCode.Conflict, await LinkAsync("bank-1", new { create = new { name = "Outra" } }));
    }

    /// <summary>030 spec test 16.</summary>
    [Fact]
    public async Task Another_listed_user_neither_sees_the_link_nor_can_link_the_owners_account()
    {
        var ct = TestContext.Current.CancellationToken;
        var pluggy = new FakePluggy().With(Checking, new Row("a", -5m));
        await using var factory = new IdentityApiFactory(
            postgres.ConnectionString, services: pluggy.Install, settings: Settings("@example.com"));
        var owner = await factory.SignInNewUserAsync("sync-owner", ct);
        var other = await factory.SignInNewUserAsync("sync-other", ct);
        var account = await CreateFromAsync(owner, Checking, ct);

        var listed = (await other.Client.GetFromJsonAsync<BankAccounts>("/api/bank-sync/accounts", ct))!;
        Assert.Null(Assert.Single(listed.Accounts).AccountId);
        Assert.Empty(await SyncAsync(other, ct));

        using var stolen = await other.Client.SendAsync(
            TransactionsFixtures.Put("/api/bank-sync/accounts/bank-1/link", new { accountId = account.Id }), ct);
        Assert.Equal(HttpStatusCode.BadRequest, stolen.StatusCode);
    }

    private sealed class RecordingLogs : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Enqueue($"{formatter(state, exception)} {exception}");

        public void Dispose()
        {
        }
    }
}

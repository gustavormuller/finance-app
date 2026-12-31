using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Finance.Api.Domain.Import;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static Finance.Api.Tests.Integration.FakePluggy;

namespace Finance.Api.Tests.Integration;

/// <summary>030 spec tests 7, 9, 10, 13, 14 and 16, and 031's 3 to 9, against <see cref="FakePluggy"/> and a real PostgreSQL.</summary>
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
        Guid AccountId, string AccountName, Guid? BatchId, int Added, int Removed, int Invalid, int Pending,
        decimal LaterInstalments, string? Problem);

    private sealed record Session(IdentityApiFactory Factory, SignedInUser User) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => Factory.DisposeAsync();
    }

    private async Task<Session> OwnerAsync(FakePluggy pluggy, CancellationToken ct, ILoggerProvider? logs = null, string? salaryBank = null, string? company = null)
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
            settings: new Dictionary<string, string?>(Settings(email)) 
            {
                ["Pluggy:SalaryBanks:Banco Cinza"] = salaryBank ?? "",
                ["Pluggy:Companies:Minha Empresa"] = company ?? "",
            });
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

    private static async Task<decimal> BalanceAsync(SignedInUser user, Guid accountId, CancellationToken ct)
    {
        var summary = await user.Client.GetFromJsonAsync<Summary>("/api/dashboard/summary", ct);
        return summary!.Balances.Single(balance => balance.AccountId == accountId).Balance;
    }

    private sealed record Summary(List<AccountBalance> Balances);

    private sealed record AccountBalance(Guid AccountId, decimal Balance);

    /// <summary>030 spec test 9 and 031 spec test 3: equal rows with their own ids both count.</summary>
    [Fact]
    public async Task Linking_brings_the_history_and_a_second_sync_brings_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        var pluggy = new FakePluggy().With(
            Checking,
            new Row("a", -12.50m), new Row("b", -12.50m), new Row("c", 300.00m, "Pix recebido"), new Row("d", -7m, Status: "PENDING"));
        await using var session = await OwnerAsync(pluggy, ct);

        var account = await CreateFromAsync(session.User, Checking, ct);
        Assert.Equal(725.00m, account.OpeningBalance);
        Assert.Equal(3, (await session.User.ListTransactionsAsync(ct)).Total);
        Assert.Equal(1_000.00m, await BalanceAsync(session.User, account.Id, ct));

        Assert.Equal(
            new SyncItem(account.Id, "Conta Azul", null, 0, 0, 0, 1, 0m, null),
            Assert.Single(await SyncAsync(session.User, ct)));

        // The balance is the bank's, whatever the new row adds up to.
        pluggy.Rows["bank-1"].Add(new Row("e", -1.00m));
        Assert.Equal(1, Assert.Single(await SyncAsync(session.User, ct)).Added);
        Assert.Equal(1_000.00m, await BalanceAsync(session.User, account.Id, ct));
    }

    /// <summary>031 spec tests 4 and 5: 55.00 in use, 30.00 of it on later bills.</summary>
    [Fact]
    public async Task A_card_ends_at_minus_what_is_owed_now_even_one_that_was_already_wrong()
    {
        var ct = TestContext.Current.CancellationToken;
        var pluggy = new FakePluggy().With(
            Card,
            new Row("payment", -500m, "Pagamento recebido", Category: "Credit card payment"),
            new Row("charged", 15m, "Loja", Status: "PENDING", CreditCardMetadata: new(3, "2026-03-11T00:00:00.000Z")),
            new Row("later", 15m, "Loja", Status: "PENDING", CreditCardMetadata: new(3, null)),
            new Row("last", 15m, "Loja", Status: "PENDING", CreditCardMetadata: new(3, null)));
        await using var session = await OwnerAsync(pluggy, ct);
        var card = await CreateFromAsync(session.User, Card, ct);

        Assert.Equal("CreditCard", card.Type);
        Assert.Equal(-25.00m, await BalanceAsync(session.User, card.Id, ct));
        Assert.Equal([-15m, 500m], (await session.User.ListTransactionsAsync(ct)).Items.Select(item => item.Amount).Order());

        // As 030 left the owner's cards: from zero, so the old bill's payment is a gain.
        await using var context = TransactionsFixtures.ContextFor(postgres.ConnectionString, session.User.Id);
        await context.Accounts.ExecuteUpdateAsync(set => set.SetProperty(account => account.OpeningBalance, 0m), ct);
        Assert.Equal(485m, await BalanceAsync(session.User, card.Id, ct));

        Assert.Equal(30.00m, Assert.Single(await SyncAsync(session.User, ct)).LaterInstalments);
        Assert.Equal(-25.00m, await BalanceAsync(session.User, card.Id, ct));
    }

    /// <summary>031 spec test 6.</summary>
    [Fact]
    public async Task A_pending_row_is_corrected_when_it_posts_and_removed_when_it_vanishes()
    {
        var ct = TestContext.Current.CancellationToken;
        var pluggy = new FakePluggy().With(
            Card,
            new Row("a", 20m, "Restaurante", Status: "PENDING"),
            new Row("b", 9m, "Hotel caucao", Status: "PENDING"),
            new Row("c", 5m, "Farmacia", Status: "PENDING"));
        await using var session = await OwnerAsync(pluggy, ct);
        var user = session.User;
        await CreateFromAsync(user, Card, ct);
        var leisure = (await user.CategoriesAsync(ct))["Lazer"].Id;

        await using var context = TransactionsFixtures.ContextFor(postgres.ConnectionString, user.Id);
        Assert.All(await context.Transactions.AsNoTracking().ToListAsync(ct), row => Assert.True(row.Pending));
        await context.Transactions.ExecuteUpdateAsync(set => set.SetProperty(row => row.CategoryId, leisure), ct);

        // "a" posts with a tip, "b" is gone, and "c" comes back under another id.
        pluggy.Rows["card-1"] =
        [
            new Row("a", 22m, "Restaurante Sol", Date: "2026-03-11T15:00:00.000Z"),
            new Row("c2", 5m, "Farmacia"),
        ];
        var synced = Assert.Single(await SyncAsync(user, ct));

        Assert.Equal((1, 2), (synced.Added, synced.Removed));
        var rows = await context.Transactions.AsNoTracking().OrderBy(row => row.ExternalId).ToListAsync(ct);
        Assert.Equal(
            [("a", -22m, "Restaurante Sol", new DateOnly(2026, 3, 11), false), ("c2", -5m, "Farmacia", new DateOnly(2026, 3, 10), false)],
            rows.Select(row => (row.ExternalId!, row.Money.Amount, row.Description, row.Date, row.Pending)));
        Assert.All(rows, row => Assert.Equal(leisure, row.CategoryId));
    }

    /// <summary>030 spec test 10: the bank's transfer loses to what the person chose before.</summary>
    [Fact]
    public async Task A_remembered_category_beats_the_banks_transfer_and_the_banks_word_is_kept()
    {
        var ct = TestContext.Current.CancellationToken;
        var pluggy = new FakePluggy().With(Checking, new Row("a", -50m, "Aplicacao cofrinho", Category: "Investments"));
        await using var session = await OwnerAsync(pluggy, ct);
        await CreateFromAsync(session.User, Checking, ct);
        var categories = await session.User.CategoriesAsync(ct);

        await using var context = TransactionsFixtures.ContextFor(postgres.ConnectionString, session.User.Id);
        var first = await context.Transactions.SingleAsync(ct);
        Assert.Equal((categories["Transferência"].Id, "Investments"), (first.CategoryId, first.ProviderCategory));
        first.CategoryId = categories["Lazer"].Id;
        first.CategorySource = CategorySource.User;
        await context.SaveChangesAsync(ct);

        pluggy.Rows["bank-1"].Add(new Row("b", -60m, "Aplicacao cofrinho", Category: "Investments"));
        await SyncAsync(session.User, ct);
        Assert.Equal(categories["Lazer"].Id, (await context.Transactions.SingleAsync(row => row.ExternalId == "b", ct)).CategoryId);
    }

    /// <summary>032 spec tests 4 and 5.</summary>
    [Fact]
    public async Task The_bank_files_what_it_names_and_never_over_the_persons_choice()
    {
        var ct = TestContext.Current.CancellationToken;
        var pluggy = new FakePluggy().With(
            Checking,
            new Row("a", -50m, "Corrida", Category: "Taxi and ride-hailing"),
            new Row("b", 50m, "Loja estorno", Category: "Shopping"),
            new Row("c", -9m, "Pix enviado", Category: "Transfer - PIX"),
            new Row("d", -30m, "Barbearia", Category: "Services"));
        await using var session = await OwnerAsync(pluggy, ct);
        await CreateFromAsync(session.User, Checking, ct);

        Assert.Equal(
            [
                ("a", "Transporte", CategorySource.Provider),
                ("b", "Outras receitas", CategorySource.Default),
                ("c", "Outros", CategorySource.Default),
                ("d", "Serviços", CategorySource.Provider),
            ],
            await FiledAsync(session.User, ct));

        // "Outros" chosen by the person is a choice, not the lack of one.
        await RecategoriseAsync(session.User, "d", "Outros", ct);
        pluggy.Rows["bank-1"].AddRange(
        [
            new Row("e", -30m, "Barbearia", Category: "Services"),
            new Row("f", -9m, "Corrida", Category: "Eating out"),
        ]);
        await SyncAsync(session.User, ct);

        var filed = await FiledAsync(session.User, ct);
        Assert.Contains(("d", "Outros", CategorySource.User), filed);
        Assert.Contains(("e", "Outros", CategorySource.History), filed);
        Assert.Contains(("f", "Alimentação", CategorySource.Provider), filed);

        await SyncAsync(session.User, ct);
        Assert.Equal(filed, await FiledAsync(session.User, ct));
    }

    /// <summary>041 spec test 2.</summary>
    [Fact]
    public async Task A_choice_for_a_pix_that_names_nobody_does_not_reach_the_next_one()
    {
        var ct = TestContext.Current.CancellationToken;
        const string pix = "Transfer - PIX";
        var pluggy = new FakePluggy().With(
            Checking,
            new Row("a", 5_000m, "PIX recebido", Category: pix),
            new Row("b", -80m, "PIX enviado Maria", Category: pix));
        await using var session = await OwnerAsync(pluggy, ct);
        await CreateFromAsync(session.User, Checking, ct);
        await RecategoriseAsync(session.User, "a", "Transferência", ct);
        await RecategoriseAsync(session.User, "b", "Moradia", ct);

        pluggy.Rows[Checking.Id].AddRange(
        [
            new Row("c", 1_200m, "PIX recebido", Category: pix),
            new Row("d", -90m, "PIX enviado Maria", Category: pix),
        ]);
        await SyncAsync(session.User, ct);

        Assert.Equal(
            [
                ("a", "Transferência", CategorySource.User),
                ("b", "Moradia", CategorySource.User),
                ("c", "Outras receitas", CategorySource.Default),
                ("d", "Moradia", CategorySource.History),
            ],
            await FiledAsync(session.User, ct));
    }

    /// <summary>032 spec test 6.</summary>
    [Fact]
    public async Task Rows_from_before_are_refiled_and_the_ones_the_person_filed_are_not()
    {
        var ct = TestContext.Current.CancellationToken;
        var pluggy = new FakePluggy().With(
            Checking,
            new Row("a", -50m, "Corrida", Category: "Taxi and ride-hailing"),
            new Row("b", -40m, "Mercado", Category: "Groceries"),
            new Row("c", 50m, "Loja estorno", Category: "Shopping"),
            new Row("d", -9m, "Corretora", Category: "Variable income"));
        await using var session = await OwnerAsync(pluggy, ct);
        await CreateFromAsync(session.User, Checking, ct);
        var categories = await session.User.CategoriesAsync(ct);

        // As 031 left them: the sign default, with nobody recorded as choosing it.
        await using var context = TransactionsFixtures.ContextFor(postgres.ConnectionString, session.User.Id);
        await context.Transactions.ExecuteUpdateAsync(set => set
            .SetProperty(row => row.CategorySource, CategorySource.None)
            .SetProperty(row => row.CategoryId, row => row.Money.Amount < 0 ? categories["Outros"].Id : categories["Outras receitas"].Id), ct);
        await context.Transactions.Where(row => row.ExternalId == "b")
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.CategoryId, categories["Lazer"].Id), ct);

        await SyncAsync(session.User, ct);

        Assert.Equal(
            [
                ("a", "Transporte", CategorySource.Provider),
                ("b", "Lazer", CategorySource.None),
                ("c", "Outras receitas", CategorySource.None),
                ("d", "Transferência", CategorySource.Provider),
            ],
            await FiledAsync(session.User, ct));
    }

    /// <summary>032 spec test 7.</summary>
    [Fact]
    public async Task Only_changing_the_category_makes_it_the_persons()
    {
        var ct = TestContext.Current.CancellationToken;
        var pluggy = new FakePluggy().With(Checking, new Row("a", -50m, "Corrida", Category: "Taxi and ride-hailing"));
        await using var session = await OwnerAsync(pluggy, ct);
        await CreateFromAsync(session.User, Checking, ct);

        await RecategoriseAsync(session.User, "a", "Transporte", ct);
        Assert.Equal([("a", "Transporte", CategorySource.Provider)], await FiledAsync(session.User, ct));

        await RecategoriseAsync(session.User, "a", "Lazer", ct);
        Assert.Equal([("a", "Lazer", CategorySource.User)], await FiledAsync(session.User, ct));
    }

    /// <summary>036 spec test 2.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_payment_of_a_linked_cards_bill_is_a_transfer(bool cardFirst)
    {
        var ct = TestContext.Current.CancellationToken;
        Row Paid(string id, decimal amount, int day, string category = "Transfers") =>
            new(id, amount, $"Pagamento {id}", $"2026-03-{day:00}T15:00:00.000Z", category);
        var pluggy = new FakePluggy()
            .With(Checking,
                Paid("bill", -300m, 13), Paid("elsewhere", -70m, 10), Paid("late", -80m, 14), Paid("mine", -90m, 10), Paid("refund", 300m, 10))
            // On a card Pluggy sends money in as negative.
            .With(Card,
                Paid("c-bill", -300m, 10, "Credit card payment"), Paid("c-late", -80m, 10, "Credit card payment"),
                Paid("c-mine", -90m, 10, "Credit card payment"), Paid("c-other", -70m, 10, "Shopping"));
        await using var session = await OwnerAsync(pluggy, ct);
        foreach (var account in cardFirst ? new[] { Card, Checking } : [Checking, Card])
        {
            await CreateFromAsync(session.User, account, ct);
        }

        var filed = (await FiledAsync(session.User, ct)).ToDictionary(row => row.Id);
        Assert.Equal(("bill", "Transferência", CategorySource.Provider), filed["bill"]);
        Assert.Equal("Transferência", filed["mine"].Category);
        Assert.Equal("Outros", filed["elsewhere"].Category);
        Assert.Equal("Outros", filed["late"].Category);
        Assert.Equal("Outras receitas", filed["refund"].Category);

        await RecategoriseAsync(session.User, "mine", "Lazer", ct);
        await SyncAsync(session.User, ct);
        filed = (await FiledAsync(session.User, ct)).ToDictionary(row => row.Id);
        Assert.Equal(("mine", "Lazer", CategorySource.User), filed["mine"]);
        Assert.Equal("Transferência", filed["bill"].Category);
    }

    /// <summary>036 spec test 3.</summary>
    [Fact]
    public async Task A_pix_from_the_bank_that_only_brings_the_salary_is_income()
    {
        var ct = TestContext.Current.CancellationToken;
        const string same = "Same person transfer";
        var pluggy = new FakePluggy().With(
            Checking,
            new Row("a-old", 2_000m, "PIX recebido", Category: same, PaymentData: PixFrom("11111111")),
            new Row("b-savings", 2_000m, "PIX recebido", Category: same, PaymentData: PixFrom("22222222")),
            new Row("c-out", -2_000m, "PIX enviado", Category: same, PaymentData: PixFrom("11111111")),
            new Row("d-friend", 40m, "PIX de um amigo", Category: "Transfer - PIX", PaymentData: PixFrom("11111111")),
            new Row("e-unknown", 10m, "PIX recebido", Category: same, PaymentData: new PaymentData(null)));
        await using var session = await OwnerAsync(pluggy, ct, salaryBank: " 11111111 ");
        await CreateFromAsync(session.User, Checking, ct);

        string[] expected = ["Salário", "Transferência", "Transferência", "Outras receitas", "Transferência"];
        Assert.Equal(expected, (await FiledAsync(session.User, ct)).Select(row => row.Category));

        // As a sync before 036 filed it, beside a new one.
        var categories = await session.User.CategoriesAsync(ct);
        await using var context = TransactionsFixtures.ContextFor(postgres.ConnectionString, session.User.Id);
        await context.Transactions.Where(row => row.ExternalId == "a-old").ExecuteUpdateAsync(set => set
            .SetProperty(row => row.CategoryId, categories["Transferência"].Id)
            .SetProperty(row => row.CategorySource, CategorySource.None), ct);
        pluggy.Rows[Checking.Id].Add(new Row("f-new", 2_500m, "PIX recebido", Category: same, PaymentData: PixFrom("11111111")));
        await SyncAsync(session.User, ct);
        Assert.Equal([.. expected, "Salário"], (await FiledAsync(session.User, ct)).Select(row => row.Category));

        await RecategoriseAsync(session.User, "a-old", "Outras receitas", ct);
        await SyncAsync(session.User, ct);
        Assert.Equal(("a-old", "Outras receitas", CategorySource.User), (await FiledAsync(session.User, ct))[0]);
    }

    /// <summary>036 spec test 4.</summary>
    [Fact]
    public async Task Without_a_salary_bank_the_same_pix_stays_a_transfer()
    {
        var ct = TestContext.Current.CancellationToken;
        var pluggy = new FakePluggy().With(
            Checking, new Row("a", 2_000m, "PIX recebido", Category: "Same person transfer", PaymentData: PixFrom("11111111")));
        await using var session = await OwnerAsync(pluggy, ct);
        await CreateFromAsync(session.User, Checking, ct);

        Assert.Equal([("a", "Transferência", CategorySource.Provider)], await FiledAsync(session.User, ct));
    }

    /// <summary>040 spec tests 7 and 8.</summary>
    [Fact]
    public async Task Money_in_is_filed_by_what_it_is_and_a_refund_lowers_the_months_expenses()
    {
        var ct = TestContext.Current.CancellationToken;
        const string pix = "Transfer - PIX", back = "Devolução de recebimento via PIX", savings = "Resgate na carteira Cofrinho";
        var pluggy = new FakePluggy()
            .With(
                Checking,
                new Row("a-company", 9_000m, "PIX recebido", Category: pix, PaymentData: PixBy("CNPJ", "11222333000144")),
                new Row("b-friend", 40m, "PIX recebido", Category: pix, PaymentData: PixBy("CPF", "12345678900")),
                new Row("c-gift", 1_000m, "PIX recebido", Category: pix, PaymentData: PixBy("CPF", "12345678900")),
                new Row("d-savings", 700m, savings, Category: "Proceeds interests and dividends"),
                new Row("e-cashback", 90m, savings, Category: "Proceeds interests and dividends"),
                new Row("f-topup", 80m, "Recarga em carteira via Cartão de Crédito", Category: "Telecommunications"),
                new Row("g-bought", -300m, "PIX enviado Loja", Category: "Shopping"),
                new Row("h-sent-back", 300m, back, Category: "Third party transfer - PIX"),
                new Row("i-sent-back", 7m, back, Category: "Third party transfer - PIX"))
            .With(
                Card,
                new Row("j-ride", 25m, "Corrida", Category: "Taxi and ride-hailing"),
                new Row("k-ride-back", -25m, "Estorno", Category: "Transfers"),
                new Row("l-shop-back", -60m, "Devolução", Category: "Shopping"),
                new Row("m-bill", -100m, "Pagamento", Category: "Credit card payment"),
                new Row("n-credit", -5m, "Crédito", Category: "Cashback"));
        await using var session = await OwnerAsync(pluggy, ct, company: "11.222.333/0001-44");
        await CreateFromAsync(session.User, Checking, ct);
        await CreateFromAsync(session.User, Card, ct);

        string[] expected =
        [
            "Empresa (PJ)", "Reembolsos", "Outras receitas", "Transferência", "Rendimentos", "Outros", "Compras", "Compras", "Outros",
            "Transporte", "Transporte", "Compras", "Transferência", "Outros",
        ];
        Assert.Equal(expected, (await FiledAsync(session.User, ct)).Select(row => row.Category));

        var month = (await session.User.Client.GetFromJsonAsync<MonthSummary>("/api/dashboard/summary?month=2026-03", ct))!.Month;
        Assert.Equal((10_090m, 192m), (month.Income, month.Expense));

        // As a sync before 040 filed them; the person's own choice stays.
        await RecategoriseAsync(session.User, "b-friend", "Lazer", ct);
        await using var context = TransactionsFixtures.ContextFor(postgres.ConnectionString, session.User.Id);
        var other = (await session.User.CategoriesAsync(ct))["Outras receitas"].Id;
        await context.Transactions
            .Where(row => row.Money.Amount > 0m && row.CategorySource != CategorySource.User)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.CategoryId, other).SetProperty(row => row.CategorySource, CategorySource.Default), ct);
        await SyncAsync(session.User, ct);

        expected[1] = "Lazer";
        // Only the bank's own word files these two, and it is asked once, when the row comes in.
        (expected[4], expected[12]) = ("Outras receitas", "Outras receitas");
        Assert.Equal(expected, (await FiledAsync(session.User, ct)).Select(row => row.Category));
        Assert.Single(await context.Categories.Where(category => category.Name == "Reembolsos").ToListAsync(ct));
    }

    private sealed record MonthSummary(MonthItem Month);

    private sealed record MonthItem(decimal Income, decimal Expense);

    /// <summary>040 spec test 9.</summary>
    [Fact]
    public async Task Without_a_company_its_pix_is_other_income()
    {
        var ct = TestContext.Current.CancellationToken;
        var pluggy = new FakePluggy().With(
            Checking,
            new Row("a", 9_000m, "PIX recebido", Category: "Transfer - PIX", PaymentData: PixBy("CNPJ", "11222333000144")));
        await using var session = await OwnerAsync(pluggy, ct);
        await CreateFromAsync(session.User, Checking, ct);

        Assert.Equal([("a", "Outras receitas", CategorySource.Default)], await FiledAsync(session.User, ct));
        Assert.DoesNotContain("Empresa (PJ)", (await session.User.CategoriesAsync(ct)).Keys);
    }

    private async Task<List<(string Id, string Category, CategorySource Source)>> FiledAsync(SignedInUser user, CancellationToken ct)
    {
        await using var context = TransactionsFixtures.ContextFor(postgres.ConnectionString, user.Id);
        var names = await context.Categories.ToDictionaryAsync(category => category.Id, category => category.Name, ct);
        var rows = await context.Transactions.OrderBy(row => row.ExternalId).ToListAsync(ct);
        return [.. rows.Select(row => (row.ExternalId!, names[row.CategoryId], row.CategorySource))];
    }

    /// <summary>The edit form: every field goes, the description changed as well.</summary>
    private async Task RecategoriseAsync(SignedInUser user, string externalId, string category, CancellationToken ct)
    {
        await using var context = TransactionsFixtures.ContextFor(postgres.ConnectionString, user.Id);
        var row = await context.Transactions.SingleAsync(entity => entity.ExternalId == externalId, ct);
        using var response = await user.Client.SendAsync(
            TransactionsFixtures.Put($"/api/transactions/{row.Id}", new
            {
                accountId = row.AccountId,
                categoryId = (await user.CategoriesAsync(ct))[category].Id,
                amount = row.Money.Amount,
                currency = row.Money.Currency,
                date = row.Date,
                description = $"{row.Description} editada",
            }), ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>031 spec test 7, and decision 9's batch left open by 030.</summary>
    [Fact]
    public async Task A_file_in_review_holds_its_own_account_and_a_bank_batch_left_open_is_saved()
    {
        var ct = TestContext.Current.CancellationToken;
        var pluggy = new FakePluggy().With(Checking).With(Card);
        await using var session = await OwnerAsync(pluggy, ct);
        var checking = await CreateFromAsync(session.User, Checking, ct);
        var card = await CreateFromAsync(session.User, Card, ct);

        await using var context = TransactionsFixtures.ContextFor(postgres.ConnectionString, session.User.Id);
        var file = ImportFixtures.ABatch(session.User.Id, checking.Id);
        var left = ImportFixtures.ABatch(session.User.Id, card.Id);
        left.Source = ImportSource.Pluggy;
        context.AddRange(file, left);
        await context.SaveChangesAsync(ct);
        pluggy.Rows["bank-1"].Add(new Row("a", -5m));
        pluggy.Rows["card-1"].Add(new Row("b", 20m));

        var synced = await SyncAsync(session.User, ct);

        var held = synced.Single(item => item.AccountId == checking.Id);
        Assert.Equal((file.Id, 0), (held.BatchId, held.Added));
        Assert.Contains("em revisão", held.Problem);
        var saved = synced.Single(item => item.AccountId == card.Id);
        Assert.Equal((1, null), (saved.Added, saved.Problem));
        Assert.Equal(-20m, Assert.Single((await session.User.ListTransactionsAsync(ct)).Items).Amount);
    }

    /// <summary>031 spec test 8.</summary>
    [Fact]
    public async Task A_row_that_cannot_be_read_is_counted_and_leaves_no_batch_behind()
    {
        var ct = TestContext.Current.CancellationToken;
        var pluggy = new FakePluggy().With(Checking, new Row("a", -5m, CurrencyCode: "USD"));
        await using var session = await OwnerAsync(pluggy, ct);
        await CreateFromAsync(session.User, Checking, ct);

        var synced = Assert.Single(await SyncAsync(session.User, ct));

        Assert.Equal((0, 1, null), (synced.Added, synced.Invalid, synced.BatchId));
        await using var context = TransactionsFixtures.ContextFor(postgres.ConnectionString, session.User.Id);
        Assert.Empty(await context.ImportBatches.ToListAsync(ct));
    }

    /// <summary>030 spec test 13, and a link that survives its first sync failing.</summary>
    [Fact]
    public async Task One_account_failing_leaves_the_others_saved()
    {
        var ct = TestContext.Current.CancellationToken;
        var pluggy = new FakePluggy().With(Checking, new Row("a", -5m)).With(Card, new Row("b", 20m));
        await using var session = await OwnerAsync(pluggy, ct);
        var checking = await CreateFromAsync(session.User, Checking, ct);
        await CreateFromAsync(session.User, Card, ct);
        pluggy.Rows["card-1"].Add(new Row("c", 30m));
        pluggy.Broken.Add("bank-1");

        var synced = await SyncAsync(session.User, ct);

        Assert.NotNull(synced.Single(item => item.AccountId == checking.Id).Problem);
        Assert.Equal(1, synced.Single(item => item.AccountId != checking.Id).Added);
    }

    /// <summary>031 spec test 9.</summary>
    [Fact]
    public async Task The_job_syncs_a_listed_user_without_being_asked()
    {
        var ct = TestContext.Current.CancellationToken;
        var pluggy = new FakePluggy().With(Checking);
        await using var session = await OwnerAsync(pluggy, ct);
        await CreateFromAsync(session.User, Checking, ct);
        pluggy.Rows["bank-1"].Add(new Row("a", -5m));

        await using var context = TransactionsFixtures.ContextFor(postgres.ConnectionString, session.User.Id);
        var email = await context.Users.Where(user => user.Id == session.User.Id).Select(user => user.Email).SingleAsync(ct);
        var settings = Settings(email!);
        settings["Pluggy:SyncEveryMinutes"] = "60";
        await using var host = new IdentityApiFactory(postgres.ConnectionString, services: pluggy.Install, settings: settings);
        using var started = host.CreateApiClient();

        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!await context.Transactions.AnyAsync(ct) && DateTime.UtcNow < deadline)
        {
            await Task.Delay(100, ct);
        }

        Assert.Equal("a", (await context.Transactions.SingleAsync(ct)).ExternalId);
    }

    private sealed record Held(decimal Total, List<HeldItem> Investments);

    private sealed record HeldItem(
        string Id, string Bank, string Name, decimal? Rate, string? RateType, DateOnly? DueDate, decimal? Invested, decimal Value, decimal? Gain,
        int Deposits);

    private static async Task<Held> HeldAsync(SignedInUser user, CancellationToken ct) =>
        (await user.Client.GetFromJsonAsync<Held>("/api/investments/bank", ct))!;

    /// <summary>033 spec tests 1, 2 and 4.</summary>
    [Fact]
    public async Task What_the_bank_holds_is_read_with_the_accounts_and_a_withdrawn_one_leaves_the_list()
    {
        var ct = TestContext.Current.CancellationToken;
        var pluggy = new FakePluggy().With(Checking);
        pluggy.Investments.AddRange(
        [
            new Investment("small", "item-azul", 10.10m, 10m),
            new Investment("withdrawn", "item-azul", 0m, 0m),
            new Investment("share", "item-azul", 99m, 90m, Type: "EQUITY"),
            new Investment("big", "item-azul", 1_050.255m, 1_000m, DueDate: "2028-12-21T03:00:00.000Z"),
        ]);
        await using var session = await OwnerAsync(pluggy, ct);
        Assert.Empty((await HeldAsync(session.User, ct)).Investments);
        await CreateFromAsync(session.User, Checking, ct);

        var held = await HeldAsync(session.User, ct);
        Assert.Equal(1_060.36m, held.Total);
        // 037 spec test 1: one bank, name and rate are one entry.
        var one = Assert.Single(held.Investments);
        Assert.Equal(
            new HeldItem(one.Id, "Banco Azul", "CDB", 120m, "CDI", new DateOnly(2028, 12, 21), 1_010m, 1_060.36m, 50.36m, 2),
            one);

        // Yesterday's reading stays; today's is replaced, and the one gone is worth zero.
        await using var context = TransactionsFixtures.ContextFor(postgres.ConnectionString, session.User.Id);
        await context.BankInvestmentDaily.ExecuteUpdateAsync(set => set.SetProperty(row => row.Date, row => row.Date.AddDays(-1)), ct);
        pluggy.Investments.RemoveAll(each => each.Id == "big");
        await SyncAsync(session.User, ct);
        await SyncAsync(session.User, ct);

        var left = Assert.Single((await HeldAsync(session.User, ct)).Investments);
        Assert.Equal((one.Id, 1, 10.10m), (left.Id, left.Deposits, left.Value));
        Assert.Equal(
            [("big", 0m), ("big", 1_050.26m), ("small", 10.10m), ("small", 10.10m)],
            (await context.BankInvestmentDaily.ToListAsync(ct)).Select(row => (row.ExternalId, row.Value)).Order());

        pluggy.InvestmentsBroken = true;
        pluggy.Rows["bank-1"].Add(new Row("a", -5m));
        var synced = Assert.Single(await SyncAsync(session.User, ct));
        Assert.Equal((1, null), (synced.Added, synced.Problem));
        Assert.Equal(10.10m, (await HeldAsync(session.User, ct)).Total);
    }

    /// <summary>037 spec test 1.</summary>
    [Fact]
    public async Task Another_rate_or_another_bank_is_another_entry_and_an_unknown_cost_is_unknown_for_the_group()
    {
        var ct = TestContext.Current.CancellationToken;
        var elsewhere = new Account("bank-2", "item-verde", "BANK", "Conta Verde", 1m);
        var pluggy = new FakePluggy().With(Checking).With(elsewhere);
        pluggy.Investments.AddRange(
        [
            new Investment("a", "item-azul", 30m, 25m, DueDate: "2029-01-05T03:00:00.000Z"),
            new Investment("b", "item-azul", 20m, DueDate: "2028-06-05T03:00:00.000Z"),
            new Investment("c", "item-azul", 40m, 35m, Rate: 110m),
            new Investment("d", "item-verde", 5m, 5m),
        ]);
        await using var session = await OwnerAsync(pluggy, ct);
        await CreateFromAsync(session.User, Checking, ct);
        await CreateFromAsync(session.User, elsewhere, ct);

        var held = (await HeldAsync(session.User, ct)).Investments;

        Assert.Equal(
            [
                (120m, new DateOnly(2028, 6, 5), (decimal?)null, 50m, (decimal?)null, 2),
                (110m, (DateOnly?)null, 35m, 40m, 5m, 1),
                (120m, null, 5m, 5m, 0m, 1),
            ],
            held.Select(each => (each.Rate!.Value, each.DueDate, each.Invested, each.Value, each.Gain, each.Deposits)));
        Assert.Equal(3, held.Select(each => each.Id).Distinct().Count());
    }

    /// <summary>033 spec test 3.</summary>
    [Fact]
    public async Task Investments_reach_only_the_user_with_an_account_at_that_bank()
    {
        var ct = TestContext.Current.CancellationToken;
        var elsewhere = new Account("bank-2", "item-verde", "BANK", "Conta Verde", 1m);
        var pluggy = new FakePluggy().With(Checking).With(elsewhere);
        pluggy.Investments.Add(new Investment("azul", "item-azul", 10m, 10m));
        await using var factory = new IdentityApiFactory(
            postgres.ConnectionString, services: pluggy.Install, settings: Settings("@example.com"));
        var owner = await factory.SignInNewUserAsync("held-owner", ct);
        var other = await factory.SignInNewUserAsync("held-other", ct);
        await CreateFromAsync(owner, Checking, ct);
        await CreateFromAsync(other, elsewhere, ct);

        Assert.Single((await HeldAsync(owner, ct)).Investments);
        Assert.Empty((await HeldAsync(other, ct)).Investments);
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

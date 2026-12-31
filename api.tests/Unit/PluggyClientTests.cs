using Finance.Api.Infrastructure.BankSync;
using Finance.Api.Tests.Integration;
using Microsoft.Extensions.Options;

namespace Finance.Api.Tests.Unit;

/// <summary>030: Pluggy's API, against <see cref="FakePluggy"/>. The network is never reached.</summary>
public sealed class PluggyClientTests
{
    private readonly FakePluggy pluggy = new FakePluggy().With(
        new FakePluggy.Account("acc-1", "item-azul", "CREDIT", "Cartão Azul", 120.10m),
        [.. Enumerable.Range(1, 5).Select(number => new FakePluggy.Row($"tx-{number}", number + 0.10m))]);

    private PluggyClient Client() => new(
        new HttpClient(pluggy, disposeHandler: false),
        Options.Create(new PluggyOptions
        {
            BaseUrl = "https://pluggy.test/",
            ClientId = FakePluggy.ClientId,
            ClientSecret = FakePluggy.Secret,
        }));

    /// <summary>030 spec test 8.</summary>
    [Fact]
    public async Task Every_page_is_read_after_one_sign_in()
    {
        var rows = await Client().GetTransactionsAsync("acc-1", TestContext.Current.CancellationToken);

        Assert.Equal(["tx-1", "tx-2", "tx-3", "tx-4", "tx-5"], rows.Select(row => row.Id));
        Assert.Equal(5.10m, rows[^1].Amount);
        Assert.Equal(4, pluggy.Calls);
    }

    [Fact]
    public async Task A_connection_says_when_the_bank_was_read_and_which_account_is_a_card()
    {
        var connection = await Client().GetConnectionAsync("item-azul", TestContext.Current.CancellationToken);

        Assert.Equal(new DateTimeOffset(2026, 3, 11, 9, 0, 0, TimeSpan.Zero), connection.ReadAt);
        var account = Assert.Single(connection.Accounts);
        Assert.Equal(("Cartão Azul", true, 120.10m), (account.Name, account.IsCard, account.Balance));
    }

    /// <summary>030 spec test 14, the client's half. The fake echoes the credentials, as a server might.</summary>
    [Fact]
    public async Task A_refused_key_is_told_apart_and_the_secret_stays_out_of_the_error()
    {
        pluggy.KeyRefused = true;

        var refused = await Assert.ThrowsAsync<PluggyException>(
            () => Client().GetTransactionsAsync("acc-1", TestContext.Current.CancellationToken));

        Assert.True(refused.KeyRefused);
        Assert.DoesNotContain(FakePluggy.Secret, refused.ToString());
    }

    [Fact]
    public async Task A_failing_account_is_not_a_refused_key()
    {
        pluggy.Broken.Add("acc-1");

        var failed = await Assert.ThrowsAsync<PluggyException>(
            () => Client().GetTransactionsAsync("acc-1", TestContext.Current.CancellationToken));

        Assert.False(failed.KeyRefused);
        Assert.DoesNotContain("acc-1", failed.Message);
    }
}

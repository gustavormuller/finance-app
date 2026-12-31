using System.Net.Http.Json;
using Finance.Api.Domain.Investments;
using static Finance.Api.Tests.Integration.InvestmentsApi;

namespace Finance.Api.Tests.Integration;

/// <summary>
/// Spec 039 integration tests 5-8: the banks' fixed income in the portfolio's return. The
/// readings are written by hand, and there is no CDI, so each estimated path is a line.
/// </summary>
[Collection(nameof(PostgresCollection))]
public sealed class ReturnsFixedIncomeTests(PostgresFixture postgres)
{
    private static readonly DateOnly Bought = new(2025, 6, 30);
    private static readonly DateOnly Read = new(2026, 6, 30);

    /// <summary>
    /// 1000 in a coin, then worth 1050, and 1000 in a CDB, then worth 1150: 2000 into 2200
    /// in 365 days, so TWR and XIRR are both 10%. Test 8: the asset's own return is its 5%.
    /// </summary>
    [Fact]
    public async Task The_portfolio_measures_the_coin_and_the_cdb_together()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await StartAsync(postgres, ct, ReturnsFixtures.ClockOn(Read));
        var user = await api.SignInAsync("investor", ct);
        var asset = await api.HoldAsync(user.Id, await api.CatalogueAsync("PETR4", ct), ct, Buy(Bought, 100m, 10m));
        await api.DailyAsync(asset, Bought, Read.AddDays(-1), 100m, 10m, ct);
        await api.DailyAsync(asset, Read, Read, 100m, 10.5m, ct);
        await ReadingAsync(api, user.Id, 1150m, ct);

        var portfolio = await user.Client.GetFromJsonAsync<Body>("/api/returns/portfolio", ct);
        var own = await user.Client.GetFromJsonAsync<Body>($"/api/returns/assets/{asset.Id}", ct);

        Assert.Equal(new PeriodBody(Bought, Read, 365), portfolio!.Period);
        Assert.Equal((0.1m, 0.1m), (portfolio.Twr!.Total, Math.Round(portfolio.Xirr!.Value, 6)));
        Assert.Equal(Read, portfolio.FixedIncomeSince);
        Assert.Equal((0.05m, null), (own!.Twr!.Total, own.FixedIncomeSince));
    }

    /// <summary>Test 6, and test 8's other user.</summary>
    [Fact]
    public async Task A_cdb_and_no_position_is_measured_to_its_last_reading_and_only_for_its_owner()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await StartAsync(postgres, ct, ReturnsFixtures.ClockOn(Read.AddDays(5)));
        var user = await api.SignInAsync("investor", ct);
        var other = await api.SignInAsync("other", ct);
        await ReadingAsync(api, user.Id, 1100m, ct);

        var mine = await user.Client.GetFromJsonAsync<Body>("/api/returns/portfolio", ct);
        var theirs = await other.Client.GetFromJsonAsync<Body>("/api/returns/portfolio", ct);

        Assert.Equal(new PeriodBody(Bought, Read, 365), mine!.Period);
        Assert.Equal((0.1m, 0.1m), (mine.Twr!.Total, Math.Round(mine.Xirr!.Value, 6)));
        Assert.Equal((null, null, null), (theirs!.Period, theirs.Twr, theirs.FixedIncomeSince));
    }

    /// <summary>Test 7: 183 of the 365 days in, the line is at 1000 + 100 x 183 / 365 = 1050.14.</summary>
    [Fact]
    public async Task A_period_that_starts_after_the_purchase_opens_with_the_estimated_value()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await StartAsync(postgres, ct, ReturnsFixtures.ClockOn(Read));
        var user = await api.SignInAsync("investor", ct);
        await ReadingAsync(api, user.Id, 1100m, ct);

        var body = await user.Client.GetFromJsonAsync<Body>("/api/returns/portfolio?period=custom&from=2025-12-31", ct);

        Assert.Equal(new PeriodBody(new DateOnly(2025, 12, 31), Read, 182), body!.Period);
        Assert.Equal(Math.Round(1100m / 1050.14m - 1m, 8), Math.Round(body.Twr!.Total, 8));
        Assert.Equal(Math.Round(body.Twr.Annualised!.Value, 6), Math.Round(body.Xirr!.Value, 6));
    }

    /// <summary>1000 put in on <see cref="Bought"/> and first read a year later at <paramref name="value"/>.</summary>
    private static async Task ReadingAsync(InvestmentsApi api, Guid userId, decimal value, CancellationToken cancellationToken)
    {
        await using var context = api.Context(userId);
        context.Add(new BankInvestmentDaily
        {
            UserId = userId,
            ExternalId = Guid.NewGuid().ToString(),
            Date = Read,
            Bank = "Azul",
            Name = "CDB",
            Rate = 100m,
            RateType = "CDI",
            PurchaseDate = Bought,
            Invested = 1000m,
            Value = value,
        });
        await context.SaveChangesAsync(cancellationToken);
    }

    private sealed record Body(PeriodBody? Period, TwrBody? Twr, decimal? Xirr, DateOnly? FixedIncomeSince);
}

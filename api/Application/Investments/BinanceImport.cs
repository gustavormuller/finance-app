using Finance.Api.Application.MarketData;
using Finance.Api.Domain.Import;
using Finance.Api.Domain.Investments;
using Finance.Api.Domain.MarketData;
using Finance.Api.Domain.Transactions;
using Finance.Api.Infrastructure;
using Finance.Api.Infrastructure.Binance;
using Finance.Api.Infrastructure.Jobs;
using Microsoft.EntityFrameworkCore;

namespace Finance.Api.Application.Investments;

/// <summary>What an import did for one coin.</summary>
/// <param name="Quantity">By the movements.</param>
/// <param name="Held">By Binance; differs when coins came or went in another way (034, decision 6).</param>
public sealed record BinanceCoinResult(string Ticker, int Added, decimal Quantity, decimal Held, string? Problem)
{
    /// <summary>Said when the movements do not add up to what Binance holds.</summary>
    public string? Warning => Problem is null && Quantity != Held ? BinanceProblems.Difference(Held, Quantity) : null;
}

/// <summary>034: the owner's trades at Binance as movements of the portfolio.</summary>
public sealed class BinanceImport(
    AppDbContext database,
    BinanceAccount binance,
    IPriceProviderRegistry prices,
    SnapshotRebuild rebuild,
    ManualMarketDataSync marketData,
    BinanceProblems problems,
    TimeProvider clock,
    ILogger<BinanceImport> logger)
{
    private const string Brl = "BRL";

    private const string Usdt = "USDT";

    /// <summary>In BRL; less than this is what a sale or a fee left behind.</summary>
    private const decimal Leftover = 10m;

    /// <summary>In BRL; a deposit under this is too easily an ordinary purchase (035, decision 3).</summary>
    private const decimal SmallTransfer = 100m;

    /// <summary>The job and the button never overlap: there is one process (ADR-004).</summary>
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    /// <summary>Whether the user asked for it once, which is what lets the job go on (decision 7).</summary>
    public Task<bool> ImportedAsync(CancellationToken ct) => database.Movements.AnyAsync(movement => movement.ExternalId != null, ct);

    /// <exception cref="BinanceException">Binance gave no answer, or the key was refused.</exception>
    public async Task<IReadOnlyList<BinanceCoinResult>> ImportAsync(Guid userId, CancellationToken ct)
    {
        await OneAtATime.WaitAsync(ct);

        try
        {
            await binance.EnsureReadOnlyAsync(ct);
            var balances = await binance.GetBalancesAsync(ct);
            var last = await binance.GetPricesAsync(ct);

            var imported = await (
                    from movement in database.Movements
                    join asset in database.Assets on movement.AssetId equals asset.Id
                    join market in database.MarketAssets on asset.MarketAssetId equals market.Id
                    where movement.ExternalId != null
                    select market.Ticker)
                .Distinct().ToListAsync(ct);

            var coins = balances
                .Where(held => held.Value * last.GetValueOrDefault(held.Key + Brl) >= Leftover)
                .Select(held => held.Key)
                .Union(imported)
                .Order(StringComparer.Ordinal);

            var results = new List<BinanceCoinResult>();
            foreach (var coin in coins)
            {
                results.Add(await ImportAsync(userId, coin, balances.GetValueOrDefault(coin), last, ct));
            }

            try
            {
                await RefileTransfersAsync(ct);
            }
            catch (BinanceException failure)
            {
                logger.LogWarning(failure, "The deposits at Binance could not be read");
            }

            // Refused within ten minutes of another run; the job asks again, and the nightly sync loads it anyway.
            if (await database.Assets.AnyAsync(
                asset => database.MarketAssets.Any(market => market.Id == asset.MarketAssetId
                    && market.Provider == ProviderKind.Binance && market.HistoryLoadedAt == null), ct))
            {
                await marketData.StartAsync(ct);
            }

            problems.Record(userId, [.. results
                .Where(coin => (coin.Problem ?? coin.Warning) is not null)
                .Select(coin => $"{coin.Ticker}: {coin.Problem ?? coin.Warning}")]);

            return results;
        }
        catch (Exception failure) when (!ct.IsCancellationRequested)
        {
            problems.Record(userId, [BinanceProblems.Sentence((failure as BinanceException)?.Failure)]);
            throw;
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    /// <summary>The bank's rows of what went to Binance or came back are the owner's own money (035).</summary>
    private async Task RefileTransfersAsync(CancellationToken ct)
    {
        var linked = database.Transactions.Where(row => row.ExternalId != null && row.Money.Currency == Brl);
        var transfer = await database.Categories
            .Where(category => category.ParentId == null && category.Name == DefaultCategories.TransferName)
            .Select(category => (Guid?)category.Id)
            .SingleOrDefaultAsync(ct);

        if (transfer is null || await linked.MinAsync(row => (DateOnly?)row.Date, ct) is not { } first)
        {
            return;
        }

        var transfers = (await binance.GetTransfersAsync(first.AddDays(-OwnMoney.DaysApart), ct))
            .Where(each => Math.Abs(each.Amount) >= SmallTransfer)
            .ToList();
        var amounts = transfers.Select(each => each.Amount).Distinct().ToList();
        var rows = await linked
            .Where(row => amounts.Contains(row.Money.Amount))
            .Select(row => new { row.Id, row.Date, row.Money.Amount, row.ProviderCategory })
            .ToListAsync(ct);

        var matched = OwnMoney.Match(
            transfers,
            rows.Where(row => !BankCategories.IsInvestment(row.ProviderCategory)).Select(row => new BankRow(row.Id, row.Date, row.Amount)));

        await database.Transactions
            .Where(row => matched.Contains(row.Id) && row.CategorySource != CategorySource.User && row.CategoryId != transfer)
            .ExecuteUpdateAsync(set => set
                .SetProperty(row => row.CategoryId, transfer.Value)
                .SetProperty(row => row.CategorySource, CategorySource.Provider), ct);
    }

    private async Task<BinanceCoinResult> ImportAsync(
        Guid userId, string coin, decimal held, IReadOnlyDictionary<string, decimal> last, CancellationToken ct)
    {
        var orders = new List<ExchangeOrder>();
        foreach (var quote in new[] { Brl, Usdt }.Where(quote => last.ContainsKey(coin + quote)))
        {
            var read = ExchangeTrades.Orders(await binance.GetTradesAsync(coin + quote, ct), coin, quote);
            orders.AddRange(quote == Brl ? read : await InBrlAsync(read, ct));
        }

        if (orders.Count == 0)
        {
            return new BinanceCoinResult(coin, 0, 0m, held, null);
        }

        var asset = await AssetAsync(userId, coin, ct);
        var history = await database.Movements.Where(movement => movement.AssetId == asset.Id).ToListAsync(ct);
        var known = history.Where(movement => movement.ExternalId != null).ToDictionary(movement => movement.ExternalId!);
        var changed = new List<Movement>();
        var added = 0;

        foreach (var order in orders)
        {
            if (!known.TryGetValue(order.ExternalId, out var movement))
            {
                movement = new Movement
                {
                    Id = Guid.NewGuid(), UserId = userId, AssetId = asset.Id, ExternalId = order.ExternalId,
                    Currency = Brl, Notes = "Importado da Binance", CreatedAt = order.At,
                };
                database.Movements.Add(movement);
                history.Add(movement);
                added++;
            }
            else if (movement.Quantity == order.Quantity)
            {
                continue;
            }

            (movement.Date, movement.Kind, movement.Quantity) = (order.Date, order.Kind, order.Quantity);
            movement.UnitPrice = decimal.Round(order.Paid / order.Quantity, 8, MidpointRounding.ToEven);
            movement.Fees = decimal.Round(order.Fee, 2, MidpointRounding.ToEven);
            changed.Add(movement);
        }

        if (MovementRules.ValidatePositions(history) is not null)
        {
            // Sold here, but it came from outside: there is no purchase to sell from.
            database.ChangeTracker.Clear();
            return new BinanceCoinResult(coin, 0, 0m, held, "Há vendas de moedas que não foram compradas na Binance. Nada foi importado.");
        }

        if (changed.Count > 0)
        {
            await using var transaction = await database.Database.BeginTransactionAsync(ct);
            await database.SaveChangesAsync(ct);
            await rebuild.RebuildAsync(asset.Id, changed.Min(movement => movement.Date), ct);
            await transaction.CommitAsync(ct);
        }

        return new BinanceCoinResult(coin, added, PositionCalculator.Calculate(history)[^1].Position.Quantity, held, null);
    }

    /// <summary>At the USDTBRL close of each order's day (decision 4).</summary>
    private async Task<IReadOnlyList<ExchangeOrder>> InBrlAsync(IReadOnlyList<ExchangeOrder> orders, CancellationToken ct)
    {
        if (orders.Count == 0)
        {
            return orders;
        }

        IReadOnlyList<DailyClose> closes;
        try
        {
            closes = await prices.For(ProviderKind.Binance)
                .GetDailyClosesAsync(Usdt + Brl, orders.Min(order => order.Date), orders.Max(order => order.Date), ct);
        }
        catch (Exception failure) when (failure is HttpRequestException or MarketDataProviderException)
        {
            throw new BinanceException("Binance gave no USDTBRL closes.", inner: failure);
        }

        return [.. orders.Select(order =>
        {
            // The last one before it on a day with no candle of its own.
            var rate = closes.LastOrDefault(close => close.Date <= order.Date) is { Close: > 0m } close
                ? close.Close
                : throw new BinanceException("Binance has no USDTBRL close for the day of a trade.");
            return order with { Paid = order.Paid * rate, Fee = order.Fee * rate };
        })];
    }

    /// <summary>The user's position in the coin, tracked and not saved when it is new.</summary>
    private async Task<Asset> AssetAsync(Guid userId, string coin, CancellationToken ct)
    {
        var market = await database.MarketAssets.SingleOrDefaultAsync(
            entry => entry.Provider == ProviderKind.Binance && entry.ProviderSymbol == coin + Brl, ct);
        if (market is null)
        {
            market = new MarketAsset
            {
                Id = Guid.NewGuid(), Ticker = coin, Name = coin, Class = MarketAssetClass.Crypto, Currency = Brl,
                Provider = ProviderKind.Binance, ProviderSymbol = coin + Brl, IsActive = true, CreatedAt = clock.GetUtcNow(),
            };
            database.MarketAssets.Add(market);
        }

        var asset = await database.Assets.SingleOrDefaultAsync(held => held.MarketAssetId == market.Id, ct);
        if (asset is null)
        {
            asset = new Asset { Id = Guid.NewGuid(), UserId = userId, MarketAssetId = market.Id, CreatedAt = clock.GetUtcNow() };
            database.Assets.Add(asset);
        }

        return asset;
    }
}

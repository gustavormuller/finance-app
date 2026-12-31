using System.Globalization;
using Finance.Api.Domain.Import;
using Finance.Api.Domain.Investments;
using Finance.Api.Domain.Transactions;
using Finance.Api.Infrastructure;
using Finance.Api.Infrastructure.BankSync;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Finance.Api.Application.Investments;

public sealed record BankInvestmentView(
    string Id,
    string Bank,
    string Name,
    decimal? Rate,
    string? RateType,
    DateOnly? DueDate,
    decimal? Invested,
    decimal Value,
    decimal? Gain,
    DateOnly Date,
    int Deposits);

public sealed record BankInvestmentsView(decimal Total, IReadOnlyList<BankInvestmentView> Investments);

/// <summary>033: the fixed income behind the linked banks' cofrinhos, one reading per day.</summary>
public sealed class BankInvestments(
    AppDbContext database,
    PluggyClient pluggy,
    IOptions<PluggyOptions> options,
    TimeProvider clock,
    ILogger<BankInvestments> logger)
{
    /// <summary>What is held now: the last reading of each, without the withdrawn ones.</summary>
    public static async Task<List<BankInvestmentDaily>> HeldAsync(AppDbContext database, CancellationToken ct) =>
        [.. (await LatestAsync(database, DateOnly.MaxValue, ct)).Where(row => row.Value != 0m)];

    /// <summary>
    /// What is held, one entry per bank, name, rate and kind of rate: every deposit into a
    /// cofrinho is a CDB of its own, and the bank does not say which one it belongs to (037).
    /// </summary>
    public async Task<BankInvestmentsView> ListAsync(CancellationToken ct)
    {
        var held = await HeldAsync(database, ct);

        return new BankInvestmentsView(
            held.Sum(row => row.Value),
            [.. held
                .GroupBy(row => (row.Bank, row.Name, row.Rate, row.RateType))
                .Select(group =>
                {
                    var (bank, name, rate, rateType) = group.Key;
                    var value = group.Sum(row => row.Value);
                    // Unknown for one is unknown for the line: a partial cost would overstate the gain.
                    var invested = group.All(row => row.Invested is not null) ? group.Sum(row => row.Invested) : null;

                    return new BankInvestmentView(
                        string.Create(CultureInfo.InvariantCulture, $"{bank}|{name}|{rate:0.############}|{rateType}"),
                        bank, name, rate, rateType, group.Min(row => row.DueDate),
                        invested, value, value - invested, group.Min(row => row.Date), group.Count());
                })
                .OrderBy(each => each.Bank, StringComparer.Ordinal)
                .ThenByDescending(each => each.Value)
                .ThenBy(each => each.Id, StringComparer.Ordinal)]);
    }

    /// <summary>
    /// Today's reading of every bank where the user has a linked account: the key reads one
    /// person's banks, whoever the sync is for. A bank that fails keeps its last reading.
    /// </summary>
    /// <exception cref="PluggyException">The key was refused.</exception>
    public async Task ReadAsync(Guid userId, CancellationToken ct)
    {
        var linked = await database.Accounts
            .Where(account => account.ExternalId != null)
            .Select(account => account.ExternalId!)
            .ToHashSetAsync(ct);

        if (linked.Count == 0)
        {
            return;
        }

        foreach (var (bank, itemId) in options.Value.Items)
        {
            try
            {
                if ((await pluggy.GetConnectionAsync(itemId, ct)).Accounts.Any(account => linked.Contains(account.Id)))
                {
                    await SaveAsync(userId, bank, await pluggy.GetInvestmentsAsync(itemId, ct), ct);
                }
            }
            catch (PluggyException failure) when (!failure.KeyRefused)
            {
                logger.LogWarning(failure, "The investments of one bank could not be read");
            }
        }
    }

    private async Task SaveAsync(Guid userId, string bank, IReadOnlyList<BankInvestment> sent, CancellationToken ct)
    {
        var today = BankRows.DayOf(clock.GetUtcNow());
        var rows = sent
            .Where(each => each is { FixedIncome: true, Currency: Account.DefaultCurrency, Balance: not 0m })
            .Select(each => new BankInvestmentDaily
            {
                UserId = userId,
                ExternalId = each.Id,
                Date = today,
                Bank = bank,
                Name = each.Name,
                Rate = each.Rate,
                RateType = each.RateType,
                PurchaseDate = each.PurchasedAt is { } bought ? BankRows.DayOf(bought) : null,
                DueDate = each.DueAt is { } due ? BankRows.DayOf(due) : null,
                Invested = each.Invested is { } invested ? decimal.Round(invested, 2, MidpointRounding.ToEven) : null,
                Value = decimal.Round(each.Balance, 2, MidpointRounding.ToEven),
            })
            .ToList();

        // Withdrawn since the last day it was read, which has to be said once.
        var gone = (await LatestAsync(database, today, ct))
            .Where(row => row.Bank == bank && row.Value != 0m && rows.TrueForAll(now => now.ExternalId != row.ExternalId))
            .ToList();
        gone.ForEach(row => (row.Date, row.Value) = (today, 0m));

        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await database.BankInvestmentDaily.Where(row => row.Bank == bank && row.Date == today).ExecuteDeleteAsync(ct);
        database.BankInvestmentDaily.AddRange([.. rows, .. gone]);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>The last reading of each investment before <paramref name="day"/>, not tracked.</summary>
    private static Task<List<BankInvestmentDaily>> LatestAsync(AppDbContext database, DateOnly day, CancellationToken ct) =>
        database.BankInvestmentDaily
            .AsNoTracking()
            .Where(row => row.Date < day)
            .GroupBy(row => row.ExternalId)
            .Select(group => group.OrderByDescending(row => row.Date).First())
            .ToListAsync(ct);
}

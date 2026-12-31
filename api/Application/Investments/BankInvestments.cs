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
    DateOnly Date);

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
    public async Task<BankInvestmentsView> ListAsync(CancellationToken ct)
    {
        var held = (await LatestAsync(DateOnly.MaxValue, ct)).Where(row => row.Value != 0m).ToList();

        return new BankInvestmentsView(
            held.Sum(row => row.Value),
            [.. held
                .OrderBy(row => row.Bank, StringComparer.Ordinal)
                .ThenByDescending(row => row.Value)
                .Select(row => new BankInvestmentView(
                    row.ExternalId, row.Bank, row.Name, row.Rate, row.RateType, row.DueDate,
                    row.Invested, row.Value, row.Value - row.Invested, row.Date))]);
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
        var gone = (await LatestAsync(today, ct))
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
    private Task<List<BankInvestmentDaily>> LatestAsync(DateOnly day, CancellationToken ct) =>
        database.BankInvestmentDaily
            .AsNoTracking()
            .Where(row => row.Date < day)
            .GroupBy(row => row.ExternalId)
            .Select(group => group.OrderByDescending(row => row.Date).First())
            .ToListAsync(ct);
}

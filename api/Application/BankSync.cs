using Finance.Api.Domain.Import;
using Finance.Api.Domain.Transactions;
using Finance.Api.Infrastructure;
using Finance.Api.Infrastructure.BankSync;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Finance.Api.Application;

/// <summary>An account at the bank, and the app's account it feeds, if any.</summary>
public sealed record BankAccountView(
    string ExternalId,
    string Bank,
    string Name,
    AccountType Type,
    string? LastDigits,
    decimal Balance,
    string Currency,
    DateTimeOffset? ReadAt,
    Guid? AccountId);

/// <summary><paramref name="Problems"/> names the banks that did not answer.</summary>
public sealed record BankAccountsView(IReadOnlyList<BankAccountView> Accounts, IReadOnlyList<string> Problems);

/// <summary>What a sync did for one account. With a problem, a batch is the one already in review.</summary>
public sealed record AccountSyncResult(
    Guid AccountId,
    string AccountName,
    Guid? BatchId,
    int Ready,
    int Duplicates,
    int Invalid,
    int Pending,
    string? Problem);

/// <summary>
/// 030: the owner's accounts at the bank, and their movements into the import's staging.
/// Nothing here writes a transaction; the review and its commit do, as for a file.
/// </summary>
public sealed class BankSync(
    AppDbContext database,
    PluggyClient pluggy,
    IOptions<PluggyOptions> options,
    ImportStaging staging,
    TimeProvider clock,
    ILogger<BankSync> logger)
{
    private const string InReview = "Há uma importação em revisão nesta conta. Confirme ou descarte-a antes de atualizar.";

    private const string Unreadable = "Não foi possível ler esta conta no banco agora. Tente de novo mais tarde.";

    /// <summary>One bank failing is named and the others are listed. All of them failing is the exception.</summary>
    /// <exception cref="PluggyException">The key was refused, or no bank answered.</exception>
    public async Task<BankAccountsView> ListAsync(CancellationToken ct)
    {
        var links = await database.Accounts
            .Where(account => account.ExternalId != null)
            .ToDictionaryAsync(account => account.ExternalId!, account => account.Id, ct);

        var accounts = new List<BankAccountView>();
        var problems = new List<string>();
        PluggyException? last = null;

        foreach (var (bank, itemId) in options.Value.Items.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            try
            {
                var connection = await pluggy.GetConnectionAsync(itemId, ct);

                accounts.AddRange(connection.Accounts.Select(account => new BankAccountView(
                    account.Id,
                    bank,
                    account.Name,
                    TypeOf(account),
                    LastDigits(account.Number),
                    account.Balance,
                    account.Currency,
                    connection.ReadAt,
                    links.TryGetValue(account.Id, out var linked) ? linked : null)));
            }
            catch (PluggyException failure) when (!failure.KeyRefused)
            {
                logger.LogWarning(failure, "The accounts of one bank could not be read");
                problems.Add(bank);
                last = failure;
            }
        }

        return problems.Count == options.Value.Items.Count ? throw last! : new BankAccountsView(accounts, problems);
    }

    /// <summary>The account at the bank, only when it belongs to a configured connection.</summary>
    public async Task<BankAccount?> FindAsync(string externalId, CancellationToken ct) =>
        (await ListAsync(ct)).Accounts.Any(account => account.ExternalId == externalId)
            ? await pluggy.GetAccountAsync(externalId, ct)
            : null;

    /// <summary>
    /// An account that starts where the bank's history does, so that committing every row
    /// ends at the bank's balance. A card starts at zero: its balance follows the bill (030,
    /// decision 15).
    /// </summary>
    public async Task<Account> NewAccountAsync(Guid userId, BankAccount bank, string name, CancellationToken ct)
    {
        var opening = 0m;

        if (!bank.IsCard)
        {
            var read = BankRows.Read(await pluggy.GetTransactionsAsync(bank.Id, ct), card: false, bank.Currency);

            // Rounded per row, as the staging will, and without the rows it will refuse.
            opening = bank.Balance - read.Rows
                .Where(row => row.Currency == bank.Currency)
                .Sum(row => decimal.Round(row.Amount!.Value, 2, MidpointRounding.ToEven));
        }

        return new Account
        {
            UserId = userId,
            Name = name,
            Type = TypeOf(bank),
            Currency = bank.Currency,
            OpeningBalance = decimal.Round(opening, 2, MidpointRounding.ToEven),
            ExternalId = bank.Id,
            CreatedAt = clock.GetUtcNow(),
        };
    }

    /// <summary>Every linked account, each on its own: one failing does not lose the others.</summary>
    /// <exception cref="PluggyException">The key was refused, which no account survives.</exception>
    public async Task<IReadOnlyList<AccountSyncResult>> SyncAsync(Guid userId, CancellationToken ct)
    {
        var accounts = await database.Accounts
            .AsNoTracking()
            .Where(account => account.ExternalId != null)
            .OrderBy(account => account.Name)
            .ToListAsync(ct);

        var results = new List<AccountSyncResult>();

        foreach (var account in accounts)
        {
            try
            {
                results.Add(await SyncAsync(userId, account, ct));
            }
            catch (PluggyException failure) when (!failure.KeyRefused)
            {
                logger.LogWarning(failure, "Account {AccountId} could not be read at the bank", account.Id);
                results.Add(Failed(account, Unreadable));
            }
        }

        return results;
    }

    private async Task<AccountSyncResult> SyncAsync(Guid userId, Account account, CancellationToken ct)
    {
        var open = await database.ImportBatches
            .Where(batch => batch.AccountId == account.Id && batch.Status == ImportBatchStatus.Staged)
            .Select(batch => (Guid?)batch.Id)
            .FirstOrDefaultAsync(ct);

        if (open is not null)
        {
            return Failed(account, InReview, open);
        }

        var bank = await pluggy.GetAccountAsync(account.ExternalId!, ct);
        var read = BankRows.Read(await pluggy.GetTransactionsAsync(bank.Id, ct), bank.IsCard, account.Currency);

        // Pluggy sends the whole year every time. What is already in the account is counted
        // here rather than staged, so the review holds the news and not the year.
        var known = await database.Transactions
            .Where(transaction => transaction.AccountId == account.Id && transaction.ExternalId != null)
            .Select(transaction => transaction.ExternalId!)
            .ToHashSetAsync(ct);

        var news = read.Rows
            .Where(row => !known.Contains(row.ExternalId!))
            .Select((row, index) => row with { RowNumber = index + 1 })
            .ToList();
        var duplicates = read.Rows.Count - news.Count;

        if (news.Count == 0)
        {
            return new AccountSyncResult(account.Id, account.Name, null, 0, duplicates, 0, read.Pending, null);
        }

        var today = clock.GetUtcNow().AddHours(-3);
        var outcome = await staging.StageAsync(
            userId, account, ImportSource.Pluggy, $"Atualização de {today:dd'/'MM'/'yyyy}", news, ct);

        return outcome.Summary is { } staged
            ? new AccountSyncResult(
                account.Id, account.Name, staged.BatchId, staged.Ready, duplicates + staged.Duplicates, staged.Invalid, read.Pending, null)
            : Failed(account, InReview, outcome.OpenBatchId);
    }

    private static AccountSyncResult Failed(Account account, string problem, Guid? open = null) =>
        new(account.Id, account.Name, open, 0, 0, 0, 0, problem);

    private static AccountType TypeOf(BankAccount account) =>
        account.IsCard ? AccountType.CreditCard : AccountType.Checking;

    private static string? LastDigits(string? number)
    {
        var digits = string.Concat((number ?? "").Where(char.IsAsciiDigit));

        return digits.Length == 0 ? null : digits[^Math.Min(4, digits.Length)..];
    }
}

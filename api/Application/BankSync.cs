using Finance.Api.Application.Investments;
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

/// <summary>What a sync did for one account. With a problem, a batch is the file in review.</summary>
/// <param name="Pending">Not settled at the bank and left out, on a bank account.</param>
/// <param name="LaterInstalments">What a card charges only on later bills; in no balance (031).</param>
public sealed record AccountSyncResult(
    Guid AccountId,
    string AccountName,
    Guid? BatchId,
    int Added,
    int Removed,
    int Invalid,
    int Pending,
    decimal LaterInstalments,
    string? Problem);

/// <summary>
/// 030: the owner's accounts at the bank, and their movements into the import's staging.
/// They commit themselves (031): the bank's record leaves nothing to review, unlike a file.
/// </summary>
public sealed class BankSync(
    AppDbContext database,
    PluggyClient pluggy,
    IOptions<PluggyOptions> options,
    ImportStaging staging,
    ImportCommands commands,
    BankInvestments investments,
    TimeProvider clock,
    ILogger<BankSync> logger)
{
    /// <summary>The job and the button never overlap: there is one process (ADR-004).</summary>
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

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

    /// <summary>An account fed by the bank. Its first sync brings the history and sets where it starts.</summary>
    public Account NewAccount(Guid userId, BankAccount bank, string name) => new()
    {
        UserId = userId,
        Name = name,
        Type = TypeOf(bank),
        Currency = bank.Currency,
        ExternalId = bank.Id,
        CreatedAt = clock.GetUtcNow(),
    };

    /// <summary>Every linked account, or one, each on its own: one failing does not lose the others.</summary>
    /// <exception cref="PluggyException">The key was refused, which no account survives.</exception>
    public async Task<IReadOnlyList<AccountSyncResult>> SyncAsync(Guid userId, CancellationToken ct, Guid? only = null)
    {
        await OneAtATime.WaitAsync(ct);

        try
        {
            var accounts = await database.Accounts
                .AsNoTracking()
                .Where(account => account.ExternalId != null && (only == null || account.Id == only))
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

            await FileBillPaymentsAsync(ct);
            await investments.ReadAsync(userId, ct);

            return results;
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    private async Task<AccountSyncResult> SyncAsync(Guid userId, Account account, CancellationToken ct)
    {
        var open = await database.ImportBatches
            .Where(batch => batch.AccountId == account.Id && batch.Status == ImportBatchStatus.Staged)
            .Select(batch => new { batch.Id, batch.Source })
            .FirstOrDefaultAsync(ct);

        if (open is { Source: not ImportSource.Pluggy })
        {
            return Failed(account, InReview, open.Id);
        }

        if (open is not null)
        {
            // Left by 030, or by a sync that stopped halfway.
            await commands.CommitAsync(open.Id, ct);
        }

        await RefileAsync(account, ct);

        var bank = await pluggy.GetAccountAsync(account.ExternalId!, ct);
        var sent = await pluggy.GetTransactionsAsync(bank.Id, ct);
        var read = BankRows.Read(sent, bank.IsCard, account.Currency);

        var vanished = await CorrectPendingAsync(account, read.Rows, ct);

        // Pluggy sends the whole year every time; only the news is staged.
        var known = await database.Transactions
            .Where(transaction => transaction.AccountId == account.Id && transaction.ExternalId != null)
            .Select(transaction => transaction.ExternalId!)
            .ToHashSetAsync(ct);

        var news = read.Rows
            .Where(row => !known.Contains(row.ExternalId!))
            .Select((row, index) => row with { RowNumber = index + 1 })
            .ToList();

        var (added, invalid) = (0, 0);

        if (news.Count > 0)
        {
            var today = clock.GetUtcNow().AddHours(-3);
            var outcome = await staging.StageAsync(
                userId, account, ImportSource.Pluggy, $"Atualização de {today:dd'/'MM'/'yyyy}", news, ct);

            if (outcome.Summary is not { } staged)
            {
                return Failed(account, InReview, outcome.OpenBatchId);
            }

            invalid = staged.Invalid;

            if (staged.Ready > 0)
            {
                added = (await commands.CommitAsync(staged.BatchId, ct)).Committed;
            }
            else
            {
                await commands.DiscardAsync(staged.BatchId, ct);
            }
        }

        // After the news, so a row the bank sent again under another id finds its category in the history.
        await database.Transactions.Where(transaction => vanished.Contains(transaction.Id)).ExecuteDeleteAsync(ct);

        await FileSalaryAsync(account, sent, ct);
        await FileMoneyInAsync(userId, account, bank.IsCard, sent, ct);

        await EndAtAsync(account, bank.IsCard ? read.LaterInstalments - bank.Balance : bank.Balance, ct);

        return new AccountSyncResult(
            account.Id, account.Name, null, added, vanished.Count, invalid, read.Pending, read.LaterInstalments, null);
    }

    /// <summary>
    /// Rows from before 032 that nobody filed take the bank's category. Each gets a source,
    /// so it happens once, and a later "Outros" is the person's (032, decision 7).
    /// </summary>
    private async Task RefileAsync(Account account, CancellationToken ct)
    {
        var categories = await database.Categories.AsNoTracking().Where(category => category.ParentId == null).ToListAsync(ct);
        var defaults = categories
            .Where(category => category.Name is DefaultCategories.OtherExpenseName or DefaultCategories.OtherIncomeName)
            .Select(category => category.Id)
            .ToList();
        var unfiled = database.Transactions
            .Where(row => row.AccountId == account.Id && row.CategorySource == CategorySource.None)
            .Where(row => row.ProviderCategory != null && defaults.Contains(row.CategoryId));

        foreach (var sent in await unfiled.Select(row => row.ProviderCategory!).Distinct().ToListAsync(ct))
        {
            if (categories.Find(category => category.Name == BankCategories.NameFor(sent)) is not { } named)
            {
                continue;
            }

            await unfiled
                .Where(row => row.ProviderCategory == sent)
                .Where(row => named.Kind == CategoryKind.Transfer || row.Money.Amount < 0 == (named.Kind == CategoryKind.Expense))
                .ExecuteUpdateAsync(set => set
                    .SetProperty(row => row.CategoryId, named.Id)
                    .SetProperty(row => row.CategorySource, CategorySource.Provider), ct);
        }
    }

    /// <summary>
    /// What came from a bank that only brings the salary is income (036): the app sees that
    /// money for the first time. Reaches the rows already filed as a transfer too.
    /// </summary>
    private async Task FileSalaryAsync(Account account, IReadOnlyList<BankTransaction> sent, CancellationToken ct)
    {
        var banks = options.Value.SalaryBanks.Values.Select(ispb => ispb.Trim()).Where(ispb => ispb.Length > 0).ToHashSet();
        var salaries = sent
            .Where(row => row is { Amount: > 0m, Category: BankCategories.SamePerson, PayerBank: { } payer } && banks.Contains(payer))
            .Select(row => row.Id)
            .ToList();

        await FileAsync(
            database.Transactions.Where(row => row.AccountId == account.Id && salaries.Contains(row.ExternalId!)),
            DefaultCategories.SalaryName, ct);
    }

    /// <summary>
    /// Money in that is not plain income: the owner's company, a friend's share, savings
    /// coming back, a refund (040).
    /// </summary>
    private async Task FileMoneyInAsync(Guid userId, Account account, bool card, IReadOnlyList<BankTransaction> sent, CancellationToken ct)
    {
        var companies = options.Value.Companies.Values.Select(MoneyIn.Digits).Where(cnpj => cnpj.Length > 0).ToHashSet();
        var kinds = sent.ToLookup(row => MoneyIn.KindOf(row, card, companies), row => row.Id);

        IQueryable<Transaction> Rows(MoneyInKind kind)
        {
            var ids = kinds[kind].ToList();
            return database.Transactions.Where(row => row.AccountId == account.Id && ids.Contains(row.ExternalId!));
        }

        await FileAsync(Rows(MoneyInKind.Savings), DefaultCategories.TransferName, ct);
        await FileAsync(Rows(MoneyInKind.TopUp), DefaultCategories.OtherExpenseName, ct);

        foreach (var (kind, name, side) in new[]
                 {
                     (MoneyInKind.Company, MoneyIn.CompanyCategory, CategoryKind.Income),
                     (MoneyInKind.Reimbursement, MoneyIn.ReimbursementCategory, CategoryKind.Expense),
                 })
        {
            if (await Rows(kind).AnyAsync(row => row.CategorySource != CategorySource.User, ct))
            {
                await EnsureCategoryAsync(userId, name, side, ct);
                await FileAsync(Rows(kind), name, ct);
            }
        }

        await FileRefundsAsync(account, await Rows(MoneyInKind.Refund).AsNoTracking().ToListAsync(ct), ct);
    }

    /// <summary>Under the bank's expense category, else with the purchase given back, else "Outros".</summary>
    private async Task FileRefundsAsync(Account account, List<Transaction> refunds, CancellationToken ct)
    {
        if (refunds.Count == 0)
        {
            return;
        }

        var purchases = await (
                from row in database.Transactions
                join category in database.Categories on row.CategoryId equals category.Id
                where row.AccountId == account.Id && row.Money.Amount < 0m
                select new Purchase(row.Date, row.Money.Amount, category.Id, category.Kind))
            .ToListAsync(ct);
        var names = await database.Categories
            .Where(category => category.ParentId == null)
            .ToDictionaryAsync(category => category.Name, category => category.Id, ct);

        foreach (var refund in refunds)
        {
            var id = BankCategories.NameFor(refund.ProviderCategory) is { } name && names.TryGetValue(name, out var named)
                ? named
                : MoneyIn.GivenBack(new BankRow(refund.Id, refund.Date, refund.Money.Amount), purchases)
                    ?? names.GetValueOrDefault(DefaultCategories.OtherExpenseName);

            await FileAsync(database.Transactions.Where(row => row.Id == refund.Id), id, ct);
        }
    }

    /// <summary>One of the two 040 brought, on the first row that needs it.</summary>
    private async Task EnsureCategoryAsync(Guid userId, string name, CategoryKind kind, CancellationToken ct)
    {
        if (!await database.Categories.AnyAsync(category => category.ParentId == null && category.Name == name, ct))
        {
            database.Categories.Add(new Category { UserId = userId, Name = name, Kind = kind, CreatedAt = clock.GetUtcNow() });
            await database.SaveChangesAsync(ct);
        }
    }

    /// <summary>
    /// The bank's row that paid a linked card's bill is a transfer, or the bill would count
    /// on top of its purchases (036). Found by the payment the card received.
    /// </summary>
    private async Task FileBillPaymentsAsync(CancellationToken ct)
    {
        var rows = await (
                from row in database.Transactions
                join account in database.Accounts on row.AccountId equals account.Id
                where account.ExternalId != null && row.Money.Currency == Account.DefaultCurrency
                    && (account.Type == AccountType.CreditCard
                        ? row.Money.Amount > 0 && row.ProviderCategory == BankCategories.BillPayment
                        : row.Money.Amount < 0)
                select new { row.Id, row.Date, row.Money.Amount, row.ProviderCategory, Card = account.Type == AccountType.CreditCard })
            .ToListAsync(ct);

        var payments = OwnMoney.Match(
            rows.Where(row => row.Card).Select(row => new ExchangeTransfer(row.Date, -row.Amount)),
            rows.Where(row => !row.Card && !BankCategories.IsInvestment(row.ProviderCategory))
                .Select(row => new BankRow(row.Id, row.Date, row.Amount)),
            OwnMoney.BillDaysApart);

        await FileAsync(database.Transactions.Where(row => payments.Contains(row.Id)), DefaultCategories.TransferName, ct);
    }

    /// <summary>Under one of the app's own categories, except what a person filed.</summary>
    private async Task FileAsync(IQueryable<Transaction> rows, string category, CancellationToken ct)
    {
        var id = await database.Categories
            .Where(each => each.ParentId == null && each.Name == category)
            .Select(each => each.Id)
            .SingleOrDefaultAsync(ct);

        await FileAsync(rows, id, ct);
    }

    /// <summary>Nothing happens when the category does not exist, which is an empty id.</summary>
    private static async Task FileAsync(IQueryable<Transaction> rows, Guid category, CancellationToken ct)
    {
        if (category != Guid.Empty)
        {
            await rows
                .Where(row => row.CategorySource != CategorySource.User && row.CategoryId != category)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(row => row.CategoryId, category)
                    .SetProperty(row => row.CategorySource, CategorySource.Provider), ct);
        }
    }

    /// <summary>
    /// What the bank had not settled takes what it says now. Answers the ones it no longer
    /// sends, or that turned from money out into money in, which no category survives.
    /// </summary>
    private async Task<List<Guid>> CorrectPendingAsync(Account account, IReadOnlyList<ParsedRow> rows, CancellationToken ct)
    {
        var sent = rows.ToDictionary(row => row.ExternalId!);
        var pending = await database.Transactions
            .Where(transaction => transaction.AccountId == account.Id && transaction.Pending)
            .ToListAsync(ct);
        var vanished = new List<Guid>();

        foreach (var transaction in pending)
        {
            var row = sent.GetValueOrDefault(transaction.ExternalId ?? "");
            var amount = decimal.Round(row?.Amount ?? 0m, 2, MidpointRounding.ToEven);

            if (row is null || row.Currency != account.Currency || Math.Sign(amount) != Math.Sign(transaction.Money.Amount))
            {
                // Free for the same id to come in again as a new row.
                transaction.ExternalId = null;
                vanished.Add(transaction.Id);
                continue;
            }

            transaction.Money = new Money(amount, account.Currency);
            transaction.Date = row.Date!.Value;
            transaction.Pending = row.Pending;

            if (DescriptionNormalizer.Normalize(row.RawDescription) is { Length: > 0 } normalized)
            {
                transaction.Description = ImportCommands.Truncate(row.RawDescription.Trim());
                transaction.NormalizedDescription = normalized;
            }
        }

        await database.SaveChangesAsync(ct);

        return vanished;
    }

    /// <summary>Moves where the account starts, so that it ends at <paramref name="balance"/> (031, decision 7).</summary>
    private async Task EndAtAsync(Account account, decimal balance, CancellationToken ct)
    {
        var moved = await database.Transactions
            .Where(transaction => transaction.AccountId == account.Id)
            .SumAsync(transaction => transaction.Money.Amount, ct);
        var opening = decimal.Round(balance, 2, MidpointRounding.ToEven) - moved;

        await database.Accounts
            .Where(entity => entity.Id == account.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(entity => entity.OpeningBalance, opening), ct);
    }

    private static AccountSyncResult Failed(Account account, string problem, Guid? open = null) =>
        new(account.Id, account.Name, open, 0, 0, 0, 0, 0m, problem);

    private static AccountType TypeOf(BankAccount account) =>
        account.IsCard ? AccountType.CreditCard : AccountType.Checking;

    private static string? LastDigits(string? number)
    {
        var digits = string.Concat((number ?? "").Where(char.IsAsciiDigit));

        return digits.Length == 0 ? null : digits[^Math.Min(4, digits.Length)..];
    }
}

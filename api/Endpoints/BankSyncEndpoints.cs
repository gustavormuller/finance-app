using Finance.Api.Application;
using Finance.Api.Domain.Transactions;
using Finance.Api.Infrastructure;
using Finance.Api.Infrastructure.BankSync;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Finance.Api.Endpoints;

/// <summary>030: the owner's banks. To anyone else, and where no key is configured, a 404.</summary>
public static class BankSyncEndpoints
{
    private sealed record NewAccount(string? Name);

    private sealed record LinkRequest(Guid? AccountId, NewAccount? Create);

    private sealed record LinkedAccount(Guid Id, string Name, AccountType Type, decimal OpeningBalance);

    public static IEndpointRouteBuilder MapBankSyncEndpoints(this IEndpointRouteBuilder routes)
    {
        var sync = routes.MapGroup("/api/bank-sync").RequireAuthorization();

        // First the list, checked on every request: a session outlives a change to it, and
        // this key reads one person's bank whoever is signed in (030, decision 3).
        sync.AddEndpointFilter(async (context, next) =>
            context.HttpContext.RequestServices.GetRequiredService<IOptions<PluggyOptions>>().Value.IsConfigured
                && await IsListedAsync(context.HttpContext)
                ? await next(context)
                : Results.NotFound());

        sync.AddEndpointFilter(async (context, next) =>
        {
            try
            {
                return await next(context);
            }
            catch (PluggyException failure)
            {
                context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                    .CreateLogger(nameof(BankSyncEndpoints)).LogWarning(failure, "Pluggy gave no answer");

                return Results.Problem(
                    title: "Falha na conexão com os bancos",
                    detail: failure.KeyRefused
                        ? "O Pluggy recusou a chave de acesso. Ela pode ter vencido: gere uma nova no Pluggy e atualize a configuração do aplicativo."
                        : "Não foi possível falar com o Pluggy agora. Tente de novo em alguns minutos.",
                    statusCode: StatusCodes.Status502BadGateway);
            }
        });

        sync.MapGet("/accounts", async (BankSync banks, CancellationToken ct) => Results.Ok(await banks.ListAsync(ct)));

        sync.MapPost("/", async (BankSync banks, ICurrentUser user, CancellationToken ct) =>
            Results.Ok(await banks.SyncAsync(user.Id!.Value, ct)));

        sync.MapPut("/accounts/{externalId}/link", LinkAsync);

        return routes;
    }

    /// <summary>Whether the signed-in user's address is on the list now (030, decision 3).</summary>
    internal static async Task<bool> IsListedAsync(HttpContext context)
    {
        var userId = context.RequestServices.GetRequiredService<ICurrentUser>().Id;
        var email = await context.RequestServices.GetRequiredService<AppDbContext>().Users
            .Where(user => user.Id == userId)
            .Select(user => user.Email)
            .SingleOrDefaultAsync(context.RequestAborted);

        return context.RequestServices.GetRequiredService<AllowedEmails>().Lists(email);
    }

    private static async Task<IResult> LinkAsync(
        string externalId, LinkRequest request, BankSync banks, AppDbContext database, ICurrentUser user,
        ILoggerFactory loggers, CancellationToken ct)
    {
        var name = request.Create?.Name?.Trim();

        if (request.AccountId is null == string.IsNullOrEmpty(name))
        {
            return Problems.Validation("accountId", "Escolha uma conta existente ou dê um nome à conta nova.");
        }

        if (await database.Accounts.AnyAsync(account => account.ExternalId == externalId, ct))
        {
            return Problems.Conflict("Esta conta do banco já está vinculada.");
        }

        if (await banks.FindAsync(externalId, ct) is not { } bank)
        {
            return Results.NotFound();
        }

        Account account;

        if (request.AccountId is { } accountId)
        {
            // Through the query filter: somebody else's account is one that does not exist.
            if (await database.Accounts.SingleOrDefaultAsync(entity => entity.Id == accountId, ct) is not { } existing)
            {
                return Problems.Validation("accountId", "Conta não encontrada.");
            }

            if (existing.Currency != bank.Currency)
            {
                return Problems.Validation("accountId", $"A conta do banco é em {bank.Currency} e '{existing.Name}' é em {existing.Currency}.");
            }

            if (existing.ExternalId is not null)
            {
                return Problems.Conflict($"'{existing.Name}' já está vinculada a outra conta do banco.");
            }

            existing.ExternalId = bank.Id;
            account = existing;
        }
        else
        {
            account = banks.NewAccount(user.Id!.Value, bank, name!);
            database.Accounts.Add(account);
        }

        if (!await database.TrySaveAsync(ct))
        {
            return Problems.Conflict($"Já existe uma conta chamada '{account.Name}'.");
        }

        try
        {
            await banks.SyncAsync(user.Id!.Value, ct, only: account.Id);
        }
        catch (PluggyException failure)
        {
            // The link stands; the next sync brings the history.
            loggers.CreateLogger(nameof(BankSyncEndpoints)).LogWarning(failure, "A linked account's first sync failed");
        }

        return Results.Ok(await database.Accounts
            .AsNoTracking()
            .Where(entity => entity.Id == account.Id)
            .Select(entity => new LinkedAccount(entity.Id, entity.Name, entity.Type, entity.OpeningBalance))
            .SingleAsync(ct));
    }
}

using Finance.Api.Application;
using Finance.Api.Application.Investments;
using Finance.Api.Infrastructure.BankSync;
using Finance.Api.Infrastructure.Binance;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Finance.Api.Infrastructure.Jobs;

/// <summary>
/// 031: reads the owner's banks at startup and then every <c>Pluggy:SyncEveryMinutes</c>.
/// An interval and not a cron expression: the app runs on a computer that may be off at any
/// given hour. Pluggy itself refreshes about once a day, so a run usually finds nothing.
/// Binance is read in the same run, for whoever imported from it once (034).
/// </summary>
/// <remarks>Each user in a scope of their own, acting for them, so the query filters stay on.</remarks>
public sealed class BankSyncJob(
    IServiceScopeFactory scopes,
    IOptions<PluggyOptions> options,
    IOptions<BinanceOptions> binance,
    AllowedEmails allowed,
    TimeProvider clock,
    ILogger<BankSyncJob> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!(options.Value.IsConfigured || binance.Value.IsConfigured) || options.Value.SyncEveryMinutes <= 0)
        {
            return;
        }

        while (true)
        {
            try
            {
                await SyncOnceAsync(stoppingToken);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(error, "The bank sync failed; it runs again in {Minutes} minutes.", options.Value.SyncEveryMinutes);
            }

            await Task.Delay(TimeSpan.FromMinutes(options.Value.SyncEveryMinutes), clock, stoppingToken);
        }
    }

    private async Task SyncOnceAsync(CancellationToken stoppingToken)
    {
        await using var root = scopes.CreateAsyncScope();
        var users = await root.ServiceProvider.GetRequiredService<AppDbContext>().Users.AsNoTracking()
            .Select(user => new { user.Id, user.Email })
            .ToListAsync(stoppingToken);

        foreach (var user in users.Where(user => allowed.Lists(user.Email)))
        {
            try
            {
                if (options.Value.IsConfigured)
                {
                    await ReadBanksAsync(user.Id, stoppingToken);
                }
            }
            finally
            {
                // After the banks, whose new rows may be deposits there (035).
                if (binance.Value.IsConfigured)
                {
                    await ImportAsync(user.Id, stoppingToken);
                }
            }
        }
    }

    private async Task ReadBanksAsync(Guid userId, CancellationToken stoppingToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ActingUser>().ActAs(userId);
        var results = await scope.ServiceProvider.GetRequiredService<Application.BankSync>().SyncAsync(userId, stoppingToken);

        logger.LogInformation(
            "Bank sync: {Accounts} accounts, {Added} rows added, {Removed} removed, {Problems} with a problem.",
            results.Count, results.Sum(each => each.Added), results.Sum(each => each.Removed), results.Count(each => each.Problem is not null));
    }

    /// <summary>In a scope of its own: a failure here leaves the banks to be read.</summary>
    private async Task ImportAsync(Guid userId, CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ActingUser>().ActAs(userId);
            var import = scope.ServiceProvider.GetRequiredService<BinanceImport>();

            if (await import.ImportedAsync(stoppingToken))
            {
                var results = await import.ImportAsync(userId, stoppingToken);
                logger.LogInformation("Binance: {Coins} coins read, {Added} movements added.", results.Count, results.Sum(each => each.Added));
            }
        }
        catch (Exception error) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning(error, "Binance could not be read; it is tried again with the next bank sync.");
        }
    }
}

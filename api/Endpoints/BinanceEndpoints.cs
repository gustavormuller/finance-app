using Finance.Api.Application;
using Finance.Api.Application.Investments;
using Finance.Api.Infrastructure.Binance;
using Microsoft.Extensions.Options;

namespace Finance.Api.Endpoints;

/// <summary>034: the owner's Binance account. To anyone else, and where no key is configured, a 404.</summary>
public static class BinanceEndpoints
{
    private sealed record Status(bool Imported, IReadOnlyList<string> Problems);

    public static IEndpointRouteBuilder MapBinanceEndpoints(this IEndpointRouteBuilder routes)
    {
        var binance = routes.MapGroup("/api/investments/binance").RequireAuthorization();

        binance.AddEndpointFilter(async (context, next) =>
            context.HttpContext.RequestServices.GetRequiredService<IOptions<BinanceOptions>>().Value.IsConfigured
                && await BankSyncEndpoints.IsListedAsync(context.HttpContext)
                ? await next(context)
                : Results.NotFound());

        binance.MapGet("/", async (BinanceImport import, BinanceProblems problems, ICurrentUser user, CancellationToken ct) =>
            Results.Ok(new Status(await import.ImportedAsync(ct), problems.Of(user.Id!.Value))));

        binance.MapPost("/", async (BinanceImport import, ICurrentUser user, ILoggerFactory loggers, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await import.ImportAsync(user.Id!.Value, ct));
            }
            catch (BinanceException failure)
            {
                loggers.CreateLogger(nameof(BinanceEndpoints)).LogWarning(failure, "Binance gave no answer");

                return Results.Problem(
                    title: "Falha na conexão com a Binance",
                    detail: BinanceProblems.Sentence(failure.Failure),
                    statusCode: StatusCodes.Status502BadGateway);
            }
        });

        return routes;
    }
}

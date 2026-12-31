using Finance.Api.Application.Investments;

namespace Finance.Api.Infrastructure.Binance;

public static class BinanceSetup
{
    public static IServiceCollection AddBinance(this IServiceCollection services)
    {
        services.AddOptions<BinanceOptions>().BindConfiguration(BinanceOptions.Section);

        // The factory's own loggers write each request's address, which carries its signature.
        services.AddHttpClient<BinanceAccount>(client => client.Timeout = TimeSpan.FromSeconds(30)).RemoveAllLoggers();
        services.AddScoped<BinanceImport>();
        services.AddSingleton<BinanceProblems>();

        return services;
    }
}

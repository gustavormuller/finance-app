namespace Finance.Api.Infrastructure.BankSync;

public static class BankSyncSetup
{
    public static IServiceCollection AddBankSync(this IServiceCollection services)
    {
        services.AddOptions<PluggyOptions>().BindConfiguration(PluggyOptions.Section);

        // The factory's own loggers write each request's address, which carries the owner's
        // connection and account ids; PluggyException says what the log needs.
        services.AddHttpClient<PluggyClient>(client => client.Timeout = TimeSpan.FromSeconds(30)).RemoveAllLoggers();

        services.AddScoped<Application.BankSync>();
        services.AddHostedService<Jobs.BankSyncJob>();

        return services;
    }
}

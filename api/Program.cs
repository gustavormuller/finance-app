using System.Text.Json.Serialization;
using Finance.Api.Application;
using Finance.Api.Application.Ai;
using Finance.Api.Application.Categories;
using Finance.Api.Application.Compare;
using Finance.Api.Application.Dashboard;
using Finance.Api.Application.Investments;
using Finance.Api.Application.Returns;
using Finance.Api.Application.Transactions;
using Finance.Api.Endpoints;
using Finance.Api.Infrastructure;
using Finance.Api.Infrastructure.Ai;
using Finance.Api.Infrastructure.BankSync;
using Finance.Api.Infrastructure.Binance;
using Finance.Api.Infrastructure.MarketData;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// The query filters read the caller's id from the request, so the context needs an
// ICurrentUser in every scope, including the ones that serve no request at all.
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ActingUser>();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();

// The connection string is read from the built service provider rather than from
// builder.Configuration, because configuration sources added by the host — including
// the ones WebApplicationFactory injects in the integration tests — are only merged
// in during Build().
builder.Services.AddDbContext<AppDbContext>((serviceProvider, options) =>
    options.UseNpgsql(serviceProvider.GetRequiredService<IConfiguration>().GetConnectionString("Default")));

// Enums cross the wire as their names. "Checking" survives a renumbering of the
// enum and reads the same in a 400 message, an OpenAPI schema and the generated TS
// client; the columns stay int.
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// Behind Caddy, the browser's scheme and address come from trusted proxies only.
builder.Services.AddFinanceForwardedHeaders();

builder.Services.AddFinanceAuthentication();
builder.Services.AddAuthorization();

// 003's category and transaction rules, and 004's use cases. Scoped, like the context they take (ADR-016).
builder.Services.AddScoped<CategoryRules>();
builder.Services.AddScoped<TransactionInputRules>();
builder.Services.AddScoped<ImportStaging>();
builder.Services.AddScoped<ImportCommands>();

// 030: the owner's banks, read through Pluggy.
builder.Services.AddBankSync();

// 005's dashboard reads: Dapper on the context's connection (ARCHITECTURE.md section 6).
builder.Services.AddScoped<DashboardQueries>();

builder.Services.AddMarketDataProviders();
builder.Services.AddMarketDataSync();

// 007's snapshot rebuild, run by every movement write, POST /rebuild and after the sync.
builder.Services.AddScoped<SnapshotRebuild>();
builder.Services.AddScoped<PositionQueries>();
builder.Services.AddScoped<BankInvestments>();
builder.Services.AddScoped<MovementCommands>();

// 034: the owner's trades at Binance.
builder.Services.AddBinance();

// 008's returns: the benchmarks they compare with, and the reads behind /api/returns.
builder.Services.AddOptions<ReturnsOptions>().BindConfiguration(ReturnsOptions.Section);
builder.Services.AddScoped<ReturnsQueries>();

// 026's comparison: catalogue assets and benchmark series side by side.
builder.Services.AddScoped<CompareQueries>();

builder.Services.AddAi();

// 023's account deletion (ADR-013).
builder.Services.AddScoped<UserDeletion>();

var app = builder.Build();

// Everything the process cannot run without, checked once, at boot, with a message
// that says what the setting is for. In development these come from user secrets
// (UserSecretsId finance-app-api), in production from the environment. Each of them
// otherwise fails later and worse: inside Npgsql, inside the Google handler on every
// single request, at the first sign-in, or — for the keys — silently, as sessions
// quietly dying on every restart.
Require(
    "ConnectionStrings:Default",
    "the PostgreSQL connection string");
Require(
    "Google:ClientId",
    "the OAuth client id from the Google Cloud Console; Google is the only way in");
Require(
    "Google:ClientSecret",
    "the OAuth client secret matching Google:ClientId");
Require(
    ConfigurationKeys.AppOrigin,
    "the exact scheme, host and port the browser loads the application from; every "
    + "mutating request to /api must carry it as its Origin header");
Require(
    ConfigurationKeys.DataProtectionKeysPath,
    "the directory holding the Data Protection key ring; without one, every restart "
    + "invalidates every session");

AllowedEmails.RefuseOpenOutsideDevelopment(app.Configuration, app.Environment);

MarketDataSetup.RefuseFakeProvidersOutsideDevelopment(app.Configuration, app.Environment);

AiSetup.RefuseFakeProviderOutsideDevelopment(app.Configuration, app.Environment);

// 009's models must each have a price, or a call would cost nothing against the budget.
AiOptions.RefuseInvalid(app.Configuration);

// 008's benchmark types must match the units 006 records for their series (spec test 21).
ReturnsOptions.RefuseMismatchedBenchmarks(app.Configuration);

var appOrigin = app.Configuration[ConfigurationKeys.AppOrigin]!;

void Require(string key, string purpose)
{
    if (!string.IsNullOrWhiteSpace(app.Configuration[key]))
    {
        return;
    }

    throw new InvalidOperationException(
        $"{key} is not configured. It is {purpose}. In development, set it with "
        + $"`dotnet user-secrets set \"{key}\" \"...\" --project api`.");
}

// Production never migrates on the way up (010, decision 2; appsettings.Production.json):
// deploy.sh runs the published app with the `migrate` argument as its own step, which
// applies the migrations and exits before serving anything, so a failed migration
// leaves the running containers alone. Development and the test hosts still migrate on
// startup. The unreachable-database test switches that off: the process has to boot
// without a database in order to be able to report that it has none.
var migrateOnly = args.Contains("migrate", StringComparer.Ordinal);

if (migrateOnly || app.Configuration.GetValue("Database:MigrateOnStartup", defaultValue: true))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
}

if (migrateOnly)
{
    return;
}

// First, so everything after it (the Google redirect_uri, the per-IP rate limit, the
// logs) sees the browser's scheme and address rather than Caddy's.
app.UseForwardedHeaders();

app.UseRouting();

// Before authentication, so a cross-origin request is refused without its cookie ever
// being looked at.
app.UseApiOriginCheck(appOrigin);

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

// Liveness: the process is up. No database work — scripts/verify-e2e.sh polls this to
// know the API is ready, and e2e/smoke.spec.ts asserts its shape.
app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));

// Readiness: the process can serve traffic, which means the database answers.
app.MapHealthEndpoints();

app.MapAuthEndpoints(app.Environment);

app.MapAccountEndpoints();
app.MapCategoryEndpoints();
app.MapTransactionEndpoints();
app.MapImportEndpoints();
app.MapCsvTemplateEndpoints();
app.MapBankSyncEndpoints();
app.MapDashboardEndpoints();
app.MapMarketDataEndpoints();
app.MapInvestmentEndpoints();
app.MapBinanceEndpoints();
app.MapReturnsEndpoints();
app.MapCompareEndpoints();
app.MapAiEndpoints();

app.Run();

// Exposed so api.tests can drive the real pipeline with WebApplicationFactory<Program>.
public partial class Program;

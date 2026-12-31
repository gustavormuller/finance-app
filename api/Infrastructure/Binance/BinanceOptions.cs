namespace Finance.Api.Infrastructure.Binance;

/// <summary>The <c>Binance</c> section (034): a read-only key, in user secrets or the environment, never the database.</summary>
public sealed class BinanceOptions
{
    public const string Section = "Binance";

    public string BaseUrl { get; set; } = "https://api.binance.com/";

    public string ApiKey { get; set; } = "";

    public string SecretKey { get; set; } = "";

    public bool IsConfigured => ApiKey.Length > 0 && SecretKey.Length > 0;
}

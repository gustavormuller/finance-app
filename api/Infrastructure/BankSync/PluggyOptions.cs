namespace Finance.Api.Infrastructure.BankSync;

/// <summary>
/// The <c>Pluggy</c> section (030, decision 4): user secrets in development, the
/// environment in production, never the database.
/// </summary>
public sealed class PluggyOptions
{
    public const string Section = "Pluggy";

    public string BaseUrl { get; set; } = "https://api.pluggy.ai/";

    public string ClientId { get; set; } = "";

    public string ClientSecret { get; set; } = "";

    /// <summary>The bank's name, as the screen shows it, to the id of its connection.</summary>
    public Dictionary<string, string> Items { get; set; } = [];

    /// <summary>
    /// The banks that are not linked and only bring the owner's salary, by name, to their
    /// ISPB (036). A Pix from one of them to themselves is income and not a transfer.
    /// </summary>
    public Dictionary<string, string> SalaryBanks { get; set; } = [];

    /// <summary>The owner's companies, by name, to their CNPJ (040): what they send is the company's income.</summary>
    public Dictionary<string, string> Companies { get; set; } = [];

    /// <summary>How often the banks are read without being asked (031); 0 turns it off.</summary>
    public int SyncEveryMinutes { get; set; } = 60;

    public bool IsConfigured => ClientId.Length > 0 && ClientSecret.Length > 0 && Items.Count > 0;
}

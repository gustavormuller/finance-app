using Finance.Api.Domain.Transactions;

namespace Finance.Api.Domain.Import;

/// <summary>
/// The bank connection's categories (Pluggy's <c>GET /categories</c>) as the app's default
/// ones (032). What is missing says nothing about what the money was for, or has no
/// category here, and falls to the sign default.
/// </summary>
public static class BankCategories
{
    public const string SamePerson = "Same person transfer";

    public const string BillPayment = "Credit card payment";

    private static readonly Dictionary<string, string> Names = Table(
        // The owner's own money changing place: neither income nor spending (030, decision 12).
        (DefaultCategories.TransferName,
        [
            SamePerson, "Same person transfer - CASH", "Same person transfer - PIX", "Same person transfer - TED",
            BillPayment, "Investments", "Automatic investment", "Fixed income", "Mutual funds", "Variable income",
        ]),
        ("Salário", ["Salary"]),
        ("Rendimentos", ["Proceeds interests and dividends"]),
        ("Alimentação", ["Groceries", "Food and drinks", "Eating out", "Food delivery"]),
        ("Transporte",
        [
            "Transportation", "Taxi and ride-hailing", "Public transportation", "Car rental", "Bicycle", "Automotive",
            "Gas stations", "Parking", "Tolls and in vehicle payment", "Vehicle ownership taxes and fees",
            "Vehicle maintenance", "Traffic tickets", "Vehicle insurance", "Vehicle financing",
        ]),
        ("Moradia",
        [
            "Housing", "Rent", "Utilities", "Water", "Electricity", "Gas", "Houseware", "Urban land and building tax",
            "Internet", "Home insurance", "Real estate financing",
        ]),
        ("Saúde",
        [
            "Healthcare", "Dentist", "Pharmacy", "Optometry", "Hospital clinics and labs", "Health insurance",
            "Wellness and fitness", "Gyms and fitness centers", "Sports practice", "Wellness",
        ]),
        ("Lazer",
        [
            "Leisure", "Tickets", "Stadiums and arenas", "Landmarks and museums", "Cinema, theater and concerts",
            "Gaming", "Gambling", "Lottery", "Online bet",
        ]),
        ("Compras",
        [
            "Shopping", "Online shopping", "Electronics", "Pet supplies and vet", "Clothing", "Kids and toys",
            "Bookstore", "Sports goods", "Office supplies",
        ]),
        ("Viagem", ["Travel", "Airport and airlines", "Accomodation", "Mileage programs", "Bus tickets"]),
        ("Serviços",
        [
            "Services", "Telecommunications", "Mobile", "TV", "Digital services", "Video streaming", "Music streaming",
            "Insurance", "Life insurance",
        ]),
        ("Taxas e impostos",
        [
            "Taxes", "Income taxes", "Taxes on investments", "Tax on financial operations", "Bank fees", "Account fees",
            "Wire transfer fees and ATM fees", "Credit card fees", "Late payment and overdraft costs", "Interests charged",
        ]));

    private static readonly HashSet<string> Investments = new(StringComparer.OrdinalIgnoreCase)
    {
        "Investments", "Automatic investment", "Fixed income", "Mutual funds", "Variable income",
    };

    /// <summary>Money the bank says went into, or came out of, something it holds itself.</summary>
    public static bool IsInvestment(string? bankCategory) => bankCategory is not null && Investments.Contains(bankCategory);

    /// <summary>The app's names the table uses.</summary>
    public static IEnumerable<string> Targets => Names.Values.Distinct();

    /// <summary>The name of a top-level category of the app, or null when the bank's says too little.</summary>
    public static string? NameFor(string? bankCategory) =>
        bankCategory is null ? null : Names.GetValueOrDefault(bankCategory);

    private static Dictionary<string, string> Table(params (string Name, string[] Sent)[] entries) =>
        entries
            .SelectMany(entry => entry.Sent.Select(sent => (sent, entry.Name)))
            .ToDictionary(pair => pair.sent, pair => pair.Name, StringComparer.OrdinalIgnoreCase);
}

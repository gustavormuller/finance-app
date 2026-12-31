namespace Finance.Api.Application;

/// <summary>
/// Who may sign in: <c>Auth:AllowedEmails</c>, comma separated (030, decision 3; ADR-010 as
/// amended). The app holds a key that reads its owner's bank, so it is not open to anyone
/// with a Google account.
/// </summary>
/// <remarks>
/// An empty list lets everyone in, which only Development and the test hosts may have:
/// anywhere else it refuses the boot. What must never be open, not even there, asks
/// <see cref="Lists"/>, which an empty list answers with no.
/// <para>
/// An entry starting with <c>@</c> lists a whole domain. The E2E run needs one, because each
/// of its tests signs in a new address; outside Development it refuses the boot, where
/// <c>@gmail.com</c> would open the app to everyone.
/// </para>
/// </remarks>
public sealed class AllowedEmails(IConfiguration configuration)
{
    public const string Key = "Auth:AllowedEmails";

    private readonly HashSet<string> emails = (configuration[Key] ?? "")
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether this address may start a session.</summary>
    public bool MaySignIn(string email) => emails.Count == 0 || Lists(email);

    /// <summary>Whether this address is on the list by name.</summary>
    public bool Lists(string? email) => email is not null
        && (emails.Contains(email.Trim()) || emails.Contains(email.Trim()[Math.Max(email.Trim().LastIndexOf('@'), 0)..]));

    public static void RefuseOpenOutsideDevelopment(IConfiguration configuration, IHostEnvironment environment)
    {
        if (environment.IsDevelopment())
        {
            return;
        }

        var emails = new AllowedEmails(configuration).emails;

        if (emails.Any(email => email.StartsWith('@')))
        {
            throw new InvalidOperationException(
                $"{Key} lists a whole domain, which is refused outside Development. List each address in full.");
        }

        if (emails.Count == 0)
        {
            throw new InvalidOperationException(
                $"{Key} is not configured. It is the comma-separated list of the Google addresses allowed to sign "
                + "in; without it anyone with a Google account could open this app.");
        }
    }
}

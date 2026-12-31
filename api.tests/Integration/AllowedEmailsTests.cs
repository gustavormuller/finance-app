using System.Net;
using Npgsql;

namespace Finance.Api.Tests.Integration;

/// <summary>030, decision 3: only the listed addresses sign in, and Production needs a list.</summary>
[Collection(nameof(PostgresCollection))]
public sealed class AllowedEmailsTests(PostgresFixture postgres)
{
    private const string CallbackPath = "/api/auth/google/callback";

    private static Dictionary<string, string?> Allowing(string emails) => new() { ["Auth:AllowedEmails"] = emails };

    /// <summary>030 spec test 6, first half.</summary>
    [Fact]
    public async Task An_email_outside_the_list_is_refused_and_creates_no_user()
    {
        var ct = TestContext.Current.CancellationToken;
        var email = $"stranger-{Guid.NewGuid():N}@example.com";

        await using var factory = new IdentityApiFactory(postgres.ConnectionString, settings: Allowing("owner@example.com"));
        factory.GoogleAccount.Subject = Guid.NewGuid().ToString("N");
        factory.GoogleAccount.Email = email;

        using var client = factory.CreateApiClient();
        using var callback = await client.GetAsync(CallbackPath, ct);

        Assert.Equal(HttpStatusCode.Found, callback.StatusCode);
        Assert.Equal("/login?error=not_allowed", callback.Headers.Location?.ToString());
        Assert.Equal(0, await CountUsersAsync(email, ct));

        using var me = await client.GetAsync("/api/auth/me", ct);
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    /// <summary>The list is about new sessions, so an account that already exists is refused too.</summary>
    [Fact]
    public async Task An_existing_user_taken_off_the_list_can_no_longer_sign_in()
    {
        var ct = TestContext.Current.CancellationToken;
        var email = $"former-{Guid.NewGuid():N}@example.com";

        await using (var open = new IdentityApiFactory(postgres.ConnectionString))
        {
            using var signedIn = await open.CreateSignedInClientAsync(email, "Former", ct);
        }

        await using var closed = new IdentityApiFactory(postgres.ConnectionString, settings: Allowing("owner@example.com"));
        using var client = closed.CreateApiClient();
        using var refused = await client.SendAsync(AuthRequests.DevLogin(email, "Former"), ct);

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
    }

    [Fact]
    public async Task A_listed_email_signs_in_whatever_its_case_or_the_spaces_around_it()
    {
        var ct = TestContext.Current.CancellationToken;
        var email = $"owner-{Guid.NewGuid():N}@example.com";

        await using var factory = new IdentityApiFactory(
            postgres.ConnectionString, settings: Allowing($"other@example.com ,  {email.ToUpperInvariant()} "));
        using var client = await factory.CreateSignedInClientAsync(email, "Owner", ct);
        using var me = await client.GetAsync("/api/auth/me", ct);

        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    /// <summary>030 spec test 6, second half.</summary>
    [Theory]
    [InlineData("")]
    [InlineData(" , ")]
    [InlineData("owner@example.com, @gmail.com")]
    public async Task Production_without_a_list_of_whole_addresses_does_not_boot(string emails)
    {
        await using var factory = new IdentityApiFactory(
            postgres.ConnectionString, environment: "Production", settings: Allowing(emails));

        var error = Assert.ThrowsAny<Exception>(() => factory.Services);

        Assert.Contains("Auth:AllowedEmails", error.ToString());
    }

    private async Task<long> CountUsersAsync(string email, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand("SELECT COUNT(*) FROM \"AspNetUsers\" WHERE \"Email\" = @email", connection);
        command.Parameters.AddWithValue("email", email);
        return (long)(await command.ExecuteScalarAsync(ct))!;
    }
}

using Finance.Api.Domain.Transactions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Finance.Api.Tests.Integration;

/// <summary>032 spec test 8.</summary>
[Collection(nameof(PostgresCollection))]
public sealed class AddCategorySourceMigrationTests(PostgresFixture postgres)
{
    private const string PreviousMigration = "20261231082235_AddPendingTransactions";

    [Fact]
    public async Task An_existing_user_gets_the_new_categories_and_keeps_one_of_the_same_name()
    {
        var ct = TestContext.Current.CancellationToken;
        var database = await postgres.CreateEmptyDatabaseAsync(ct);
        try
        {
            var user = Guid.NewGuid();
            var mine = Guid.NewGuid();
            await using (var before = TransactionsFixtures.ContextFor(database, null))
            {
                var migrator = before.GetService<IMigrator>();
                await migrator.MigrateAsync(PreviousMigration, ct);
                await before.Database.ExecuteSqlAsync(
                    $"""INSERT INTO "AspNetUsers" ("Id", "CreatedAt", "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount") VALUES ({user}, now(), false, false, false, false, 0)""", ct);
                await before.Database.ExecuteSqlAsync(
                    $"""
                    INSERT INTO "Categories" ("Id", "UserId", "Name", "Kind", "ParentId", "CreatedAt")
                    VALUES ({mine}, {user}, 'Viagem', 1, NULL, now())
                    """,
                    ct);
                await migrator.MigrateAsync(targetMigration: null, ct);
            }

            await using var after = TransactionsFixtures.ContextFor(database, user);
            var categories = await after.Categories.ToListAsync(ct);

            Assert.Equal(
                ["Compras", "Rendimentos", "Serviços", "Taxas e impostos", "Viagem"],
                categories.Select(category => category.Name).Order(StringComparer.Ordinal));
            Assert.Equal(CategoryKind.Income, categories.Single(category => category.Name == "Rendimentos").Kind);
            Assert.Equal(mine, categories.Single(category => category.Name == "Viagem").Id);
        }
        finally
        {
            PostgresFixture.ReleaseConnections(database);
        }
    }
}

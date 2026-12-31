using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddCategorySource : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CategorySource",
                table: "Transactions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // The default categories 032 adds, for users created before it (kind: 0 income,
            // 1 expense). Down leaves them: rows may be filed under them by then.
            migrationBuilder.Sql(
                """
                INSERT INTO "Categories" ("Id", "UserId", "Name", "Kind", "ParentId", "CreatedAt")
                SELECT gen_random_uuid(), u."Id", n."Name", n."Kind", NULL, now()
                FROM "AspNetUsers" u
                CROSS JOIN (VALUES ('Rendimentos', 0), ('Compras', 1), ('Viagem', 1), ('Serviços', 1), ('Taxas e impostos', 1))
                    AS n("Name", "Kind")
                WHERE NOT EXISTS (
                    SELECT 1 FROM "Categories" c
                    WHERE c."UserId" = u."Id" AND c."ParentId" IS NULL AND c."Name" = n."Name");
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CategorySource",
                table: "Transactions");
        }
    }
}

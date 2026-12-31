using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddBankSync : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ImportBatches_UserId_Staged",
                table: "ImportBatches");

            migrationBuilder.AddColumn<string>(
                name: "ProviderCategory",
                table: "Transactions",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProviderCategory",
                table: "StagedTransactions",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExternalId",
                table: "Accounts",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ImportBatches_UserId_AccountId_Staged",
                table: "ImportBatches",
                columns: new[] { "UserId", "AccountId" },
                unique: true,
                filter: "\"Status\" = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Accounts_UserId_ExternalId",
                table: "Accounts",
                columns: new[] { "UserId", "ExternalId" },
                unique: true,
                filter: "\"ExternalId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ImportBatches_UserId_AccountId_Staged",
                table: "ImportBatches");

            migrationBuilder.DropIndex(
                name: "IX_Accounts_UserId_ExternalId",
                table: "Accounts");

            migrationBuilder.DropColumn(
                name: "ProviderCategory",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "ProviderCategory",
                table: "StagedTransactions");

            migrationBuilder.DropColumn(
                name: "ExternalId",
                table: "Accounts");

            migrationBuilder.CreateIndex(
                name: "IX_ImportBatches_UserId_Staged",
                table: "ImportBatches",
                column: "UserId",
                unique: true,
                filter: "\"Status\" = 0");
        }
    }
}

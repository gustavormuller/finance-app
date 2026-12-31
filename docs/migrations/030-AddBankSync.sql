START TRANSACTION;
DROP INDEX "IX_ImportBatches_UserId_Staged";

ALTER TABLE "Transactions" ADD "ProviderCategory" character varying(100);

ALTER TABLE "StagedTransactions" ADD "ProviderCategory" character varying(100);

ALTER TABLE "Accounts" ADD "ExternalId" character varying(100);

CREATE UNIQUE INDEX "IX_ImportBatches_UserId_AccountId_Staged" ON "ImportBatches" ("UserId", "AccountId") WHERE "Status" = 0;

CREATE UNIQUE INDEX "IX_Accounts_UserId_ExternalId" ON "Accounts" ("UserId", "ExternalId") WHERE "ExternalId" IS NOT NULL;

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261231072150_AddBankSync', '10.0.12');

COMMIT;


START TRANSACTION;
ALTER TABLE "Transactions" ADD "Pending" boolean NOT NULL DEFAULT FALSE;

ALTER TABLE "StagedTransactions" ADD "Pending" boolean NOT NULL DEFAULT FALSE;

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261231082235_AddPendingTransactions', '10.0.16');

COMMIT;


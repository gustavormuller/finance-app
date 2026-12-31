START TRANSACTION;
ALTER TABLE "Movements" ADD "ExternalId" character varying(100);

CREATE UNIQUE INDEX "IX_Movements_UserId_ExternalId" ON "Movements" ("UserId", "ExternalId") WHERE "ExternalId" IS NOT NULL;

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261231160922_AddMovementExternalId', '10.0.16');

COMMIT;


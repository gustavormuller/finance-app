START TRANSACTION;
ALTER TABLE "Transactions" ADD "CategorySource" integer NOT NULL DEFAULT 0;

INSERT INTO "Categories" ("Id", "UserId", "Name", "Kind", "ParentId", "CreatedAt")
SELECT gen_random_uuid(), u."Id", n."Name", n."Kind", NULL, now()
FROM "AspNetUsers" u
CROSS JOIN (VALUES ('Rendimentos', 0), ('Compras', 1), ('Viagem', 1), ('Serviços', 1), ('Taxas e impostos', 1))
    AS n("Name", "Kind")
WHERE NOT EXISTS (
    SELECT 1 FROM "Categories" c
    WHERE c."UserId" = u."Id" AND c."ParentId" IS NULL AND c."Name" = n."Name");

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261231084709_AddCategorySource', '10.0.16');

COMMIT;


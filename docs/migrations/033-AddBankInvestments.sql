START TRANSACTION;
CREATE TABLE "BankInvestmentDaily" (
    "UserId" uuid NOT NULL,
    "ExternalId" character varying(100) NOT NULL,
    "Date" date NOT NULL,
    "Bank" character varying(100) NOT NULL,
    "Name" character varying(200) NOT NULL,
    "Rate" numeric(18,8),
    "RateType" character varying(50),
    "PurchaseDate" date,
    "DueDate" date,
    "Invested" numeric(18,2),
    "Value" numeric(18,2) NOT NULL,
    CONSTRAINT "PK_BankInvestmentDaily" PRIMARY KEY ("UserId", "ExternalId", "Date"),
    CONSTRAINT "FK_BankInvestmentDaily_AspNetUsers_UserId" FOREIGN KEY ("UserId") REFERENCES "AspNetUsers" ("Id") ON DELETE CASCADE
);

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261231091236_AddBankInvestments', '10.0.16');

COMMIT;


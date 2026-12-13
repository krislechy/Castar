using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Castar.Backend.Persistence.Migrations;

[DbContext(typeof(CastarDbContext))]
[Migration("20261214090000_ManualPurchaseOrigin")]
public sealed class ManualPurchaseOrigin : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(name: "IsManual", table: "Purchases", type: "INTEGER", nullable: false, defaultValue: false);

        // The archive import uses UUID version 8. Once subscriptions existed, unlinked rows no longer identify manual entry.
        migrationBuilder.Sql("""
            UPDATE "Purchases"
            SET "IsManual" = 1
            WHERE "RawData" IS NULL
                AND "ReceiptDate" IS NULL
                AND "ReceiptSource" IS NULL
                AND "ReceiptKey" IS NULL
                AND "OriginalReceiptSnapshot" IS NULL
                AND substr("Id", 15, 1) <> '8'
                AND ("TelegramOriginUserId" IS NOT NULL OR "CreatedOn" < '2026-11-22 14:58:38')
                AND NOT EXISTS (SELECT 1 FROM "PurchaseAdjustments" WHERE "PurchaseId" = "Purchases"."Id");
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""ALTER TABLE "Purchases" DROP COLUMN "IsManual";""");
    }
}

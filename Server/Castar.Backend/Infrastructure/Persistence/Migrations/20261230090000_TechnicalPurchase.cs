using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Castar.Backend.Persistence.Migrations;

[DbContext(typeof(CastarDbContext))]
[Migration("20261230090000_TechnicalPurchase")]
public sealed class TechnicalPurchase : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(name: "IsTechnical", table: "Purchases", type: "INTEGER", nullable: false, defaultValue: false);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""ALTER TABLE "Purchases" DROP COLUMN "IsTechnical";""");
    }
}

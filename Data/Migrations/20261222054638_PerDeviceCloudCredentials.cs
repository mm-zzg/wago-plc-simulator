using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WagoCloudDeviceSimulator.Data.Migrations
{
    /// <inheritdoc />
    public partial class PerDeviceCloudCredentials : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Hostname",
                table: "Devices",
                type: "TEXT",
                maxLength: 253,
                nullable: false,
                defaultValue: "");

            // Preserve the previously shared hostname on every existing device.
            migrationBuilder.Sql("""
                UPDATE "Devices"
                SET "Hostname" = COALESCE(
                    (SELECT "Hostname" FROM "Subscriptions" WHERE "Id" = 1),
                    'wagocloud.azure-devices.net')
                WHERE "Hostname" = '';
                """);

            migrationBuilder.DropTable(
                name: "Subscriptions");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Subscriptions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Hostname = table.Column<string>(type: "TEXT", maxLength: 253, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Subscriptions", x => x.Id);
                });

            migrationBuilder.Sql("""
                INSERT INTO "Subscriptions" ("Id", "Hostname")
                SELECT 1, COALESCE(
                    (SELECT "Hostname" FROM "Devices" WHERE "Hostname" <> '' LIMIT 1),
                    'wagocloud.azure-devices.net');
                """);

            migrationBuilder.DropColumn(
                name: "Hostname",
                table: "Devices");
        }
    }
}

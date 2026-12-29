using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WagoCloudDeviceSimulator.Data.Migrations
{
    /// <inheritdoc />
    public partial class MoveWagoPlcSaasTenantToNodes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TenantId",
                table: "Nodes",
                type: "TEXT",
                maxLength: 128,
                nullable: false,
                defaultValue: "");

            migrationBuilder.Sql("""
                UPDATE "Nodes"
                SET "TenantId" = COALESCE(
                    (SELECT "TenantId"
                     FROM "Devices"
                     WHERE "Devices"."NodeId" = "Nodes"."Id" AND "Devices"."TenantId" <> ''
                     LIMIT 1),
                    '')
                WHERE "Transport" = 'WagoPlcSaas' AND "TenantId" = '';
                """);

            migrationBuilder.DropColumn(
                name: "TenantId",
                table: "Devices");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TenantId",
                table: "Devices",
                type: "TEXT",
                maxLength: 128,
                nullable: false,
                defaultValue: "");

            migrationBuilder.Sql("""
                UPDATE "Devices"
                SET "TenantId" = COALESCE(
                    (SELECT "TenantId"
                     FROM "Nodes"
                     WHERE "Nodes"."Id" = "Devices"."NodeId" AND "Nodes"."Transport" = 'WagoPlcSaas'),
                    '');
                """);

            migrationBuilder.DropColumn(
                name: "TenantId",
                table: "Nodes");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WagoCloudDeviceSimulator.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddServerNodes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Nodes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Transport = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Hostname = table.Column<string>(type: "TEXT", maxLength: 253, nullable: false),
                    MqttPort = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 1883),
                    MqttUseTls = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Nodes", x => x.Id);
                });

            migrationBuilder.Sql("""
                INSERT INTO "Nodes" ("Id", "Transport", "Hostname", "MqttPort", "MqttUseTls")
                SELECT
                    upper(
                        substr(hex(randomblob(4)), 1, 8) || '-' ||
                        substr(hex(randomblob(2)), 1, 4) || '-' ||
                        substr(hex(randomblob(2)), 1, 4) || '-' ||
                        substr(hex(randomblob(2)), 1, 4) || '-' ||
                        hex(randomblob(6))),
                    "Transport",
                    MIN("Hostname"),
                    CASE WHEN "Transport" = 'WagoPlc' THEN "MqttPort" ELSE 1883 END,
                    CASE WHEN "Transport" = 'WagoPlc' AND "MqttUseTls" <> 0 THEN 1 ELSE 0 END
                FROM "Devices"
                WHERE "Transport" IN ('WagoCloud', 'WagoPlc')
                GROUP BY
                    "Transport",
                    lower("Hostname"),
                    CASE WHEN "Transport" = 'WagoPlc' THEN "MqttPort" ELSE 1883 END,
                    CASE WHEN "Transport" = 'WagoPlc' AND "MqttUseTls" <> 0 THEN 1 ELSE 0 END;
                """);

            migrationBuilder.AddColumn<Guid>(
                name: "NodeId",
                table: "Devices",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.Sql("""
                UPDATE "Devices"
                SET "NodeId" = (
                    SELECT "Nodes"."Id"
                    FROM "Nodes"
                    WHERE "Nodes"."Transport" = "Devices"."Transport"
                      AND lower("Nodes"."Hostname") = lower("Devices"."Hostname")
                      AND (
                          "Nodes"."Transport" = 'WagoCloud' OR
                          ("Nodes"."MqttPort" = "Devices"."MqttPort" AND
                           "Nodes"."MqttUseTls" = CASE WHEN "Devices"."MqttUseTls" <> 0 THEN 1 ELSE 0 END))
                    LIMIT 1);
                """);

            migrationBuilder.DropColumn(
                name: "Hostname",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "MqttPort",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "MqttUseTls",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "Transport",
                table: "Devices");

            migrationBuilder.CreateIndex(
                name: "IX_Devices_NodeId",
                table: "Devices",
                column: "NodeId");

            migrationBuilder.AddForeignKey(
                name: "FK_Devices_Nodes_NodeId",
                table: "Devices",
                column: "NodeId",
                principalTable: "Nodes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Transport",
                table: "Devices",
                type: "TEXT",
                maxLength: 32,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Hostname",
                table: "Devices",
                type: "TEXT",
                maxLength: 253,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "MqttPort",
                table: "Devices",
                type: "INTEGER",
                nullable: false,
                defaultValue: 1883);

            migrationBuilder.AddColumn<bool>(
                name: "MqttUseTls",
                table: "Devices",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.Sql("""
                UPDATE "Devices"
                SET "Transport" = (SELECT "Nodes"."Transport" FROM "Nodes" WHERE "Nodes"."Id" = "Devices"."NodeId"),
                    "Hostname" = (SELECT "Nodes"."Hostname" FROM "Nodes" WHERE "Nodes"."Id" = "Devices"."NodeId"),
                    "MqttPort" = (SELECT "Nodes"."MqttPort" FROM "Nodes" WHERE "Nodes"."Id" = "Devices"."NodeId"),
                    "MqttUseTls" = (SELECT "Nodes"."MqttUseTls" FROM "Nodes" WHERE "Nodes"."Id" = "Devices"."NodeId");
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_Devices_Nodes_NodeId",
                table: "Devices");

            migrationBuilder.DropIndex(
                name: "IX_Devices_NodeId",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "NodeId",
                table: "Devices");

            migrationBuilder.DropTable(
                name: "Nodes");
        }
    }
}

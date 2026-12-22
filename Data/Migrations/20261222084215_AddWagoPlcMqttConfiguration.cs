using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WagoCloudDeviceSimulator.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddWagoPlcMqttConfiguration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "MqttPassword",
                table: "Devices",
                type: "TEXT",
                maxLength: 512,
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

            migrationBuilder.AddColumn<string>(
                name: "MqttUsername",
                table: "Devices",
                type: "TEXT",
                maxLength: 256,
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MqttPassword",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "MqttPort",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "MqttUseTls",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "MqttUsername",
                table: "Devices");
        }
    }
}

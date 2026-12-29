using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WagoCloudDeviceSimulator.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemovePlcMqttUsername : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MqttUsername",
                table: "Devices");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "MqttUsername",
                table: "Devices",
                type: "TEXT",
                maxLength: 256,
                nullable: false,
                defaultValue: "");
        }
    }
}

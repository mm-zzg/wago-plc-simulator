using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WagoCloudDeviceSimulator.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemovePreviewTransport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "DELETE FROM Tags WHERE DeviceDefinitionId IN (SELECT Id FROM Devices WHERE Transport = 'Preview');");
            migrationBuilder.Sql("DELETE FROM Devices WHERE Transport = 'Preview';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}

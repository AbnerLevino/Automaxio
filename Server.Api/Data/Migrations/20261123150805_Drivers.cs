using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutomationPlatform.Server.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class Drivers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ApprovedDriverVersion",
                table: "Tickets",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DriverManufacturer",
                table: "Tickets",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DriverName",
                table: "Tickets",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DriverStatus",
                table: "Tickets",
                type: "TEXT",
                maxLength: 32,
                nullable: false,
                defaultValue: "NotRead");   // chamados anteriores não têm o driver registrado

            migrationBuilder.AddColumn<string>(
                name: "DriverVersion",
                table: "Tickets",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "OnlySantaCatarina",
                table: "Tickets",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "PrinterBrand",
                table: "Tickets",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PrinterCategory",
                table: "Tickets",
                type: "TEXT",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PrinterModel",
                table: "Tickets",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Tickets_PrinterCategory",
                table: "Tickets",
                column: "PrinterCategory");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Tickets_PrinterCategory",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "ApprovedDriverVersion",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "DriverManufacturer",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "DriverName",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "DriverStatus",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "DriverVersion",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "OnlySantaCatarina",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "PrinterBrand",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "PrinterCategory",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "PrinterModel",
                table: "Tickets");
        }
    }
}

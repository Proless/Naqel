using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Naqel.Data.Migrations
{
    /// <inheritdoc />
    public partial class TransferWriteMode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Mode",
                table: "Locations");

            migrationBuilder.AddColumn<string>(
                name: "WriteMode",
                table: "Jobs",
                type: "TEXT",
                nullable: false,
                defaultValue: "KeepBoth");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "WriteMode",
                table: "Jobs");

            migrationBuilder.AddColumn<string>(
                name: "Mode",
                table: "Locations",
                type: "TEXT",
                nullable: false,
                defaultValue: "Overwrite");
        }
    }
}

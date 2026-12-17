using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Naqel.Data.Migrations
{
    /// <inheritdoc />
    public partial class JobSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Settings",
                table: "Jobs",
                type: "TEXT",
                nullable: false,
                defaultValue: "{}");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Settings",
                table: "Jobs");
        }
    }
}

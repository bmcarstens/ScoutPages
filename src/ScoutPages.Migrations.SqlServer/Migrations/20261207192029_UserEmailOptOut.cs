using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ScoutPages.Migrations.SqlServer.Migrations
{
    /// <inheritdoc />
    public partial class UserEmailOptOut : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "EmailOptOut",
                table: "AspNetUsers",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EmailOptOut",
                table: "AspNetUsers");
        }
    }
}

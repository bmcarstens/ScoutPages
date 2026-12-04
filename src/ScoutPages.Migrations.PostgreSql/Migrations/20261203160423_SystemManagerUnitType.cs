using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ScoutPages.Migrations.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class SystemManagerUnitType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "OrgType",
                table: "SwimClassifications");

            migrationBuilder.AddColumn<int>(
                name: "UserTypes",
                table: "Roles",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "UserTypes",
                table: "Roles");

            migrationBuilder.AddColumn<int>(
                name: "OrgType",
                table: "SwimClassifications",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }
    }
}

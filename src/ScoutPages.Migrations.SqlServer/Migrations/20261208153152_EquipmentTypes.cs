using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ScoutPages.Migrations.SqlServer.Migrations
{
    /// <inheritdoc />
    public partial class EquipmentTypes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "MemberCheckout",
                table: "Equipment",
                type: "bit",
                nullable: false,
                defaultValue: true); // existing equipment keeps working as before: members can check it out

            migrationBuilder.AddColumn<string>(
                name: "Type",
                table: "Equipment",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MemberCheckout",
                table: "Equipment");

            migrationBuilder.DropColumn(
                name: "Type",
                table: "Equipment");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ScoutPages.Migrations.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class ContactAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ClaimUserId",
                table: "Invitations",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsContactOnly",
                table: "AspNetUsers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // Email confirmation starts with this version: addresses members already had count as confirmed, so their
            // notifications carry on. New and changed addresses are confirmed from the emailed link.
            migrationBuilder.Sql(@"UPDATE ""AspNetUsers"" SET ""EmailConfirmed"" = TRUE WHERE ""Email"" IS NOT NULL AND NOT ""EmailConfirmed"";");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ClaimUserId",
                table: "Invitations");

            migrationBuilder.DropColumn(
                name: "IsContactOnly",
                table: "AspNetUsers");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ScoutPages.Migrations.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class MemberApproval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ApprovedAt",
                table: "AspNetUsers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ApprovedByUserId",
                table: "AspNetUsers",
                type: "integer",
                nullable: true);
        
            // Everyone who registered before approvals existed keeps full access.
            migrationBuilder.Sql(@"UPDATE ""AspNetUsers"" SET ""ApprovedAt"" = ""CreatedAt"" WHERE ""ApprovedAt"" IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ApprovedAt",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "ApprovedByUserId",
                table: "AspNetUsers");
        }
    }
}

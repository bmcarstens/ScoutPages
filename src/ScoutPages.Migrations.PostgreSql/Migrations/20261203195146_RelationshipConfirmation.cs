using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ScoutPages.Migrations.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class RelationshipConfirmation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ConfirmedAt",
                table: "UserRelationships",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RequestedByUserId",
                table: "UserRelationships",
                type: "integer",
                nullable: true);

            // Links made before confirmations existed were created by a User Manager or the member: keep them in force.
            migrationBuilder.Sql(@"UPDATE ""UserRelationships"" SET ""ConfirmedAt"" = ""CreatedAt"" WHERE ""ConfirmedAt"" IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ConfirmedAt",
                table: "UserRelationships");

            migrationBuilder.DropColumn(
                name: "RequestedByUserId",
                table: "UserRelationships");
        }
    }
}

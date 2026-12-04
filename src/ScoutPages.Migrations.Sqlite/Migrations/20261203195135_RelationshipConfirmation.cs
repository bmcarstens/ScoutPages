using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ScoutPages.Migrations.Sqlite.Migrations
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
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RequestedByUserId",
                table: "UserRelationships",
                type: "INTEGER",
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

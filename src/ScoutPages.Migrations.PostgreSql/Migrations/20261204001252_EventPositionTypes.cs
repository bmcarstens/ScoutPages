using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ScoutPages.Migrations.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class EventPositionTypes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "Position",
                table: "EventAssignments",
                newName: "PositionTypeId");

            migrationBuilder.RenameIndex(
                name: "IX_EventAssignments_EventId_Position",
                table: "EventAssignments",
                newName: "IX_EventAssignments_EventId_PositionTypeId");

            migrationBuilder.AddColumn<bool>(
                name: "EquipmentRequired",
                table: "Events",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "EventPositionTypes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Title = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Builtin = table.Column<int>(type: "integer", nullable: true),
                    OrgType = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EventPositionTypes", x => x.Id);
                });

            // Events that already have equipment assigned need it.
            migrationBuilder.Sql(@"UPDATE ""Events"" SET ""EquipmentRequired"" = TRUE WHERE EXISTS (SELECT 1 FROM ""EventEquipment"" x WHERE x.""EventId"" = ""Events"".""Id"");");

            // The built-in event positions (Builtin = the old EventPosition value) plus Grubmaster, then point existing
            // assignments at their rows.
            migrationBuilder.Sql(@"INSERT INTO ""EventPositionTypes"" (""Title"", ""Builtin"", ""OrgType"", ""CreatedAt"", ""IsDeleted"") VALUES
('Senior Patrol Leader', 1, 1, NOW(), FALSE),
('Assistant Senior Patrol Leader', 2, 1, NOW(), FALSE),
('Patrol Leader', 3, 1, NOW(), FALSE),
('Assistant Patrol Leader', 4, 1, NOW(), FALSE),
('Quartermaster', 5, NULL, NOW(), FALSE),
('Event Master', 6, NULL, NOW(), FALSE),
('Health Officer', 7, NULL, NOW(), FALSE),
('Grubmaster', NULL, NULL, NOW(), FALSE);");
            migrationBuilder.Sql(@"UPDATE ""EventAssignments"" SET ""PositionTypeId"" = (SELECT t.""Id"" FROM ""EventPositionTypes"" t WHERE t.""Builtin"" = ""EventAssignments"".""PositionTypeId"");");

            migrationBuilder.CreateIndex(
                name: "IX_EventAssignments_PositionTypeId",
                table: "EventAssignments",
                column: "PositionTypeId");

            migrationBuilder.AddForeignKey(
                name: "FK_EventAssignments_EventPositionTypes_PositionTypeId",
                table: "EventAssignments",
                column: "PositionTypeId",
                principalTable: "EventPositionTypes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_EventAssignments_EventPositionTypes_PositionTypeId",
                table: "EventAssignments");

            migrationBuilder.DropTable(
                name: "EventPositionTypes");

            migrationBuilder.DropIndex(
                name: "IX_EventAssignments_PositionTypeId",
                table: "EventAssignments");

            migrationBuilder.DropColumn(
                name: "EquipmentRequired",
                table: "Events");

            migrationBuilder.RenameColumn(
                name: "PositionTypeId",
                table: "EventAssignments",
                newName: "Position");

            migrationBuilder.RenameIndex(
                name: "IX_EventAssignments_EventId_PositionTypeId",
                table: "EventAssignments",
                newName: "IX_EventAssignments_EventId_Position");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ScoutPages.Migrations.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class HealthFormTypes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "HealthFormTypeId",
                table: "Documents",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "HealthFormTypeId",
                table: "AspNetUsers",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "HealthFormTypes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Title = table.Column<string>(type: "TEXT", maxLength: 150, nullable: false),
                    ShortTitle = table.Column<string>(type: "TEXT", maxLength: 30, nullable: true),
                    Url = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    OrgType = table.Column<int>(type: "INTEGER", nullable: false),
                    Ordinal = table.Column<int>(type: "INTEGER", nullable: false),
                    OrganizationId = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HealthFormTypes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HealthFormTypes_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Documents_HealthFormTypeId",
                table: "Documents",
                column: "HealthFormTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUsers_HealthFormTypeId",
                table: "AspNetUsers",
                column: "HealthFormTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_HealthFormTypes_OrganizationId",
                table: "HealthFormTypes",
                column: "OrganizationId");

            migrationBuilder.AddForeignKey(
                name: "FK_AspNetUsers_HealthFormTypes_HealthFormTypeId",
                table: "AspNetUsers",
                column: "HealthFormTypeId",
                principalTable: "HealthFormTypes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Documents_HealthFormTypes_HealthFormTypeId",
                table: "Documents",
                column: "HealthFormTypeId",
                principalTable: "HealthFormTypes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AspNetUsers_HealthFormTypes_HealthFormTypeId",
                table: "AspNetUsers");

            migrationBuilder.DropForeignKey(
                name: "FK_Documents_HealthFormTypes_HealthFormTypeId",
                table: "Documents");

            migrationBuilder.DropTable(
                name: "HealthFormTypes");

            migrationBuilder.DropIndex(
                name: "IX_Documents_HealthFormTypeId",
                table: "Documents");

            migrationBuilder.DropIndex(
                name: "IX_AspNetUsers_HealthFormTypeId",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "HealthFormTypeId",
                table: "Documents");

            migrationBuilder.DropColumn(
                name: "HealthFormTypeId",
                table: "AspNetUsers");
        }
    }
}

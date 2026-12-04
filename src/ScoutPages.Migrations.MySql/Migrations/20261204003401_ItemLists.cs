using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace ScoutPages.Migrations.MySql.Migrations
{
    /// <inheritdoc />
    public partial class ItemLists : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ListId",
                table: "EventQuestions",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ListItemId",
                table: "EventQuestionOptions",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ItemLists",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    Name = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    IsDeleted = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ItemLists", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "ItemListItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    ListId = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true),
                    Cost = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    IconVersion = table.Column<string>(type: "longtext", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    IsDeleted = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ItemListItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ItemListItems_ItemLists_ListId",
                        column: x => x.ListId,
                        principalTable: "ItemLists",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_EventQuestions_ListId",
                table: "EventQuestions",
                column: "ListId");

            migrationBuilder.CreateIndex(
                name: "IX_EventQuestionOptions_ListItemId",
                table: "EventQuestionOptions",
                column: "ListItemId");

            migrationBuilder.CreateIndex(
                name: "IX_ItemListItems_ListId_SortOrder",
                table: "ItemListItems",
                columns: new[] { "ListId", "SortOrder" });

            migrationBuilder.AddForeignKey(
                name: "FK_EventQuestionOptions_ItemListItems_ListItemId",
                table: "EventQuestionOptions",
                column: "ListItemId",
                principalTable: "ItemListItems",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EventQuestions_ItemLists_ListId",
                table: "EventQuestions",
                column: "ListId",
                principalTable: "ItemLists",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_EventQuestionOptions_ItemListItems_ListItemId",
                table: "EventQuestionOptions");

            migrationBuilder.DropForeignKey(
                name: "FK_EventQuestions_ItemLists_ListId",
                table: "EventQuestions");

            migrationBuilder.DropTable(
                name: "ItemListItems");

            migrationBuilder.DropTable(
                name: "ItemLists");

            migrationBuilder.DropIndex(
                name: "IX_EventQuestions_ListId",
                table: "EventQuestions");

            migrationBuilder.DropIndex(
                name: "IX_EventQuestionOptions_ListItemId",
                table: "EventQuestionOptions");

            migrationBuilder.DropColumn(
                name: "ListId",
                table: "EventQuestions");

            migrationBuilder.DropColumn(
                name: "ListItemId",
                table: "EventQuestionOptions");
        }
    }
}

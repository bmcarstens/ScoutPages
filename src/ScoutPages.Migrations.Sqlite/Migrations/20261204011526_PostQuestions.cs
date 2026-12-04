using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ScoutPages.Migrations.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class PostQuestions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PostQuestions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PostId = table.Column<int>(type: "INTEGER", nullable: false),
                    Text = table.Column<string>(type: "TEXT", nullable: false),
                    Type = table.Column<int>(type: "INTEGER", nullable: false),
                    IsRequired = table.Column<bool>(type: "INTEGER", nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    ChoiceCount = table.Column<int>(type: "INTEGER", nullable: false),
                    ListId = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PostQuestions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PostQuestions_ItemLists_ListId",
                        column: x => x.ListId,
                        principalTable: "ItemLists",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PostQuestions_Posts_PostId",
                        column: x => x.PostId,
                        principalTable: "Posts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PostResponses",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PostId = table.Column<int>(type: "INTEGER", nullable: false),
                    UserId = table.Column<int>(type: "INTEGER", nullable: false),
                    IsCurrent = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PostResponses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PostResponses_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PostResponses_Posts_PostId",
                        column: x => x.PostId,
                        principalTable: "Posts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PostQuestionOptions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    QuestionId = table.Column<int>(type: "INTEGER", nullable: false),
                    Text = table.Column<string>(type: "TEXT", nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    ListItemId = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PostQuestionOptions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PostQuestionOptions_ItemListItems_ListItemId",
                        column: x => x.ListItemId,
                        principalTable: "ItemListItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PostQuestionOptions_PostQuestions_QuestionId",
                        column: x => x.QuestionId,
                        principalTable: "PostQuestions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PostAnswers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ResponseId = table.Column<int>(type: "INTEGER", nullable: false),
                    QuestionId = table.Column<int>(type: "INTEGER", nullable: false),
                    BoolValue = table.Column<bool>(type: "INTEGER", nullable: true),
                    OptionId = table.Column<int>(type: "INTEGER", nullable: true),
                    Rank = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PostAnswers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PostAnswers_PostQuestionOptions_OptionId",
                        column: x => x.OptionId,
                        principalTable: "PostQuestionOptions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PostAnswers_PostQuestions_QuestionId",
                        column: x => x.QuestionId,
                        principalTable: "PostQuestions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PostAnswers_PostResponses_ResponseId",
                        column: x => x.ResponseId,
                        principalTable: "PostResponses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PostAnswers_OptionId",
                table: "PostAnswers",
                column: "OptionId");

            migrationBuilder.CreateIndex(
                name: "IX_PostAnswers_QuestionId",
                table: "PostAnswers",
                column: "QuestionId");

            migrationBuilder.CreateIndex(
                name: "IX_PostAnswers_ResponseId",
                table: "PostAnswers",
                column: "ResponseId");

            migrationBuilder.CreateIndex(
                name: "IX_PostQuestionOptions_ListItemId",
                table: "PostQuestionOptions",
                column: "ListItemId");

            migrationBuilder.CreateIndex(
                name: "IX_PostQuestionOptions_QuestionId",
                table: "PostQuestionOptions",
                column: "QuestionId");

            migrationBuilder.CreateIndex(
                name: "IX_PostQuestions_ListId",
                table: "PostQuestions",
                column: "ListId");

            migrationBuilder.CreateIndex(
                name: "IX_PostQuestions_PostId",
                table: "PostQuestions",
                column: "PostId");

            migrationBuilder.CreateIndex(
                name: "IX_PostResponses_PostId_UserId_IsCurrent",
                table: "PostResponses",
                columns: new[] { "PostId", "UserId", "IsCurrent" });

            migrationBuilder.CreateIndex(
                name: "IX_PostResponses_UserId",
                table: "PostResponses",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PostAnswers");

            migrationBuilder.DropTable(
                name: "PostQuestionOptions");

            migrationBuilder.DropTable(
                name: "PostResponses");

            migrationBuilder.DropTable(
                name: "PostQuestions");
        }
    }
}

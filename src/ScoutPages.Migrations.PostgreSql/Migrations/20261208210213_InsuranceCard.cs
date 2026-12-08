using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ScoutPages.Migrations.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class InsuranceCard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "InsuranceDocumentId",
                table: "AspNetUsers",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUsers_InsuranceDocumentId",
                table: "AspNetUsers",
                column: "InsuranceDocumentId");

            migrationBuilder.AddForeignKey(
                name: "FK_AspNetUsers_Documents_InsuranceDocumentId",
                table: "AspNetUsers",
                column: "InsuranceDocumentId",
                principalTable: "Documents",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AspNetUsers_Documents_InsuranceDocumentId",
                table: "AspNetUsers");

            migrationBuilder.DropIndex(
                name: "IX_AspNetUsers_InsuranceDocumentId",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "InsuranceDocumentId",
                table: "AspNetUsers");
        }
    }
}

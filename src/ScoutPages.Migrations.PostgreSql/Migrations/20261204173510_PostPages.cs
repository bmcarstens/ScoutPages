using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ScoutPages.Migrations.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class PostPages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Posts_OrganizationId",
                table: "Posts");

            migrationBuilder.AddColumn<bool>(
                name: "IsPage",
                table: "Posts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "PageSlug",
                table: "Posts",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Posts_OrganizationId_PageSlug",
                table: "Posts",
                columns: new[] { "OrganizationId", "PageSlug" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Posts_OrganizationId_PageSlug",
                table: "Posts");

            migrationBuilder.DropColumn(
                name: "IsPage",
                table: "Posts");

            migrationBuilder.DropColumn(
                name: "PageSlug",
                table: "Posts");

            migrationBuilder.CreateIndex(
                name: "IX_Posts_OrganizationId",
                table: "Posts",
                column: "OrganizationId");
        }
    }
}

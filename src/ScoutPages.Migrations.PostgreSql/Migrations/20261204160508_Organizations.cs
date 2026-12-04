using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ScoutPages.Migrations.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class Organizations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "PK_SiteSettings",
                table: "SiteSettings");

            migrationBuilder.DropIndex(
                name: "UserNameIndex",
                table: "AspNetUsers");

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "UserRoleAssignments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "UserRelationships",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "UserPositions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "UserAwards",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "Units",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "SwimClassifications",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "SiteSettings",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "Roles",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "Ranks",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "Posts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "PostRsvps",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "PostResponses",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "PostQuestions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "PostQuestionOptions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "PostDocuments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "PostAnswers",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "Positions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "ItemLists",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "ItemListItems",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "Invitations",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "Icons",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "EventUnits",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "Events",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "EventRsvps",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "EventRsvpDocuments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "EventQuestions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "EventQuestionResponses",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "EventQuestionOptions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "EventPositionTypes",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "EventMessages",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "EventMessagePhotos",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "EventEquipment",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "EventDocuments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "EventCosts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "EventAssignments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "EquipmentCheckouts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "Equipment",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "DocumentSharedWith",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "Documents",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "Channels",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "ChannelMessages",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "ChannelMessagePhotos",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "ChannelMessageDocuments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "ChannelMembers",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "Awards",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "AuditLogs",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "AspNetUsers",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddPrimaryKey(
                name: "PK_SiteSettings",
                table: "SiteSettings",
                columns: new[] { "OrganizationId", "Key" });

            migrationBuilder.CreateTable(
                name: "Organizations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Slug = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    UnitType = table.Column<int>(type: "integer", nullable: false),
                    IsSystemAdmin = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Organizations", x => x.Id);
                });

            // Units: a site that already has accounts becomes the first unit (its name and type come from SITE_NAME and
            // UNIT_TYPE at startup), and every existing row belongs to it. A site with no accounts yet has only seed rows,
            // which are cleared: each unit gets its own when it's set up.
            migrationBuilder.Sql(@"INSERT INTO ""Organizations"" (""Slug"", ""Name"", ""UnitType"", ""IsSystemAdmin"", ""CreatedAt"") SELECT 'unit', '', 0, FALSE, NOW() WHERE EXISTS (SELECT 1 FROM ""AspNetUsers"");");
            foreach (var table in new[] { "UserRoleAssignments", "UserRelationships", "UserPositions", "UserAwards", "Units", "SwimClassifications", "SiteSettings", "Roles", "Ranks", "Posts", "PostRsvps", "PostResponses", "PostQuestions", "PostQuestionOptions", "PostDocuments", "PostAnswers", "Positions", "ItemLists", "ItemListItems", "Invitations", "Icons", "EventUnits", "Events", "EventRsvps", "EventRsvpDocuments", "EventQuestions", "EventQuestionResponses", "EventQuestionOptions", "EventPositionTypes", "EventMessages", "EventMessagePhotos", "EventEquipment", "EventDocuments", "EventCosts", "EventAssignments", "EquipmentCheckouts", "Equipment", "DocumentSharedWith", "Documents", "Channels", "ChannelMessages", "ChannelMessagePhotos", "ChannelMessageDocuments", "ChannelMembers", "Awards", "AuditLogs", "AspNetUsers" })
            {
                migrationBuilder.Sql($@"UPDATE ""{table}"" SET ""OrganizationId"" = (SELECT MIN(""Id"") FROM ""Organizations"") WHERE EXISTS (SELECT 1 FROM ""Organizations"");");
            }
            foreach (var table in new[] { "AuditLogs", "SiteSettings", "Icons", "ItemListItems", "ItemLists", "EventPositionTypes", "Positions", "Ranks", "Awards", "Roles", "SwimClassifications", "Units", "UserRoleAssignments", "UserRelationships", "UserPositions", "UserAwards", "Posts", "PostRsvps", "PostResponses", "PostQuestions", "PostQuestionOptions", "PostDocuments", "PostAnswers", "Invitations", "EventUnits", "Events", "EventRsvps", "EventRsvpDocuments", "EventQuestions", "EventQuestionResponses", "EventQuestionOptions", "EventMessages", "EventMessagePhotos", "EventEquipment", "EventDocuments", "EventCosts", "EventAssignments", "EquipmentCheckouts", "Equipment", "DocumentSharedWith", "Documents", "Channels", "ChannelMessages", "ChannelMessagePhotos", "ChannelMessageDocuments", "ChannelMembers", "AspNetUsers" })
                migrationBuilder.Sql($@"DELETE FROM ""{table}"" WHERE ""OrganizationId"" = 0;");

            migrationBuilder.CreateIndex(
                name: "IX_UserRoleAssignments_OrganizationId",
                table: "UserRoleAssignments",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_UserRelationships_OrganizationId",
                table: "UserRelationships",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_UserPositions_OrganizationId",
                table: "UserPositions",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_UserAwards_OrganizationId",
                table: "UserAwards",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_Units_OrganizationId",
                table: "Units",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_SwimClassifications_OrganizationId",
                table: "SwimClassifications",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_Roles_OrganizationId",
                table: "Roles",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_Ranks_OrganizationId",
                table: "Ranks",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_Posts_OrganizationId",
                table: "Posts",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_PostRsvps_OrganizationId",
                table: "PostRsvps",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_PostResponses_OrganizationId",
                table: "PostResponses",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_PostQuestions_OrganizationId",
                table: "PostQuestions",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_PostQuestionOptions_OrganizationId",
                table: "PostQuestionOptions",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_PostDocuments_OrganizationId",
                table: "PostDocuments",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_PostAnswers_OrganizationId",
                table: "PostAnswers",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_Positions_OrganizationId",
                table: "Positions",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_ItemLists_OrganizationId",
                table: "ItemLists",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_ItemListItems_OrganizationId",
                table: "ItemListItems",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_Invitations_OrganizationId",
                table: "Invitations",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_Icons_OrganizationId",
                table: "Icons",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_EventUnits_OrganizationId",
                table: "EventUnits",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_Events_OrganizationId",
                table: "Events",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_EventRsvps_OrganizationId",
                table: "EventRsvps",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_EventRsvpDocuments_OrganizationId",
                table: "EventRsvpDocuments",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_EventQuestions_OrganizationId",
                table: "EventQuestions",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_EventQuestionResponses_OrganizationId",
                table: "EventQuestionResponses",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_EventQuestionOptions_OrganizationId",
                table: "EventQuestionOptions",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_EventPositionTypes_OrganizationId",
                table: "EventPositionTypes",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_EventMessages_OrganizationId",
                table: "EventMessages",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_EventMessagePhotos_OrganizationId",
                table: "EventMessagePhotos",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_EventEquipment_OrganizationId",
                table: "EventEquipment",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_EventDocuments_OrganizationId",
                table: "EventDocuments",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_EventCosts_OrganizationId",
                table: "EventCosts",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_EventAssignments_OrganizationId",
                table: "EventAssignments",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_EquipmentCheckouts_OrganizationId",
                table: "EquipmentCheckouts",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_Equipment_OrganizationId",
                table: "Equipment",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentSharedWith_OrganizationId",
                table: "DocumentSharedWith",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_Documents_OrganizationId",
                table: "Documents",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_Channels_OrganizationId",
                table: "Channels",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_ChannelMessages_OrganizationId",
                table: "ChannelMessages",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_ChannelMessagePhotos_OrganizationId",
                table: "ChannelMessagePhotos",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_ChannelMessageDocuments_OrganizationId",
                table: "ChannelMessageDocuments",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_ChannelMembers_OrganizationId",
                table: "ChannelMembers",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_Awards_OrganizationId",
                table: "Awards",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogs_OrganizationId",
                table: "AuditLogs",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUsers_OrganizationId_NormalizedUserName",
                table: "AspNetUsers",
                columns: new[] { "OrganizationId", "NormalizedUserName" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UserNameIndex",
                table: "AspNetUsers",
                column: "NormalizedUserName");

            migrationBuilder.CreateIndex(
                name: "IX_Organizations_Slug",
                table: "Organizations",
                column: "Slug",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_AspNetUsers_Organizations_OrganizationId",
                table: "AspNetUsers",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_AuditLogs_Organizations_OrganizationId",
                table: "AuditLogs",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Awards_Organizations_OrganizationId",
                table: "Awards",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ChannelMembers_Organizations_OrganizationId",
                table: "ChannelMembers",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ChannelMessageDocuments_Organizations_OrganizationId",
                table: "ChannelMessageDocuments",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ChannelMessagePhotos_Organizations_OrganizationId",
                table: "ChannelMessagePhotos",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ChannelMessages_Organizations_OrganizationId",
                table: "ChannelMessages",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Channels_Organizations_OrganizationId",
                table: "Channels",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Documents_Organizations_OrganizationId",
                table: "Documents",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_DocumentSharedWith_Organizations_OrganizationId",
                table: "DocumentSharedWith",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Equipment_Organizations_OrganizationId",
                table: "Equipment",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EquipmentCheckouts_Organizations_OrganizationId",
                table: "EquipmentCheckouts",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EventAssignments_Organizations_OrganizationId",
                table: "EventAssignments",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EventCosts_Organizations_OrganizationId",
                table: "EventCosts",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EventDocuments_Organizations_OrganizationId",
                table: "EventDocuments",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EventEquipment_Organizations_OrganizationId",
                table: "EventEquipment",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EventMessagePhotos_Organizations_OrganizationId",
                table: "EventMessagePhotos",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EventMessages_Organizations_OrganizationId",
                table: "EventMessages",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EventPositionTypes_Organizations_OrganizationId",
                table: "EventPositionTypes",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EventQuestionOptions_Organizations_OrganizationId",
                table: "EventQuestionOptions",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EventQuestionResponses_Organizations_OrganizationId",
                table: "EventQuestionResponses",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EventQuestions_Organizations_OrganizationId",
                table: "EventQuestions",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EventRsvpDocuments_Organizations_OrganizationId",
                table: "EventRsvpDocuments",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EventRsvps_Organizations_OrganizationId",
                table: "EventRsvps",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Events_Organizations_OrganizationId",
                table: "Events",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EventUnits_Organizations_OrganizationId",
                table: "EventUnits",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Icons_Organizations_OrganizationId",
                table: "Icons",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Invitations_Organizations_OrganizationId",
                table: "Invitations",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ItemListItems_Organizations_OrganizationId",
                table: "ItemListItems",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ItemLists_Organizations_OrganizationId",
                table: "ItemLists",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Positions_Organizations_OrganizationId",
                table: "Positions",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PostAnswers_Organizations_OrganizationId",
                table: "PostAnswers",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PostDocuments_Organizations_OrganizationId",
                table: "PostDocuments",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PostQuestionOptions_Organizations_OrganizationId",
                table: "PostQuestionOptions",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PostQuestions_Organizations_OrganizationId",
                table: "PostQuestions",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PostResponses_Organizations_OrganizationId",
                table: "PostResponses",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PostRsvps_Organizations_OrganizationId",
                table: "PostRsvps",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Posts_Organizations_OrganizationId",
                table: "Posts",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Ranks_Organizations_OrganizationId",
                table: "Ranks",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Roles_Organizations_OrganizationId",
                table: "Roles",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SiteSettings_Organizations_OrganizationId",
                table: "SiteSettings",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SwimClassifications_Organizations_OrganizationId",
                table: "SwimClassifications",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Units_Organizations_OrganizationId",
                table: "Units",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_UserAwards_Organizations_OrganizationId",
                table: "UserAwards",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_UserPositions_Organizations_OrganizationId",
                table: "UserPositions",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_UserRelationships_Organizations_OrganizationId",
                table: "UserRelationships",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_UserRoleAssignments_Organizations_OrganizationId",
                table: "UserRoleAssignments",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AspNetUsers_Organizations_OrganizationId",
                table: "AspNetUsers");

            migrationBuilder.DropForeignKey(
                name: "FK_AuditLogs_Organizations_OrganizationId",
                table: "AuditLogs");

            migrationBuilder.DropForeignKey(
                name: "FK_Awards_Organizations_OrganizationId",
                table: "Awards");

            migrationBuilder.DropForeignKey(
                name: "FK_ChannelMembers_Organizations_OrganizationId",
                table: "ChannelMembers");

            migrationBuilder.DropForeignKey(
                name: "FK_ChannelMessageDocuments_Organizations_OrganizationId",
                table: "ChannelMessageDocuments");

            migrationBuilder.DropForeignKey(
                name: "FK_ChannelMessagePhotos_Organizations_OrganizationId",
                table: "ChannelMessagePhotos");

            migrationBuilder.DropForeignKey(
                name: "FK_ChannelMessages_Organizations_OrganizationId",
                table: "ChannelMessages");

            migrationBuilder.DropForeignKey(
                name: "FK_Channels_Organizations_OrganizationId",
                table: "Channels");

            migrationBuilder.DropForeignKey(
                name: "FK_Documents_Organizations_OrganizationId",
                table: "Documents");

            migrationBuilder.DropForeignKey(
                name: "FK_DocumentSharedWith_Organizations_OrganizationId",
                table: "DocumentSharedWith");

            migrationBuilder.DropForeignKey(
                name: "FK_Equipment_Organizations_OrganizationId",
                table: "Equipment");

            migrationBuilder.DropForeignKey(
                name: "FK_EquipmentCheckouts_Organizations_OrganizationId",
                table: "EquipmentCheckouts");

            migrationBuilder.DropForeignKey(
                name: "FK_EventAssignments_Organizations_OrganizationId",
                table: "EventAssignments");

            migrationBuilder.DropForeignKey(
                name: "FK_EventCosts_Organizations_OrganizationId",
                table: "EventCosts");

            migrationBuilder.DropForeignKey(
                name: "FK_EventDocuments_Organizations_OrganizationId",
                table: "EventDocuments");

            migrationBuilder.DropForeignKey(
                name: "FK_EventEquipment_Organizations_OrganizationId",
                table: "EventEquipment");

            migrationBuilder.DropForeignKey(
                name: "FK_EventMessagePhotos_Organizations_OrganizationId",
                table: "EventMessagePhotos");

            migrationBuilder.DropForeignKey(
                name: "FK_EventMessages_Organizations_OrganizationId",
                table: "EventMessages");

            migrationBuilder.DropForeignKey(
                name: "FK_EventPositionTypes_Organizations_OrganizationId",
                table: "EventPositionTypes");

            migrationBuilder.DropForeignKey(
                name: "FK_EventQuestionOptions_Organizations_OrganizationId",
                table: "EventQuestionOptions");

            migrationBuilder.DropForeignKey(
                name: "FK_EventQuestionResponses_Organizations_OrganizationId",
                table: "EventQuestionResponses");

            migrationBuilder.DropForeignKey(
                name: "FK_EventQuestions_Organizations_OrganizationId",
                table: "EventQuestions");

            migrationBuilder.DropForeignKey(
                name: "FK_EventRsvpDocuments_Organizations_OrganizationId",
                table: "EventRsvpDocuments");

            migrationBuilder.DropForeignKey(
                name: "FK_EventRsvps_Organizations_OrganizationId",
                table: "EventRsvps");

            migrationBuilder.DropForeignKey(
                name: "FK_Events_Organizations_OrganizationId",
                table: "Events");

            migrationBuilder.DropForeignKey(
                name: "FK_EventUnits_Organizations_OrganizationId",
                table: "EventUnits");

            migrationBuilder.DropForeignKey(
                name: "FK_Icons_Organizations_OrganizationId",
                table: "Icons");

            migrationBuilder.DropForeignKey(
                name: "FK_Invitations_Organizations_OrganizationId",
                table: "Invitations");

            migrationBuilder.DropForeignKey(
                name: "FK_ItemListItems_Organizations_OrganizationId",
                table: "ItemListItems");

            migrationBuilder.DropForeignKey(
                name: "FK_ItemLists_Organizations_OrganizationId",
                table: "ItemLists");

            migrationBuilder.DropForeignKey(
                name: "FK_Positions_Organizations_OrganizationId",
                table: "Positions");

            migrationBuilder.DropForeignKey(
                name: "FK_PostAnswers_Organizations_OrganizationId",
                table: "PostAnswers");

            migrationBuilder.DropForeignKey(
                name: "FK_PostDocuments_Organizations_OrganizationId",
                table: "PostDocuments");

            migrationBuilder.DropForeignKey(
                name: "FK_PostQuestionOptions_Organizations_OrganizationId",
                table: "PostQuestionOptions");

            migrationBuilder.DropForeignKey(
                name: "FK_PostQuestions_Organizations_OrganizationId",
                table: "PostQuestions");

            migrationBuilder.DropForeignKey(
                name: "FK_PostResponses_Organizations_OrganizationId",
                table: "PostResponses");

            migrationBuilder.DropForeignKey(
                name: "FK_PostRsvps_Organizations_OrganizationId",
                table: "PostRsvps");

            migrationBuilder.DropForeignKey(
                name: "FK_Posts_Organizations_OrganizationId",
                table: "Posts");

            migrationBuilder.DropForeignKey(
                name: "FK_Ranks_Organizations_OrganizationId",
                table: "Ranks");

            migrationBuilder.DropForeignKey(
                name: "FK_Roles_Organizations_OrganizationId",
                table: "Roles");

            migrationBuilder.DropForeignKey(
                name: "FK_SiteSettings_Organizations_OrganizationId",
                table: "SiteSettings");

            migrationBuilder.DropForeignKey(
                name: "FK_SwimClassifications_Organizations_OrganizationId",
                table: "SwimClassifications");

            migrationBuilder.DropForeignKey(
                name: "FK_Units_Organizations_OrganizationId",
                table: "Units");

            migrationBuilder.DropForeignKey(
                name: "FK_UserAwards_Organizations_OrganizationId",
                table: "UserAwards");

            migrationBuilder.DropForeignKey(
                name: "FK_UserPositions_Organizations_OrganizationId",
                table: "UserPositions");

            migrationBuilder.DropForeignKey(
                name: "FK_UserRelationships_Organizations_OrganizationId",
                table: "UserRelationships");

            migrationBuilder.DropForeignKey(
                name: "FK_UserRoleAssignments_Organizations_OrganizationId",
                table: "UserRoleAssignments");

            migrationBuilder.DropTable(
                name: "Organizations");

            migrationBuilder.DropIndex(
                name: "IX_UserRoleAssignments_OrganizationId",
                table: "UserRoleAssignments");

            migrationBuilder.DropIndex(
                name: "IX_UserRelationships_OrganizationId",
                table: "UserRelationships");

            migrationBuilder.DropIndex(
                name: "IX_UserPositions_OrganizationId",
                table: "UserPositions");

            migrationBuilder.DropIndex(
                name: "IX_UserAwards_OrganizationId",
                table: "UserAwards");

            migrationBuilder.DropIndex(
                name: "IX_Units_OrganizationId",
                table: "Units");

            migrationBuilder.DropIndex(
                name: "IX_SwimClassifications_OrganizationId",
                table: "SwimClassifications");

            migrationBuilder.DropPrimaryKey(
                name: "PK_SiteSettings",
                table: "SiteSettings");

            migrationBuilder.DropIndex(
                name: "IX_Roles_OrganizationId",
                table: "Roles");

            migrationBuilder.DropIndex(
                name: "IX_Ranks_OrganizationId",
                table: "Ranks");

            migrationBuilder.DropIndex(
                name: "IX_Posts_OrganizationId",
                table: "Posts");

            migrationBuilder.DropIndex(
                name: "IX_PostRsvps_OrganizationId",
                table: "PostRsvps");

            migrationBuilder.DropIndex(
                name: "IX_PostResponses_OrganizationId",
                table: "PostResponses");

            migrationBuilder.DropIndex(
                name: "IX_PostQuestions_OrganizationId",
                table: "PostQuestions");

            migrationBuilder.DropIndex(
                name: "IX_PostQuestionOptions_OrganizationId",
                table: "PostQuestionOptions");

            migrationBuilder.DropIndex(
                name: "IX_PostDocuments_OrganizationId",
                table: "PostDocuments");

            migrationBuilder.DropIndex(
                name: "IX_PostAnswers_OrganizationId",
                table: "PostAnswers");

            migrationBuilder.DropIndex(
                name: "IX_Positions_OrganizationId",
                table: "Positions");

            migrationBuilder.DropIndex(
                name: "IX_ItemLists_OrganizationId",
                table: "ItemLists");

            migrationBuilder.DropIndex(
                name: "IX_ItemListItems_OrganizationId",
                table: "ItemListItems");

            migrationBuilder.DropIndex(
                name: "IX_Invitations_OrganizationId",
                table: "Invitations");

            migrationBuilder.DropIndex(
                name: "IX_Icons_OrganizationId",
                table: "Icons");

            migrationBuilder.DropIndex(
                name: "IX_EventUnits_OrganizationId",
                table: "EventUnits");

            migrationBuilder.DropIndex(
                name: "IX_Events_OrganizationId",
                table: "Events");

            migrationBuilder.DropIndex(
                name: "IX_EventRsvps_OrganizationId",
                table: "EventRsvps");

            migrationBuilder.DropIndex(
                name: "IX_EventRsvpDocuments_OrganizationId",
                table: "EventRsvpDocuments");

            migrationBuilder.DropIndex(
                name: "IX_EventQuestions_OrganizationId",
                table: "EventQuestions");

            migrationBuilder.DropIndex(
                name: "IX_EventQuestionResponses_OrganizationId",
                table: "EventQuestionResponses");

            migrationBuilder.DropIndex(
                name: "IX_EventQuestionOptions_OrganizationId",
                table: "EventQuestionOptions");

            migrationBuilder.DropIndex(
                name: "IX_EventPositionTypes_OrganizationId",
                table: "EventPositionTypes");

            migrationBuilder.DropIndex(
                name: "IX_EventMessages_OrganizationId",
                table: "EventMessages");

            migrationBuilder.DropIndex(
                name: "IX_EventMessagePhotos_OrganizationId",
                table: "EventMessagePhotos");

            migrationBuilder.DropIndex(
                name: "IX_EventEquipment_OrganizationId",
                table: "EventEquipment");

            migrationBuilder.DropIndex(
                name: "IX_EventDocuments_OrganizationId",
                table: "EventDocuments");

            migrationBuilder.DropIndex(
                name: "IX_EventCosts_OrganizationId",
                table: "EventCosts");

            migrationBuilder.DropIndex(
                name: "IX_EventAssignments_OrganizationId",
                table: "EventAssignments");

            migrationBuilder.DropIndex(
                name: "IX_EquipmentCheckouts_OrganizationId",
                table: "EquipmentCheckouts");

            migrationBuilder.DropIndex(
                name: "IX_Equipment_OrganizationId",
                table: "Equipment");

            migrationBuilder.DropIndex(
                name: "IX_DocumentSharedWith_OrganizationId",
                table: "DocumentSharedWith");

            migrationBuilder.DropIndex(
                name: "IX_Documents_OrganizationId",
                table: "Documents");

            migrationBuilder.DropIndex(
                name: "IX_Channels_OrganizationId",
                table: "Channels");

            migrationBuilder.DropIndex(
                name: "IX_ChannelMessages_OrganizationId",
                table: "ChannelMessages");

            migrationBuilder.DropIndex(
                name: "IX_ChannelMessagePhotos_OrganizationId",
                table: "ChannelMessagePhotos");

            migrationBuilder.DropIndex(
                name: "IX_ChannelMessageDocuments_OrganizationId",
                table: "ChannelMessageDocuments");

            migrationBuilder.DropIndex(
                name: "IX_ChannelMembers_OrganizationId",
                table: "ChannelMembers");

            migrationBuilder.DropIndex(
                name: "IX_Awards_OrganizationId",
                table: "Awards");

            migrationBuilder.DropIndex(
                name: "IX_AuditLogs_OrganizationId",
                table: "AuditLogs");

            migrationBuilder.DropIndex(
                name: "IX_AspNetUsers_OrganizationId_NormalizedUserName",
                table: "AspNetUsers");

            migrationBuilder.DropIndex(
                name: "UserNameIndex",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "UserRoleAssignments");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "UserRelationships");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "UserPositions");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "UserAwards");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "Units");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "SwimClassifications");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "Roles");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "Ranks");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "Posts");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "PostRsvps");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "PostResponses");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "PostQuestions");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "PostQuestionOptions");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "PostDocuments");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "PostAnswers");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "Positions");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "ItemLists");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "ItemListItems");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "Invitations");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "Icons");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "EventUnits");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "EventRsvps");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "EventRsvpDocuments");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "EventQuestions");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "EventQuestionResponses");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "EventQuestionOptions");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "EventPositionTypes");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "EventMessages");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "EventMessagePhotos");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "EventEquipment");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "EventDocuments");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "EventCosts");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "EventAssignments");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "EquipmentCheckouts");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "Equipment");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "DocumentSharedWith");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "Documents");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "Channels");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "ChannelMessages");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "ChannelMessagePhotos");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "ChannelMessageDocuments");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "ChannelMembers");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "Awards");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "AuditLogs");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "AspNetUsers");

            migrationBuilder.AddPrimaryKey(
                name: "PK_SiteSettings",
                table: "SiteSettings",
                column: "Key");

            migrationBuilder.CreateIndex(
                name: "UserNameIndex",
                table: "AspNetUsers",
                column: "NormalizedUserName",
                unique: true);
        }
    }
}

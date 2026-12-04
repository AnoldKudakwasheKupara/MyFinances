using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MyFinances.Migrations
{
    /// <inheritdoc />
    public partial class HouseholdSharing : Migration
    {
        /// <inheritdoc />
        /// <summary>
        /// Phase 9: household sharing. Additive only: a new table, and
        /// columns that default to what everything was before (lines and
        /// goals Private, habit limits not shared), so nothing is shared
        /// until the owner shares it and older apps keep syncing.
        /// </summary>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ShareHabitLimits",
                table: "UserSettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Visibility",
                table: "SavingsGoals",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "Private");

            migrationBuilder.AddColumn<bool>(
                name: "IsPrivateAllowance",
                table: "PlanLines",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Visibility",
                table: "PlanLines",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "Private");

            migrationBuilder.AddColumn<DateTime>(
                name: "LimitSetAt",
                table: "Categories",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "HouseholdShares",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    PartnerUserId = table.Column<int>(type: "integer", nullable: true),
                    InviteEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    TokenExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    MemberId = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    AcceptedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    EndedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HouseholdShares", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HouseholdShares_AspNetUsers_PartnerUserId",
                        column: x => x.PartnerUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_HouseholdShares_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_HouseholdShares_HouseholdMembers_MemberId",
                        column: x => x.MemberId,
                        principalTable: "HouseholdMembers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_HouseholdShares_MemberId",
                table: "HouseholdShares",
                column: "MemberId");

            migrationBuilder.CreateIndex(
                name: "IX_HouseholdShares_PartnerUserId_Status",
                table: "HouseholdShares",
                columns: new[] { "PartnerUserId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_HouseholdShares_TokenHash",
                table: "HouseholdShares",
                column: "TokenHash",
                unique: true,
                filter: "\"TokenHash\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_HouseholdShares_UserId_Status",
                table: "HouseholdShares",
                columns: new[] { "UserId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "HouseholdShares");

            migrationBuilder.DropColumn(
                name: "ShareHabitLimits",
                table: "UserSettings");

            migrationBuilder.DropColumn(
                name: "Visibility",
                table: "SavingsGoals");

            migrationBuilder.DropColumn(
                name: "IsPrivateAllowance",
                table: "PlanLines");

            migrationBuilder.DropColumn(
                name: "Visibility",
                table: "PlanLines");

            migrationBuilder.DropColumn(
                name: "LimitSetAt",
                table: "Categories");
        }
    }
}

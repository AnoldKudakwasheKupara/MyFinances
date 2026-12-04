using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MyFinances.Migrations
{
    /// <inheritdoc />
    public partial class HouseholdAndHabits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SpenderId",
                table: "Transactions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsHabit",
                table: "Categories",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "MonthlyLimit",
                table: "Categories",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "HouseholdMembers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HouseholdMembers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HouseholdMembers_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_SpenderId",
                table: "Transactions",
                column: "SpenderId");

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_UserId_SpenderId",
                table: "Transactions",
                columns: new[] { "UserId", "SpenderId" });

            migrationBuilder.CreateIndex(
                name: "IX_HouseholdMembers_UserId_Role",
                table: "HouseholdMembers",
                columns: new[] { "UserId", "Role" },
                unique: true,
                filter: "\"Role\" = 'AccountHolder'");

            migrationBuilder.AddForeignKey(
                name: "FK_Transactions_HouseholdMembers_SpenderId",
                table: "Transactions",
                column: "SpenderId",
                principalTable: "HouseholdMembers",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            // Everyone already here gets their account holder, named from
            // their profile (or "Me"). Past expenses keep no spender: they
            // were not recorded, and nobody is assumed.
            migrationBuilder.Sql("""
                INSERT INTO "HouseholdMembers" ("UserId", "Name", "Role", "IsActive", "CreatedAt", "UpdatedAt")
                SELECT
                    u."Id",
                    COALESCE(NULLIF(left(regexp_replace(btrim(COALESCE(u."FullName", '')), '\s+', ' ', 'g'), 100), ''), 'Me'),
                    'AccountHolder',
                    TRUE,
                    now() AT TIME ZONE 'utc',
                    now() AT TIME ZONE 'utc'
                FROM "AspNetUsers" u
                WHERE NOT EXISTS (
                    SELECT 1 FROM "HouseholdMembers" m
                    WHERE m."UserId" = u."Id" AND m."Role" = 'AccountHolder');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Transactions_HouseholdMembers_SpenderId",
                table: "Transactions");

            migrationBuilder.DropTable(
                name: "HouseholdMembers");

            migrationBuilder.DropIndex(
                name: "IX_Transactions_SpenderId",
                table: "Transactions");

            migrationBuilder.DropIndex(
                name: "IX_Transactions_UserId_SpenderId",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "SpenderId",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "IsHabit",
                table: "Categories");

            migrationBuilder.DropColumn(
                name: "MonthlyLimit",
                table: "Categories");
        }
    }
}

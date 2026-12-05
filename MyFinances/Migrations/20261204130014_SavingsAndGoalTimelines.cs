using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MyFinances.Migrations
{
    /// <inheritdoc />
    public partial class SavingsAndGoalTimelines : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CoverMonths",
                table: "SavingsGoals",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "DueDate",
                table: "SavingsGoals",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "SavingsGoals",
                type: "character varying(12)",
                maxLength: 12,
                nullable: false,
                defaultValue: "Standard");

            migrationBuilder.AddColumn<int>(
                name: "Order",
                table: "SavingsGoals",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ReviewedOn",
                table: "SavingsGoals",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BillPaymentId",
                table: "GoalContributions",
                type: "integer",
                nullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "CategoryId",
                table: "Bills",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<int>(
                name: "GoalId",
                table: "Bills",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "GoalTargetChanges",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    GoalId = table.Column<int>(type: "integer", nullable: false),
                    ChangedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    OldTarget = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    NewTarget = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    OldDate = table.Column<DateOnly>(type: "date", nullable: true),
                    NewDate = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GoalTargetChanges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GoalTargetChanges_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_GoalTargetChanges_SavingsGoals_GoalId",
                        column: x => x.GoalId,
                        principalTable: "SavingsGoals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "IncomeAllocations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    CycleStart = table.Column<DateOnly>(type: "date", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    GoalContributionId = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IncomeAllocations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_IncomeAllocations_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_IncomeAllocations_GoalContributions_GoalContributionId",
                        column: x => x.GoalContributionId,
                        principalTable: "GoalContributions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GoalContributions_BillPaymentId",
                table: "GoalContributions",
                column: "BillPaymentId");

            migrationBuilder.CreateIndex(
                name: "IX_Bills_GoalId",
                table: "Bills",
                column: "GoalId");

            migrationBuilder.CreateIndex(
                name: "IX_GoalTargetChanges_GoalId",
                table: "GoalTargetChanges",
                column: "GoalId");

            migrationBuilder.CreateIndex(
                name: "IX_GoalTargetChanges_UserId",
                table: "GoalTargetChanges",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_IncomeAllocations_GoalContributionId",
                table: "IncomeAllocations",
                column: "GoalContributionId");

            migrationBuilder.CreateIndex(
                name: "IX_IncomeAllocations_UserId_CycleStart",
                table: "IncomeAllocations",
                columns: new[] { "UserId", "CycleStart" });

            migrationBuilder.AddForeignKey(
                name: "FK_Bills_SavingsGoals_GoalId",
                table: "Bills",
                column: "GoalId",
                principalTable: "SavingsGoals",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_GoalContributions_BillPayments_BillPaymentId",
                table: "GoalContributions",
                column: "BillPaymentId",
                principalTable: "BillPayments",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            // A goal already named as an emergency fund (the first, per person) becomes one, and it sits
            // first; the rest keep the order the goals page showed them in
            // (active first, then by target date and name). Every goal counts
            // as checked on the day it was made, for the yearly review.
            migrationBuilder.Sql("""
                UPDATE "SavingsGoals" SET "Kind" = 'Emergency', "CoverMonths" = 3
                WHERE "Id" IN (
                    SELECT DISTINCT ON ("UserId") "Id" FROM "SavingsGoals"
                    WHERE "Name" ILIKE '%emergency%' AND "Status" <> 'Cancelled'
                    ORDER BY "UserId", "Id");

                UPDATE "SavingsGoals" g SET "Order" = r.n
                FROM (
                    SELECT "Id", ROW_NUMBER() OVER (
                        PARTITION BY "UserId"
                        ORDER BY CASE WHEN "Kind" = 'Emergency' THEN 0 ELSE 1 END,
                                 CASE "Status" WHEN 'Active' THEN 0 WHEN 'Paused' THEN 1 WHEN 'Achieved' THEN 2 ELSE 3 END,
                                 "TargetDate" NULLS LAST, "Name", "Id") - 1 AS n
                    FROM "SavingsGoals") r
                WHERE g."Id" = r."Id";

                UPDATE "SavingsGoals" SET "ReviewedOn" = "CreatedAt"::date WHERE "ReviewedOn" IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Bills_SavingsGoals_GoalId",
                table: "Bills");

            migrationBuilder.DropForeignKey(
                name: "FK_GoalContributions_BillPayments_BillPaymentId",
                table: "GoalContributions");

            migrationBuilder.DropTable(
                name: "GoalTargetChanges");

            migrationBuilder.DropTable(
                name: "IncomeAllocations");

            migrationBuilder.DropIndex(
                name: "IX_GoalContributions_BillPaymentId",
                table: "GoalContributions");

            migrationBuilder.DropIndex(
                name: "IX_Bills_GoalId",
                table: "Bills");

            migrationBuilder.DropColumn(
                name: "CoverMonths",
                table: "SavingsGoals");

            migrationBuilder.DropColumn(
                name: "DueDate",
                table: "SavingsGoals");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "SavingsGoals");

            migrationBuilder.DropColumn(
                name: "Order",
                table: "SavingsGoals");

            migrationBuilder.DropColumn(
                name: "ReviewedOn",
                table: "SavingsGoals");

            migrationBuilder.DropColumn(
                name: "BillPaymentId",
                table: "GoalContributions");

            migrationBuilder.DropColumn(
                name: "GoalId",
                table: "Bills");

            migrationBuilder.AlterColumn<int>(
                name: "CategoryId",
                table: "Bills",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);
        }
    }
}
